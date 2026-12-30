// SQLBackupRestore - visual theme, custom controls and dialog builder
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SQLBackupRestore
{
    public static class Theme
    {
        public static float K = 1f;
        public static int S(float v) { return (int)Math.Round(v * K); }
        static Color H(string hex) { return ColorTranslator.FromHtml("#" + hex); }
        // Warna merek mengikuti Pengaturan > Tampilan (Palette); ApplyAccent dipanggil sebelum jendela dibuat.
        public static Color Side = H("1B3A5C"), Side2 = H("22466E"), Side3 = H("2C5682"), SideText = H("CFDDEE"), SideMuted = H("8FA6C2");
        // "Gold" dipertahankan sebagai nama aksen agar kode lain tetap sama.
        public static Color Gold = H("3B7FD0"), GoldSoft = H("EAF1FA"), Run = H("2F6FA8"), Mint = H("E8EEF6");
        public static readonly Color Bg = H("F4F7F5"), Card = Color.White, Line = H("DFE8E3");
        public static readonly Color Ink = H("1C2A26"), Muted = H("66776F"), Ok = H("2E8B57"), Bad = H("C0392B"), Warn = H("C7820C");
        public static readonly Color Hover = H("F4F8F6"), Field = H("FAFBFA");
        public static void ApplyAccent(string id)
        {
            var side = Palette.Side(id); var light = Palette.Light(id);
            Side = H(side[0].TrimStart('#')); Side2 = H(side[1].TrimStart('#')); Side3 = H(side[2].TrimStart('#'));
            Gold = H(side[3].TrimStart('#')); Run = H(light[0].TrimStart('#'));
            GoldSoft = Mint = H(light[2].TrimStart('#'));
            // teks sidebar: putih kebiruan/kehijauan lembut dari brandSoft agar tetap kontras di atas Side
            SideText = Color.FromArgb(232, 236, 240); SideMuted = Color.FromArgb(178, 188, 198);
        }
        public const string IconFont = "Segoe MDL2 Assets";
        // Segoe MDL2 glyphs
        public const string IcAdd = "\uE710", IcPlay = "\uE768", IcSave = "\uE74E", IcMore = "\uE712", IcRefresh = "\uE72C", IcHelp = "\uE897";
        public const string IcServer = "\uE968", IcDb = "\uE8F1", IcKind = "\uE9D9", IcFolder = "\uE8B7", IcLock = "\uE72E", IcCloud = "\uE753";
        public const string IcClock = "\uE823", IcMail = "\uE715", IcCode = "\uE943", IcRestore = "\uE777", IcPhone = "\uE8EA", IcChevron = "\uE76C";
        public const string IcCheck = "\uE73E", IcError = "\uE783", IcWarn = "\uE7BA", IcSync = "\uE895", IcTarget = "\uE7C3", IcOptions = "\uE713";
        public const string IcDownload = "\uE896", IcHistory = "\uE81C", IcDown = "\uE70D", IcUpload = "\uE898", IcDelete = "\uE74D", IcEdit = "\uE70F";

        static readonly Dictionary<string, Font> cache = new Dictionary<string, Font>();
        public static Font F(float px, bool bold = false) { return Get("Segoe UI", px, bold ? FontStyle.Bold : FontStyle.Regular); }
        public static Font Semi(float px) { return Get("Segoe UI Semibold", px, FontStyle.Regular); }
        public static Font Icon(float px) { return Get(IconFont, px, FontStyle.Regular); }
        public static Font Mono(float px) { return Get("Consolas", px, FontStyle.Regular); }
        static Font Get(string fam, float px, FontStyle st)
        {
            var key = fam + px + st;
            Font f;
            if (!cache.TryGetValue(key, out f)) cache[key] = f = new Font(fam, Math.Max(6, px * K), st, GraphicsUnit.Pixel);
            return f;
        }
        public static GraphicsPath Round(Rectangle r, int rad)
        {
            var p = new GraphicsPath(); int d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            if (d <= 1) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure();
            return p;
        }
        public static GraphicsPath RoundF(RectangleF r, float rad)
        {
            var p = new GraphicsPath(); float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            if (d <= 1) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure();
            return p;
        }
        public static Color Alpha(Color c, int a) { return Color.FromArgb(Math.Max(0, Math.Min(255, a)), c); }
        public static void Fill(Graphics g, Rectangle r, int rad, Color c) { using (var p = Round(r, rad)) using (var b = new SolidBrush(c)) g.FillPath(b, p); }
        public static void Border(Graphics g, Rectangle r, int rad, Color c, float w = 1)
        {
            using (var p = Round(r, rad)) using (var pen = new Pen(c, w)) g.DrawPath(pen, p);
        }
        public static void Text(Graphics g, string s, Font f, Color c, Rectangle r, TextFormatFlags fl)
        {
            TextRenderer.DrawText(g, s ?? "", f, r, c, fl | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsTranslateTransform);
        }
        public const TextFormatFlags Left = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
        public const TextFormatFlags Center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
        public const TextFormatFlags Right = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
        public static void Glyph(Graphics g, string glyph, float px, Color c, Rectangle r)
        {
            TextRenderer.DrawText(g, glyph, Icon(px), r, c, Center | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsTranslateTransform);
        }
        public static Color StateColor(string s)
        {
            return s == "ok" ? Ok : s == "run" ? Run : s == "warn" ? Warn : Bad;
        }
        public static string StateGlyph(string s)
        {
            return s == "ok" ? IcCheck : s == "run" ? IcSync : s == "warn" ? IcWarn : IcError;
        }
        public static Color Blend(Color a, Color b, float t)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        public static Bitmap Logo(int size)
        {
            var bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);
                var r = new Rectangle(0, 0, size - 1, size - 1);
                using (var p = Round(r, Math.Max(2, size / 5)))
                using (var br = new LinearGradientBrush(r, H("2A7A61"), Side, 60f)) g.FillPath(br, p);
                // database cylinder
                float w = size * 0.56f, x = (size - w) / 2f, top = size * 0.2f, h = size * 0.6f, e = size * 0.16f;
                using (var gold = new SolidBrush(Color.White))
                using (var pen = new Pen(Side, Math.Max(1f, size / 28f)))
                {
                    g.FillRectangle(gold, x, top + e / 2, w, h - e);
                    g.FillEllipse(gold, x, top + h - e, w, e);
                    for (int i = 1; i <= 2; i++) g.DrawArc(pen, x, top + (h - e) * i / 3f, w, e, 0, 180);
                    g.FillEllipse(new SolidBrush(H("CFEADB")), x, top, w, e);
                }
                // checkmark
                using (var pen = new Pen(Color.White, Math.Max(1.5f, size / 11f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    float cx = size * 0.62f, cy = size * 0.66f, s = size * 0.2f;
                    using (var bg = new SolidBrush(Gold)) g.FillEllipse(bg, cx - s * 0.2f, cy - s * 0.55f, s * 1.5f, s * 1.5f);
                    g.DrawLines(pen, new[] { new PointF(cx + s * 0.12f, cy + s * 0.2f), new PointF(cx + s * 0.45f, cy + s * 0.5f), new PointF(cx + s * 1.0f, cy - s * 0.12f) });
                }
            }
            return bmp;
        }
    }

    // ~60 fps animation clock. A WinForms Timer normally ticks on the 15.6 ms system tick, so a 16 ms
    // interval jitters between 16 and 31 ms (choppy). While any animation runs we ask Windows for 1 ms
    // timer resolution, and every animation reads its position from one System.Diagnostics.Stopwatch (time-based, not
    // tick-counting), so a late frame never makes the motion stutter or slow down.
    public static class Anim
    {
        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);
        static readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        static int active;
        public static double Now { get { return clock.Elapsed.TotalSeconds; } }
        // spinner rotation (degrees, 0..720 so the arc length can breathe) and indeterminate slide (0..1.6)
        public static float Spin { get { return (float)(Now * 300.0 % 720.0); } }
        public static float Slide { get { return (float)(Now * 0.4 % 1.6); } }
        internal static void Hold(bool on)
        {
            try
            {
                if (on) { if (active++ == 0) timeBeginPeriod(1); }
                else if (active > 0 && --active == 0) timeEndPeriod(1);
            }
            catch { }
        }
        public static float Ease(float t) { t = Math.Max(0f, Math.Min(1f, t)); return t * t * (3f - 2f * t); }
    }

    // Timer that ticks every ~16 ms (60 fps) and keeps the high timer resolution only while running.
    public class FrameTimer : IDisposable
    {
        readonly Timer t = new Timer { Interval = 15 };
        bool running;
        public event EventHandler Tick { add { t.Tick += value; } remove { t.Tick -= value; } }
        public bool Running { get { return running; } }
        public void Start() { if (running) return; running = true; Anim.Hold(true); t.Start(); }
        public void Stop() { if (!running) return; running = false; t.Stop(); Anim.Hold(false); }
        public void Dispose() { Stop(); t.Dispose(); }
    }

    // ---------- Button ----------
    // 3D gradient button: lighter top -> darker bottom face standing on a darker "side" edge.
    // On hover it eases (60 fps) to a brighter face, lifts by a pixel and shows a soft light that
    // follows the cursor; pressing pushes the face down onto its edge.
    public class HButton : Control
    {
        public enum Kinds { Primary, Secondary, Ghost, Danger, Side, SideAccent, Gold }
        public Kinds Kind;
        public string Glyph;
        public string Badge;   // small pill on the right (e.g. "Update")
        bool hover, down;
        float hoverT, downT; double lastTick; Point mouse;
        FrameTimer fx;
        public HButton(string text, Kinds kind, string glyph = null)
        {
            Text = text; Kind = kind; Glyph = glyph;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Cursor = Cursors.Hand; Height = Theme.S(36); TabStop = true;
            Font = kind == Kinds.Side || kind == Kinds.SideAccent ? Theme.Semi(14) : Theme.Semi(13.5f);
            Width = Theme.S(120);
        }
        public int Preferred()
        {
            int w = TextRenderer.MeasureText(Text ?? "", Font).Width + Theme.S(32);
            if (!string.IsNullOrEmpty(Glyph)) w += Theme.S(string.IsNullOrEmpty(Text) ? 4 : 22);
            return w;
        }
        void Kick()
        {
            if (fx == null)
            {
                fx = new FrameTimer();
                fx.Tick += (s, e) =>
                {
                    double now = Anim.Now; float dt = (float)Math.Min(0.05, now - lastTick); lastTick = now;
                    hoverT = Step(hoverT, hover && Enabled ? 1f : 0f, dt / 0.16f);
                    downT = Step(downT, down ? 1f : 0f, dt / 0.07f);
                    Invalidate();
                    if (hoverT == (hover && Enabled ? 1f : 0f) && downT == (down ? 1f : 0f)) fx.Stop();
                };
            }
            lastTick = Anim.Now; fx.Start();
        }
        static float Step(float v, float target, float d) { return v < target ? Math.Min(target, v + d) : Math.Max(target, v - d); }
        protected override void Dispose(bool disposing) { if (disposing && fx != null) fx.Dispose(); base.Dispose(disposing); }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Kick(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Kick(); base.OnMouseLeave(e); }
        protected override void OnMouseMove(MouseEventArgs e) { mouse = e.Location; if (hoverT > 0) Invalidate(); base.OnMouseMove(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Kick(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Kick(); base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { if (!Enabled) { hover = down = false; hoverT = downT = 0; } Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Enter || k == Keys.Space || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { OnClick(EventArgs.Empty); e.Handled = true; } base.OnKeyDown(e); }

        static Color H(string hex) { return ColorTranslator.FromHtml("#" + hex); }
        // top, bottom, edge (3D side), text, border  — green-white palette (+ red for Danger)
        void Palette(out Color top, out Color bot, out Color edge, out Color fg, out Color border)
        {
            border = Color.Empty;
            switch (Kind)
            {
                case Kinds.Primary: top = H("2F7D63"); bot = Theme.Side; edge = H("10352A"); fg = Color.White; break;
                case Kinds.Gold: top = H("5CC393"); bot = Theme.Gold; edge = H("267A55"); fg = Color.White; break;
                case Kinds.Danger: top = H("DA5A4C"); bot = Theme.Bad; edge = H("8A2419"); fg = Color.White; break;
                case Kinds.Side: top = H("347A63"); bot = Theme.Side2; edge = H("123A2F"); fg = Color.White; break;
                case Kinds.SideAccent: top = Color.White; bot = H("DDEFE5"); edge = H("8FBCA8"); fg = Theme.Side; break;
                case Kinds.Ghost: top = Color.White; bot = Theme.Mint; edge = H("C9DBD2"); fg = Theme.Side; break;
                default: top = Color.White; bot = H("E9F2ED"); edge = H("C3D6CC"); fg = Theme.Side; border = H("D3E2DA"); break;
            }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var parentBg = Parent != null ? Parent.BackColor : Theme.Bg;
            g.Clear(parentBg);
            Color top, bot, edge, fg, border; Palette(out top, out bot, out edge, out fg, out border);
            float h = Anim.Ease(hoverT), d = Anim.Ease(downT);
            bool ghost = Kind == Kinds.Ghost;
            float depth = Math.Max(2f, Theme.S(3));
            int rad = Theme.S(9);
            if (!Enabled)
            {
                top = Theme.Blend(top, parentBg, 0.45f); bot = Theme.Blend(bot, parentBg, 0.45f); edge = Theme.Blend(edge, parentBg, 0.6f);
                fg = Theme.Blend(fg, bot, 0.45f); border = Color.Empty;
            }
            // hover: brighter face; ghost buttons only appear on hover
            top = Theme.Blend(top, Color.White, 0.10f * h); bot = Theme.Blend(bot, Color.White, 0.08f * h);
            if (border != Color.Empty) border = Theme.Blend(border, Theme.Side3, h);
            float alpha = ghost ? h : 1f;
            // face position: rests 1 px above its lowest point, hover lifts it fully, press pushes it down onto the edge
            float rest = Theme.S(1), lift = rest * (1 - h), y = lift + (depth - 0.5f) * d;
            var faceH = Height - 1 - depth;
            var face = new RectangleF(0.5f, y + 0.5f, Width - 2f, faceH - 0.5f);
            var baseR = new RectangleF(0.5f, depth + 0.5f, Width - 2f, faceH - 0.5f);
            if (alpha > 0.01f)
            {
                // soft drop shadow grows with hover (inside our bounds)
                if (h > 0 && !ghost)
                    using (var sp = Theme.RoundF(new RectangleF(1.5f, depth + 1.5f, Width - 4f, faceH - 1f), rad))
                    using (var sb = new SolidBrush(Color.FromArgb((int)(40 * h * (1 - d)), 0, 30, 20))) g.FillPath(sb, sp);
                // 3D edge
                using (var ep = Theme.RoundF(baseR, rad)) using (var eb = new SolidBrush(Theme.Alpha(edge, (int)(255 * alpha)))) g.FillPath(eb, ep);
                // gradient face
                using (var fp = Theme.RoundF(face, rad))
                {
                    using (var fb = new LinearGradientBrush(new RectangleF(face.X, face.Y - 1, face.Width, face.Height + 2), Theme.Alpha(top, (int)(255 * alpha)), Theme.Alpha(bot, (int)(255 * alpha)), 90f))
                        g.FillPath(fb, fp);
                    var old = g.Clip; g.SetClip(fp, CombineMode.Intersect);
                    // glossy upper half
                    var gloss = new RectangleF(face.X, face.Y, face.Width, face.Height * 0.5f);
                    using (var gb = new LinearGradientBrush(new RectangleF(gloss.X, gloss.Y - 1, gloss.Width, gloss.Height + 2), Color.FromArgb((int)(55 * alpha), Color.White), Color.FromArgb(0, Color.White), 90f))
                        g.FillRectangle(gb, gloss);
                    // light that follows the cursor
                    if (h > 0.01f && Enabled)
                    {
                        float rx = Math.Max(Height * 1.6f, Width * 0.35f), mx = Math.Max(0, Math.Min(Width, mouse.X));
                        using (var lp = new GraphicsPath())
                        {
                            lp.AddEllipse(mx - rx, face.Y - Height * 0.9f, rx * 2, Height * 2.2f);
                            using (var lb = new PathGradientBrush(lp) { CenterColor = Color.FromArgb((int)(70 * h), Color.White), SurroundColors = new[] { Color.FromArgb(0, Color.White) } })
                                g.FillPath(lb, lp);
                        }
                    }
                    g.Clip = old;
                    // crisp top highlight + border
                    using (var hp = new Pen(Color.FromArgb((int)(110 * alpha * (1 - d)), Color.White), 1f))
                        g.DrawLine(hp, face.X + rad, face.Y + 1, face.Right - rad, face.Y + 1);
                    if (border != Color.Empty) using (var bp = new Pen(Theme.Alpha(border, (int)(255 * alpha)))) g.DrawPath(bp, fp);
                }
            }
            if (Focused && ShowFocusCues)
                using (var fp = Theme.RoundF(new RectangleF(face.X + 1.5f, face.Y + 1.5f, face.Width - 3, face.Height - 3), rad - 1))
                using (var pen = new Pen(Theme.Alpha(Theme.Gold, 220), 2f)) g.DrawPath(pen, fp);

            var cr = new Rectangle(0, (int)Math.Round(face.Y), Width, (int)Math.Round(face.Height));
            bool side = Kind == Kinds.Side || Kind == Kinds.SideAccent;
            bool hasText = !string.IsNullOrEmpty(Text);
            int gw = string.IsNullOrEmpty(Glyph) ? 0 : Theme.S(16);
            int tw = hasText ? TextRenderer.MeasureText(Text, Font).Width : 0;
            int gap = gw > 0 && hasText ? Theme.S(8) : 0;
            int x = side ? Theme.S(16) : (Width - gw - gap - tw) / 2;
            if (gw > 0) Theme.Glyph(g, Glyph, 14, fg, new Rectangle(x, cr.Y, gw, cr.Height));
            int textR = Width;
            if (!string.IsNullOrEmpty(Badge))
            {
                var bf = Theme.F(11.5f, true); int bw = TextRenderer.MeasureText(Badge, bf).Width + Theme.S(12), bh = Theme.S(20);
                var br = new Rectangle(Width - bw - Theme.S(12), cr.Y + (cr.Height - bh) / 2, bw, bh);
                Theme.Fill(g, br, bh / 2, Theme.Gold);
                using (var dot = new SolidBrush(Color.White)) g.FillEllipse(dot, br.X + Theme.S(6), br.Y + bh / 2 - Theme.S(2), Theme.S(4), Theme.S(4));
                Theme.Text(g, Badge, bf, Color.White, new Rectangle(br.X + Theme.S(5), br.Y, bw - Theme.S(4), bh), Theme.Center);
                textR = br.X - Theme.S(6);
            }
            if (hasText) Theme.Text(g, Text, Font, fg, new Rectangle(x + gw + gap - Theme.S(3), cr.Y, Math.Max(1, textR - (x + gw + gap - Theme.S(3))), cr.Height), Theme.Left);
        }
    }

    // ---------- Step card ----------
    public class StepCard : Control
    {
        public int Number; public string Glyph, Title, Summary, Badge; public Color BadgeColor = Theme.Ok;
        bool hover;
        public StepCard()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Cursor = Cursors.Hand; Height = Theme.S(74); TabStop = true;
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Enter || k == Keys.Space || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { OnClick(EventArgs.Empty); e.Handled = true; } base.OnKeyDown(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            var r = new Rectangle(0, 0, Width - 1, Height - Theme.S(2));
            int rad = Theme.S(12);
            if (hover) Theme.Fill(g, new Rectangle(r.X, r.Y + Theme.S(2), r.Width, r.Height), rad, Color.FromArgb(18, 0, 40, 30));
            Theme.Fill(g, r, rad, Color.White);
            bool fc = Focused && ShowFocusCues;
            Theme.Border(g, r, rad, hover || fc ? Theme.Side3 : Theme.Line, hover || fc ? 1.5f : 1f);
            int ic = Theme.S(42), pad = Theme.S(16);
            var icr = new Rectangle(pad, (r.Height - ic) / 2, ic, ic);
            Theme.Fill(g, icr, Theme.S(11), Theme.Mint);
            Theme.Glyph(g, Glyph, 18, Theme.Side, icr);
            // step number
            int nb = Theme.S(19);
            var nr = new Rectangle(icr.Right - nb + Theme.S(5), icr.Y - Theme.S(5), nb, nb);
            if (Number > 0)
            {
                using (var b = new SolidBrush(Theme.Side)) g.FillEllipse(b, nr);
                Theme.Text(g, Number.ToString(), Theme.F(11, true), Color.White, nr, Theme.Center);
            }
            int tx = icr.Right + Theme.S(16);
            int badgeW = 0;
            if (!string.IsNullOrEmpty(Badge))
            {
                badgeW = TextRenderer.MeasureText(Badge, Theme.Semi(12)).Width + Theme.S(14);
                var br = new Rectangle(r.Right - Theme.S(44) - badgeW, (r.Height - Theme.S(24)) / 2, badgeW, Theme.S(24));
                Theme.Fill(g, br, Theme.S(12), Theme.Blend(BadgeColor, Color.White, 0.86f));
                Theme.Text(g, Badge, Theme.Semi(12), BadgeColor, br, Theme.Center);
                badgeW += Theme.S(10);
            }
            int tw = r.Width - tx - Theme.S(48) - badgeW;
            Theme.Text(g, Title, Theme.Semi(15), Theme.Ink, new Rectangle(tx, r.Height / 2 - Theme.S(24), tw, Theme.S(24)), Theme.Left);
            Theme.Text(g, Summary, Theme.F(13), Theme.Muted, new Rectangle(tx, r.Height / 2 + Theme.S(1), tw, Theme.S(22)), Theme.Left);
            Theme.Glyph(g, Theme.IcChevron, 12, hover ? Theme.Side : Theme.Muted, new Rectangle(r.Right - Theme.S(38), 0, Theme.S(24), r.Height));
        }
    }

    // ---------- Dialog builder ----------
    public class FormDialog : Form
    {
        public readonly Panel Body;
        readonly Panel head, foot;
        public int Y;
        public readonly int LabelW, Pad;
        public Func<bool> OnOk;
        public HButton OkButton, CancelBtn;
        string title, subtitle;
        public void SetTitle(string t, string sub)
        {
            if (t == title && sub == subtitle) return;
            title = t; if (sub != null) subtitle = sub; Text = title + " · " + AppInfo.Title; head.Invalidate();
        }
        readonly ToolTip tips = new ToolTip();

        // ---- modern UI hosting: the page mirrors these controls; they stay the model (events, validation) ----
        public static Func<FormDialog, IWin32Window, DialogResult?> Host;   // returns null = show as a normal window
        public bool WebHosted;
        public string WebError;
        public Action Changed;
        public readonly Dictionary<Control, string> Roles = new Dictionary<Control, string>();
        public string Title { get { return title; } }
        public string Subtitle { get { return subtitle; } }
        public Panel Foot { get { return foot; } }
        public new DialogResult ShowDialog(IWin32Window owner)
        {
            if (Host != null && ShotPath == null) { var r = Host(this, owner); if (r.HasValue) return r.Value; }
            return base.ShowDialog(owner);
        }
        public new DialogResult ShowDialog() { return ShowDialog(null); }
        public void FireShown() { OnShown(EventArgs.Empty); }
        public void ClickControl(Control c) { InvokeOnClick(c, EventArgs.Empty); }
        public bool TryClose(DialogResult r)
        {
            var e = new FormClosingEventArgs(CloseReason.UserClosing, false);
            OnFormClosing(e);
            if (e.Cancel) return false;
            DialogResult = r;
            OnFormClosed(new FormClosedEventArgs(CloseReason.UserClosing));
            return true;
        }
        protected override void WndProc(ref Message m)
        {
            // Close() on a hosted (hidden) dialog: behave like a modal close (no dispose, values stay readable)
            if (WebHosted && m.Msg == 0x0010) { TryClose(DialogResult == DialogResult.None ? DialogResult.Cancel : DialogResult); return; }
            base.WndProc(ref m);
        }

        public FormDialog(string title, string subtitle, int width)
        {
            this.title = title; this.subtitle = subtitle;
            AutoScaleMode = AutoScaleMode.None;
            Font = Theme.F(14); BackColor = Color.White; FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent;
            Text = title + " · " + AppInfo.Title; KeyPreview = true;
            Pad = Theme.S(24); LabelW = Theme.S(178);
            ClientSize = new Size(Theme.S(width), Theme.S(400));
            head = new Panel { Dock = DockStyle.Top, Height = Theme.S(string.IsNullOrEmpty(subtitle) ? 64 : 84), BackColor = Color.White };
            head.Paint += PaintHead;
            foot = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(68), BackColor = Theme.Bg };
            foot.Paint += (s, e) => { using (var p = new Pen(Theme.Line)) e.Graphics.DrawLine(p, 0, 0, foot.Width, 0); };
            Body = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, AutoScroll = true };
            Controls.Add(Body); Controls.Add(foot); Controls.Add(head);
            Y = Theme.S(6);
            if (ShotPath != null) { StartPosition = FormStartPosition.Manual; Location = new Point(-4000, -4000); }
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); } };
        }
        void PaintHead(object s, PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(Theme.Gold)) g.FillRectangle(b, Pad, Theme.S(20), Theme.S(4), Theme.S(24));
            Theme.Text(g, title, Theme.Semi(19), Theme.Ink, new Rectangle(Pad + Theme.S(14), Theme.S(14), head.Width - Pad * 2, Theme.S(36)), Theme.Left);
            if (!string.IsNullOrEmpty(subtitle))
                Theme.Text(g, subtitle, Theme.F(13), Theme.Muted, new Rectangle(Pad + Theme.S(14), Theme.S(46), head.Width - Pad * 2 - Theme.S(14), Theme.S(24)), Theme.Left);
        }
        int CtlX { get { return Pad + LabelW; } }
        int CtlW { get { return ClientSize.Width - CtlX - Pad; } }
        public int FullW { get { return ClientSize.Width - Pad * 2; } }

        Label Lbl(string text, int y, int h)
        {
            var l = new Label { UseMnemonic = false, Text = text, Location = new Point(Pad, y), Size = new Size(LabelW - Theme.S(10), h), Font = Theme.F(13.5f), ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            Roles[l] = "label"; Body.Controls.Add(l); return l;
        }
        public TextBox AddText(string label, string value, bool password = false, string hint = null, int max = 400)
        {
            int h = Theme.S(32);
            Lbl(label, Y, h);
            var t = new TextBox { Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top, Text = value ?? "", Location = new Point(CtlX, Y + Theme.S(2)), Width = CtlW, Font = Theme.F(14), BorderStyle = BorderStyle.FixedSingle, MaxLength = max, BackColor = Theme.Field };
            if (password) t.UseSystemPasswordChar = true;
            Body.Controls.Add(t);
            Y += h + Theme.S(8);
            if (!string.IsNullOrEmpty(hint)) AddHint(hint);
            return t;
        }
        public void AddHint(string hint)
        {
            var sz = TextRenderer.MeasureText(hint, Theme.F(12.5f), new Size(CtlW, 1000), TextFormatFlags.WordBreak);
            var l = new Label { Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top, UseMnemonic = false, Text = hint, Location = new Point(CtlX, Y - Theme.S(4)), Size = new Size(CtlW, sz.Height + Theme.S(4)), Font = Theme.F(12.5f), ForeColor = Theme.Muted };
            Roles[l] = "hint"; Body.Controls.Add(l); Y += sz.Height + Theme.S(8);
        }
        public TextBox AddMulti(string label, string value, int lines)
        {
            int h = Theme.S(22 * lines + 10);
            Lbl(label, Y, Theme.S(32));
            var t = new TextBox { Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top, Text = value ?? "", Location = new Point(CtlX, Y + Theme.S(2)), Size = new Size(CtlW, h), Font = Theme.Mono(13), BorderStyle = BorderStyle.FixedSingle, Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, BackColor = Theme.Field, MaxLength = 20000 };
            Body.Controls.Add(t); Y += h + Theme.S(10); return t;
        }
        public ComboBox AddCombo(string label, string[] items, int index)
        {
            int h = Theme.S(32);
            Lbl(label, Y, h);
            var c = new ComboBox { Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top, DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(CtlX, Y + Theme.S(2)), Width = CtlW, Font = Theme.F(14), FlatStyle = FlatStyle.System };
            c.Items.AddRange(items); if (items.Length > 0) c.SelectedIndex = Math.Max(0, Math.Min(index, items.Length - 1));
            Body.Controls.Add(c); Y += h + Theme.S(8); return c;
        }
        public DateTimePicker AddDate(string label, DateTime value, string format)
        {
            int h = Theme.S(32);
            Lbl(label, Y, h);
            var d = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = format, Value = value, Location = new Point(CtlX, Y + Theme.S(2)), Width = CtlW, Font = Theme.F(14), Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
            Body.Controls.Add(d); Y += h + Theme.S(8); return d;
        }
        public NumericUpDown AddNumber(string label, int value, int min, int max, string suffix)
        {
            int h = Theme.S(32);
            Lbl(label, Y, h);
            var n = new NumericUpDown { Minimum = min, Maximum = max, Value = Math.Max(min, Math.Min(max, value)), Location = new Point(CtlX, Y + Theme.S(2)), Width = Theme.S(110), Font = Theme.F(14), BorderStyle = BorderStyle.FixedSingle };
            Body.Controls.Add(n);
            if (!string.IsNullOrEmpty(suffix)) Body.Controls.Add(Role("suffix", new Label { Text = suffix, Location = new Point(CtlX + Theme.S(120), Y), Size = new Size(CtlW - Theme.S(120), h), ForeColor = Theme.Muted, Font = Theme.F(13.5f), TextAlign = ContentAlignment.MiddleLeft }));
            Y += h + Theme.S(8); return n;
        }
        public CheckBox AddCheck(string text, bool value, bool indent = true)
        {
            var c = new CheckBox { Text = text, Checked = value, Location = new Point(indent ? CtlX : Pad, Y), AutoSize = false, Size = new Size(indent ? CtlW : FullW, Theme.S(28)), Font = Theme.F(14), ForeColor = Theme.Ink, Cursor = Cursors.Hand };
            Body.Controls.Add(c); Y += Theme.S(34); return c;
        }
        public TextBox AddFolder(string label, string value, string hint = null)
        {
            int h = Theme.S(32);
            Lbl(label, Y, h);
            int bw = Theme.S(40);
            var t = new TextBox { Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top, Text = value ?? "", Location = new Point(CtlX, Y + Theme.S(2)), Width = CtlW - bw - Theme.S(6), Font = Theme.F(14), BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.Field, MaxLength = 500 };
            var b = new HButton("", HButton.Kinds.Secondary, Theme.IcFolder) { Anchor = AnchorStyles.Right | AnchorStyles.Top, Location = new Point(CtlX + CtlW - bw, Y + Theme.S(1)), Size = new Size(bw, Theme.S(31)) };
            tips.SetToolTip(b, "Pilih folder"); Roles[b] = "browse";
            b.Click += (s, e) =>
            {
                using (var fb = new FolderBrowserDialog { Description = label, ShowNewFolderButton = true })
                {
                    try { if (System.IO.Directory.Exists(t.Text)) fb.SelectedPath = t.Text; } catch { }
                    if (fb.ShowDialog(this) == DialogResult.OK) t.Text = fb.SelectedPath;
                }
            };
            Body.Controls.Add(t); Body.Controls.Add(b);
            Y += h + Theme.S(8);
            if (!string.IsNullOrEmpty(hint)) AddHint(hint);
            return t;
        }
        public Label AddNote(string text, Color? color = null, bool box = false)
        {
            var f = Theme.F(13);
            int w = FullW - (box ? Theme.S(24) : 0);
            var sz = TextRenderer.MeasureText(text, f, new Size(w, 2000), TextFormatFlags.WordBreak);
            var l = new Label { Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top, UseMnemonic = false, Text = text, Font = f, ForeColor = color ?? Theme.Muted, Location = new Point(Pad + (box ? Theme.S(12) : 0), Y + (box ? Theme.S(10) : 0)), Size = new Size(w, sz.Height + Theme.S(4)) };
            if (box)
            {
                var bg = new Panel { Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top, Location = new Point(Pad, Y), Size = new Size(FullW, sz.Height + Theme.S(24)), BackColor = Theme.GoldSoft };
                l.Location = new Point(Theme.S(12), Theme.S(10)); l.BackColor = Theme.GoldSoft;
                Roles[bg] = "box"; Roles[l] = "note";
                bg.Controls.Add(l); Body.Controls.Add(bg); Y += bg.Height + Theme.S(12);
            }
            else { Roles[l] = "note"; Body.Controls.Add(l); Y += l.Height + Theme.S(8); }
            return l;
        }
        public void AddSection(string text)
        {
            Y += Theme.S(6);
            var l = new Label { UseMnemonic = false, Text = text.ToUpperInvariant(), Font = Theme.F(11.5f, true), ForeColor = Theme.Side3, Location = new Point(Pad, Y), Size = new Size(FullW, Theme.S(22)) };
            Roles[l] = "section"; Body.Controls.Add(l);
            var line = new Panel { Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top, BackColor = Theme.Line, Location = new Point(Pad, Y + Theme.S(23)), Size = new Size(FullW, 1) };
            Roles[line] = "line"; Body.Controls.Add(line);
            Y += Theme.S(32);
        }
        public T AddFull<T>(T c, int height) where T : Control
        {
            c.Location = new Point(Pad, Y); c.Size = new Size(FullW, height); c.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            Body.Controls.Add(c); Y += height + Theme.S(10); return c;
        }
        public Label AddStatus()
        {
            var l = new Label { Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top, UseMnemonic = false, Text = "", Font = Theme.F(13), ForeColor = Theme.Muted, Location = new Point(Pad, Y), Size = new Size(FullW, Theme.S(44)) };
            Roles[l] = "status"; Body.Controls.Add(l); Y += Theme.S(48); return l;
        }
        public HButton AddFootButton(string text, string glyph, Action click)
        {
            var b = new HButton(text, HButton.Kinds.Secondary, glyph);
            b.Width = b.Preferred(); b.Location = new Point(Pad + foot.Controls.OfType<HButton>().Where(x => x.Tag as string == "left").Sum(x => x.Width + Theme.S(8)), Theme.S(16)); b.Tag = "left";
            b.Click += (s, e) => click();
            foot.Controls.Add(b); return b;
        }
        public void Finish(string okText)
        {
            // widen the dialog when footer buttons would collide (anchored body controls stretch along)
            int leftEnd = foot.Controls.OfType<HButton>().Where(x => x.Tag as string == "left").Select(x => x.Right).DefaultIfEmpty(Pad).Max();
            int need = leftEnd + Theme.S(24) + Theme.S(96) + Theme.S(10) + (okText != null ? Math.Max(Theme.S(120), new HButton(okText, HButton.Kinds.Primary).Preferred()) + Theme.S(10) : 0) + Pad;
            if (need > ClientSize.Width) ClientSize = new Size(need, ClientSize.Height);
            CancelBtn = new HButton(okText == null ? "Tutup" : "Batal", HButton.Kinds.Secondary);
            CancelBtn.Width = Math.Max(Theme.S(96), CancelBtn.Preferred());
            CancelBtn.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            int right = ClientSize.Width - Pad;
            if (okText != null)
            {
                OkButton = new HButton(okText, HButton.Kinds.Primary);
                OkButton.Width = Math.Max(Theme.S(120), OkButton.Preferred());
                OkButton.Location = new Point(right - OkButton.Width, Theme.S(16));
                OkButton.Click += (s, e) => { if (OnOk == null || OnOk()) { DialogResult = DialogResult.OK; Close(); } };
                foot.Controls.Add(OkButton);
                right -= OkButton.Width + Theme.S(10);
            }
            CancelBtn.Location = new Point(right - CancelBtn.Width, Theme.S(16));
            foot.Controls.Add(CancelBtn);
            int bodyH = Y + Theme.S(12);
            var screen = Screen.FromPoint(Cursor.Position).WorkingArea;
            int maxBody = screen.Height - head.Height - foot.Height - Theme.S(90);
            ClientSize = new Size(ClientSize.Width, head.Height + foot.Height + Math.Min(bodyH, maxBody));
        }
        public static string ShotPath;
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (ShotPath == null) return;
            Application.DoEvents();
            int wait; if (int.TryParse(Environment.GetEnvironmentVariable("SQLBACKUPRESTORE_SHOT_WAIT"), out wait))
                for (var until = DateTime.Now.AddMilliseconds(wait); DateTime.Now < until; ) { Application.DoEvents(); System.Threading.Thread.Sleep(50); }
            if (Controls.OfType<Control>().SelectMany(c => c.Controls.OfType<Control>()).Any(c => c is RichTextBox))
            {
                // RichTextBox cannot DrawToBitmap: show on screen briefly and copy the pixels
                TopMost = true; Location = new Point(40, 40); Refresh(); Application.DoEvents(); System.Threading.Thread.Sleep(400); Application.DoEvents();
                using (var bmp = new Bitmap(Width, Height)) { using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(Location, Point.Empty, Size); bmp.Save(ShotPath); }
            }
            else using (var bmp = new Bitmap(Width, Height)) { DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height)); bmp.Save(ShotPath); }
            DialogResult = DialogResult.Cancel; Close();
        }
        T Role<T>(string role, T c) where T : Control { Roles[c] = role; return c; }
        public void Error(string msg)
        {
            if (WebHosted && Changed != null) { WebError = msg; Changed(); return; }
            MessageBox.Show(this, msg, AppInfo.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
