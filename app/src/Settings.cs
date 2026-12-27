using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace RustVibrance
{
    public class Profile
    {
        public string Name = "";
        public bool VibranceOn = true;
        public int Vibrance = 90;        // Control Panel scale, 50 = normal
        public bool NightOn;
        public int NightBoost = 100;     // % of the tuned night curve
        public int NightVibrance = 100;  // vibrance while night mode is on
        public int Gamma = 100;          // x100: 100 = 1.00
        public int Brightness;           // -50..50
        public int Contrast = 100;       // %

        public Profile Clone() { return (Profile)MemberwiseClone(); }

        public Profile Named(string name) { var p = Clone(); p.Name = name; return p; }

        public bool SameValues(Profile o)
        {
            return o != null && VibranceOn == o.VibranceOn && Vibrance == o.Vibrance && NightOn == o.NightOn
                && NightBoost == o.NightBoost && NightVibrance == o.NightVibrance && Gamma == o.Gamma
                && Brightness == o.Brightness && Contrast == o.Contrast;
        }

        public void CopyValuesFrom(Profile o)
        {
            string n = Name;
            VibranceOn = o.VibranceOn; Vibrance = o.Vibrance; NightOn = o.NightOn; NightBoost = o.NightBoost;
            NightVibrance = o.NightVibrance; Gamma = o.Gamma; Brightness = o.Brightness; Contrast = o.Contrast;
            Name = n;
        }

        static int C(int v, int lo, int hi) { return Math.Min(Math.Max(v, lo), hi); }

        public void Clamp()
        {
            Vibrance = C(Vibrance, Limits.VibMin, 100); NightVibrance = C(NightVibrance, Limits.VibMin, 100);
            NightBoost = C(NightBoost, 0, Limits.BoostMax); Gamma = C(Gamma, Limits.GammaMin, Limits.GammaMax);
            Brightness = C(Brightness, -Limits.BrightMax, Limits.BrightMax); Contrast = C(Contrast, Limits.ContrastMin, Limits.ContrastMax);
            if (Name == null) Name = "";
        }

        public static Profile Default() { return new Profile { Name = "Default" }; }

        public static List<Profile> BuiltIns()
        {
            return new List<Profile>
            {
                Default(),
                new Profile { Name = "Daytime", Vibrance = 80, Contrast = 105 },
                new Profile { Name = "Night", NightOn = true },
            };
        }

        public static bool IsReservedName(string n)
        {
            foreach (var b in BuiltIns()) if (string.Equals(b.Name, n, StringComparison.OrdinalIgnoreCase)) return true;
            return string.Equals(n, "Custom", StringComparison.OrdinalIgnoreCase);
        }
    }

    // Slider ranges. Each slider alone is accepted by Windows at its extremes (tested); strong combinations
    // can still be refused, and the engine then applies the strongest blend Windows accepts.
    public static class Limits
    {
        public const int VibMin = 50, BoostMax = 130, GammaMin = 50, GammaMax = 250, BrightMax = 50, ContrastMin = 50, ContrastMax = 150;
    }

    public class HotkeyDef
    {
        public int Mods;   // Native.MOD_ALT | MOD_CONTROL | MOD_SHIFT
        public int Key;    // System.Windows.Forms.Keys value, 0 = not set

        public HotkeyDef() { }
        public HotkeyDef(int mods, Keys key) { Mods = mods; Key = (int)key; }

        public bool Same(HotkeyDef o) { return Key != 0 && o != null && o.Key == Key && o.Mods == Mods; }

        public string Text()
        {
            if (Key == 0) return "Not set";
            string s = "";
            if ((Mods & Native.MOD_CONTROL) != 0) s += "Ctrl+";
            if ((Mods & Native.MOD_ALT) != 0) s += "Alt+";
            if ((Mods & Native.MOD_SHIFT) != 0) s += "Shift+";
            return s + KeyName((Keys)Key);
        }

        static string KeyName(Keys k)
        {
            if (k >= Keys.D0 && k <= Keys.D9) return ((int)(k - Keys.D0)).ToString();
            switch (k)
            {
                case Keys.Next: return "PageDown";
                case Keys.Prior: return "PageUp";
                case Keys.Oemtilde: return "`";
                case Keys.OemMinus: return "-";
                case Keys.Oemplus: return "=";
                case Keys.OemOpenBrackets: return "[";
                case Keys.Oem6: return "]";
                case Keys.Oem5: return "\\";
                case Keys.Oem1: return ";";
                case Keys.Oem7: return "'";
                case Keys.Oemcomma: return ",";
                case Keys.OemPeriod: return ".";
                case Keys.OemQuestion: return "/";
                default: return k.ToString();
            }
        }
    }

    public class AppSettings
    {
        public int Version = 1;
        public Profile Current = Profile.Default();
        public Profile LastCustom;                       // last unsaved edit, shown as the "Custom" profile
        public List<Profile> Saved = new List<Profile>();
        public HotkeyDef VibranceKey = new HotkeyDef(0, Keys.F10);
        public HotkeyDef NightKey = new HotkeyDef(0, Keys.F9);
        public HotkeyDef RestoreKey = new HotkeyDef();
        public bool HotkeysOnlyWhileGame = true;
        public string Target = "RustClient";
        public bool TrayTipShown;

        public static HotkeyDef DefaultKey(int action)
        {
            return action == HotkeyManager.ActVibrance ? new HotkeyDef(0, Keys.F10)
                 : action == HotkeyManager.ActNight ? new HotkeyDef(0, Keys.F9) : new HotkeyDef();
        }

        public HotkeyDef Key(int action)
        {
            return action == HotkeyManager.ActVibrance ? VibranceKey : action == HotkeyManager.ActNight ? NightKey : RestoreKey;
        }

        public void SetKey(int action, HotkeyDef d)
        {
            if (action == HotkeyManager.ActVibrance) VibranceKey = d;
            else if (action == HotkeyManager.ActNight) NightKey = d;
            else RestoreKey = d;
        }
    }

    class SettingsStore
    {
        public readonly string Dir, FilePath, RestorePath;
        public string LastError;
        readonly Timer saveTimer = new Timer { Interval = 400 };
        AppSettings pending;

        public SettingsStore(string dir)
        {
            Dir = dir;
            Directory.CreateDirectory(dir);
            FilePath = Path.Combine(dir, "settings.json");
            RestorePath = Path.Combine(dir, "restore.json");
            saveTimer.Tick += delegate { saveTimer.Stop(); SaveNow(pending); };
        }

        public static string DefaultDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RustVibrance"); }
        }

        public AppSettings Load()
        {
            if (!File.Exists(FilePath)) return new AppSettings();
            try { return Sanitize(new JavaScriptSerializer().Deserialize<AppSettings>(File.ReadAllText(FilePath))); }
            catch (Exception ex)
            {
                // keep the broken file for inspection, start from defaults
                try { File.Copy(FilePath, FilePath + ".bad", true); } catch { }
                LastError = "Settings file was unreadable and was reset (copy kept as settings.json.bad): " + ex.Message;
                return new AppSettings();
            }
        }

        static AppSettings Sanitize(AppSettings s)
        {
            if (s == null) s = new AppSettings();
            if (s.Current == null) s.Current = Profile.Default();
            if (s.Saved == null) s.Saved = new List<Profile>();
            s.Saved.RemoveAll(p => p == null || string.IsNullOrWhiteSpace(p.Name) || Profile.IsReservedName(p.Name));
            s.Current.Clamp();
            if (s.LastCustom != null) s.LastCustom.Clamp();
            foreach (var p in s.Saved) p.Clamp();
            if (s.VibranceKey == null) s.VibranceKey = AppSettings.DefaultKey(HotkeyManager.ActVibrance);
            if (s.NightKey == null) s.NightKey = AppSettings.DefaultKey(HotkeyManager.ActNight);
            if (s.RestoreKey == null) s.RestoreKey = new HotkeyDef();
            if (string.IsNullOrWhiteSpace(s.Target)) s.Target = "RustClient";
            return s;
        }

        public void SaveSoon(AppSettings s) { pending = s; saveTimer.Stop(); saveTimer.Start(); }

        public void SaveNow(AppSettings s)
        {
            saveTimer.Stop();
            if (s == null) return;
            try
            {
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(s));
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null); else File.Move(tmp, FilePath);
                LastError = null;
            }
            catch (Exception ex) { LastError = "Could not save settings: " + ex.Message; }
        }
    }

    static class Startup
    {
        public static string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";  // overridden by the self-test
        const string Name = "RustVibrance";

        public static bool Enabled
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue(Name) != null; }
        }

        public static void Set(bool on)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) k.SetValue(Name, "\"" + Application.ExecutablePath + "\" --tray");
                else k.DeleteValue(Name, false);
            }
        }
    }

    // One place for settings: dashboard, hotkeys, profiles and tray all edit through here and listen to Changed.
    class AppState
    {
        public AppSettings S;
        public readonly SettingsStore Store;
        public string TargetOverride;
        public event EventHandler Changed;

        public AppState(AppSettings s, SettingsStore store) { S = s; Store = store; }

        public string Target { get { return string.IsNullOrEmpty(TargetOverride) ? S.Target : TargetOverride; } }
        public Profile P { get { return S.Current; } }

        public void Edit(Action<Profile> change) { change(S.Current); Commit(); }

        public void Commit()
        {
            S.Current.Clamp();
            S.Current.Name = "";
            if (ActiveName() == "Custom") S.LastCustom = S.Current.Named("Custom");
            if (Store != null) Store.SaveSoon(S);
            if (Changed != null) Changed(this, EventArgs.Empty);
        }

        public string ActiveName()
        {
            foreach (var p in Profile.BuiltIns()) if (p.SameValues(S.Current)) return p.Name;
            foreach (var p in S.Saved) if (p.SameValues(S.Current)) return p.Name;
            return "Custom";
        }

        public List<Profile> All()
        {
            var l = Profile.BuiltIns();
            if (S.LastCustom != null) l.Add(S.LastCustom.Named("Custom"));
            l.AddRange(S.Saved);
            return l;
        }

        public bool IsSaved(Profile p) { return S.Saved.Contains(p); }

        public void Load(Profile p) { S.Current = p.Named(""); Commit(); }
        public void RestoreDefaults() { Load(Profile.Default()); }

        // returns an error message, or null on success
        string CheckName(string name, Profile except)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return "Enter a name.";
            if (name.Length > 40) return "Keep the name under 40 characters.";
            if (Profile.IsReservedName(name)) return "\"" + name + "\" is a built-in profile name.";
            foreach (var p in S.Saved)
                if (p != except && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return "A profile named \"" + name + "\" already exists.";
            return null;
        }

        public string SaveAs(string name)
        {
            string err = CheckName(name, null);
            if (err != null) return err;
            S.Saved.Add(S.Current.Named(name.Trim()));
            Commit();
            return null;
        }

        public string Rename(Profile p, string name)
        {
            if (!IsSaved(p)) return "Built-in profiles can't be renamed.";
            string err = CheckName(name, p);
            if (err != null) return err;
            p.Name = name.Trim();
            Commit();
            return null;
        }

        public string Delete(Profile p)
        {
            if (!IsSaved(p)) return "Built-in profiles can't be deleted.";
            S.Saved.Remove(p);
            Commit();
            return null;
        }

        public string Overwrite(Profile p)
        {
            if (!IsSaved(p)) return "Built-in profiles can't be changed. Use \"Save as new\".";
            p.CopyValuesFrom(S.Current);
            Commit();
            return null;
        }
    }
}
