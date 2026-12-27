using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace RustVibrance
{
    static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(14, 16, 20);
        public static readonly Color Side = Color.FromArgb(19, 22, 27);
        public static readonly Color Card = Color.FromArgb(24, 28, 34);
        public static readonly Color CardHi = Color.FromArgb(32, 37, 45);
        public static readonly Color Border = Color.FromArgb(39, 45, 54);
        public static readonly Color Text = Color.FromArgb(232, 234, 237);
        public static readonly Color Muted = Color.FromArgb(139, 148, 161);
        public static readonly Color Faint = Color.FromArgb(90, 98, 110);
        public static readonly Color Track = Color.FromArgb(44, 50, 60);
        public static readonly Color Accent = Color.FromArgb(118, 185, 0);
        public static readonly Color Warn = Color.FromArgb(242, 177, 52);
        public static readonly Color Danger = Color.FromArgb(240, 90, 90);
        public static readonly Color Night = Color.FromArgb(122, 162, 255);

        static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();

        public static Font F(float size, bool bold = false)
        {
            string k = size + "|" + bold;
            Font f;
            if (!fonts.TryGetValue(k, out f)) { f = new Font(bold ? "Segoe UI Semibold" : "Segoe UI", size, GraphicsUnit.Point); fonts[k] = f; }
            return f;
        }

        public static Font Icons(float size)
        {
            string k = "icons|" + size;
            Font f;
            if (!fonts.TryGetValue(k, out f)) { f = new Font("Segoe MDL2 Assets", size, GraphicsUnit.Point); fonts[k] = f; }
            return f;
        }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = rad * 2;
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static Color Mix(Color a, Color b, float t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return Color.FromArgb((int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        public static void Smooth(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        }

        public static Label Label(Control parent, string text, Font font, Color color, int x, int y, int w = 0, int h = 0)
        {
            var l = new Label { Text = text, Font = font, ForeColor = color, BackColor = parent.BackColor, Location = new Point(x, y), UseMnemonic = false };
            if (w > 0) { l.AutoSize = false; l.Size = new Size(w, h > 0 ? h : font.Height + 4); } else l.AutoSize = true;
            parent.Controls.Add(l);
            return l;
        }
    }

    // Base for owner-drawn controls: double buffered, paints its own background.
    class DrawnControl : Control
    {
        public DrawnControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Card;
            ForeColor = Theme.Text;
        }

        // ease a 0..1 value toward a target on a short-lived timer (stops when settled)
        protected sealed class Tween
        {
            readonly Timer t = new Timer { Interval = 15 };
            public float Value, Target;
            public Tween(Control owner) { t.Tick += delegate { Value += (Target - Value) * 0.3f; if (Math.Abs(Target - Value) < 0.01f) { Value = Target; t.Stop(); } owner.Invalidate(); }; }
            public void To(float target) { Target = target; t.Start(); }
            public void Snap(float v) { Value = Target = v; }
        }
    }

    class ToggleSwitch : DrawnControl
    {
        bool on;
        readonly Tween knob;
        public Color OnColor = Theme.Accent;
        public event EventHandler CheckedChanged;

        public ToggleSwitch() { knob = new Tween(this); Size = new Size(46, 26); Cursor = Cursors.Hand; TabStop = true; }

        public bool Checked
        {
            get { return on; }
            set { if (on == value) return; on = value; knob.To(on ? 1 : 0); if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty); }
        }

        // update from state without raising CheckedChanged (avoids feedback loops)
        public void SetSilently(bool v) { if (on == v) return; on = v; if (IsHandleCreated && Visible) knob.To(on ? 1 : 0); else knob.Snap(on ? 1 : 0); Invalidate(); }

        protected override void OnClick(EventArgs e) { Focus(); Checked = !Checked; base.OnClick(e); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) Checked = !Checked; base.OnKeyDown(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor); Theme.Smooth(g);
            float t = knob.Value;
            var r = new RectangleF(1, 1, Width - 3, Height - 3);
            Color track = Enabled ? Theme.Mix(Theme.Track, OnColor, t) : Theme.Track;
            using (var p = Theme.Round(r, r.Height / 2)) using (var b = new SolidBrush(track)) g.FillPath(b, p);
            float d = r.Height - 6, x = r.X + 3 + (r.Width - d - 6) * t;
            using (var b = new SolidBrush(Enabled ? Color.White : Theme.Muted)) g.FillEllipse(b, x, r.Y + 3, d, d);
            if (Focused && ShowFocusCues) using (var pen = new Pen(Theme.Mix(OnColor, Color.White, 0.3f), 1)) using (var p = Theme.Round(new RectangleF(0, 0, Width - 1, Height - 1), (Height - 1) / 2f)) g.DrawPath(pen, p);
        }
    }

    class Slider : DrawnControl
    {
        int min, max = 100, val;
        bool drag;
        readonly Tween hover;
        public Color FillColor = Theme.Accent;
        public event EventHandler ValueChanged;

        public Slider() { hover = new Tween(this); Height = 26; Cursor = Cursors.Hand; TabStop = true; }

        public int Minimum { get { return min; } set { min = value; Invalidate(); } }
        public int Maximum { get { return max; } set { max = value; Invalidate(); } }
        public int Value
        {
            get { return val; }
            set { int v = Math.Max(min, Math.Min(max, value)); if (v == val) return; val = v; Invalidate(); if (ValueChanged != null) ValueChanged(this, EventArgs.Empty); }
        }
        public void SetSilently(int v) { val = Math.Max(min, Math.Min(max, v)); Invalidate(); }

        float Left0 { get { return 9; } }
        float Span { get { return Width - 18; } }

        void FromMouse(int x) { Value = min + (int)Math.Round((x - Left0) / Span * (max - min)); }

        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { Focus(); drag = true; Capture = true; FromMouse(e.X); } base.OnMouseDown(e); }
        protected override void OnMouseMove(MouseEventArgs e) { if (drag) FromMouse(e.X); base.OnMouseMove(e); }
        protected override void OnMouseUp(MouseEventArgs e) { drag = false; Capture = false; base.OnMouseUp(e); }
        protected override void OnMouseEnter(EventArgs e) { hover.To(1); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover.To(0); base.OnMouseLeave(e); }
        protected override void OnMouseWheel(MouseEventArgs e) { Value += e.Delta > 0 ? 1 : -1; base.OnMouseWheel(e); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Down) Value -= 1;
            else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Up) Value += 1;
            else if (e.KeyCode == Keys.PageDown) Value -= 10;
            else if (e.KeyCode == Keys.PageUp) Value += 10;
            base.OnKeyDown(e);
        }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor); Theme.Smooth(g);
            float cy = Height / 2f, t = max > min ? (val - min) / (float)(max - min) : 0, x = Left0 + Span * t;
            Color fill = Enabled ? FillColor : Theme.Faint;
            using (var p = Theme.Round(new RectangleF(Left0, cy - 2, Span, 4), 2)) using (var b = new SolidBrush(Theme.Track)) g.FillPath(b, p);
            if (x > Left0 + 1) using (var p = Theme.Round(new RectangleF(Left0, cy - 2, x - Left0, 4), 2)) using (var b = new SolidBrush(fill)) g.FillPath(b, p);
            float r = 7 + 1.5f * hover.Value + (drag ? 1 : 0);
            if (Focused || drag) using (var b = new SolidBrush(Color.FromArgb(50, fill))) g.FillEllipse(b, x - r - 4, cy - r - 4, 2 * r + 8, 2 * r + 8);
            using (var b = new SolidBrush(Enabled ? Color.White : Theme.Muted)) g.FillEllipse(b, x - r, cy - r, 2 * r, 2 * r);
            using (var pen = new Pen(fill, 2)) g.DrawEllipse(pen, x - r + 1, cy - r + 1, 2 * r - 2, 2 * r - 2);
        }
    }

    class FlatButton : DrawnControl
    {
        public enum Kind { Normal, Primary, Danger, Link }
        public Kind Style = Kind.Normal;
        readonly Tween hover;
        bool down;

        public FlatButton(string text) { hover = new Tween(this); Text = text; Size = new Size(110, 34); Cursor = Cursors.Hand; TabStop = true; Font = Theme.F(9.5f, true); }

        protected override void OnMouseEnter(EventArgs e) { hover.To(1); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover.To(0); down = false; base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) OnClick(EventArgs.Empty); base.OnKeyDown(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor); Theme.Smooth(g);
            float h = hover.Value;
            Color fill, border, text;
            switch (Style)
            {
                case Kind.Primary: fill = Theme.Mix(Theme.Accent, Color.White, 0.12f * h); border = fill; text = Color.FromArgb(12, 16, 8); break;
                case Kind.Danger: fill = Theme.Mix(Theme.Card, Theme.Danger, 0.12f + 0.12f * h); border = Theme.Mix(Theme.Border, Theme.Danger, 0.6f); text = Theme.Danger; break;
                case Kind.Link: fill = Theme.Mix(BackColor, Theme.CardHi, h); border = fill; text = Theme.Mix(Theme.Muted, Theme.Text, h); break;
                default: fill = Theme.Mix(Theme.CardHi, Theme.Border, h); border = Theme.Mix(Theme.Border, Theme.Faint, h); text = Theme.Text; break;
            }
            if (down) fill = Theme.Mix(fill, Color.Black, 0.15f);
            if (!Enabled) { fill = Theme.Mix(BackColor, Theme.CardHi, 0.5f); border = fill; text = Theme.Faint; }
            var r = new RectangleF(0.5f, 0.5f, Width - 2, Height - 2);
            using (var p = Theme.Round(r, 6)) { using (var b = new SolidBrush(fill)) g.FillPath(b, p); using (var pen = new Pen(Focused && ShowFocusCues ? Theme.Accent : border)) g.DrawPath(pen, p); }
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    // Rounded panel with a title; children use its BackColor (Theme.Card).
    class Card : Panel
    {
        public string Title, Subtitle;

        public Card(string title, string subtitle = null)
        {
            Title = title; Subtitle = subtitle;
            DoubleBuffered = true;
            BackColor = Theme.Card;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Parent != null ? Parent.BackColor : Theme.Bg); Theme.Smooth(g);
            var r = new RectangleF(0.5f, 0.5f, Width - 2, Height - 2);
            using (var p = Theme.Round(r, 10)) { using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, p); using (var pen = new Pen(Theme.Border)) g.DrawPath(pen, p); }
            if (!string.IsNullOrEmpty(Title)) TextRenderer.DrawText(g, Title, Theme.F(11.5f, true), new Point(16, 14), Theme.Text, Theme.Card);
            if (!string.IsNullOrEmpty(Subtitle)) TextRenderer.DrawText(g, Subtitle, Theme.F(9), new Point(17, 38), Theme.Muted, Theme.Card);
        }
    }

    // Rounded chip showing a key binding.
    class KeyChip : DrawnControl
    {
        public bool Problem, Recording;
        public KeyChip() { Size = new Size(140, 30); Font = Theme.F(10, true); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor); Theme.Smooth(g);
            Color border = Recording ? Theme.Accent : Problem ? Theme.Danger : Theme.Border;
            using (var p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 2, Height - 2), 6))
            {
                using (var b = new SolidBrush(Recording ? Theme.Mix(Theme.Bg, Theme.Accent, 0.12f) : Theme.Bg)) g.FillPath(b, p);
                using (var pen = new Pen(border, Recording ? 1.5f : 1)) g.DrawPath(pen, p);
            }
            Color tc = Text == "Not set" ? Theme.Faint : Problem ? Theme.Danger : Theme.Text;
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, tc, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    // Status pill: coloured dot + text, tinted when active.
    class Pill : DrawnControl
    {
        public bool Active;
        public Color DotColor = Theme.Accent;
        public Pill() { Size = new Size(120, 28); Font = Theme.F(9, true); BackColor = Theme.Bg; }
        public void Set(string text, bool active, Color dot)
        {
            if (Text == text && Active == active && DotColor == dot) return;
            Text = text; Active = active; DotColor = dot;
            Width = TextRenderer.MeasureText(text, Font).Width + 36;
            Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor); Theme.Smooth(g);
            var r = new RectangleF(0.5f, 0.5f, Width - 2, Height - 2);
            using (var p = Theme.Round(r, r.Height / 2))
            {
                using (var b = new SolidBrush(Active ? Theme.Mix(Theme.Card, DotColor, 0.14f) : Theme.Card)) g.FillPath(b, p);
                using (var pen = new Pen(Active ? Theme.Mix(Theme.Border, DotColor, 0.5f) : Theme.Border)) g.DrawPath(pen, p);
            }
            float cy = Height / 2f;
            if (Active) using (var b = new SolidBrush(Color.FromArgb(60, DotColor))) g.FillEllipse(b, 9, cy - 7, 14, 14);
            using (var b = new SolidBrush(Active ? DotColor : Theme.Faint)) g.FillEllipse(b, 12, cy - 4, 8, 8);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(26, 0, Width - 30, Height), Active ? Theme.Text : Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        }
    }

    class NavButton : DrawnControl
    {
        public string Glyph;
        bool selected;
        readonly Tween hover, sel;

        public NavButton(string text, string glyph)
        {
            hover = new Tween(this); sel = new Tween(this);
            Text = text; Glyph = glyph; Size = new Size(196, 42); Cursor = Cursors.Hand; BackColor = Theme.Side; Font = Theme.F(10.5f, true); TabStop = true;
        }

        public bool Selected { get { return selected; } set { selected = value; sel.To(value ? 1 : 0); } }

        protected override void OnMouseEnter(EventArgs e) { hover.To(1); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover.To(0); base.OnMouseLeave(e); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) OnClick(EventArgs.Empty); base.OnKeyDown(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor); Theme.Smooth(g);
            float s = sel.Value, h = hover.Value;
            Color fill = Theme.Mix(Theme.Mix(Theme.Side, Theme.CardHi, h * 0.6f), Theme.Mix(Theme.Side, Theme.Accent, 0.12f), s);
            using (var p = Theme.Round(new RectangleF(0, 0, Width - 1, Height - 1), 8)) using (var b = new SolidBrush(fill)) g.FillPath(b, p);
            if (s > 0.01f) using (var b = new SolidBrush(Theme.Accent)) { float bh = (Height - 18) * s; g.FillRectangle(b, 0, (Height - bh) / 2, 3, bh); }
            Color tc = Theme.Mix(Theme.Mix(Theme.Muted, Theme.Text, h), Theme.Text, s);
            TextRenderer.DrawText(g, Glyph, Theme.Icons(12), new Rectangle(14, 0, 24, Height), s > 0.5f ? Theme.Accent : tc, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(46, 0, Width - 50, Height), tc, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            if (Focused && ShowFocusCues) using (var pen = new Pen(Theme.Faint)) using (var p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 2, Height - 2), 8)) g.DrawPath(pen, p);
        }
    }

    // Dark owner-drawn profile list.
    class ProfileList : ListBox
    {
        public Func<Profile, string> TagText;
        public Func<Profile, bool> IsActive;

        public ProfileList()
        {
            DrawMode = DrawMode.OwnerDrawFixed; ItemHeight = 46; BorderStyle = BorderStyle.None;
            BackColor = Theme.Card; ForeColor = Theme.Text; Font = Theme.F(10.5f, true); IntegralHeight = false;
            SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count) return;
            var p = (Profile)Items[e.Index];
            var g = e.Graphics; Theme.Smooth(g);
            bool sel = (e.State & DrawItemState.Selected) != 0;
            using (var b = new SolidBrush(Theme.Card)) g.FillRectangle(b, e.Bounds);
            var r = new RectangleF(e.Bounds.X + 2, e.Bounds.Y + 3, e.Bounds.Width - 5, e.Bounds.Height - 6);
            using (var path = Theme.Round(r, 7))
            {
                using (var b = new SolidBrush(sel ? Theme.Mix(Theme.Card, Theme.Accent, 0.14f) : Theme.Mix(Theme.Card, Theme.CardHi, 0.6f))) g.FillPath(b, path);
                if (sel) using (var pen = new Pen(Theme.Mix(Theme.Border, Theme.Accent, 0.6f))) g.DrawPath(pen, path);
            }
            bool active = IsActive != null && IsActive(p);
            int x = e.Bounds.X + 14;
            if (active) using (var b = new SolidBrush(Theme.Accent)) g.FillEllipse(b, x, e.Bounds.Y + e.Bounds.Height / 2 - 4, 8, 8);
            TextRenderer.DrawText(g, p.Name, Font, new Point(x + 16, e.Bounds.Y + 6), Theme.Text);
            string tag = TagText != null ? TagText(p) : "";
            TextRenderer.DrawText(g, tag, Theme.F(8.5f), new Point(x + 17, e.Bounds.Y + 25), Theme.Muted);
        }
    }
}
