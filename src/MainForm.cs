// SQLBackupRestore - main window
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SQLBackupRestore
{
    public partial class MainForm : Form
    {
        readonly Panel side, header, content, history, statusBar, empty;
        readonly ListBox jobList, histList;
        readonly HButton btnSettings, btnNewBackup, btnNewRestore, btnRun, btnRunMenu, btnMore, btnHistRefresh, btnHistOpen, btnHistExport;
        readonly List<StepCard> cards = new List<StepCard>();
        readonly Label sectionLbl;
        readonly NotifyIcon tray;
        readonly Timer poll;
        readonly RemoteService remote = new RemoteService();
        List<Job> jobs = new List<Job>();
        List<RunRecord> runs = new List<RunRecord>();
        Job current;
        string status = "Siap.";
        string runsSig = "";
        bool exiting, startHidden, trayTipShown;
        public string ScreenshotPath;
        public static bool Headless;

        public MainForm(bool hidden)
        {
            startHidden = hidden;
            AutoScaleMode = AutoScaleMode.None;
            Text = AppInfo.Title + (string.IsNullOrEmpty(AppInfo.Org) ? "" : " · " + AppInfo.Org);
            Font = Theme.F(14); BackColor = Theme.Bg; KeyPreview = true;
            MinimumSize = new Size(Theme.S(1080), Theme.S(680));
            var wa = Screen.PrimaryScreen.WorkingArea;
            Size = new Size(Math.Min(wa.Width - Theme.S(40), Theme.S(1380)), Math.Min(wa.Height - Theme.S(30), Theme.S(860)));
            StartPosition = FormStartPosition.CenterScreen;
            DoubleBuffered = true;
            using (var b = Theme.Logo(64)) Icon = Icon.FromHandle(b.GetHicon());
            try { var ico = Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location); if (ico != null && ico.Width > 0) Icon = ico; } catch { }

            // sidebar
            side = new DoubleBufferedPanel { BackColor = Theme.Side };
            side.Paint += PaintSide;
            btnNewBackup = new HButton("Backup job baru", HButton.Kinds.SideAccent, Theme.IcAdd);
            btnNewRestore = new HButton("Restore job baru", HButton.Kinds.Side, Theme.IcRestore);
            // Update, Akses dari HP and Panduan live behind one Pengaturan button
            btnSettings = new HButton("Pengaturan", HButton.Kinds.Side, Theme.IcOptions);
            btnSettings.Click += (s, e) => OpenSettings();
            jobList = new ListBox { BackColor = Theme.Side, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawVariable, IntegralHeight = false, ForeColor = Color.White };
            jobList.MeasureItem += (s, e) => { e.ItemHeight = jobList.Items[e.Index] is string ? Theme.S(38) : Theme.S(58); };
            jobList.DrawItem += DrawJob;
            jobList.MouseDown += JobClick;
            foreach (var c in new Control[] { btnNewBackup, btnNewRestore, jobList, btnSettings }) side.Controls.Add(c);
            btnNewBackup.Click += (s, e) => NewJob("backup");
            btnNewRestore.Click += (s, e) => NewJob("restore");

            // header
            header = new DoubleBufferedPanel { BackColor = Color.White };
            header.Paint += PaintHeader;
            btnRun = new HButton("Jalankan", HButton.Kinds.Primary, Theme.IcPlay);
            btnRunMenu = new HButton("", HButton.Kinds.Primary, Theme.IcDown);
            btnMore = new HButton("Kelola", HButton.Kinds.Secondary, Theme.IcMore);
            header.Controls.Add(btnRun); header.Controls.Add(btnRunMenu); header.Controls.Add(btnMore);
            btnRun.Click += (s, e) => Run(null);
            btnRunMenu.Click += (s, e) => RunMenu();
            btnMore.Click += (s, e) => ManageMenu();

            // content
            content = new DoubleBufferedPanel { BackColor = Theme.Bg, AutoScroll = true };
            sectionLbl = new Label { Font = Theme.F(12, true), ForeColor = Theme.Muted, AutoSize = false, BackColor = Theme.Bg };
            content.Controls.Add(sectionLbl);
            empty = new DoubleBufferedPanel { BackColor = Theme.Bg, Visible = false };
            empty.Paint += PaintEmpty;
            var eb = new HButton("Buat backup job pertama", HButton.Kinds.Primary, Theme.IcAdd); eb.Width = eb.Preferred() + Theme.S(10); eb.Height = Theme.S(42); eb.Tag = "b";
            var er = new HButton("Buat restore job", HButton.Kinds.Secondary, Theme.IcRestore); er.Width = er.Preferred() + Theme.S(10); er.Height = Theme.S(42); er.Tag = "r";
            eb.Click += (s, e) => NewJob("backup"); er.Click += (s, e) => NewJob("restore");
            empty.Controls.Add(eb); empty.Controls.Add(er);
            empty.Resize += (s, e) => { int cx = empty.Width / 2, y = empty.Height / 2 + Theme.S(70); eb.Location = new Point(cx - eb.Width - Theme.S(6), y); er.Location = new Point(cx + Theme.S(6), y); };

            // history
            history = new DoubleBufferedPanel { BackColor = Color.White };
            history.Paint += PaintHistoryHead;
            histList = new ListBox { BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = Theme.S(64), IntegralHeight = false, BackColor = Color.White };
            histList.DrawItem += DrawRun;
            histList.DoubleClick += (s, e) => OpenRun();
            histList.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) OpenRun(); };
            histList.MouseMove += (s, e) => { int i = histList.IndexFromPoint(e.Location); histList.Cursor = i >= 0 ? Cursors.Hand : Cursors.Default; };
            histList.Click += (s, e) => OpenRun();
            btnHistRefresh = new HButton("", HButton.Kinds.Ghost, Theme.IcRefresh);
            btnHistRefresh.Click += (s, e) => { runsSig = ""; RefreshRuns(true); SetStatus("Riwayat dimuat ulang."); };
            btnHistExport = new HButton("", HButton.Kinds.Ghost, Theme.IcDownload);
            btnHistExport.Click += (s, e) => Windows2.ExportLogs(this, current);
            new ToolTip().SetToolTip(btnHistExport, "Unduh log harian / mingguan / bulanan / tahunan");
            btnHistOpen = new HButton("Restore dari file backup…", HButton.Kinds.Secondary, Theme.IcRestore);
            btnHistOpen.Click += (s, e) => RestoreFromCurrent();
            history.Controls.Add(histList); history.Controls.Add(btnHistRefresh); history.Controls.Add(btnHistExport); history.Controls.Add(btnHistOpen);

            statusBar = new DoubleBufferedPanel { BackColor = Theme.Bg };
            statusBar.Paint += PaintStatus;

            Controls.Add(content); Controls.Add(history); Controls.Add(header); Controls.Add(statusBar); Controls.Add(side); Controls.Add(empty);
            Resize += (s, e) => DoLayout();

            // tray
            tray = new NotifyIcon { Icon = Icon, Text = AppInfo.Title, Visible = !Headless };
            var menu = new ContextMenuStrip();
            menu.Items.Add("Buka " + AppInfo.Title, null, (s, e) => ShowMain());
            menu.Items.Add("Pengaturan…", null, (s, e) => { ShowMain(); OpenSettings(); });
            menu.Items.Add("Akses dari HP…", null, (s, e) => { ShowMain(); Windows2.Remote(this, remote); });
            menu.Items.Add("Cek update…", null, (s, e) => { ShowMain(); CheckUpdate(true); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Keluar", null, (s, e) => ExitApp());
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += (s, e) => ShowMain();

            anim = new FrameTimer();
            anim.Tick += (s, e) => AnimTick();
            poll = new Timer { Interval = 2000 };
            poll.Tick += (s, e) => RefreshRuns(false);
            remote.Changed += () => { try { BeginInvoke(new Action(() => { runsSig = ""; RefreshRuns(false); })); } catch { } };

            LoadJobs(null);
            DoLayout();
            var st = Store.Settings();
            if (!Headless) remote.Start(st);
            if (!string.IsNullOrEmpty(remote.Status)) status = remote.Status;
            if (!Headless)
            {
                var all = jobs.ToList();
                // only Full backups are offered: switch old jobs off Diff/Log/copy-only and drop their tasks
                var old = all.Where(x => !x.IsRestore && (x.DiffEnabled || x.LogEnabled || x.FullType == "copy")).ToList();
                foreach (var x in old) { x.DiffEnabled = false; x.LogEnabled = false; x.FullType = "full"; Store.SaveJob(x); }
                System.Threading.Tasks.Task.Run(() => { foreach (var x in old) try { Scheduler.RemoveExtra(x); } catch { } return Scheduler.RepairPaths(all); }).ContinueWith(t =>
                {
                    if (!string.IsNullOrEmpty(t.Result)) try { BeginInvoke(new Action(() => SetStatus(t.Result))); } catch { }
                });
            }
            poll.Start();
            // modern UI (WebView2) unless disabled; classic WinForms UI stays as fallback
            if ((!Headless && ScreenshotPath == null || ShotWeb != null) && Environment.GetEnvironmentVariable("SQLBACKUPRESTORE_CLASSIC") != "1" && !st.ClassicUi)
                StartWeb();
            if (ShotWeb != null) ShotWebTick();
            if (!Headless && ScreenshotPath == null && Updater.Configured)
            {
                updTimer = new Timer { Interval = 20000 };
                updTimer.Tick += (s, e) => { updTimer.Interval = 6 * 3600 * 1000; if (Store.Settings().AutoUpdateCheck) CheckUpdate(false); };
                updTimer.Start();
            }
        }

        Timer updTimer;
        FrameTimer anim;
        float spin, slide;
        Dictionary<string, LogProgress> runProg = new Dictionary<string, LogProgress>();
        bool Busy { get { return runs.Any(r => r.State == "run"); } }
        void AnimTick()
        {
            if (!Busy) { anim.Stop(); return; }
            spin = Anim.Spin; slide = Anim.Slide;
            if (!Visible || WindowState == FormWindowState.Minimized) return;
            for (int i = 0; i < runs.Count && i < histList.Items.Count; i++)
                if (runs[i].State == "run") { var r = histList.GetItemRectangle(i); if (histList.ClientRectangle.IntersectsWith(r)) histList.Invalidate(r); }
            header.Invalidate(new Rectangle(0, header.Height - Theme.S(4), header.Width, Theme.S(4)));
            statusBar.Invalidate(new Rectangle(0, 0, Theme.S(44), statusBar.Height));
        }
        UpdateInfo pendingUpdate;
        bool updateBalloon;
        public void CheckUpdate(bool manual)
        {
            if (!Updater.Configured) { if (manual) MessageBox.Show(this, "Alamat update belum diatur di versi ini.", AppInfo.Title); return; }
            if (manual) SetStatus("Memeriksa update…");
            Task.Run(() => Updater.Check()).ContinueWith(t =>
            {
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (t.Exception != null) { if (manual) { SetStatus("Cek update gagal."); MessageBox.Show(this, t.Exception.InnerException.Message, AppInfo.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning); } return; }
                        var u = t.Result;
                        if (u == null) { SetPendingUpdate(null); if (manual) { SetStatus("Sudah versi terbaru."); MessageBox.Show(this, AppInfo.Title + " v" + AppInfo.Version + " sudah versi terbaru.", AppInfo.Title); } return; }
                        if (!manual && u.Version == Store.Settings().SkipVersion) return;
                        SetPendingUpdate(u);
                        SetStatus("Versi baru v" + u.Version + " tersedia. Klik Pengaturan → Update aplikasi.");
                        if (manual) OpenUpdate(u);
                        else if (!updateBalloon) { updateBalloon = true; tray.ShowBalloonTip(5000, AppInfo.Title, "Versi baru v" + u.Version + " tersedia. Buka aplikasi lalu klik Pengaturan → Update aplikasi.", ToolTipIcon.Info); }
                    }));
                }
                catch { }
            });
        }
        void SetPendingUpdate(UpdateInfo u)
        {
            pendingUpdate = u;
            btnSettings.Badge = u == null ? null : "Update";
            btnSettings.Invalidate();
            PushState();
        }
        void OpenSettings()
        {
            var pick = Windows2.Settings(this, remote, pendingUpdate, ModernAvailable);
            if (pick == "update") { if (pendingUpdate != null) OpenUpdate(pendingUpdate); else CheckUpdate(true); }
            else if (pick == "remote") Windows2.Remote(this, remote);
            else if (pick == "help") Windows2.Help(this);
            else if (pick == "look") { if (Windows2.Look(this)) { Text = AppInfo.Title + (string.IsNullOrEmpty(AppInfo.Org) ? "" : " · " + AppInfo.Org); Invalidate(true); SetStatus("Nama kantor dan warna disimpan."); } }
            else if (pick == "modern") { var s = Store.Settings(); s.ClassicUi = false; Store.SaveSettings(s); StartWeb(); }
        }
        void OpenUpdate(UpdateInfo u)
        {
            ShowMain();
            if (UpdateUi.Show(this, u)) { exiting = true; Close(); Application.Exit(); }
        }

        class DoubleBufferedPanel : Panel { public DoubleBufferedPanel() { DoubleBuffered = true; ResizeRedraw = true; } }

        protected override void SetVisibleCore(bool value)
        {
            if (startHidden) { startHidden = false; if (!IsHandleCreated) CreateHandle(); value = false; }
            base.SetVisibleCore(value);
        }
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (ScreenshotPath != null)
            {
                var fakeUpd = Environment.GetEnvironmentVariable("SQLBACKUPRESTORE_SHOT_UPDATE");
                if (!string.IsNullOrEmpty(fakeUpd)) SetPendingUpdate(new UpdateInfo { Version = fakeUpd });
                Application.DoEvents();
                using (var bmp = new Bitmap(Width, Height)) { DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height)); bmp.Save(ScreenshotPath); }
                exiting = true; Close();
            }
        }
        public void ShowMain()
        {
            Show(); if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate(); BringToFront();
        }
        void ExitApp()
        {
            var running = runs.Any(r => r.State == "run");
            if (running && MessageBox.Show(this, "Ada job yang sedang berjalan. Job tetap berjalan di latar belakang walau aplikasi ditutup. Keluar?", AppInfo.Title, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            exiting = true; Close();
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!exiting && e.CloseReason == CloseReason.UserClosing && Store.Settings().CloseToTray)
            {
                e.Cancel = true; Hide();
                if (!trayTipShown) { trayTipShown = true; tray.ShowBalloonTip(3000, AppInfo.Title, "Aplikasi tetap berjalan di tray untuk akses HP. Klik kanan ikon untuk keluar.", ToolTipIcon.Info); }
                return;
            }
            remote.Stop(); poll.Stop(); tray.Visible = false; tray.Dispose();
            base.OnFormClosing(e);
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            if (k == Keys.F1) { Windows2.Help(this); return true; }
            if (k == Keys.F5) { LoadJobs(current == null ? null : current.Id); runsSig = ""; RefreshRuns(true); return true; }
            return base.ProcessCmdKey(ref msg, k);
        }

        // ---------------- layout ----------------
        int SW { get { return Theme.S(264); } }
        int HW { get { return Theme.S(372); } }
        void DoLayout()
        {
            var cs = ClientSize; if (cs.Width <= 0) return;
            if (LayoutWeb()) return;
            foreach (var c in new Control[] { side, header, content, history, statusBar }) c.Visible = true;
            int hh = Theme.S(88), sb = Theme.S(36);
            side.SetBounds(0, 0, SW, cs.Height);
            int y = Theme.S(96);
            btnNewBackup.SetBounds(Theme.S(16), y, SW - Theme.S(32), Theme.S(42));
            btnNewRestore.SetBounds(Theme.S(16), y + Theme.S(50), SW - Theme.S(32), Theme.S(42));
            jobList.SetBounds(Theme.S(10), y + Theme.S(108), SW - Theme.S(20), cs.Height - y - Theme.S(108) - Theme.S(90));
            btnSettings.SetBounds(Theme.S(16), cs.Height - Theme.S(80), SW - Theme.S(32), Theme.S(42));
            bool none = current == null;
            empty.Visible = none;
            header.Visible = content.Visible = history.Visible = !none;
            if (none) { empty.SetBounds(SW, 0, cs.Width - SW, cs.Height - sb); statusBar.SetBounds(SW, cs.Height - sb, cs.Width - SW, sb); empty.BringToFront(); return; }
            header.SetBounds(SW, 0, cs.Width - SW, hh);
            int cw = cs.Width - SW - HW;
            content.SetBounds(SW, hh, cw, cs.Height - hh - sb);
            statusBar.SetBounds(SW, cs.Height - sb, cw, sb);
            history.SetBounds(cs.Width - HW, hh, HW, cs.Height - hh);
            int bx = header.Width - Theme.S(24);
            bool menuOn = false;   // only Full backups
            btnRunMenu.SetBounds(bx - Theme.S(38), Theme.S(24), Theme.S(38), Theme.S(40)); btnRunMenu.Visible = menuOn;
            btnRun.Text = btnBusy ? "Sedang berjalan…" : current != null && current.IsRestore ? "Jalankan restore" : "Jalankan backup";
            btnRun.Width = btnRun.Preferred();
            btnRun.SetBounds((menuOn ? btnRunMenu.Left - Theme.S(1) : bx) - btnRun.Width, Theme.S(24), btnRun.Width, Theme.S(40));
            btnMore.Width = btnMore.Preferred();
            btnMore.SetBounds(btnRun.Left - Theme.S(10) - btnMore.Width, Theme.S(24), btnMore.Width, Theme.S(40));
            // cards
            int pad = Theme.S(24), w = content.ClientSize.Width - pad * 2;
            sectionLbl.SetBounds(pad, Theme.S(18), w, Theme.S(24));
            int cy = Theme.S(48);
            foreach (var c in cards) { c.SetBounds(pad, cy + content.AutoScrollPosition.Y, w, Theme.S(76)); cy += Theme.S(86); }
            // history
            btnHistRefresh.SetBounds(HW - Theme.S(54), Theme.S(14), Theme.S(36), Theme.S(36));
            btnHistExport.SetBounds(HW - Theme.S(94), Theme.S(14), Theme.S(36), Theme.S(36));
            histList.SetBounds(1, Theme.S(62), HW - 1, history.Height - Theme.S(62) - Theme.S(72));
            btnHistOpen.SetBounds(Theme.S(18), history.Height - Theme.S(60), HW - Theme.S(36), Theme.S(42));
            btnHistOpen.Text = current != null && current.IsRestore ? "Pilih titik restore…" : "Restore dari file backup…";
            Invalidate(true);
        }

        // ---------------- painting ----------------
        void PaintSide(object s, PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var logo = Theme.Logo(Theme.S(44))) g.DrawImage(logo, Theme.S(18), Theme.S(24));
            Theme.Text(g, "SQLBackupRestore", Theme.F(19, true), Color.White, new Rectangle(Theme.S(72), Theme.S(22), SW - Theme.S(76), Theme.S(28)), Theme.Left);
            Theme.Text(g, "Backup & Restore SQL Server", Theme.F(12.5f), Theme.SideMuted, new Rectangle(Theme.S(72), Theme.S(48), SW - Theme.S(76), Theme.S(20)), Theme.Left);
            using (var p = new Pen(Theme.Side3)) g.DrawLine(p, Theme.S(16), side.Height - Theme.S(90), SW - Theme.S(16), side.Height - Theme.S(90));
            Theme.Text(g, "v" + AppInfo.Version + (string.IsNullOrEmpty(AppInfo.Org) ? "" : " · " + AppInfo.Org), Theme.F(11.5f), Theme.SideMuted, new Rectangle(Theme.S(20), side.Height - Theme.S(34), SW - Theme.S(30), Theme.S(24)), Theme.Left);
        }
        void PaintHeader(object s, PaintEventArgs e)
        {
            if (current == null) return;
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            int x = Theme.S(28), maxW = btnMore.Left - x - Theme.S(16);
            var chip = current.IsRestore ? "RESTORE JOB" : "BACKUP JOB";
            var cf = Theme.F(11, true); int cwid = TextRenderer.MeasureText(chip, cf).Width + Theme.S(14);
            var cr = new Rectangle(x, Theme.S(16), cwid, Theme.S(20));
            Theme.Fill(g, cr, Theme.S(10), current.IsRestore ? Theme.GoldSoft : Theme.Mint);
            Theme.Text(g, chip, cf, current.IsRestore ? Theme.Blend(Theme.Gold, Color.Black, 0.35f) : Theme.Side, cr, Theme.Center);
            Theme.Text(g, current.Name, Theme.Semi(22), Theme.Ink, new Rectangle(x, Theme.S(38), maxW, Theme.S(32)), Theme.Left);
            var last = runs.FirstOrDefault();
            string sub = current.Server + "   ·   " + (last == null ? "Belum pernah dijalankan" : "Terakhir: " + Util.StateName(last.State) + " · " + Nice(last.Start));
            if (!current.IsRestore && current.Scheduled) { var n = Scheduler.NextRun(current); if (n.Length > 0) sub += "   ·   Berikutnya " + n; }
            Theme.Text(g, sub, Theme.F(13), Theme.Muted, new Rectangle(cr.Right + Theme.S(10), Theme.S(16), maxW - cr.Width - Theme.S(10), Theme.S(20)), Theme.Left);
            using (var p = new Pen(Theme.Line)) g.DrawLine(p, 0, header.Height - 1, header.Width, header.Height - 1);
            var active = runs.FirstOrDefault(r => r.State == "run");
            if (active != null)
            {
                // thin green progress strip along the bottom of the header while the job runs
                int h = Theme.S(3), y = header.Height - h;
                using (var b = new SolidBrush(Theme.GoldSoft)) g.FillRectangle(b, 0, y, header.Width, h);
                LogProgress lp; int pct = runProg.TryGetValue(active.Id, out lp) ? lp.Percent : -1;
                using (var b = new SolidBrush(Theme.Gold))
                {
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    if (pct >= 0) g.FillRectangle(b, 0, y, header.Width * pct / 100f, h);
                    else { float seg = 0.3f, pos = slide - seg; float x1 = header.Width * Math.Max(0f, pos), x2 = header.Width * Math.Min(1f, pos + seg); if (x2 > x1) g.FillRectangle(b, x1, y, x2 - x1, h); }
                }
            }
        }
        bool btnBusy;
        void PaintHistoryHead(object s, PaintEventArgs e)
        {
            var g = e.Graphics;
            using (var p = new Pen(Theme.Line)) { g.DrawLine(p, 0, 0, 0, history.Height); g.DrawLine(p, 0, Theme.S(61), history.Width, Theme.S(61)); g.DrawLine(p, 0, history.Height - Theme.S(73), history.Width, history.Height - Theme.S(73)); }
            Theme.Glyph(g, Theme.IcHistory, 16, Theme.Side, new Rectangle(Theme.S(18), Theme.S(14), Theme.S(28), Theme.S(36)));
            Theme.Text(g, "Riwayat", Theme.Semi(17), Theme.Ink, new Rectangle(Theme.S(50), Theme.S(14), Theme.S(200), Theme.S(36)), Theme.Left);
            Theme.Text(g, runs.Count + " run", Theme.F(12.5f), Theme.Muted, new Rectangle(Theme.S(140), Theme.S(14), HW - Theme.S(245), Theme.S(36)), Theme.Right);
            if (runs.Count == 0)
                Theme.Text(g, "Belum ada riwayat. Jalankan job untuk melihat log di sini.", Theme.F(13), Theme.Muted, new Rectangle(Theme.S(24), Theme.S(90), HW - Theme.S(48), Theme.S(60)), TextFormatFlags.WordBreak | TextFormatFlags.HorizontalCenter);
        }
        void PaintStatus(object s, PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            bool run = runs.Any(r => r.State == "run");
            if (run) StatusIcon.Draw(g, new Rectangle(Theme.S(22), statusBar.Height / 2 - Theme.S(8), Theme.S(16), Theme.S(16)), "run", spin);
            else using (var b = new SolidBrush(Theme.Ok)) g.FillEllipse(b, Theme.S(26), statusBar.Height / 2 - Theme.S(4), Theme.S(8), Theme.S(8));
            var text = status;
            if (run && (status == "Siap." || status.StartsWith("Job dimulai")))
            {
                var ar = runs.First(r => r.State == "run"); LogProgress lp;
                text = "Sedang berjalan" + (runProg.TryGetValue(ar.Id, out lp) && !string.IsNullOrEmpty(lp.Step) ? " · " + lp.Step : "…");
            }
            Theme.Text(g, text, Theme.F(13), run ? Theme.Side : Theme.Muted, new Rectangle(Theme.S(42), 0, statusBar.Width - Theme.S(60), statusBar.Height), Theme.Left | TextFormatFlags.EndEllipsis);
        }
        void PaintEmpty(object s, PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            int cx = empty.Width / 2, cy = empty.Height / 2 - Theme.S(80);
            using (var logo = Theme.Logo(Theme.S(84))) g.DrawImage(logo, cx - Theme.S(42), cy - Theme.S(42));
            Theme.Text(g, "Selamat datang di SQLBackupRestore", Theme.Semi(24), Theme.Ink, new Rectangle(0, cy + Theme.S(56), empty.Width, Theme.S(36)), Theme.Center);
            Theme.Text(g, "Backup otomatis SQL Server ke folder, NAS dan FTP · restore berantai · pantau dari HP", Theme.F(14), Theme.Muted, new Rectangle(0, cy + Theme.S(94), empty.Width, Theme.S(26)), Theme.Center);
        }

        static string Nice(string iso)
        {
            DateTime t; if (!DateTime.TryParse(iso, out t)) return iso ?? "";
            if (t.Date == DateTime.Today) return "hari ini " + t.ToString("HH:mm");
            if (t.Date == DateTime.Today.AddDays(-1)) return "kemarin " + t.ToString("HH:mm");
            return t.ToString("dd MMM yyyy HH:mm");
        }

        void DrawJob(object s, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var g = e.Graphics; var r = e.Bounds; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(Theme.Side)) g.FillRectangle(b, r);
            var item = jobList.Items[e.Index];
            var head = item as string;
            if (head != null)
            {
                Theme.Text(g, head, Theme.F(11.5f, true), Theme.SideMuted, new Rectangle(r.X + Theme.S(10), r.Y + Theme.S(12), r.Width - Theme.S(20), Theme.S(22)), Theme.Left);
                return;
            }
            var j = (Job)item;
            bool sel = current != null && j.Id == current.Id;
            var card = new Rectangle(r.X + Theme.S(2), r.Y + Theme.S(3), r.Width - Theme.S(4), r.Height - Theme.S(6));
            if (sel) { Theme.Fill(g, card, Theme.S(10), Theme.Side3); using (var b = new SolidBrush(Theme.Gold)) g.FillRectangle(b, card.X, card.Y + Theme.S(12), Theme.S(3), card.Height - Theme.S(24)); }
            else if ((e.State & DrawItemState.HotLight) != 0) Theme.Fill(g, card, Theme.S(10), Theme.Side2);
            var ic = new Rectangle(card.X + Theme.S(12), card.Y + (card.Height - Theme.S(32)) / 2, Theme.S(32), Theme.S(32));
            Theme.Fill(g, ic, Theme.S(8), sel ? Theme.Side : Theme.Side2);
            Theme.Glyph(g, j.IsRestore ? Theme.IcRestore : Theme.IcDb, 14, j.IsRestore ? Theme.Gold : Theme.SideText, ic);
            Theme.Text(g, j.Name, Theme.Semi(14), Color.White, new Rectangle(ic.Right + Theme.S(10), card.Y + Theme.S(7), card.Width - Theme.S(60), Theme.S(22)), Theme.Left);
            string detail = j.IsRestore ? ("→ " + (string.IsNullOrEmpty(j.TargetDb) ? "belum diatur" : j.TargetDb)) : (j.Scheduled ? (j.FullFreq == "hourly" ? "Tiap " + j.FullHours + " jam" : (j.FullFreq == "weekly" ? "Mingguan " : "Harian ") + j.FullTime) : "Tanpa jadwal");
            Theme.Text(g, detail, Theme.F(12), Theme.SideMuted, new Rectangle(ic.Right + Theme.S(10), card.Y + Theme.S(28), card.Width - Theme.S(60), Theme.S(18)), Theme.Left);
        }
        void DrawRun(object s, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= runs.Count) return;
            // owner-drawn ListBox items paint straight to the screen; draw into a buffer first so the
            // 60 fps spinner does not flicker
            // (Theme.Text/Glyph pass PreserveGraphicsTranslateTransform, so text lands in the translated buffer)
            using (var buf = BufferedGraphicsManager.Current.Allocate(e.Graphics, e.Bounds))
            {
                DrawRunTo(buf.Graphics, e);
                buf.Render(e.Graphics);
            }
        }
        void DrawRunTo(Graphics g, DrawItemEventArgs e)
        {
            var r = e.Bounds; g.SmoothingMode = SmoothingMode.AntiAlias;
            bool sel = (e.State & DrawItemState.Selected) != 0;
            using (var b = new SolidBrush(sel ? Theme.Hover : Color.White)) g.FillRectangle(b, r);
            var run = runs[e.Index];
            var col = Theme.StateColor(run.State);
            var ic = new Rectangle(r.X + Theme.S(18), r.Y + Theme.S(15), Theme.S(32), Theme.S(32));
            StatusIcon.Draw(g, Rectangle.Inflate(ic, -Theme.S(2), -Theme.S(2)), run.State == "run" ? "run" : run.State, spin);
            int tx = ic.Right + Theme.S(12), tw = r.Width - tx - Theme.S(16);
            Theme.Text(g, Nice(run.Start), Theme.Semi(14), Theme.Ink, new Rectangle(tx, r.Y + Theme.S(10), tw - Theme.S(80), Theme.S(22)), Theme.Left);
            Theme.Text(g, run.State == "run" ? "berjalan…" : Util.Size(run.Bytes), Theme.F(12.5f), Theme.Muted, new Rectangle(r.Right - Theme.S(110), r.Y + Theme.S(10), Theme.S(94), Theme.S(22)), Theme.Right);
            string line2 = Util.ModeName(run.Type) + " · " + Util.StateName(run.State) + (run.Trigger != "manual" ? " · " + Util.TriggerName(run.Trigger) : "");
            LogProgress rp;
            DateTime fd;
            if (!string.IsNullOrEmpty(run.FileLabel) || DateTime.TryParse(run.FileDate, out fd))
                line2 += " · " + (DateTime.TryParse(run.FileDate, out fd) ? "file tgl " + fd.ToString("dd/MM") + " " : "") + BackupFile.LabelText(run.FileLabel);
            if (run.State == "run" && runProg.TryGetValue(run.Id, out rp)) line2 = (rp.Percent >= 0 ? rp.Percent + "% · " : "") + (string.IsNullOrEmpty(rp.Step) ? "Menyiapkan…" : rp.Step);
            Theme.Text(g, line2, Theme.F(12.5f), col == Theme.Ok ? Theme.Muted : col, new Rectangle(tx, r.Y + Theme.S(33), tw, Theme.S(20)), Theme.Left);
            using (var p = new Pen(Theme.Line)) g.DrawLine(p, r.X + Theme.S(18), r.Bottom - 1, r.Right - Theme.S(18), r.Bottom - 1);
        }

        // ---------------- data ----------------
        void LoadJobs(string selectId)
        {
            jobs = Store.Jobs();
            jobList.BeginUpdate(); jobList.Items.Clear();
            var bj = jobs.Where(j => !j.IsRestore).ToList(); var rj = jobs.Where(j => j.IsRestore).ToList();
            jobList.Items.Add("BACKUP JOB  ·  " + bj.Count); foreach (var j in bj) jobList.Items.Add(j);
            jobList.Items.Add("RESTORE JOB  ·  " + rj.Count); foreach (var j in rj) jobList.Items.Add(j);
            jobList.EndUpdate();
            var pick = jobs.FirstOrDefault(j => j.Id == selectId) ?? (current != null ? jobs.FirstOrDefault(j => j.Id == current.Id) : null) ?? jobs.FirstOrDefault();
            Select(pick);
        }
        void JobClick(object s, MouseEventArgs e)
        {
            int i = jobList.IndexFromPoint(e.Location); if (i < 0) return;
            var j = jobList.Items[i] as Job; if (j == null) return;
            Select(j);
        }
        void Select(Job j)
        {
            current = j == null ? null : j.Clone();
            runsSig = ""; RefreshRuns(true);
            BuildCards(); DoLayout(); jobList.Invalidate();
            PushState();
        }
        void Persist(string msg)
        {
            Store.SaveJob(current);
            var id = current.Id; jobs = Store.Jobs();
            var idx = -1;
            for (int i = 0; i < jobList.Items.Count; i++) { var x = jobList.Items[i] as Job; if (x != null && x.Id == id) idx = i; }
            if (idx >= 0) jobList.Items[idx] = current.Clone();
            BuildCards(); header.Invalidate(); jobList.Invalidate();
            SetStatus(msg ?? "Tersimpan otomatis.");
            PushState();
        }
        public void SetStatus(string s) { status = s; statusBar.Invalidate(); PushState(); }

        void RefreshRuns(bool force)
        {
            if (current == null) { runs.Clear(); histList.Items.Clear(); PushState(); return; }
            string sig;
            try { var di = new DirectoryInfo(Store.P("runs")); sig = di.LastWriteTimeUtc.Ticks + ":" + current.Id; } catch { sig = Guid.NewGuid().ToString(); }
            bool active = runs.Any(r => r.State == "run");
            if (!force && sig == runsSig && !active) return;
            runsSig = sig;
            var sel = histList.SelectedIndex;
            var wasRunning = runs.Where(r => r.State == "run").Select(r => r.Id).ToList();
            runs = Store.Runs(current.Id, 200);
            histList.BeginUpdate(); histList.Items.Clear(); foreach (var r in runs) histList.Items.Add(r.Id); histList.EndUpdate();
            if (sel >= 0 && sel < histList.Items.Count) histList.SelectedIndex = -1;
            foreach (var id in wasRunning)
            {
                var done = runs.FirstOrDefault(r => r.Id == id && r.State != "run");
                if (done != null)
                {
                    SetStatus(current.Name + " · " + Util.ModeName(done.Type) + " " + Util.StateName(done.State).ToLowerInvariant() + " · " + Nice(done.End));
                    if (!Visible) tray.ShowBalloonTip(4000, AppInfo.Title, current.Name + ": " + Util.StateName(done.State), done.State == "ok" ? ToolTipIcon.Info : ToolTipIcon.Warning);
                }
            }
            runProg = runs.Where(r => r.State == "run").ToDictionary(r => r.Id, r => LogProgress.Parse(Store.ReadLog(r.Id)));
            bool busy = Busy;
            if (busy && !anim.Running) anim.Start();
            if (busy != btnBusy) { btnBusy = busy; btnRun.Enabled = !busy; DoLayout(); }
            header.Invalidate(); history.Invalidate(); histList.Invalidate(); statusBar.Invalidate();
            PushState();
        }
        void OpenRun()
        {
            int i = histList.SelectedIndex; if (i < 0 || i >= runs.Count) return;
            var id = runs[i].Id; histList.SelectedIndex = -1;
            Windows2.Log(this, id);
        }

        // ---------------- cards ----------------
        void BuildCards()
        {
            foreach (var c in cards) { content.Controls.Remove(c); c.Dispose(); }
            cards.Clear(); steps.Clear();
            if (current == null) return;
            var j = current;
            var defs = new List<Tuple<string, string, string, string, Color, Func<bool>>>();
            Func<string, Color, Tuple<string, Color>> B = (t, c) => Tuple.Create(t, c);
            if (!j.IsRestore)
            {
                sectionLbl.Text = "LANGKAH BACKUP JOB";
                Add(Theme.IcServer, "Koneksi SQL Server", j.Server + "  ·  " + (j.Auth == "sql" ? "SQL Auth (" + j.User + ")" : "Windows Authentication") + "  ·  " + Sql.ProviderNames[Math.Max(0, Array.IndexOf(Sql.ProviderIds, j.Provider))].Split('(')[0].Trim(), null, Theme.Ok, () => Dialogs.Connection(this, current));
                Add(Theme.IcDb, "Pilih database", j.AllDatabases ? "Semua database pengguna" : j.Databases.Count == 0 ? "Belum ada database dipilih" : string.Join(", ", j.Databases.Take(4)) + (j.Databases.Count > 4 ? "  +" + (j.Databases.Count - 4) + " lainnya" : ""), j.AllDatabases || j.Databases.Count > 0 ? (j.AllDatabases ? "Semua" : j.Databases.Count + " DB") : "Wajib", j.AllDatabases || j.Databases.Count > 0 ? Theme.Ok : Theme.Bad, () => Dialogs.Databases(this, current));
                Add(Theme.IcKind, "Jenis backup & verifikasi", Util.ModeName(j.FullType) + (j.NativeCompression ? "  ·  kompresi native" : "") + (j.Verify ? "  ·  VERIFYONLY + CHECKSUM" : "  ·  tanpa verifikasi"), null, Theme.Ok, () => Dialogs.Kind(this, current));
                Add(Theme.IcFolder, "Folder backup di server", j.ServerFolder + (string.IsNullOrEmpty(j.LocalView) ? "" : "   (dari PC: " + j.LocalView + ")") + (j.ServerKeepDays > 0 ? "  ·  simpan " + j.ServerKeepDays + " hari" : ""), null, Theme.Ok, () => Dialogs.ServerFolder(this, current));
                Add(Theme.IcLock, "Kompresi & enkripsi", !j.Zip && !j.EncryptFile ? "File .bak asli tanpa proses tambahan" : (j.Zip ? "ZIP" : "") + (j.Zip && j.EncryptFile ? " + " : "") + (j.EncryptFile ? "AES-256 berkata sandi" : ""), j.Zip || j.EncryptFile ? "Aktif" : "Nonaktif", j.Zip || j.EncryptFile ? Theme.Ok : Theme.Muted, () => Dialogs.Archive(this, current));
                var act = j.Destinations.Where(d => d.Enabled).ToList();
                Add(Theme.IcCloud, "Tujuan penyimpanan", act.Count == 0 ? "Hanya di folder server · tambahkan NAS, drive eksternal atau FTP" : string.Join("   ·   ", act.Select(d => d.Label())), act.Count + " tujuan", act.Count > 0 ? Theme.Ok : Theme.Warn, () => Dialogs.Destinations(this, current));
                Add(Theme.IcClock, "Jadwal otomatis", ScheduleText(j), j.Scheduled ? "Aktif" : "Nonaktif", j.Scheduled ? Theme.Ok : Theme.Muted, EditSchedule);
                Add(Theme.IcMail, "Notifikasi", NotifyText(j), j.TgEnabled || j.MailEnabled ? "Aktif" : "Nonaktif", j.TgEnabled || j.MailEnabled ? Theme.Ok : Theme.Muted, () => Dialogs.Notifications(this, current));
                Add(Theme.IcCode, "Lanjutan", string.IsNullOrEmpty(j.PreSql) && string.IsNullOrEmpty(j.PostSql) ? "Skrip T-SQL sebelum/sesudah backup (opsional)" : (string.IsNullOrEmpty(j.PreSql) ? "" : "Skrip sebelum ✓  ") + (string.IsNullOrEmpty(j.PostSql) ? "" : "Skrip sesudah ✓"), null, Theme.Ok, () => Dialogs.Advanced(this, current));
            }
            else
            {
                sectionLbl.Text = "LANGKAH RESTORE JOB";
                Add(Theme.IcServer, "Koneksi SQL Server tujuan", j.Server + "  ·  " + (j.Auth == "sql" ? "SQL Auth (" + j.User + ")" : "Windows Authentication"), null, Theme.Ok, () => Dialogs.Connection(this, current));
                bool src = !string.IsNullOrEmpty(j.Source.Path) || !string.IsNullOrEmpty(j.Source.Host);
                Add(Theme.IcFolder, "Sumber backup", src ? j.Source.Label() + (string.IsNullOrEmpty(j.FilePass) ? "" : "  ·  sandi dekripsi tersimpan") : "Folder, NAS atau FTP tempat file backup disimpan", src ? null : "Wajib", src ? Theme.Ok : Theme.Bad, () => Dialogs.Source(this, current));
                var pf = BackupFile.Parse(j.PointFile ?? "");
                Add(Theme.IcTarget, "Titik restore", pf == null ? "Pilih database & file backup" : pf.Db + "  ·  " + Util.ModeName(pf.Kind) + "  ·  " + pf.Time.ToString("dd MMM yyyy HH:mm:ss"), pf == null ? "Wajib" : null, pf == null ? Theme.Bad : Theme.Ok, () => Dialogs.Point(this, current));
                Add(Theme.IcDb, "Database tujuan", string.IsNullOrEmpty(j.TargetDb) ? "Nama database hasil restore" : j.TargetDb + (j.Overwrite ? "  ·  TIMPA bila ada" : "  ·  database baru") + "  ·  " + (string.IsNullOrEmpty(j.DataDir) ? "folder default server" : j.DataDir), j.Overwrite ? "Timpa" : null, j.Overwrite ? Theme.Bad : Theme.Ok, () => Dialogs.Target(this, current));
                Add(Theme.IcOptions, "Opsi restore", (j.UseChain ? "Rantai lengkap" : "File tunggal") + (j.SafetyBackup ? " · backup pengaman" : "") + (j.CloseConnections ? " · putus koneksi" : "") + (j.CheckDb ? " · DBCC CHECKDB" : "") + (string.IsNullOrEmpty(j.WorkServer) ? "" : " · kerja di " + j.WorkServer), null, Theme.Ok, () => Dialogs.RestoreOptions(this, current));
                Add(Theme.IcMail, "Notifikasi", NotifyText(j), j.TgEnabled || j.MailEnabled ? "Aktif" : "Nonaktif", j.TgEnabled || j.MailEnabled ? Theme.Ok : Theme.Muted, () => Dialogs.Notifications(this, current));
            }
            DoLayout();
        }
        void Add(string glyph, string title, string summary, string badge, Color badgeColor, Func<bool> edit)
        {
            string ico; IconOf.TryGetValue(glyph, out ico);
            steps.Add(new StepDef { Icon = ico ?? "sliders", Title = title, Summary = summary, Badge = badge, Tone = Tone(badgeColor), Edit = edit });
            var c = new StepCard { Number = cards.Count + 1, Glyph = glyph, Title = title, Summary = summary, Badge = badge, BadgeColor = badgeColor };
            c.Click += (s, e) =>
            {
                if (current == null) return;
                if (edit()) Persist(title + " diperbarui dan tersimpan.");
            };
            cards.Add(c); content.Controls.Add(c);
        }
        static string ScheduleText(Job j)
        {
            if (!j.Scheduled) return "Belum dijadwalkan · jalankan manual atau aktifkan Task Scheduler";
            string[] codes = { "MON", "TUE", "WED", "THU", "FRI", "SAT", "SUN" }, names = { "Sen", "Sel", "Rab", "Kam", "Jum", "Sab", "Min" };
            var full = j.FullFreq == "hourly" ? "Full tiap " + j.FullHours + " jam" : j.FullFreq == "weekly" ? "Full " + string.Join(",", codes.Select((c, i) => j.FullDays.Contains(c) ? names[i] : null).Where(x => x != null)) + " " + j.FullTime : "Full harian " + j.FullTime;
            return full + (j.RunLoggedOff ? "  ·  tanpa login" : "");
        }
        static string NotifyText(Job j)
        {
            if (!j.TgEnabled && !j.MailEnabled) return "Kirim hasil ke Telegram atau email";
            return (j.TgEnabled ? "Telegram" + (j.TgOnlyFail ? " (gagal saja)" : "") : "") + (j.TgEnabled && j.MailEnabled ? "  ·  " : "") + (j.MailEnabled ? "Email ke " + j.MailTo + (j.MailOnlyFail ? " (gagal saja)" : "") : "");
        }
        bool EditSchedule()
        {
            string pw;
            if (!Dialogs.Schedule(this, current, out pw)) return false;
            Store.SaveJob(current);
            try
            {
                Scheduler.Apply(current, pw);
                SetStatus(current.Scheduled ? "Jadwal terdaftar di Windows Task Scheduler." : "Jadwal dinonaktifkan.");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Jadwal gagal didaftarkan ke Task Scheduler:\n\n" + ex.Message + (current.RunLoggedOff ? "\n\nPeriksa pengguna/kata sandi Windows. Mode tanpa login mungkin butuh hak 'Log on as a batch job'." : ""), AppInfo.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            return true;
        }

        // ---------------- actions ----------------
        void NewJob(string kind)
        {
            var name = Dialogs.Ask(this, kind == "restore" ? "Restore job baru" : "Backup job baru", "Nama job", kind == "restore" ? "Restore uji" : "Backup harian", false,
                kind == "restore" ? "Restore job memulihkan database dari file backup di folder/NAS/FTP." : "Satu job dapat membackup banyak database ke beberapa tujuan sekaligus.");
            if (name == null) return;
            var j = new Job { Name = name, Kind = kind };
            if (current != null) { j.Server = current.Server; j.Auth = current.Auth; j.User = current.User; j.Pass = current.Pass; j.Provider = current.Provider; j.Encrypt = current.Encrypt; j.TrustCert = current.TrustCert; }
            if (kind == "restore") { j.Source = new Destination { Type = "folder", Path = "" }; }
            Store.SaveJob(j);
            LoadJobs(j.Id);
            SetStatus("Job dibuat. Lengkapi setiap langkah; perubahan tersimpan otomatis.");
        }
        void ManageMenu()
        {
            if (current == null) return;
            var m = new ContextMenuStrip { Font = Theme.F(14) };
            m.Items.Add("Ubah nama…", null, (s, e) => { var n = Dialogs.Ask(this, "Ubah nama job", "Nama job", current.Name); if (n != null) { current.Name = n; Persist("Nama job diubah."); LoadJobs(current.Id); } });
            m.Items.Add("Duplikat job", null, (s, e) =>
            {
                var c = current.Clone(); c.Id = ""; c.Name = current.Name + " (salinan)"; c.Scheduled = false; c.Created = DateTime.Now.ToString("s");
                Store.SaveJob(c); LoadJobs(c.Id); SetStatus("Job diduplikat (jadwal dinonaktifkan).");
            });
            m.Items.Add("Buka folder data aplikasi", null, (s, e) => { try { Process.Start("explorer.exe", Store.Root); } catch { } });
            if (!current.IsRestore && !string.IsNullOrEmpty(current.LocalView + current.ServerFolder))
                m.Items.Add("Buka folder backup", null, (s, e) => { try { Process.Start("explorer.exe", string.IsNullOrEmpty(current.LocalView) ? current.ServerFolder : current.LocalView); } catch { } });
            m.Items.Add(new ToolStripSeparator());
            var del = m.Items.Add("Hapus job…", null, (s, e) =>
            {
                if (MessageBox.Show(this, "Hapus job '" + current.Name + "' beserta jadwal Windows-nya?\nFile backup dan riwayat tidak dihapus.", AppInfo.Title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                try { Scheduler.Remove(current); } catch { }
                Store.DeleteJob(current.Id); current = null; LoadJobs(null); SetStatus("Job dihapus.");
            });
            del.ForeColor = Theme.Bad;
            if (webOn) m.Show(Cursor.Position); else m.Show(btnMore, new Point(0, btnMore.Height + 2));
        }
        void RunMenu()
        {
            if (current == null || current.IsRestore) return;
            var m = new ContextMenuStrip { Font = Theme.F(14) };
            m.Items.Add("Backup " + Util.ModeName(current.FullType == "copy" ? "copy" : "full"), null, (s, e) => Run("full"));
            m.Items.Add("Backup Diferensial", null, (s, e) => Run("diff"));
            m.Items.Add("Backup Log transaksi", null, (s, e) => Run("log"));
            m.Show(btnRunMenu, new Point(btnRunMenu.Width - m.Width, btnRunMenu.Height + 2));
        }
        void Run(string type)
        {
            DateTime? asOf = null; string fileLabel = null;
            if (current == null) return;
            var err = Engine.Validate(current);
            if (err == null && current.IsRestore && string.IsNullOrEmpty(current.PointFile)) err = "Pilih titik restore terlebih dahulu.";
            if (err != null) { MessageBox.Show(this, err, AppInfo.Title, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (runs.Any(r => r.State == "run")) { MessageBox.Show(this, "Job ini sedang berjalan.", AppInfo.Title); return; }
            if (current.IsRestore) { if (!Dialogs.ConfirmRestore(this, current)) return; }
            else
            {
                type = type ?? "full";
                type = "full";
                if (!Dialogs.ConfirmBackup(this, current, "Full", "FULL", out asOf, out fileLabel)) return;
            }
            Process p;
            try { p = Engine.Launch(current, type, "manual", null, asOf, fileLabel); }
            catch (Exception ex) { MessageBox.Show(this, "Tidak bisa memulai job: " + ex.Message, AppInfo.Title); return; }
            SetStatus("Job dimulai · " + current.Name);
            // wait briefly for the run record, then open its log
            string runId = null;
            for (int i = 0; i < 40 && runId == null; i++)
            {
                System.Threading.Thread.Sleep(100);
                var r = Store.Runs(current.Id, 3).FirstOrDefault(x => x.Pid == p.Id);
                if (r != null) runId = r.Id;
                if (p.HasExited && runId == null && i > 10) break;
            }
            runsSig = ""; RefreshRuns(true);
            if (runId != null && !webOn) Windows2.Log(this, runId);
        }
        void RestoreFromCurrent()
        {
            if (current == null) return;
            if (current.IsRestore) { if (Dialogs.Point(this, current)) Persist("Titik restore dipilih."); return; }
            var last = runs.FirstOrDefault(r => r.Kind == "backup" && r.Items.Count > 0 && (r.State == "ok" || r.State == "warn" || r.State == "partial"));
            CreateRestoreFrom(current, last != null ? last.Items.First() : null);
        }
        public void CreateRestoreFrom(Job src, RunItem item)
        {
            var j = new Job { Kind = "restore", Name = "Restore " + (item != null ? item.Db : src.Name) };
            j.Server = src.Server; j.Provider = src.Provider; j.Auth = src.Auth; j.User = src.User; j.Pass = src.Pass; j.Encrypt = src.Encrypt; j.TrustCert = src.TrustCert;
            var dest = src.Destinations.FirstOrDefault(d => d.Enabled);
            string ext = "";
            if (dest != null) { j.Source = dest.Clone(); j.Source.KeepDays = 0; ext = (src.Zip ? ".zip" : "") + (src.EncryptFile ? ".hkenc" : ""); }
            else { j.Source = new Destination { Type = "folder", Path = string.IsNullOrEmpty(src.LocalView) ? src.ServerFolder : src.LocalView }; ext = (src.Zip ? ".zip" : "") + (src.EncryptFile ? ".hkenc" : ""); }
            j.FilePass = src.FilePass;
            j.WorkServer = (dest != null || src.Zip || src.EncryptFile) ? src.ServerFolder : "";
            j.WorkLocal = (dest != null || src.Zip || src.EncryptFile) ? src.LocalView : "";
            if (item != null) { j.SourceDb = item.Db; j.PointFile = item.File + ext; j.TargetDb = item.Db + "_Restore"; }
            Store.SaveJob(j);
            LoadJobs(j.Id);
            SetStatus("Restore job dibuat dari '" + src.Name + "'. Periksa titik restore dan database tujuan, lalu klik Jalankan restore.");
        }
    }
}
