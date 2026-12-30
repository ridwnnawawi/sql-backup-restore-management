// SQLBackupRestore - visual progress: spinner, progress bar, status icons (green check / red exclamation)
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace SQLBackupRestore
{
    public static class StatusIcon
    {
        public static bool IsBad(string s) { return s == "fail" || s == "lost" || s == "partial"; }
        public static Color Color(string s) { return s == "ok" ? Theme.Ok : s == "run" ? Theme.Gold : s == "warn" ? Theme.Warn : Theme.Bad; }

        // angle: spinner rotation in degrees; reveal: 0..1 draw-in of the check/exclamation (1 = complete)
        public static void Draw(Graphics g, Rectangle r, string state, float angle, float reveal = 1f)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float w = Math.Max(2f, r.Width / 9f);
            if (state == "run")
            {
                var rr = new RectangleF(r.X + w / 2, r.Y + w / 2, r.Width - w, r.Height - w);
                using (var p = new Pen(Theme.Blend(Theme.Gold, System.Drawing.Color.White, 0.78f), w)) g.DrawEllipse(p, rr);
                using (var p = new Pen(Theme.Gold, w) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    float sweep = 70 + 40 * (float)Math.Sin(angle * Math.PI / 360.0);
                    g.DrawArc(p, rr, angle % 360f, sweep + 30);
                }
                return;
            }
            var col = Color(state);
            float k = 0.86f + 0.14f * Math.Min(1f, reveal * 1.6f);   // small "pop" when it finishes
            var c = new RectangleF(r.X + r.Width * (1 - k) / 2, r.Y + r.Height * (1 - k) / 2, r.Width * k, r.Height * k);
            using (var b = new SolidBrush(col)) g.FillEllipse(b, c);
            float cx = c.X + c.Width / 2, cy = c.Y + c.Height / 2, s = c.Width;
            using (var p = new Pen(System.Drawing.Color.White, Math.Max(2f, s / 9.5f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                if (state == "ok")
                {
                    var a = new PointF(cx - s * 0.22f, cy + s * 0.01f); var m = new PointF(cx - s * 0.06f, cy + s * 0.17f); var e = new PointF(cx + s * 0.24f, cy - s * 0.15f);
                    float t = Math.Max(0f, Math.Min(1f, reveal));
                    if (t <= 0.4f) { var q = t / 0.4f; g.DrawLine(p, a, new PointF(a.X + (m.X - a.X) * q, a.Y + (m.Y - a.Y) * q)); }
                    else { var q = (t - 0.4f) / 0.6f; g.DrawLines(p, new[] { a, m, new PointF(m.X + (e.X - m.X) * q, m.Y + (e.Y - m.Y) * q) }); }
                }
                else
                {
                    float t = Math.Max(0f, Math.Min(1f, reveal));
                    g.DrawLine(p, cx, cy - s * 0.24f, cx, cy - s * 0.24f + s * 0.30f * t);
                    if (t > 0.6f) using (var b = new SolidBrush(System.Drawing.Color.White)) { float d = p.Width * 1.15f; g.FillEllipse(b, cx - d / 2, cy + s * 0.2f - d / 2, d, d); }
                }
            }
        }
    }

    // What is happening right now, read from the run log.
    public class LogProgress
    {
        public string Step = "";     // last meaningful step
        public int Percent = -1;     // SQL Server percent of the current step, -1 = unknown
        public int Errors, Warnings;
        static readonly Regex Pct = new Regex(@"(\d{1,3}) percent processed", RegexOptions.IgnoreCase);
        public static LogProgress Parse(string log)
        {
            var r = new LogProgress();
            foreach (var raw in (log ?? "").Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                if (line.Length < 12) continue;
                var rest = line.Length > 10 ? line.Substring(10).TrimStart() : line;
                int sp = rest.IndexOf(' '); if (sp < 0) continue;
                var level = rest.Substring(0, sp); var msg = rest.Substring(sp).Trim();
                if (level == "GAGAL") r.Errors++; else if (level == "WARN") r.Warnings++;
                if (msg.StartsWith("SQL:"))
                {
                    var m = Pct.Match(msg);
                    if (m.Success) r.Percent = Math.Min(100, int.Parse(m.Groups[1].Value));
                    continue;
                }
                r.Step = msg; r.Percent = -1;
            }
            return r;
        }
    }

    public class ProgressCard : Control
    {
        string state = "";
        public string Title = "", Detail = "", Corner = "";
        public int Percent = -1;
        float angle, marquee, reveal = 1f;
        double revealStart;
        readonly FrameTimer anim = new FrameTimer();

        public ProgressCard()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            anim.Tick += (s, e) =>
            {
                if (state == "run") { angle = Anim.Spin; marquee = Anim.Slide; }
                else if (reveal < 1f) reveal = (float)Math.Min(1.0, (Anim.Now - revealStart) / 0.55);
                else { anim.Stop(); }
                Invalidate();
            };
            anim.Start();
        }
        public string State
        {
            get { return state; }
            set
            {
                if (value == state) return;
                bool finished = state == "run" && value != "run";   // animate only a live finish, not when opening an old run
                state = value; reveal = finished ? 0f : 1f; revealStart = Anim.Now;
                if (state == "run" || reveal < 1f) anim.Start();
                Invalidate();
            }
        }
        protected override void Dispose(bool disposing) { if (disposing) anim.Dispose(); base.Dispose(disposing); }

        Color Tint
        {
            get { return state == "run" ? Theme.GoldSoft : state == "ok" ? Theme.Mint : state == "warn" ? Theme.Blend(Theme.Warn, Color.White, 0.88f) : Theme.Blend(Theme.Bad, Color.White, 0.9f); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Color.White);
            var card = new Rectangle(0, 0, Width - 1, Height - 1);
            Theme.Fill(g, card, Theme.S(12), Tint);
            int pad = Theme.S(18), icon = Theme.S(52);
            var ir = new Rectangle(pad, Theme.S(16), icon, icon);
            StatusIcon.Draw(g, ir, state, angle, reveal);
            int tx = ir.Right + Theme.S(16), rw = Theme.S(150);
            var col = StatusIcon.Color(state);
            Theme.Text(g, Title, Theme.Semi(19), state == "run" ? Theme.Ink : Theme.Blend(col, Color.Black, 0.15f), new Rectangle(tx, Theme.S(14), Width - tx - rw - pad, Theme.S(30)), Theme.Left | TextFormatFlags.EndEllipsis);
            Theme.Text(g, Detail, Theme.F(13), Theme.Muted, new Rectangle(tx, Theme.S(44), Width - tx - rw - pad, Theme.S(24)), Theme.Left | TextFormatFlags.EndEllipsis);
            Theme.Text(g, Corner, Theme.Semi(15), state == "run" ? Theme.Side : col, new Rectangle(Width - pad - rw, Theme.S(14), rw, Theme.S(30)), Theme.Right);

            // progress bar
            var bar = new Rectangle(tx, Height - Theme.S(26), Width - tx - pad, Theme.S(10));
            Theme.Fill(g, bar, bar.Height / 2, Color.White);
            using (var p = new Pen(Theme.Line)) using (var path = Theme.Round(bar, bar.Height / 2)) g.DrawPath(p, path);
            if (state == "run" && Percent < 0)
            {
                // indeterminate: a green segment sliding left to right
                // sub-pixel positions (float) so the segment glides instead of jumping whole pixels
                float seg = 0.32f, pos = marquee - seg;
                float x1 = bar.X + bar.Width * Math.Max(0f, pos), x2 = bar.X + bar.Width * Math.Min(1f, pos + seg);
                if (x2 - x1 > 1f)
                {
                    var old = g.Clip; using (var clip = Theme.Round(bar, bar.Height / 2)) g.SetClip(clip);
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    using (var path = Theme.RoundF(new RectangleF(x1, bar.Y, x2 - x1, bar.Height), bar.Height / 2f))
                    using (var br = new LinearGradientBrush(new RectangleF(x1 - 1, bar.Y, x2 - x1 + 2, bar.Height), Theme.Blend(Theme.Gold, Color.White, 0.25f), Theme.Gold, 0f))
                        g.FillPath(br, path);
                    g.Clip = old;
                }
            }
            else
            {
                float f = state == "run" ? Math.Max(0.02f, Percent / 100f) : 1f;
                var fill = new Rectangle(bar.X, bar.Y, Math.Max(bar.Height, (int)(bar.Width * f)), bar.Height);
                using (var br = new LinearGradientBrush(new Rectangle(fill.X, fill.Y, Math.Max(1, fill.Width), fill.Height), Theme.Blend(col, Color.White, 0.15f), col, 0f))
                using (var path = Theme.Round(fill, bar.Height / 2)) g.FillPath(br, path);
                if (state == "run")
                {
                    // moving shine on the determinate bar
                    var old = g.Clip; using (var clip = Theme.Round(fill, bar.Height / 2)) g.SetClip(clip);
                    float sx = fill.X + (marquee / 1.6f) * (fill.Width + Theme.S(60)) - Theme.S(60);
                    using (var sh = new LinearGradientBrush(new RectangleF(sx, fill.Y, Theme.S(60), fill.Height), Color.FromArgb(0, Color.White), Color.FromArgb(110, Color.White), 0f) { WrapMode = WrapMode.TileFlipX })
                        g.FillRectangle(sh, sx, fill.Y, Theme.S(60), fill.Height);
                    g.Clip = old;
                }
            }
        }
    }
}
