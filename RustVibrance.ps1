# Raises NVIDIA Digital Vibrance while Rust is running (focused or not), restores it when Rust closes.
# Driver-level only (nvapi64.dll): nothing touches the game process or its files.
param(
    [int]$Percent = 90,              # Control Panel scale: 50 = normal, 100 = max
    [double]$NightStrength = 1.0,    # night curve: 0 = off, 1 = tuned, up to ~1.5 = stronger (more grey/banding)
    [int]$NightPercent = 100,        # vibrance while night mode is on (lifted shadows look grey without extra color)
    [string]$NightKey = 'F9',        # toggles night brightness; only grabbed while Rust is running
    [string]$Target = 'RustClient',  # process name to watch (no .exe)
    [switch]$Status                  # print current level per display and exit
)

Add-Type -AssemblyName System.Windows.Forms
Add-Type @'
using System;
using System.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public static class NvDvc {
    [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", CallingConvention = CallingConvention.Cdecl)]
    static extern IntPtr QI(uint id);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int InitD();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int EnumD(int i, out IntPtr h);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int NameD(IntPtr h, StringBuilder name);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int GetD(IntPtr h, uint outputId, ref Info info);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int SetD(IntPtr h, uint outputId, int level);
    [StructLayout(LayoutKind.Sequential)] public struct Info { public uint Version; public int Current, Min, Max; }

    static Delegate F(uint id, Type t) {
        IntPtr p = QI(id);
        if (p == IntPtr.Zero) throw new Exception(string.Format("nvapi_QueryInterface(0x{0:X8}) returned null", id));
        return Marshal.GetDelegateForFunctionPointer(p, t);
    }
    static void Ok(int r, string what) { if (r != 0) throw new Exception(what + " failed, NvAPI status " + r); }

    static GetD get; static SetD set;
    // display name (\\.\DISPLAYn) -> nvapi display handle
    public static Dictionary<string, IntPtr> Init() {
        Ok(((InitD)F(0x0150E828, typeof(InitD)))(), "NvAPI_Initialize");
        EnumD en = (EnumD)F(0x9ABDD40D, typeof(EnumD));
        NameD nm = (NameD)F(0x22A78B05, typeof(NameD)); // NvAPI_GetAssociatedNvidiaDisplayName
        get = (GetD)F(0x4085DE45, typeof(GetD));
        set = (SetD)F(0x172409B4, typeof(SetD));
        var map = new Dictionary<string, IntPtr>(StringComparer.OrdinalIgnoreCase);
        IntPtr h;
        for (int i = 0; en(i, out h) == 0; i++) {
            var sb = new StringBuilder(64);
            Ok(nm(h, sb), "NvAPI_GetAssociatedNvidiaDisplayName");
            map[sb.ToString()] = h;
        }
        return map;
    }
    public static Info Get(IntPtr h) {
        Info i = new Info(); i.Version = (uint)(Marshal.SizeOf(typeof(Info)) | (1 << 16));
        Ok(get(h, 0, ref i), "NvAPI_GetDVCInfo");
        return i;
    }
    public static void Set(IntPtr h, int level) { Ok(set(h, 0, level), "NvAPI_SetDVCLevel"); }
}
// Windows display gamma ramp (GDI), per monitor
public static class Gamma {
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateDC(string drv, string dev, string o, IntPtr d);
    [DllImport("gdi32.dll")] static extern bool GetDeviceGammaRamp(IntPtr dc, ushort[] r);
    [DllImport("gdi32.dll")] static extern bool SetDeviceGammaRamp(IntPtr dc, ushort[] r);
    static Dictionary<string, IntPtr> dcs = new Dictionary<string, IntPtr>(StringComparer.OrdinalIgnoreCase);
    static IntPtr Dc(string name) {
        IntPtr dc;
        if (!dcs.TryGetValue(name, out dc)) { dc = CreateDC(null, name, null, IntPtr.Zero); dcs[name] = dc; }
        return dc;
    }
    public static ushort[] Get(string name) {
        var r = new ushort[768];
        if (!GetDeviceGammaRamp(Dc(name), r)) throw new Exception("GetDeviceGammaRamp failed for " + name);
        return r;
    }
    public static void Set(string name, ushort[] r) {
        if (!SetDeviceGammaRamp(Dc(name), r)) throw new Exception("SetDeviceGammaRamp failed for " + name);
    }
    public static bool Is(string name, ushort[] r) {
        var cur = Get(name);
        for (int i = 0; i < 768; i++) if (cur[i] != r[i]) return false;
        return true;
    }
    // Piecewise-linear curve through (xs, ys) on the 0-255 scale, blended with identity by strength.
    public static ushort[] Curve(double[] xs, double[] ys, double strength) {
        var r = new ushort[768]; int k = 0;
        for (int i = 0; i < 256; i++) {
            while (i > xs[k + 1]) k++;
            double c = ys[k] + (ys[k + 1] - ys[k]) * (i - xs[k]) / (xs[k + 1] - xs[k]);
            double y = Math.Max(0, Math.Min(255, i + strength * (c - i))) / 255.0;
            r[i] = r[256 + i] = r[512 + i] = (ushort)Math.Round(y * 65535);
            if (i > 0 && r[i] < r[i - 1]) throw new Exception("night curve is not increasing at " + i);
        }
        return r;
    }
}
// global hotkey without a window: WM_HOTKEY lands in this thread's message queue
public static class Hotkey {
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr w, l; public uint time; public int x, y; }
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll")] static extern bool PeekMessage(out MSG m, IntPtr h, uint min, uint max, uint remove);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] public static extern bool IsHungAppWindow(IntPtr h);
    public static bool On(uint vk) { return RegisterHotKey(IntPtr.Zero, 1, 0x4000 /* MOD_NOREPEAT */, vk); }
    public static void Off() { UnregisterHotKey(IntPtr.Zero, 1); }
    public static int Presses() { MSG m; int n = 0; while (PeekMessage(out m, IntPtr.Zero, 0x0312, 0x0312, 1)) n++; return n; }
}
'@

