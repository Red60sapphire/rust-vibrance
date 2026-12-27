using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace RustVibrance
{
    // RustVibrance.exe --selftest <result.txt>: logic, persistence and dashboard wiring, no display changes.
    static class SelfTest
    {
        static List<string> log;
        static int fails;

        static void Check(bool ok, string what) { log.Add((ok ? "PASS  " : "FAIL  ") + what); if (!ok) fails++; }

        static bool Monotonic(ushort[] r) { for (int i = 1; i < 256; i++) if (r[i] < r[i - 1]) return false; return true; }

        public static int Run(string outPath)
        {
            log = new List<string>(); fails = 0;
            string dir = Path.Combine(Path.GetTempPath(), "RustVibranceSelfTest_" + Guid.NewGuid().ToString("N"));
            const int V = HotkeyManager.ActVibrance, N = HotkeyManager.ActNight, R = HotkeyManager.ActRestore;
            try
            {
                // ramps
                var id = Gamma.Build(Profile.Default());
                Check(id[0] == 0 && id[128] == 32896 && id[255] == 65535 && id[256 + 128] == 32896, "neutral profile builds the identity ramp");
                var night = Profile.Default(); night.NightOn = true;
                Check(Gamma.Build(night)[32] == 30943, "night ramp matches the tuned script curve (level 32 -> 30943)");
                bool mono = true;
                foreach (var g in new[] { Limits.GammaMin, 100, Limits.GammaMax })
                    foreach (var b in new[] { -Limits.BrightMax, 0, Limits.BrightMax })
                        foreach (var c in new[] { Limits.ContrastMin, 100, Limits.ContrastMax })
                            foreach (var n in new[] { false, true })
                                foreach (var s in new[] { 0, Limits.BoostMax })
                                    mono &= Monotonic(Gamma.Build(new Profile { Gamma = g, Brightness = b, Contrast = c, NightOn = n, NightBoost = s }));
                Check(mono, "every slider extreme combination gives a non-decreasing ramp");

                // persistence
                var store = new SettingsStore(dir);
                var s1 = new AppSettings();
                s1.Current.Vibrance = 77; s1.Current.NightOn = true;
                s1.Saved.Add(new Profile { Name = "Mine", Gamma = 130 });
                s1.NightKey = new HotkeyDef((int)Native.MOD_CONTROL, Keys.F8);
                s1.HotkeysOnlyWhileGame = false;
                store.SaveNow(s1);
                var l = new SettingsStore(dir).Load();
                Check(l.Current.Vibrance == 77 && l.Current.NightOn && l.Saved.Count == 1 && l.Saved[0].Name == "Mine" && l.Saved[0].Gamma == 130
                      && l.NightKey.Mods == (int)Native.MOD_CONTROL && l.NightKey.Key == (int)Keys.F8 && !l.HotkeysOnlyWhileGame,
                      "settings, profiles and keybinds survive save + load");
                File.WriteAllText(store.FilePath, "{not json");
                var bad = new SettingsStore(dir);
                var c1 = bad.Load();
                Check(c1.Current.Vibrance == 90 && bad.LastError != null && File.Exists(store.FilePath + ".bad"), "corrupt settings file falls back to defaults and is kept as .bad");
                File.WriteAllText(store.FilePath, "{\"Current\":{\"Vibrance\":400,\"Gamma\":1},\"Saved\":[{\"Name\":\"Night\"}]}");
                var cl = new SettingsStore(dir).Load();
                Check(cl.Current.Vibrance == 100 && cl.Current.Gamma == Limits.GammaMin && cl.Saved.Count == 0, "out-of-range values are clamped and reserved names dropped on load");

                // hotkey conflicts
                var k = new AppSettings { RestoreKey = new HotkeyDef(0, Keys.F9) };
                var conf = HotkeyManager.Conflicts(k);
                Check(conf.ContainsKey(R) && !conf.ContainsKey(N), "duplicate binding is flagged on the later action only");
                Check(HotkeyManager.Conflicts(new AppSettings()).Count == 0, "default bindings have no conflicts");
                Check(new HotkeyDef((int)(Native.MOD_CONTROL | Native.MOD_SHIFT), Keys.F9).Text() == "Ctrl+Shift+F9", "binding text reads Ctrl+Shift+F9");

                // profiles
                var st = new AppState(new AppSettings(), null);
                Check(st.ActiveName() == "Default", "starts on Default");
                st.Edit(p => p.NightOn = true);
                Check(st.ActiveName() == "Night", "night on top of Default is recognised as the Night profile");
                st.Edit(p => p.Vibrance = 70);
                Check(st.ActiveName() == "Custom" && st.S.LastCustom != null && st.S.LastCustom.Vibrance == 70, "editing switches to Custom and remembers the edit");
                Check(st.SaveAs("Night") != null, "saving under a built-in name is refused");
                Check(st.SaveAs("My look") == null && st.ActiveName() == "My look", "save as new profile");
                Check(st.SaveAs("my look") != null, "duplicate names are refused (case-insensitive)");
                var mine = st.S.Saved[0];
                Check(st.Rename(mine, "Dark") == null && mine.Name == "Dark", "rename saved profile");
                Check(st.Rename(Profile.Default(), "X") != null && st.Delete(Profile.Default()) != null, "built-ins can't be renamed or deleted");
                st.RestoreDefaults();
                Check(st.ActiveName() == "Default" && st.P.Vibrance == 90, "restore defaults");
                st.Load(mine);
                Check(st.P.Vibrance == 70 && st.ActiveName() == "Dark", "load saved profile");
                st.Edit(p => p.Contrast = 120);
                Check(st.Overwrite(mine) == null && mine.Contrast == 120 && st.ActiveName() == "Dark", "update saved profile with current settings");
                Check(st.Delete(mine) == null && st.S.Saved.Count == 0, "delete saved profile");

                // dashboard wiring (form is created but never shown)
                var ui = new AppState(new AppSettings(), null);
                using (var f = new MainForm(ui, null, null))
                {
                    f.tVib.Checked = false;
                    Check(!ui.P.VibranceOn, "vibrance toggle updates the shared state");
                    f.sVib.Value = 66;
                    Check(ui.P.Vibrance == 66, "vibrance slider updates the shared state");
                    f.tNight.Checked = true; f.sBoost.Value = 120; f.sNightVib.Value = 95; f.sGamma.Value = 140; f.sBright.Value = -10; f.sContrast.Value = 110;
                    Check(ui.P.NightOn && ui.P.NightBoost == 120 && ui.P.NightVibrance == 95 && ui.P.Gamma == 140 && ui.P.Brightness == -10 && ui.P.Contrast == 110,
                          "night and color controls update the shared state");
                    ui.RestoreDefaults();
                    Check(f.tVib.Checked && !f.tNight.Checked && f.sVib.Value == 90 && f.sGamma.Value == 100 && f.sContrast.Value == 100,
                          "a state change (restore defaults) updates the dashboard controls");
                    ui.Edit(p => p.NightOn = true);   // what a hotkey or the tray does
                    Check(f.tNight.Checked && f.lActive.Text == "Night", "hotkey/tray-style edits show up in the dashboard and active profile");
                    f.tOnlyGame.Checked = false;
                    Check(!ui.S.HotkeysOnlyWhileGame, "hotkeys-only-while-Rust toggle updates the shared state");

                    f.ShowPage("Hotkeys");
                    f.StartRecording(V);
                    f.RecordKey(Keys.Control | Keys.ControlKey);
                    Check(f.recordingAction == V, "a modifier on its own keeps recording");
                    f.RecordKey(Keys.Control | Keys.Alt | Keys.F7);
                    Check(ui.S.VibranceKey.Text() == "Ctrl+Alt+F7" && f.recordingAction == 0 && f.kcVib.Text == "Ctrl+Alt+F7", "recording captures a combination and shows it beside the control");
                    f.StartRecording(R);
                    f.RecordKey(Keys.F9);
                    Check(f.hkChip[R].Problem && f.hkStatus[R].Text.StartsWith("Same keys"), "recording a key that's already used shows a conflict");
                    f.StartRecording(N);
                    f.RecordKey(Keys.Escape);
                    Check(ui.S.NightKey.Key == (int)Keys.F9 && f.recordingAction == 0, "Esc cancels recording and keeps the old key");
                    Check(f.plist.Items.Count >= 4, "profile list shows built-ins and Custom");
                }

                // start with Windows, against a throwaway key instead of the real Run key
                Startup.RunKey = @"Software\RustVibranceSelfTest";
                Startup.Set(true);
                bool on = Startup.Enabled;
                Startup.Set(false);
                Check(on && !Startup.Enabled, "start-with-Windows writes and removes its Run value");
                Registry.CurrentUser.DeleteSubKeyTree(@"Software\RustVibranceSelfTest", false);
            }
            catch (Exception ex) { Check(false, "exception: " + ex); }
            finally { try { Directory.Delete(dir, true); } catch { } }
            log.Add(fails == 0 ? "ALL PASSED" : fails + " FAILED");
            File.WriteAllLines(outPath, log);
            return fails == 0 ? 0 : 1;
        }
    }
}
