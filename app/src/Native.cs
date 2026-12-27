using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace RustVibrance
{
    // NVIDIA Digital Vibrance through nvapi64.dll (driver level; never touches the game).
    // Function IDs verified on this machine when the PowerShell version was built.
    public static class NvDvc
    {
        [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", CallingConvention = CallingConvention.Cdecl)]
        static extern IntPtr QI(uint id);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int InitD();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int EnumD(int i, out IntPtr h);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int NameD(IntPtr h, StringBuilder name);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int GetD(IntPtr h, uint outputId, ref Info info);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int SetD(IntPtr h, uint outputId, int level);
        [StructLayout(LayoutKind.Sequential)] public struct Info { public uint Version; public int Current, Min, Max; }

        static Delegate F(uint id, Type t)
        {
            IntPtr p = QI(id);
            if (p == IntPtr.Zero) throw new Exception(string.Format("nvapi_QueryInterface(0x{0:X8}) returned null", id));
            return Marshal.GetDelegateForFunctionPointer(p, t);
        }
        static void Ok(int r, string what) { if (r != 0) throw new Exception(what + " failed, NvAPI status " + r); }

        static GetD get; static SetD set;

        // display name (\\.\DISPLAYn) -> nvapi display handle
        public static Dictionary<string, IntPtr> Init()
        {
            Ok(((InitD)F(0x0150E828, typeof(InitD)))(), "NvAPI_Initialize");
            EnumD en = (EnumD)F(0x9ABDD40D, typeof(EnumD));
            NameD nm = (NameD)F(0x22A78B05, typeof(NameD)); // NvAPI_GetAssociatedNvidiaDisplayName
            get = (GetD)F(0x4085DE45, typeof(GetD));
            set = (SetD)F(0x172409B4, typeof(SetD));
            var map = new Dictionary<string, IntPtr>(StringComparer.OrdinalIgnoreCase);
            IntPtr h;
            for (int i = 0; en(i, out h) == 0; i++)
            {
                var sb = new StringBuilder(64);
                Ok(nm(h, sb), "NvAPI_GetAssociatedNvidiaDisplayName");
                map[sb.ToString()] = h;
            }
            return map;
        }

        public static Info Get(IntPtr h)
        {
            Info i = new Info(); i.Version = (uint)(Marshal.SizeOf(typeof(Info)) | (1 << 16));
            Ok(get(h, 0, ref i), "NvAPI_GetDVCInfo");
            return i;
        }

        public static void Set(IntPtr h, int level) { Ok(set(h, 0, level), "NvAPI_SetDVCLevel"); }

        // This legacy DVC range has its minimum at the Control Panel's 50% (normal) and its maximum at 100%.
        public static int Level(Info i, int percent)
        {
            int p = Math.Min(Math.Max(percent, 50), 100);
            return (int)Math.Round(i.Min + (p - 50) / 50.0 * (i.Max - i.Min));
        }
    }

    // Windows display gamma ramp (GDI), per monitor. Carries night mode, gamma, brightness and contrast.
    public static class Gamma
    {
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateDC(string drv, string dev, string o, IntPtr d);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool GetDeviceGammaRamp(IntPtr dc, ushort[] r);
        [DllImport("gdi32.dll")] static extern bool SetDeviceGammaRamp(IntPtr dc, ushort[] r);

        static readonly Dictionary<string, IntPtr> dcs = new Dictionary<string, IntPtr>(StringComparer.OrdinalIgnoreCase);

        static IntPtr Dc(string name)
        {
            IntPtr dc;
            if (!dcs.TryGetValue(name, out dc)) { dc = CreateDC(null, name, null, IntPtr.Zero); dcs[name] = dc; }
            return dc;
        }

        public static void Reset() { foreach (var dc in dcs.Values) DeleteDC(dc); dcs.Clear(); }
        public static ushort[] Get(string name) { var r = new ushort[768]; return GetDeviceGammaRamp(Dc(name), r) ? r : null; }
        public static bool Set(string name, ushort[] r) { return SetDeviceGammaRamp(Dc(name), r); }

        public static bool Same(ushort[] a, ushort[] b)
        {
            if (a == null || b == null) return false;
            for (int i = 0; i < 768; i++) if (a[i] != b[i]) return false;
            return true;
        }

        // Night curve tuned on a real Rust night capture: ground detail sat at levels 2-19, sky ~30, nothing below 2.
        static readonly double[] NX = { 0, 2, 5, 10, 20, 35, 60, 100, 160, 255 };
        static readonly double[] NY = { 0, 10, 36, 64, 98, 126, 152, 178, 212, 255 };

        public static bool IsNeutral(Profile p) { return !p.NightOn && IsColorNeutral(p); }
        public static bool IsColorNeutral(Profile p) { return p.Gamma == 100 && p.Brightness == 0 && p.Contrast == 100; }

        static double Clamp(double v, double lo, double hi) { return v < lo ? lo : v > hi ? hi : v; }

        // t = 1 gives r, t = 0 gives the identity ramp
        public static ushort[] Blend(ushort[] r, double t)
        {
            var o = new ushort[768];
            for (int i = 0; i < 768; i++) { int id = (i % 256) * 257; o[i] = (ushort)Math.Round(id + t * (r[i] - id)); }
            return o;
        }

        // night curve (on raw levels) -> contrast -> brightness -> gamma
        public static ushort[] Build(Profile p)
        {
            var r = new ushort[768];
            double s = p.NightBoost / 100.0, c = p.Contrast / 100.0, b = p.Brightness / 200.0, g = p.Gamma / 100.0;
            int k = 0;
            for (int i = 0; i < 256; i++)
            {
                double v = i;
                if (p.NightOn)
                {
                    while (i > NX[k + 1]) k++;
                    double n = NY[k] + (NY[k + 1] - NY[k]) * (i - NX[k]) / (NX[k + 1] - NX[k]);
                    v = Clamp(i + s * (n - i), 0, 255);
                }
                double x = (v / 255.0 - 0.5) * c + 0.5 + b;
                x = Math.Pow(Clamp(x, 0, 1), 1 / g);
                ushort u = (ushort)Math.Round(x * 65535);
                if (i > 0 && u < r[i - 1]) u = r[i - 1];
                r[i] = r[256 + i] = r[512 + i] = u;
            }
            return r;
        }
    }

    static class Native
    {
        public const int WM_HOTKEY = 0x0312;
        public const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_NOREPEAT = 0x4000;
        public static readonly IntPtr HWND_BROADCAST = (IntPtr)0xffff;

        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] public static extern bool IsHungAppWindow(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string s);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);

        // a second launch broadcasts these to the running instance
        public static readonly uint ShowMsg = RegisterWindowMessage("RustVibrance.Show");
        public static readonly uint ExitMsg = RegisterWindowMessage("RustVibrance.Exit");
    }
}