$displays = [NvDvc]::Init()
if ($Status) {
    foreach ($n in $displays.Keys) { $i = [NvDvc]::Get($displays[$n]); "$n current=$($i.Current) min=$($i.Min) max=$($i.Max) gamma[32]=$([Gamma]::Get($n)[32])" }
    return
}

# one watcher only: a second copy started while Rust is boosted would record the boost as "original"
$mutex = New-Object System.Threading.Mutex($false, 'Local\RustVibrance')
if (-not $mutex.WaitOne(0)) { Write-Host 'Rust Vibrance is already running.'; Start-Sleep 3; return }

# This legacy DVC range has its minimum at the Control Panel's 50% (normal) and its maximum at 100%.
function Get-Level($i, $pct) { $p = [Math]::Min([Math]::Max($pct, 50), 100); [int][Math]::Round($i.Min + ($p - 50) / 50.0 * ($i.Max - $i.Min)) }
$orig = @{}; $boost = @{}; $nightBoost = @{}
foreach ($n in $displays.Keys) {
    $i = [NvDvc]::Get($displays[$n])
    $orig[$n] = $i.Current
    $boost[$n] = Get-Level $i $Percent
    $nightBoost[$n] = Get-Level $i $NightPercent
    Write-Host "$n original=$($i.Current) boost=$($boost[$n]) (range $($i.Min)..$($i.Max))"
}
$origRamp = @{}; foreach ($n in $displays.Keys) { $origRamp[$n] = [Gamma]::Get($n) }
# Tuned on a real Rust night capture: ground detail sat at levels 2-19, sky ~30, nothing below 2.
# Stretch 2-20 hard, keep 0 black, ease off above 35 so lit things don't blow out.
$nightRamp = [Gamma]::Curve([double[]](0, 2, 5, 10, 20, 35, 60, 100, 160, 255), [double[]](0, 10, 36, 64, 98, 126, 152, 178, 212, 255), $NightStrength)
$vk = [uint32][System.Windows.Forms.Keys]$NightKey
$night = $false; $keyOn = $false
Write-Host "Watching for $Target. $NightKey toggles night brightness. Press Ctrl+C to stop (everything is restored on exit)."
Write-Host "hotkey thread $([Hotkey]::GetCurrentThreadId())"

try {
    while ($true) {
        $want = $orig.Clone(); $wantRamp = $origRamp.Clone()
        # boost while the game has a window at all, focused or not
        # a crashed/frozen game (Windows marks its window hung after ~5 s) counts as closed
        $proc = Get-Process $Target -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 -and -not [Hotkey]::IsHungAppWindow($_.MainWindowHandle) } | Select-Object -First 1
        # grab the hotkey only while the game runs, so the key works normally in other apps otherwise
        if ($proc -and -not $keyOn) {
            $keyOn = [Hotkey]::On($vk)
            if (-not $keyOn) { Write-Host "Could not register $NightKey (another program has it)." }
        }
        elseif (-not $proc -and $keyOn) { [Hotkey]::Off(); $keyOn = $false }
        if ([Hotkey]::Presses() % 2) { $night = -not $night; Write-Host "$(Get-Date -f HH:mm:ss) night brightness $(if ($night) {'on'} else {'off'})" }
        if ($proc) {
            # boost only the monitor the game window is on (a minimized window counts where it was)
            $screen = [System.Windows.Forms.Screen]::FromHandle($proc.MainWindowHandle).DeviceName
            if ($want.ContainsKey($screen)) { $want[$screen] = $boost[$screen]; if ($night) { $want[$screen] = $nightBoost[$screen]; $wantRamp[$screen] = $nightRamp } }
        }
        foreach ($n in $displays.Keys) {
            if (-not [Gamma]::Is($n, $wantRamp[$n])) { [Gamma]::Set($n, $wantRamp[$n]) }
            # compare with the driver, not with what we last set: the driver can reset it (e.g. fullscreen mode switches)
            if ([NvDvc]::Get($displays[$n]).Current -ne $want[$n]) {
                [NvDvc]::Set($displays[$n], $want[$n])
                Write-Host "$(Get-Date -f HH:mm:ss) $n -> $($want[$n])"
            }
        }
        Start-Sleep -Milliseconds 200
    }
}
finally {
    if ($keyOn) { [Hotkey]::Off() }
    foreach ($n in $displays.Keys) { [NvDvc]::Set($displays[$n], $orig[$n]); [Gamma]::Set($n, $origRamp[$n]) }
    Write-Host "Restored original vibrance and brightness."
}
