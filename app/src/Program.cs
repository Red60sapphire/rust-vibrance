using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace RustVibrance
{
    class Tray : IDisposable
    {
        readonly NotifyIcon ni;
        readonly ToolStripMenuItem miVib, miNight;
        readonly AppState st;
        readonly Engine eng;

        public Tray(AppState state, Engine engine, Action open, Action exit)
        {
            st = state; eng = engine;
            var menu = new ContextMenuStrip { Renderer = new ToolStripProfessionalRenderer(new DarkMenuColors()), ShowImageMargin = false, Font = Theme.F(9.5f) };
            var miOpen = Item(menu, "Open dashboard", delegate { open(); });
            miOpen.Font = Theme.F(9.5f, true);
            menu.Items.Add(new ToolStripSeparator());
            miVib = Item(menu, "Vibrance", delegate { st.Edit(p => p.VibranceOn = !p.VibranceOn); });
            miNight = Item(menu, "Night mode", delegate { st.Edit(p => p.NightOn = !p.NightOn); });
            Item(menu, "Restore defaults", delegate { st.RestoreDefaults(); });
            menu.Items.Add(new ToolStripSeparator());
            Item(menu, "Exit", delegate { exit(); });

            ni = new NotifyIcon { ContextMenuStrip = menu, Visible = true };
            try { ni.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { ni.Icon = SystemIcons.Application; }
            ni.DoubleClick += delegate { open(); };
            ni.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) open(); };
            st.Changed += delegate { Sync(); };
            eng.StatusChanged += delegate { Sync(); };
            Sync();
        }

        static ToolStripMenuItem Item(ContextMenuStrip m, string text, EventHandler click)
        {
            var i = new ToolStripMenuItem(text) { ForeColor = Theme.Text };
            i.Click += click;
            m.Items.Add(i);
            return i;
        }

        void Sync()
        {
            var p = st.P;
            miVib.Text = "Vibrance: " + (p.VibranceOn ? "on" : "off") + Hint(st.S.VibranceKey);
            miNight.Text = "Night mode: " + (p.NightOn ? "on" : "off") + Hint(st.S.NightKey);
            miVib.Checked = p.VibranceOn; miNight.Checked = p.NightOn;
            string t = "Rust Vibrance - " + (eng.GameRunning ? "active" : "waiting for Rust") + (p.NightOn ? ", night" : "");
            ni.Text = t.Length > 63 ? t.Substring(0, 63) : t;
        }

        static string Hint(HotkeyDef d) { return d.Key == 0 ? "" : "   (" + d.Text() + ")"; }

        public void Tip(string text) { ni.ShowBalloonTip(4000, "Rust Vibrance", text, ToolTipIcon.Info); }

        public void Dispose() { ni.Visible = false; ni.Dispose(); }

        class DarkMenuColors : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return Theme.Card; } }
            public override Color MenuBorder { get { return Theme.Border; } }
            public override Color MenuItemBorder { get { return Theme.CardHi; } }
            public override Color MenuItemSelected { get { return Theme.CardHi; } }
            public override Color SeparatorDark { get { return Theme.Border; } }
            public override Color SeparatorLight { get { return Theme.Card; } }
            public override Color ImageMarginGradientBegin { get { return Theme.Card; } }
            public override Color ImageMarginGradientMiddle { get { return Theme.Card; } }
            public override Color ImageMarginGradientEnd { get { return Theme.Card; } }
            public override Color CheckBackground { get { return Theme.CardHi; } }
            public override Color CheckSelectedBackground { get { return Theme.CardHi; } }
        }
    }

    static class Program
    {
        static string Arg(string[] args, string name)
        {
            for (int i = 0; i < args.Length - 1; i++) if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }

        static bool Flag(string[] args, string name)
        {
            foreach (var a in args) if (string.Equals(a, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        [STAThread]
        static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (Arg(args, "--selftest") != null) return SelfTest.Run(Arg(args, "--selftest"));

            // --exit asks a running instance to restore the display and quit
            if (Flag(args, "--exit")) { Native.PostMessage(Native.HWND_BROADCAST, Native.ExitMsg, IntPtr.Zero, IntPtr.Zero); return 0; }

            var store = new SettingsStore(Arg(args, "--settings") ?? SettingsStore.DefaultDir);
            var state = new AppState(store.Load(), store) { TargetOverride = Arg(args, "--target") };

            if (Arg(args, "--snapshot") != null)
            {
                new MainForm(state, null, null).Snapshot(Arg(args, "--snapshot"), Arg(args, "--page"));
                return 0;
            }

            bool firstApp;
            using (var appMutex = new Mutex(true, @"Local\RustVibranceApp", out firstApp))
            {
                if (!firstApp)
                {
                    Native.PostMessage(Native.HWND_BROADCAST, Native.ShowMsg, IntPtr.Zero, IntPtr.Zero);
                    return 0;
                }
                bool noScript;
                // the earlier PowerShell watcher uses this name too: never let both drive the display
                using (var scriptMutex = new Mutex(true, @"Local\RustVibrance", out noScript))
                {
                    if (!noScript)
                    {
                        MessageBox.Show("The older Rust Vibrance script (RustVibrance.ps1) is still running.\n\nOpen its window in the taskbar, press Ctrl+C to stop it, then start the app again.",
                            "Rust Vibrance", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return 1;
                    }
                    try { return RunApp(state, store, Flag(args, "--tray")); }
                    finally { scriptMutex.ReleaseMutex(); appMutex.ReleaseMutex(); }
                }
            }
        }

        static int RunApp(AppState state, SettingsStore store, bool startHidden)
        {
            var engine = new Engine(state, store.RestorePath);
            var hot = new HotkeyManager(state, () => engine.GameRunning);
            engine.StatusChanged += delegate { hot.Refresh(); };
            engine.Start();
            hot.Refresh();

            var form = new MainForm(state, engine, hot);
            Tray tray = null;
            bool exiting = false;
            Action exit = () =>
            {
                if (exiting) return;
                exiting = true;
                form.AllowClose = true;
                Application.Exit();
            };
            tray = new Tray(state, engine, form.ShowDashboard, exit);
            form.ExitClicked += delegate { exit(); };
            form.HiddenToTray += delegate
            {
                if (state.S.TrayTipShown) return;
                state.S.TrayTipShown = true; store.SaveSoon(state.S);
                tray.Tip("Still running in the tray. Effects stay on. Right-click the icon to exit.");
            };
            hot.ShowRequested += delegate { form.ShowDashboard(); };
            hot.ExitRequested += delegate { exit(); };
            // logoff/shutdown: restore before Windows tears the session down
            SystemEvents.SessionEnding += delegate { engine.Shutdown(); store.SaveNow(state.S); };

            if (!startHidden) form.Show();
            try { Application.Run(); }
            finally
            {
                engine.Shutdown();
                store.SaveNow(state.S);
                hot.Dispose();
                tray.Dispose();
            }
            return 0;
        }
    }
}
