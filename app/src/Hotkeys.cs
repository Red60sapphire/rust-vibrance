using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace RustVibrance
{
    // Global hotkeys on a hidden window, so they work while the dashboard is minimized, hidden or unfocused.
    class HotkeyManager : NativeWindow, IDisposable
    {
        public const int ActVibrance = 1, ActNight = 2, ActRestore = 3;
        public static readonly int[] Actions = { ActVibrance, ActNight, ActRestore };

        readonly AppState st;
        readonly Func<bool> gameRunning;
        string sig = "";
        bool recording;
        readonly List<int> registered = new List<int>();

        public readonly Dictionary<int, string> Problems = new Dictionary<int, string>();
        public event EventHandler ProblemsChanged;
        public event EventHandler ShowRequested, ExitRequested;

        public HotkeyManager(AppState state, Func<bool> isGameRunning)
        {
            st = state;
            gameRunning = isGameRunning;
            CreateHandle(new CreateParams { Caption = "RustVibrance.Hotkeys" }); // top-level hidden: receives broadcasts
            st.Changed += delegate { Refresh(); };
        }

        public static string ActionName(int a)
        {
            return a == ActVibrance ? "Master vibrance" : a == ActNight ? "Night mode" : "Restore defaults";
        }

        public bool Recording
        {
            get { return recording; }
            set { recording = value; Refresh(); }  // keys being recorded must not fire the old bindings
        }

        public bool Active { get { return registered.Count > 0; } }

        // Conflicts between our own bindings; the later action in the list loses.
        public static Dictionary<int, string> Conflicts(AppSettings s)
        {
            var c = new Dictionary<int, string>();
            for (int i = 0; i < Actions.Length; i++)
                for (int j = 0; j < i; j++)
                    if (s.Key(Actions[i]).Same(s.Key(Actions[j])) && !c.ContainsKey(Actions[i]))
                        c[Actions[i]] = "Same keys as " + ActionName(Actions[j]) + " - not active";
            return c;
        }

        public void Refresh()
        {
            bool want = !recording && (!st.S.HotkeysOnlyWhileGame || gameRunning());
            string s = want.ToString();
            foreach (var a in Actions) s += "|" + st.S.Key(a).Mods + "." + st.S.Key(a).Key;
            if (s == sig) return;
            sig = s;

            foreach (var id in registered) Native.UnregisterHotKey(Handle, id);
            registered.Clear();
            Problems.Clear();
            foreach (var kv in Conflicts(st.S)) Problems[kv.Key] = kv.Value;
            if (want)
                foreach (var a in Actions)
                {
                    var d = st.S.Key(a);
                    if (d.Key == 0 || Problems.ContainsKey(a)) continue;
                    if (Native.RegisterHotKey(Handle, a, (uint)d.Mods | Native.MOD_NOREPEAT, (uint)d.Key)) registered.Add(a);
                    else Problems[a] = "In use by another program - pick other keys";
                }
            if (ProblemsChanged != null) ProblemsChanged(this, EventArgs.Empty);
        }

        public void Fire(int action)
        {
            if (action == ActVibrance) st.Edit(p => p.VibranceOn = !p.VibranceOn);
            else if (action == ActNight) st.Edit(p => p.NightOn = !p.NightOn);
            else if (action == ActRestore) st.RestoreDefaults();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY) Fire(m.WParam.ToInt32());
            else if (m.Msg == (int)Native.ShowMsg && ShowRequested != null) ShowRequested(this, EventArgs.Empty);
            else if (m.Msg == (int)Native.ExitMsg && ExitRequested != null) ExitRequested(this, EventArgs.Empty);
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            foreach (var id in registered) Native.UnregisterHotKey(Handle, id);
            registered.Clear();
            DestroyHandle();
        }
    }
}
