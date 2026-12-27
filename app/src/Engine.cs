using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace RustVibrance
{
    // Applies the current profile to the monitor the game is on, and puts every display back afterwards.
    class Engine
    {
        public class RestoreData { public Dictionary<string, int> Dvc = new Dictionary<string, int>(); public Dictionary<string, int[]> Ramps = new Dictionary<string, int[]>(); }

        readonly AppState st;
        readonly string restorePath;
        readonly Timer timer = new Timer();
        Dictionary<string, IntPtr> nv;                 // null when NvAPI is unavailable
        List<string> names = new List<string>();
        readonly Dictionary<string, int> origDvc = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, ushort[]> origRamp = new Dictionary<string, ushort[]>(StringComparer.OrdinalIgnoreCase);
        bool needReinit, stopped;
        string rampKey, rejectedKey; ushort[] ramp;
        int limitedPct;                                 // >0 when Windows only accepted a weaker version of the ramp
        string statusSig;

        public IntPtr GameWindow;
        public bool GameHung;
        public string GameScreen;
        public bool VibranceActive, NightActive, ColorActive;
        public string NvError, GammaError;
        public event EventHandler StatusChanged;

        public bool GameRunning { get { return GameWindow != IntPtr.Zero; } }
        public bool VibranceSupported { get { return nv != null; } }

        public Engine(AppState state, string restoreFile)
        {
            st = state;
            restorePath = restoreFile;
            timer.Tick += delegate { Tick(); };
            st.Changed += delegate { if (!stopped) Tick(); };
            SystemEvents.DisplaySettingsChanged += delegate { needReinit = true; };
        }

        public void Start()
        {
            InitDisplays();
            // A restore file left behind means the last run ended without restoring (crash, kill, power loss):
            // put those true originals back first so a boosted value is never mistaken for "normal".
            RestoreData old = null;
            try { if (File.Exists(restorePath)) old = new JavaScriptSerializer().Deserialize<RestoreData>(File.ReadAllText(restorePath)); }
            catch { old = null; }
            if (old != null)
            {
                foreach (var kv in old.Dvc) if (nv != null && nv.ContainsKey(kv.Key)) TrySetDvc(kv.Key, kv.Value);
                foreach (var kv in old.Ramps) if (kv.Value != null && kv.Value.Length == 768) Gamma.Set(kv.Key, kv.Value.Select(v => (ushort)v).ToArray());
            }
            CaptureMissing(old);
            timer.Interval = 1500;
            timer.Start();
            Tick();
        }

        void InitDisplays()
        {
            names = Screen.AllScreens.Select(s => s.DeviceName).ToList();
            Gamma.Reset();
            try { nv = NvDvc.Init(); NvError = null; }
            catch (Exception ex) { nv = null; NvError = "NVIDIA vibrance unavailable: " + ex.Message; }
        }

        void CaptureMissing(RestoreData old)
        {
            foreach (var n in names)
            {
                if (!origDvc.ContainsKey(n) && nv != null && nv.ContainsKey(n))
                {
                    int v;
                    if (old != null && old.Dvc.TryGetValue(n, out v)) origDvc[n] = v;
                    else try { origDvc[n] = NvDvc.Get(nv[n]).Current; } catch { }
                }
                if (!origRamp.ContainsKey(n))
                {
                    int[] r;
                    if (old != null && old.Ramps.TryGetValue(n, out r) && r != null && r.Length == 768) origRamp[n] = r.Select(v => (ushort)v).ToArray();
                    else { var cur = Gamma.Get(n); if (cur != null) origRamp[n] = cur; }
                }
            }
            WriteRestoreFile();
        }

        void WriteRestoreFile()
        {
            var d = new RestoreData();
            foreach (var kv in origDvc) d.Dvc[kv.Key] = kv.Value;
            foreach (var kv in origRamp) d.Ramps[kv.Key] = kv.Value.Select(v => (int)v).ToArray();
            try { File.WriteAllText(restorePath, new JavaScriptSerializer().Serialize(d)); } catch { }
        }

        bool TrySetDvc(string n, int level)
        {
            try { NvDvc.Set(nv[n], level); return true; } catch (Exception ex) { NvError = ex.Message; return false; }
        }

        IntPtr FindGame(out bool hung)
        {
            hung = false;
            IntPtr found = IntPtr.Zero;
            foreach (var p in Process.GetProcessesByName(st.Target))
            {
                using (p)
                {
                    IntPtr h;
                    try { h = p.MainWindowHandle; } catch { continue; }
                    if (h == IntPtr.Zero || found != IntPtr.Zero) continue;
                    // a crashed/frozen game (Windows marks its window hung after ~5 s) counts as closed
                    if (Native.IsHungAppWindow(h)) { hung = true; continue; }
                    found = h;
                }
            }
            return found;
        }

        public void Tick()
        {
            if (stopped) return;
            try { TickCore(); }
            catch (Exception ex) { NvError = "Unexpected error: " + ex.Message; needReinit = true; }
            RaiseIfChanged();
        }

        void TickCore()
        {
            if (needReinit) { needReinit = false; InitDisplays(); CaptureMissing(null); }

            bool hung;
            IntPtr h = FindGame(out hung);
            GameWindow = h; GameHung = hung && h == IntPtr.Zero;
            GameScreen = h != IntPtr.Zero ? Screen.FromHandle(h).DeviceName : null;
            // poll faster only while there is something to keep applied
            timer.Interval = h != IntPtr.Zero ? 500 : 1500;

            Profile p = st.P;
            string key = p.NightOn + "|" + p.NightBoost + "|" + p.Gamma + "|" + p.Brightness + "|" + p.Contrast;
            if (key != rampKey) { rampKey = key; ramp = Gamma.Build(p); limitedPct = 0; rejectedKey = null; GammaError = null; }

            bool nvFailed = false, vibOn = false, nightOn = false, colorOn = false;
            foreach (var n in names)
            {
                bool here = GameScreen != null && string.Equals(n, GameScreen, StringComparison.OrdinalIgnoreCase);

                if (nv != null && nv.ContainsKey(n) && origDvc.ContainsKey(n))
                {
                    try
                    {
                        var info = NvDvc.Get(nv[n]);
                        int want = here && p.VibranceOn ? NvDvc.Level(info, p.NightOn ? p.NightVibrance : p.Vibrance) : origDvc[n];
                        // compare with the driver, not with what we last set: driver resets (TDR, mode switches) get re-applied
                        if (info.Current != want) NvDvc.Set(nv[n], want);
                        if (here && p.VibranceOn) vibOn = true;
                    }
                    catch (Exception ex) { NvError = "Vibrance: " + ex.Message; nvFailed = true; }
                }

                if (origRamp.ContainsKey(n))
                {
                    bool apply = here && !Gamma.IsNeutral(p);
                    ushort[] want = apply ? ramp : origRamp[n];
                    var cur = Gamma.Get(n);
                    if (cur != null && !Gamma.Same(cur, want))
                    {
                        if (apply && rejectedKey == key) { }          // already refused; wait for a change
                        else if (Gamma.Set(n, want)) { }
                        else if (apply)
                        {
                            // Windows rejects some strong combinations; use the strongest blend toward normal it accepts
                            ushort[] fit = null;
                            for (int t = 9; t >= 1 && fit == null; t--)
                            {
                                var r = Gamma.Blend(want, t / 10.0);
                                if (Gamma.Set(n, r)) { fit = r; limitedPct = t * 10; }
                            }
                            if (fit != null)
                            {
                                ramp = want = fit;
                                GammaError = "Windows limits this night/gamma/brightness/contrast combination, so it is applied at " + limitedPct + "% strength.";
                            }
                            else { rejectedKey = key; GammaError = "Windows refused this night/gamma/brightness/contrast combination. Try milder values."; }
                        }
                    }
                    if (apply && Gamma.Same(Gamma.Get(n), want)) { nightOn |= p.NightOn; colorOn |= !Gamma.IsColorNeutral(p); }
                }
            }
            if (!nvFailed && nv != null) NvError = null;
            if (nvFailed) needReinit = true;                         // e.g. handles invalid after a driver reset
            if (Gamma.IsNeutral(p)) { GammaError = null; rejectedKey = null; }
            VibranceActive = vibOn; NightActive = nightOn; ColorActive = colorOn;
        }

        void RaiseIfChanged()
        {
            string sig = GameWindow + "|" + GameHung + "|" + GameScreen + "|" + VibranceActive + NightActive + ColorActive + "|" + NvError + "|" + GammaError;
            if (sig == statusSig) return;
            statusSig = sig;
            if (StatusChanged != null) StatusChanged(this, EventArgs.Empty);
        }

        // Put every display back; returns false if anything could not be restored (restore file is then kept).
        public bool Shutdown()
        {
            if (stopped) return true;
            stopped = true;
            timer.Stop();
            bool ok = true;
            foreach (var kv in origDvc) if (nv != null && nv.ContainsKey(kv.Key)) ok &= TrySetDvc(kv.Key, kv.Value);
            foreach (var kv in origRamp) ok &= Gamma.Set(kv.Key, kv.Value);
            if (ok) try { File.Delete(restorePath); } catch { }
            return ok;
        }
    }
}
