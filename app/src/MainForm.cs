using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RustVibrance
{
    class MainForm : Form
    {
        readonly AppState st;
        readonly Engine eng;          // null in preview/self-test
        readonly HotkeyManager hot;   // null in preview/self-test
        readonly Panel root, side, main;
        readonly Label pageTitle, pageSub, sideStatus;
        readonly Dictionary<string, Panel> pages = new Dictionary<string, Panel>();
        readonly Dictionary<string, NavButton> navs = new Dictionary<string, NavButton>();
        static readonly string[] PageNames = { "Display", "Hotkeys", "Profiles", "Settings" };
        static readonly string[] PageGlyphs = { "\uE706", "\uE765", "\uE77B", "\uE713" };
        static readonly string[] PageSubs =
        {
            "Vibrance, night mode and color for the monitor Rust is on",
            "Global shortcuts that work while the dashboard is hidden",
            "Switch between saved looks",
            "Startup, game detection and safety",
        };

        internal Pill pGame, pVib, pNight, pColor;
        internal Label lError;
        internal ToggleSwitch tVib, tNight, tOnlyGame, tStartup;
        internal Slider sVib, sBoost, sNightVib, sGamma, sBright, sContrast;
        Label vVib, vBoost, vNightVib, vGamma, vBright, vContrast;
        internal KeyChip kcVib, kcNight;
        internal FlatButton bRestoreAll;
        internal readonly Dictionary<int, KeyChip> hkChip = new Dictionary<int, KeyChip>();
        internal readonly Dictionary<int, Label> hkStatus = new Dictionary<int, Label>();
        internal readonly Dictionary<int, FlatButton> hkRecord = new Dictionary<int, FlatButton>();
        internal int recordingAction;
        internal ProfileList plist;
        internal Label lActive, lProfMsg;
        internal FlatButton bLoad, bSaveAs, bUpdate, bRename, bDelete;
        TextBox tTarget;
        bool syncing;
        public bool AllowClose, SnapshotMode;
        public string CurrentPage = "Display";
        public event EventHandler ExitClicked, HiddenToTray;

        public MainForm(AppState state, Engine engine, HotkeyManager hotkeys)
        {
            st = state; eng = engine; hot = hotkeys;
            Text = "Rust Vibrance";
            ClientSize = new Size(1000, 660);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.F(9.5f);
            KeyPreview = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            root = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
            Controls.Add(root);

            side = new Panel { Location = new Point(0, 0), Size = new Size(220, 660), BackColor = Theme.Side };
            side.Paint += PaintSide;
            typeof(Panel).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(side, true, null);
            root.Controls.Add(side);
            for (int i = 0; i < PageNames.Length; i++)
            {
                string name = PageNames[i];
                var nb = new NavButton(name, PageGlyphs[i]) { Location = new Point(12, 104 + i * 48) };
                nb.Click += delegate { ShowPage(name); };
                side.Controls.Add(nb);
                navs[name] = nb;
            }
            sideStatus = Theme.Label(side, "", Theme.F(8.5f), Theme.Muted, 22, 604, 186, 40);

            main = new Panel { Location = new Point(220, 0), Size = new Size(780, 660), BackColor = Theme.Bg };
            root.Controls.Add(main);
            pageTitle = Theme.Label(main, "", Theme.F(17, true), Theme.Text, 26, 20);
            pageSub = Theme.Label(main, "", Theme.F(9.5f), Theme.Muted, 29, 56);
            pGame = AddPill(); pVib = AddPill(); pNight = AddPill(); pColor = AddPill();
            lError = Theme.Label(main, "", Theme.F(9, true), Theme.Warn, 29, 80, 724, 20);

            foreach (var n in PageNames)
            {
                var pg = new Panel { Location = new Point(0, 104), Size = new Size(780, 556), BackColor = Theme.Bg, Visible = false };
                main.Controls.Add(pg);
                pages[n] = pg;
            }
            BuildDisplay(pages["Display"]);
            BuildHotkeys(pages["Hotkeys"]);
            BuildProfiles(pages["Profiles"]);
            BuildSettings(pages["Settings"]);

            st.Changed += delegate { SyncFromState(); };
            if (eng != null) eng.StatusChanged += delegate { SyncStatus(); };
            if (hot != null) hot.ProblemsChanged += delegate { SyncHotkeys(); SyncStatus(); };
            ShowPage("Display");
            SyncFromState();
        }

        Pill AddPill() { var p = new Pill(); main.Controls.Add(p); return p; }

        void PaintSide(object sender, PaintEventArgs e)
        {
            var g = e.Graphics; Theme.Smooth(g);
            using (var pen = new Pen(Theme.Border)) g.DrawLine(pen, side.Width - 1, 0, side.Width - 1, side.Height);
            // logo: rounded square with a split "vibrance" disc
            var r = new RectangleF(22, 26, 38, 38);
            using (var p = Theme.Round(r, 10)) using (var b = new LinearGradientBrush(r, Color.FromArgb(140, 210, 20), Color.FromArgb(70, 140, 0), 45f)) g.FillPath(b, p);
            using (var b = new SolidBrush(Color.FromArgb(235, 255, 255, 255))) g.FillPie(b, 31, 35, 20, 20, 90, 180);
            using (var pen = new Pen(Color.FromArgb(235, 255, 255, 255), 2)) g.DrawEllipse(pen, 31, 35, 20, 20);
            TextRenderer.DrawText(g, "Rust Vibrance", Theme.F(12.5f, true), new Point(70, 26), Theme.Text);
            TextRenderer.DrawText(g, "GPU display utility", Theme.F(8.5f), new Point(71, 48), Theme.Muted);
            using (var pen = new Pen(Theme.Border)) g.DrawLine(pen, 20, 590, side.Width - 21, 590);
        }

        public void ShowPage(string name)
        {
            CurrentPage = name;
            foreach (var kv in pages) kv.Value.Visible = kv.Key == name;
            foreach (var kv in navs) kv.Value.Selected = kv.Key == name;
            int i = Array.IndexOf(PageNames, name);
            pageTitle.Text = name;
            pageSub.Text = PageSubs[i];
            if (name != "Hotkeys" && recordingAction != 0) StopRecording();
        }

        static Card AddCard(Panel pg, string title, string sub, int x, int y, int w, int h)
        {
            var c = new Card(title, sub) { Location = new Point(x, y), Size = new Size(w, h) };
            pg.Controls.Add(c);
            return c;
        }

        Slider SliderRow(Card c, int y, string label, int min, int max, out Label value, Action reset, Color fill)
        {
            Theme.Label(c, label, Theme.F(10), Theme.Text, 15, y);
            value = Theme.Label(c, "", Theme.F(10, true), Theme.Text, c.Width - 16 - 56 - 74, y, 70, 22);
            value.TextAlign = ContentAlignment.TopRight;
            var rb = new FlatButton("Reset") { Style = FlatButton.Kind.Link, Size = new Size(54, 24), Location = new Point(c.Width - 16 - 54, y - 2), Font = Theme.F(8.5f, true) };
            rb.Click += delegate { reset(); };
            c.Controls.Add(rb);
            var s = new Slider { Minimum = min, Maximum = max, Location = new Point(8, y + 24), Size = new Size(c.Width - 16, 28), FillColor = fill };
            c.Controls.Add(s);
            return s;
        }

        static KeyChip SmallChip(Card c, int right)
        {
            var k = new KeyChip { Size = new Size(64, 24), Font = Theme.F(8.5f, true) };
            k.Location = new Point(right - k.Width, 19);
            c.Controls.Add(k);
            return k;
        }

        void BuildDisplay(Panel pg)
        {
            var d = Profile.Default();

            var cv = AddCard(pg, "Digital Vibrance", "NVIDIA driver saturation boost", 24, 0, 356, 170);
            tVib = new ToggleSwitch { Location = new Point(cv.Width - 46 - 16, 18) };
            cv.Controls.Add(tVib);
            kcVib = SmallChip(cv, tVib.Left - 10);
            sVib = SliderRow(cv, 72, "Intensity", Limits.VibMin, 100, out vVib, () => st.Edit(p => p.Vibrance = d.Vibrance), Theme.Accent);
            Theme.Label(cv, "50% = normal, 100% = max (NVIDIA Control Panel scale)", Theme.F(8.5f), Theme.Faint, 16, 136);
            tVib.CheckedChanged += delegate { if (!syncing) st.Edit(p => p.VibranceOn = tVib.Checked); };
            sVib.ValueChanged += delegate { if (!syncing) st.Edit(p => p.Vibrance = sVib.Value); };

            var cn = AddCard(pg, "Night mode", "Brightens only the dark shadows", 24, 186, 356, 250);
            tNight = new ToggleSwitch { Location = new Point(cn.Width - 46 - 16, 18), OnColor = Theme.Night };
            cn.Controls.Add(tNight);
            kcNight = SmallChip(cn, tNight.Left - 10);
            sBoost = SliderRow(cn, 72, "Shadow boost", 0, Limits.BoostMax, out vBoost, () => st.Edit(p => p.NightBoost = d.NightBoost), Theme.Night);
            sNightVib = SliderRow(cn, 140, "Night vibrance", Limits.VibMin, 100, out vNightVib, () => st.Edit(p => p.NightVibrance = d.NightVibrance), Theme.Night);
            Theme.Label(cn, "Shadow curve tuned on a real Rust night scene. 100% = tuned.", Theme.F(8.5f), Theme.Faint, 16, 212);
            tNight.CheckedChanged += delegate { if (!syncing) st.Edit(p => p.NightOn = tNight.Checked); };
            sBoost.ValueChanged += delegate { if (!syncing) st.Edit(p => p.NightBoost = sBoost.Value); };
            sNightVib.ValueChanged += delegate { if (!syncing) st.Edit(p => p.NightVibrance = sNightVib.Value); };

            var cc = AddCard(pg, "Display color", "Windows gamma ramp on Rust's monitor", 400, 0, 356, 250);
            sGamma = SliderRow(cc, 66, "Gamma", Limits.GammaMin, Limits.GammaMax, out vGamma, () => st.Edit(p => p.Gamma = d.Gamma), Theme.Accent);
            sBright = SliderRow(cc, 126, "Brightness", -Limits.BrightMax, Limits.BrightMax, out vBright, () => st.Edit(p => p.Brightness = d.Brightness), Theme.Accent);
            sContrast = SliderRow(cc, 186, "Contrast", Limits.ContrastMin, Limits.ContrastMax, out vContrast, () => st.Edit(p => p.Contrast = d.Contrast), Theme.Accent);
            sGamma.ValueChanged += delegate { if (!syncing) st.Edit(p => p.Gamma = sGamma.Value); };
            sBright.ValueChanged += delegate { if (!syncing) st.Edit(p => p.Brightness = sBright.Value); };
            sContrast.ValueChanged += delegate { if (!syncing) st.Edit(p => p.Contrast = sContrast.Value); };

            var cs = AddCard(pg, "Saturation", null, 400, 266, 356, 100);
            Theme.Label(cs, "Not available as a separate control. On NVIDIA, Digital Vibrance is the driver's saturation setting, and the Windows gamma API can't change saturation.", Theme.F(9), Theme.Muted, 16, 42, 324, 50);

            bRestoreAll = new FlatButton("Restore all defaults") { Location = new Point(400, 382), Size = new Size(356, 38) };
            bRestoreAll.Click += delegate { st.RestoreDefaults(); };
            pg.Controls.Add(bRestoreAll);

            Theme.Label(pg, "Effects apply only to the monitor Rust is on, and only while Rust is running and responding. Turning an effect off puts that display back exactly as it was.", Theme.F(9), Theme.Faint, 26, 456, 730, 40);
        }

        void BuildHotkeys(Panel pg)
        {
            var ck = AddCard(pg, "Hotkeys", "Work in the background, even while this window is hidden or unfocused", 24, 0, 732, 300);
            string[] desc = { "Turn the vibrance boost on or off", "Turn night mode on or off", "Load the Default profile" };
            for (int i = 0; i < HotkeyManager.Actions.Length; i++)
            {
                int a = HotkeyManager.Actions[i], y = 80 + i * 70;
                Theme.Label(ck, HotkeyManager.ActionName(a), Theme.F(10.5f, true), Theme.Text, 15, y);
                Theme.Label(ck, desc[i], Theme.F(9), Theme.Muted, 16, y + 22);
                var chip = new KeyChip { Location = new Point(290, y), Size = new Size(160, 30) };
                ck.Controls.Add(chip);
                hkChip[a] = chip;
                hkStatus[a] = Theme.Label(ck, "", Theme.F(8.5f), Theme.Muted, 290, y + 34, 300, 18);
                var rec = new FlatButton("Record keybind") { Location = new Point(462, y), Size = new Size(132, 30) };
                rec.Click += delegate { if (recordingAction == a) StopRecording(); else StartRecording(a); };
                ck.Controls.Add(rec);
                hkRecord[a] = rec;
                var rs = new FlatButton("Reset") { Style = FlatButton.Kind.Link, Location = new Point(600, y), Size = new Size(58, 30) };
                rs.Click += delegate { StopRecording(); st.S.SetKey(a, AppSettings.DefaultKey(a)); st.Commit(); };
                ck.Controls.Add(rs);
                var cl = new FlatButton("Clear") { Style = FlatButton.Kind.Link, Location = new Point(660, y), Size = new Size(56, 30) };
                cl.Click += delegate { StopRecording(); st.S.SetKey(a, new HotkeyDef()); st.Commit(); };
                ck.Controls.Add(cl);
            }

            var co = AddCard(pg, "Only while Rust is running", "Releases the keys when Rust is closed, so they work normally in other apps", 24, 316, 732, 80);
            tOnlyGame = new ToggleSwitch { Location = new Point(co.Width - 46 - 16, 27) };
            co.Controls.Add(tOnlyGame);
            tOnlyGame.CheckedChanged += delegate { if (!syncing) { st.S.HotkeysOnlyWhileGame = tOnlyGame.Checked; st.Commit(); } };

            Theme.Label(pg, "Click Record keybind, then press a key or a combination with Ctrl, Alt or Shift. Esc cancels. Defaults: F9 night mode, F10 vibrance (both unused by Rust's default keys).", Theme.F(9), Theme.Faint, 26, 412, 730, 40);
        }

        void BuildProfiles(Panel pg)
        {
            var cl = AddCard(pg, "Profiles", "Built-in looks, your last unsaved edits (Custom) and saved profiles", 24, 0, 380, 452);
            plist = new ProfileList { Location = new Point(12, 66), Size = new Size(356, 374) };
            plist.TagText = p => st.IsSaved(p) ? "Saved profile" : p.Name == "Custom" ? "Last unsaved edits" : "Built-in";
            plist.IsActive = p => p.Name == st.ActiveName();
            plist.SelectedIndexChanged += delegate { SyncProfileButtons(); };
            plist.DoubleClick += delegate { LoadSelected(); };
            cl.Controls.Add(plist);

            var ca = AddCard(pg, "Active profile", null, 420, 0, 336, 452);
            lActive = Theme.Label(ca, "", Theme.F(16, true), Theme.Accent, 15, 40, 306, 36);
            bLoad = ProfileButton(ca, "Load selected", 96, FlatButton.Kind.Primary, LoadSelected);
            bSaveAs = ProfileButton(ca, "Save current as new...", 140, FlatButton.Kind.Normal, () =>
            {
                string n = NameDialog.Ask(this, "Save profile", "Name for the current settings:", "");
                if (n != null) ProfileMsg(st.SaveAs(n), "Saved \"" + n.Trim() + "\".");
            });
            bUpdate = ProfileButton(ca, "Update selected with current", 184, FlatButton.Kind.Normal, () =>
            {
                var p = Selected(); if (p != null) ProfileMsg(st.Overwrite(p), "Updated \"" + p.Name + "\".");
            });
            bRename = ProfileButton(ca, "Rename...", 228, FlatButton.Kind.Normal, () =>
            {
                var p = Selected(); if (p == null) return;
                string n = NameDialog.Ask(this, "Rename profile", "New name:", p.Name);
                if (n != null) ProfileMsg(st.Rename(p, n), "Renamed to \"" + n.Trim() + "\".");
            });
            bDelete = ProfileButton(ca, "Delete", 272, FlatButton.Kind.Danger, () =>
            {
                var p = Selected(); if (p == null) return;
                if (MessageBox.Show(this, "Delete the profile \"" + p.Name + "\"?", "Rust Vibrance", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    ProfileMsg(st.Delete(p), "Deleted \"" + p.Name + "\".");
            });
            lProfMsg = Theme.Label(ca, "Built-in profiles can be loaded but not renamed or deleted. Editing any setting switches to Custom until it matches a profile again.", Theme.F(9), Theme.Muted, 16, 326, 304, 110);
        }

        FlatButton ProfileButton(Card c, string text, int y, FlatButton.Kind kind, Action click)
        {
            var b = new FlatButton(text) { Style = kind, Location = new Point(16, y), Size = new Size(304, 36) };
            b.Click += delegate { click(); };
            c.Controls.Add(b);
            return b;
        }

        Profile Selected() { return plist.SelectedItem as Profile; }

        void LoadSelected()
        {
            var p = Selected();
            if (p == null) return;
            st.Load(p);
            ProfileMsg(null, "Loaded \"" + p.Name + "\".");
        }

        void ProfileMsg(string error, string ok)
        {
            lProfMsg.ForeColor = error != null ? Theme.Danger : Theme.Accent;
            lProfMsg.Text = error ?? ok;
        }

        void SyncProfileButtons()
        {
            var p = Selected();
            bool saved = p != null && st.IsSaved(p);
            bLoad.Enabled = p != null;
            bUpdate.Enabled = bRename.Enabled = bDelete.Enabled = saved;
        }

        void BuildSettings(Panel pg)
        {
            var cg = AddCard(pg, "General", null, 24, 0, 732, 196);
            Theme.Label(cg, "Start with Windows", Theme.F(10.5f, true), Theme.Text, 15, 52);
            Theme.Label(cg, "Starts minimized in the system tray when you sign in. Off by default.", Theme.F(9), Theme.Muted, 16, 74);
            tStartup = new ToggleSwitch { Location = new Point(cg.Width - 46 - 16, 58) };
            cg.Controls.Add(tStartup);
            tStartup.CheckedChanged += delegate
            {
                if (syncing) return;
                try { Startup.Set(tStartup.Checked); }
                catch (Exception ex) { MessageBox.Show(this, "Could not change the startup setting: " + ex.Message, "Rust Vibrance"); }
                SyncFromState();
            };

            Theme.Label(cg, "Game process", Theme.F(10.5f, true), Theme.Text, 15, 118);
            Theme.Label(cg, "Process to watch, without .exe. Default: RustClient", Theme.F(9), Theme.Muted, 16, 140);
            tTarget = new TextBox { Location = new Point(470, 124), Size = new Size(160, 26), BackColor = Theme.Bg, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Font = Theme.F(10.5f) };
            cg.Controls.Add(tTarget);
            var apply = new FlatButton("Apply") { Location = new Point(640, 122), Size = new Size(76, 30) };
            apply.Click += delegate { ApplyTarget(); };
            tTarget.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ApplyTarget(); } };
            cg.Controls.Add(apply);

            var cb = AddCard(pg, "Safety", null, 24, 212, 732, 150);
            Theme.Label(cb, "Rust Vibrance never touches the game. Vibrance goes through the NVIDIA driver (NvAPI) and brightness through Windows' display gamma. Your original display settings come back when you exit or turn an effect off, and if the app is ever killed they are restored the next time it starts. A crashed or frozen Rust counts as closed.", Theme.F(9.5f), Theme.Muted, 16, 46, 700, 64);
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string shown = st.Store == null ? "(not saved)" : st.Store.Dir.StartsWith(appData, StringComparison.OrdinalIgnoreCase) ? "%APPDATA%" + st.Store.Dir.Substring(appData.Length) : st.Store.Dir;
            Theme.Label(cb, "Settings: " + shown, Theme.F(8.5f), Theme.Faint, 16, 116, 700, 18);

            var open = new FlatButton("Open settings folder") { Location = new Point(24, 378), Size = new Size(180, 36) };
            open.Click += delegate { if (st.Store != null) try { Process.Start("explorer.exe", "\"" + st.Store.Dir + "\""); } catch { } };
            pg.Controls.Add(open);
            var exit = new FlatButton("Exit Rust Vibrance") { Style = FlatButton.Kind.Danger, Location = new Point(214, 378), Size = new Size(180, 36) };
            exit.Click += delegate { if (ExitClicked != null) ExitClicked(this, EventArgs.Empty); };
            pg.Controls.Add(exit);
        }

        void ApplyTarget()
        {
            string t = tTarget.Text.Trim();
            if (t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) t = t.Substring(0, t.Length - 4);
            if (t.Length == 0) t = "RustClient";
            st.S.Target = t;
            st.Commit();
        }

        // ---------- hotkey recording ----------
        internal void StartRecording(int a)
        {
            StopRecording();
            recordingAction = a;
            hkChip[a].Recording = true;
            hkChip[a].Text = "Press keys...";
            hkRecord[a].Text = "Cancel";
            if (hot != null) hot.Recording = true;
            ActiveControl = hkRecord[a];
        }

        void StopRecording()
        {
            if (recordingAction == 0) return;
            hkRecord[recordingAction].Text = "Record keybind";
            hkChip[recordingAction].Recording = false;
            recordingAction = 0;
            if (hot != null) hot.Recording = false;
            SyncHotkeys();
        }

        // returns true when the key was consumed by recording
        internal bool RecordKey(Keys keyData)
        {
            if (recordingAction == 0) return false;
            Keys k = keyData & Keys.KeyCode;
            if (k == Keys.ShiftKey || k == Keys.ControlKey || k == Keys.Menu || k == Keys.LWin || k == Keys.RWin || k == Keys.None) return true;
            if (k == Keys.Escape && (keyData & Keys.Modifiers) == 0) { StopRecording(); return true; }
            int mods = 0;
            if ((keyData & Keys.Control) != 0) mods |= (int)Native.MOD_CONTROL;
            if ((keyData & Keys.Alt) != 0) mods |= (int)Native.MOD_ALT;
            if ((keyData & Keys.Shift) != 0) mods |= (int)Native.MOD_SHIFT;
            int a = recordingAction;
            StopRecording();
            st.S.SetKey(a, new HotkeyDef(mods, k));
            st.Commit();
            return true;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (RecordKey(keyData)) return true;
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ---------- sync from the central state ----------
        static string Pct(int v) { return v + "%"; }
        static string Signed(int v) { return v > 0 ? "+" + v : v.ToString(); }

        public void SyncFromState()
        {
            syncing = true;
            try
            {
                var p = st.P;
                tVib.SetSilently(p.VibranceOn); tNight.SetSilently(p.NightOn);
                sVib.SetSilently(p.Vibrance); vVib.Text = Pct(p.Vibrance);
                sBoost.SetSilently(p.NightBoost); vBoost.Text = Pct(p.NightBoost);
                sNightVib.SetSilently(p.NightVibrance); vNightVib.Text = Pct(p.NightVibrance);
                sGamma.SetSilently(p.Gamma); vGamma.Text = (p.Gamma / 100.0).ToString("0.00");
                sBright.SetSilently(p.Brightness); vBright.Text = Signed(p.Brightness);
                sContrast.SetSilently(p.Contrast); vContrast.Text = Pct(p.Contrast);
                tOnlyGame.SetSilently(st.S.HotkeysOnlyWhileGame);
                bool startup = false; try { startup = Startup.Enabled; } catch { }
                tStartup.SetSilently(startup);
                if (!tTarget.Focused) tTarget.Text = st.S.Target;
                SyncHotkeys();
                SyncProfiles();
            }
            finally { syncing = false; }
            SyncStatus();
        }

        void SyncHotkeys()
        {
            var problems = hot != null ? hot.Problems : HotkeyManager.Conflicts(st.S);
            foreach (var a in HotkeyManager.Actions)
            {
                var d = st.S.Key(a);
                string problem;
                problems.TryGetValue(a, out problem);
                if (a != recordingAction) { hkChip[a].Text = d.Text(); hkChip[a].Problem = problem != null; hkChip[a].Invalidate(); }
                string status;
                Color c = Theme.Muted;
                if (problem != null) { status = problem; c = Theme.Danger; }
                else if (d.Key == 0) status = "No key assigned";
                else if (hot != null && hot.Active) { status = "Active"; c = Theme.Accent; }
                else if (st.S.HotkeysOnlyWhileGame) status = "Active while Rust is running";
                else status = "Ready";
                hkStatus[a].Text = status; hkStatus[a].ForeColor = c;
            }
            kcVib.Text = st.S.VibranceKey.Text() == "Not set" ? "No key" : st.S.VibranceKey.Text();
            kcNight.Text = st.S.NightKey.Text() == "Not set" ? "No key" : st.S.NightKey.Text();
            kcVib.Problem = problems.ContainsKey(HotkeyManager.ActVibrance);
            kcNight.Problem = problems.ContainsKey(HotkeyManager.ActNight);
            kcVib.Invalidate(); kcNight.Invalidate();
        }

        void SyncProfiles()
        {
            string selName = Selected() != null ? Selected().Name : null;
            plist.BeginUpdate();
            plist.Items.Clear();
            foreach (var p in st.All()) plist.Items.Add(p);
            for (int i = 0; i < plist.Items.Count; i++)
                if (((Profile)plist.Items[i]).Name == selName) { plist.SelectedIndex = i; break; }
            plist.EndUpdate();
            lActive.Text = st.ActiveName();
            SyncProfileButtons();
        }

        static string Short(string display)
        {
            return string.IsNullOrEmpty(display) ? "" : "Display " + display.Replace(@"\\.\DISPLAY", "");
        }

        public void SyncStatus()
        {
            var p = st.P;
            if (eng == null)
            {
                pGame.Set("Preview", false, Theme.Accent);
                pVib.Set(p.VibranceOn ? "Vibrance " + p.Vibrance + "%" : "Vibrance off", p.VibranceOn, Theme.Accent);
                pNight.Set(p.NightOn ? "Night on" : "Night off", p.NightOn, Theme.Night);
                pColor.Set(Gamma.IsColorNeutral(p) ? "Color normal" : "Color adjusted", !Gamma.IsColorNeutral(p), Theme.Warn);
            }
            else
            {
                if (eng.GameRunning) pGame.Set("Rust on " + Short(eng.GameScreen), true, Theme.Accent);
                else if (eng.GameHung) pGame.Set("Rust not responding", true, Theme.Warn);
                else pGame.Set("Waiting for Rust", false, Theme.Accent);
                int v = p.NightOn ? p.NightVibrance : p.Vibrance;
                pVib.Set(!p.VibranceOn ? "Vibrance off" : eng.VibranceActive ? "Vibrance " + v + "%" : "Vibrance ready", eng.VibranceActive, Theme.Accent);
                pNight.Set(!p.NightOn ? "Night off" : eng.NightActive ? "Night on" : "Night ready", eng.NightActive, Theme.Night);
                pColor.Set(Gamma.IsColorNeutral(p) ? "Color normal" : eng.ColorActive ? "Color adjusted" : "Color ready", eng.ColorActive, Theme.Warn);
            }
            int x = main.Width - 22;
            foreach (var pill in new[] { pColor, pNight, pVib, pGame }) { x -= pill.Width; pill.Location = new Point(x, 22); x -= 8; }

            string err = eng != null ? (eng.NvError ?? eng.GammaError) : null;
            if (err == null && st.Store != null) err = st.Store.LastError;
            lError.Text = err ?? "";

            bool hk = hot != null && hot.Active;
            sideStatus.Text = (eng == null ? "Preview mode" : eng.GameRunning ? "Watching " + st.Target + " - effects live" : "Waiting for " + st.Target)
                + "\n" + (hk ? "Hotkeys active" : st.S.HotkeysOnlyWhileGame ? "Hotkeys arm when Rust starts" : "Hotkeys idle");
        }

        // ---------- window behaviour ----------
        protected override bool ShowWithoutActivation { get { return SnapshotMode; } }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int on = 1;
            try { Native.DwmSetWindowAttribute(Handle, 20, ref on, 4); } catch { } // dark title bar (Windows 10 2004+/11)
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // closing the dashboard only hides it; effects keep running from the tray
            if (!AllowClose && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                StopRecording();
                Hide();
                if (HiddenToTray != null) HiddenToTray(this, EventArgs.Empty);
                return;
            }
            base.OnFormClosing(e);
        }

        public void ShowDashboard()
        {
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }

        // Render the dashboard to a PNG without showing it on screen (used for visual checks).
        public void Snapshot(string path, string page)
        {
            SnapshotMode = true;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(-6000, -6000);
            Opacity = 0;
            Show();
            ShowPage(string.IsNullOrEmpty(page) ? "Display" : page);
            for (int i = 0; i < 40; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(15); }
            using (var bmp = new Bitmap(root.Width, root.Height))
            {
                root.DrawToBitmap(bmp, new Rectangle(0, 0, root.Width, root.Height));
                bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
            AllowClose = true;
            Close();
        }
    }

    // Small dark text prompt.
    static class NameDialog
    {
        public static string Ask(IWin32Window owner, string title, string prompt, string initial)
        {
            using (var f = new Form())
            {
                f.Text = title; f.FormBorderStyle = FormBorderStyle.FixedDialog; f.MinimizeBox = f.MaximizeBox = false; f.ShowInTaskbar = false;
                f.StartPosition = FormStartPosition.CenterParent; f.ClientSize = new Size(380, 160); f.BackColor = Theme.Card; f.Font = Theme.F(9.5f);
                Theme.Label(f, prompt, Theme.F(10), Theme.Text, 18, 18);
                var tb = new TextBox { Text = initial, Location = new Point(20, 50), Size = new Size(340, 28), BackColor = Theme.Bg, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Font = Theme.F(11) };
                f.Controls.Add(tb);
                var ok = new FlatButton("Save") { Style = FlatButton.Kind.Primary, Location = new Point(156, 104), Size = new Size(98, 36) };
                var cancel = new FlatButton("Cancel") { Location = new Point(262, 104), Size = new Size(98, 36) };
                ok.Click += delegate { f.DialogResult = DialogResult.OK; };
                cancel.Click += delegate { f.DialogResult = DialogResult.Cancel; };
                tb.KeyDown += (s, e) =>
                {
                    if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; f.DialogResult = DialogResult.OK; }
                    else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; f.DialogResult = DialogResult.Cancel; }
                };
                f.Controls.Add(ok); f.Controls.Add(cancel);
                f.HandleCreated += delegate { int on = 1; try { Native.DwmSetWindowAttribute(f.Handle, 20, ref on, 4); } catch { } };
                f.Shown += delegate { tb.Focus(); tb.SelectAll(); };
                return f.ShowDialog(owner) == DialogResult.OK ? tb.Text : null;
            }
        }
    }
}
