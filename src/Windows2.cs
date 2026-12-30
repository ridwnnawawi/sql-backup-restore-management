// SQLBackupRestore - log viewer, phone/remote settings, guide
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SQLBackupRestore
{
    public static class Windows2
    {
        // ---------- log viewer ----------
        public static void Log(MainForm owner, string runId)
        {
            var rec = Store.LoadRun(runId); if (rec == null) return;
            var d = new FormDialog(LogTitle(rec), rec.JobName + "   ·   " + rec.Start.Replace("T", " ") + "   ·   " + Util.TriggerName(rec.Trigger), 860);
            var card = d.AddFull(new ProgressCard(), Theme.S(96));
            var sum = d.AddNote(Summary(rec), Theme.Ink, true);
            var box = d.AddFull(new RichTextBox { ReadOnly = true, ScrollBars = RichTextBoxScrollBars.Both, WordWrap = false, Font = Theme.Mono(13), BackColor = Theme.Field, BorderStyle = BorderStyle.FixedSingle, DetectUrls = false }, Theme.S(300));
            string lastLog = null;
            Action refresh = () =>
            {
                var r = Store.LoadRun(runId) ?? rec;
                if (r.State == "run" && !Process.GetProcesses().Any(p => p.Id == r.Pid)) r.State = "lost";
                rec = r; sum.Text = Summary(r);
                var txt = Store.ReadLog(runId);
                var lp = LogProgress.Parse(txt);
                UpdateCard(card, r, lp);
                d.SetTitle(LogTitle(r), null);
                if (txt != lastLog)
                {
                    lastLog = txt;
                    box.Rtf = LogRtf(txt, box.Font);
                    box.SelectionStart = box.TextLength; box.ScrollToCaret();
                }
            };
            refresh();
            var t = new Timer { Interval = 700 };
            t.Tick += (s, e) => { if (rec.State == "run") refresh(); };
            t.Start(); d.FormClosed += (s, e) => t.Dispose();
            if (rec.Kind == "backup")
                d.AddFootButton("Restore dari backup ini", Theme.IcRestore, () =>
                {
                    var job = Store.LoadJob(rec.JobId);
                    if (job == null) { d.Error("Job asal sudah dihapus."); return; }
                    var item = rec.Items.FirstOrDefault();
                    if (item == null) { d.Error("Run ini tidak menghasilkan file backup."); return; }
                    d.Close(); owner.CreateRestoreFrom(job, item);
                });
            d.AddFootButton("Simpan log", Theme.IcSave, () =>
            {
                using (var sf = new SaveFileDialog { FileName = AppInfo.Name + "-" + rec.Id + ".txt", Filter = "Teks (*.txt)|*.txt" })
                    if (sf.ShowDialog(d) == DialogResult.OK) File.WriteAllText(sf.FileName, Summary(rec) + "\r\n\r\n" + box.Text.Replace("\n", "\r\n"), Encoding.UTF8);
            });
            d.Finish(null);
            d.ShowDialog(owner);
        }

        static string LogTitle(RunRecord r)
        {
            var what = r.Kind == "restore" ? "Restore" : "Backup " + Util.ModeName(r.Type);
            switch (r.State)
            {
                case "run": return what + " · sedang berjalan";
                case "ok": return what + " · berhasil";
                case "warn": return what + " · selesai dengan peringatan";
                case "partial": return what + " · sebagian gagal";
                case "lost": return what + " · terputus";
                default: return what + " · gagal";
            }
        }

        static string Duration(RunRecord r)
        {
            DateTime s, e; if (!DateTime.TryParse(r.Start, out s)) return "";
            if (r.State == "run" || !DateTime.TryParse(r.End, out e)) e = DateTime.Now;
            var ts = e - s; if (ts.TotalSeconds < 0) ts = TimeSpan.Zero;
            return ts.TotalHours >= 1 ? ((int)ts.TotalHours) + ":" + ts.ToString(@"mm\:ss") : ts.ToString(@"mm\:ss");
        }

        public static void UpdateCard(ProgressCard card, RunRecord r, LogProgress lp)
        {
            bool restore = r.Kind == "restore";
            string what = restore ? "Restore" : "Backup";
            card.State = r.State == "run" ? "run" : r.State == "ok" ? "ok" : r.State == "warn" ? "warn" : r.State;
            card.Percent = lp.Percent;
            switch (r.State)
            {
                case "run":
                    card.Title = what + " sedang berjalan…";
                    card.Detail = string.IsNullOrEmpty(lp.Step) ? "Menyiapkan…" : lp.Step;
                    card.Corner = (lp.Percent >= 0 ? lp.Percent + "%   " : "") + Duration(r);
                    break;
                case "ok":
                    card.Title = what + " berhasil";
                    card.Detail = "Selesai dalam " + Duration(r) + (r.Bytes > 0 ? " · " + Util.Size(r.Bytes) : "") + (restore || r.Items.Count == 0 ? "" : " · " + r.Items.Count + " file");
                    card.Corner = "100%"; break;
                case "warn":
                    card.Title = "Selesai dengan peringatan";
                    card.Detail = lp.Warnings + " peringatan · lihat baris kuning di log"; card.Corner = Duration(r); break;
                case "lost":
                    card.Title = "Proses terputus";
                    card.Detail = "Proses berhenti tanpa laporan akhir (PC mati/aplikasi ditutup paksa)."; card.Corner = Duration(r); break;
                default:
                    card.Title = r.State == "partial" ? "Sebagian gagal" : what + " gagal";
                    card.Detail = string.IsNullOrEmpty(r.Error) ? "Lihat baris merah di log." : r.Error; card.Corner = Duration(r); break;
            }
            card.Invalidate();
        }

        // Colored log: OK green, WARN amber, GAGAL red, SQL engine messages muted.
        public static string LogRtf(string log, Font f)
        {
            Func<Color, string> c = x => "\\red" + x.R + "\\green" + x.G + "\\blue" + x.B + ";";
            var sb = new StringBuilder();
            sb.Append("{\\rtf1\\ansi\\deff0{\\fonttbl{\\f0\\fmodern " + f.Name + ";}}{\\colortbl ;" + c(Theme.Ink) + c(Theme.Ok) + c(Theme.Warn) + c(Theme.Bad) + c(Theme.Muted) + "}");
            sb.Append("\\f0\\fs" + (int)Math.Round(f.SizeInPoints * 2) + " ");
            foreach (var raw in (log ?? "").Replace("\r", "").TrimStart('\uFEFF').Split('\n'))
            {
                if (raw.Length == 0) continue;
                int cf = 1; bool bold = false;
                var rest = raw.Length > 10 ? raw.Substring(10).TrimStart() : "";
                if (rest.StartsWith("OK")) cf = 2;
                else if (rest.StartsWith("WARN")) cf = 3;
                else if (rest.StartsWith("GAGAL")) { cf = 4; bold = true; }
                else if (rest.StartsWith("INFO") && rest.Substring(4).TrimStart().StartsWith("SQL:")) cf = 5;
                sb.Append("\\cf" + cf + (bold ? "\\b " : " "));
                foreach (var ch in raw)
                {
                    if (ch == '\\' || ch == '{' || ch == '}') sb.Append('\\').Append(ch);
                    else if (ch == '\t') sb.Append("\\tab ");
                    else if (ch > 126) sb.Append("\\u" + (short)ch + "?");
                    else sb.Append(ch);
                }
                sb.Append(bold ? "\\b0\\par\n" : "\\par\n");
            }
            sb.Append("}");
            return sb.ToString();
        }
        // ---------- download logs per day / week / month / year ----------
        public static void ExportLogs(IWin32Window owner, Job current)
        {
            var d = new FormDialog("Unduh log", "Gabungkan log semua proses dalam satu periode ke satu file.", 600);
            var per = d.AddCombo("Periode", new[] { "Harian", "Mingguan", "Bulanan", "Tahunan" }, 0);
            var dt = d.AddDate("Tanggal", DateTime.Today, "dddd, dd MMMM yyyy");
            var scope = d.AddCombo("Job", current != null ? new[] { "Job ini · " + current.Name, "Semua job" } : new[] { "Semua job" }, 0);
            var fmt = d.AddCombo("Format", new[] { "Teks lengkap (.txt) · ringkasan + isi log", "Ringkasan untuk Excel (.csv)" }, 0);
            var info = d.AddNote("Periode:" + Environment.NewLine + "proses", Theme.Ink, true);
            Func<DateTime[]> range = () =>
            {
                var t = dt.Value.Date;
                switch (per.SelectedIndex)
                {
                    case 1: { int back = ((int)t.DayOfWeek + 6) % 7; var a = t.AddDays(-back); return new[] { a, a.AddDays(7) }; }   // Senin - Minggu
                    case 2: { var a = new DateTime(t.Year, t.Month, 1); return new[] { a, a.AddMonths(1) }; }
                    case 3: { var a = new DateTime(t.Year, 1, 1); return new[] { a, a.AddYears(1) }; }
                    default: return new[] { t, t.AddDays(1) };
                }
            };
            Func<string> jobId = () => current != null && scope.SelectedIndex == 0 ? current.Id : null;
            Func<string> label = () =>
            {
                var r = range();
                switch (per.SelectedIndex)
                {
                    case 1: return r[0].ToString("dd MMM", Util.Id) + " – " + r[1].AddDays(-1).ToString("dd MMM yyyy", Util.Id);
                    case 2: return r[0].ToString("MMMM yyyy", Util.Id);
                    case 3: return r[0].ToString("yyyy");
                    default: return r[0].ToString("dddd, dd MMMM yyyy", Util.Id);
                }
            };
            List<RunRecord> runs = new List<RunRecord>();
            Action upd = () =>
            {
                dt.CustomFormat = per.SelectedIndex == 2 ? "MMMM yyyy" : per.SelectedIndex == 3 ? "yyyy" : "dddd, dd MMMM yyyy";
                var r = range(); runs = Store.RunsBetween(jobId(), r[0], r[1]);
                info.Text = "Periode: " + label() + "\n" + runs.Count + " proses · berhasil " + runs.Count(x => x.State == "ok") + " · peringatan " + runs.Count(x => x.State == "warn")
                          + " · gagal " + runs.Count(x => x.State == "fail" || x.State == "partial" || x.State == "lost");
                info.ForeColor = runs.Count == 0 ? Theme.Muted : Theme.Ink;
            };
            per.SelectedIndexChanged += (s, e) => upd(); dt.ValueChanged += (s, e) => upd(); scope.SelectedIndexChanged += (s, e) => upd();
            upd();
            d.OnOk = () =>
            {
                if (runs.Count == 0) { d.Error("Tidak ada proses pada periode ini."); return false; }
                bool csv = fmt.SelectedIndex == 1;
                var r = range();
                string tag = per.SelectedIndex == 0 ? r[0].ToString("yyyy-MM-dd") : per.SelectedIndex == 1 ? r[0].ToString("yyyy-MM-dd") + "_minggu" : per.SelectedIndex == 2 ? r[0].ToString("yyyy-MM") : r[0].ToString("yyyy");
                string who = jobId() != null ? Util.SafeName(current.Name) : "semua-job";
                using (var sf = new SaveFileDialog { FileName = AppInfo.Name + "-log-" + who + "-" + tag + (csv ? ".csv" : ".txt"), Filter = csv ? "CSV (*.csv)|*.csv" : "Teks (*.txt)|*.txt" })
                {
                    if (sf.ShowDialog(d) != DialogResult.OK) return false;
                    try { File.WriteAllText(sf.FileName, csv ? LogsCsv(runs) : LogsText(runs, label()), Encoding.UTF8); }
                    catch (Exception ex) { d.Error("Gagal menyimpan: " + ex.Message); return false; }
                    try { Process.Start("explorer.exe", "/select,\"" + sf.FileName + "\""); } catch { }
                }
                return true;
            };
            d.Finish("Unduh");
            d.ShowDialog(owner);
        }

        static string Kind(RunRecord r) { return r.Kind == "restore" ? "Restore" : "Backup " + Util.ModeName(r.Type); }
        static string Dur(RunRecord r)
        {
            DateTime s, e; if (!DateTime.TryParse(r.Start, out s) || !DateTime.TryParse(r.End, out e)) return "";
            var t = e - s; return t.TotalHours >= 1 ? ((int)t.TotalHours) + ":" + t.ToString(@"mm\:ss") : t.ToString(@"mm\:ss");
        }
        public static string LogsText(List<RunRecord> runs, string period)
        {
            var sb = new StringBuilder();
            sb.AppendLine(AppInfo.Title + " " + AppInfo.Version + " · Log proses · " + period);
            sb.AppendLine("Komputer: " + Environment.MachineName + " · dibuat " + DateTime.Now.ToString("dd/MM/yyyy HH:mm"));
            sb.AppendLine(runs.Count + " proses · berhasil " + runs.Count(x => x.State == "ok") + " · peringatan " + runs.Count(x => x.State == "warn") + " · gagal " + runs.Count(x => x.State == "fail" || x.State == "partial" || x.State == "lost"));
            sb.AppendLine();
            sb.AppendLine("RINGKASAN");
            sb.AppendLine("Mulai               Durasi   Status               Proses               Job");
            foreach (var r in runs)
                sb.AppendLine((r.Start ?? "").Replace("T", " ").PadRight(20) + Dur(r).PadRight(9) + Util.StateName(r.State).PadRight(21) + Kind(r).PadRight(21) + r.JobName);
            foreach (var r in runs)
            {
                sb.AppendLine(); sb.AppendLine(new string('=', 90));
                sb.AppendLine(Kind(r) + " · " + r.JobName + " · " + (r.Start ?? "").Replace("T", " ") + " · " + Util.TriggerName(r.Trigger));
                sb.AppendLine(Summary(r)); sb.AppendLine(new string('-', 90));
                sb.Append((Store.ReadLog(r.Id) ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n").TrimStart('\uFEFF'));
            }
            return sb.ToString();
        }
        public static string LogsCsv(List<RunRecord> runs)
        {
            Func<string, string> q = v => "\"" + (v ?? "").Replace("\"", "\"\"") + "\"";
            var sb = new StringBuilder();
            sb.AppendLine("sep=;");
            sb.AppendLine("Mulai;Selesai;Durasi;Job;Proses;Status;Pemicu;Server;Ukuran (MB);Database;File;Kesalahan");
            foreach (var r in runs)
                sb.AppendLine(string.Join(";", new[] { q((r.Start ?? "").Replace("T", " ")), q((r.End ?? "").Replace("T", " ")), q(Dur(r)), q(r.JobName), q(Kind(r)), q(Util.StateName(r.State)), q(Util.TriggerName(r.Trigger)), q(r.Server),
                    q((r.Bytes / 1048576.0).ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("id-ID"))), q(string.Join(", ", r.Items.Select(i => i.Db).Distinct())), q(string.Join(", ", r.Items.Select(i => i.File))), q(r.Error) }));
            return sb.ToString();
        }

        static string Summary(RunRecord r)
        {
            var sb = new StringBuilder();
            sb.Append("Status: " + Util.StateName(r.State) + "    Server: " + r.Server + "    Total: " + Util.Size(r.Bytes) + "    Selesai: " + (string.IsNullOrEmpty(r.End) ? "—" : r.End.Replace("T", " ")));
            foreach (var i in r.Items.Take(6)) sb.Append("\n• " + i.Db + " · " + Util.ModeName(i.Type) + " · " + Util.Size(i.Size) + " · " + i.File + (string.IsNullOrEmpty(i.Note) ? "" : " · " + i.Note));
            if (r.Items.Count > 6) sb.Append("\n… dan " + (r.Items.Count - 6) + " file lainnya");
            if (!string.IsNullOrEmpty(r.Error)) sb.Append("\nKesalahan terakhir: " + r.Error);
            return sb.ToString();
        }

        // ---------- settings hub: Update, Akses dari HP, Panduan ----------
        // returns "update" / "remote" / "help" or null; the caller opens the chosen window
        public static string Settings(IWin32Window owner, RemoteService svc, UpdateInfo pending, bool modernAvailable = false)
        {
            var d = new FormDialog("Pengaturan", "Update aplikasi, akses dari handphone, dan panduan penggunaan.", 640);
            string pick = null;
            Action<string, string, string, string, string, Color> add = (key, glyph, title, summary, badge, badgeColor) =>
            {
                var c = new StepCard { Glyph = glyph, Title = title, Summary = summary, Badge = badge, BadgeColor = badgeColor };
                c.Click += (a, b) => { pick = key; d.DialogResult = DialogResult.OK; d.Close(); };
                d.AddFull(c, Theme.S(76));
            };
            var st = Store.Settings();
            add("update", UpdateUi.IcUpdate, "Update aplikasi",
                "Versi terpasang v" + AppInfo.Version + (pending != null ? " · versi baru v" + pending.Version + " siap dipasang" : " · klik untuk cek versi terbaru") + (st.AutoUpdateCheck ? "" : " · cek otomatis mati"),
                pending != null ? "v" + pending.Version + " tersedia" : null, Theme.Ok);
            int n = svc == null ? 0 : svc.Devices().Count(x => x.Last != DateTime.MinValue && !x.Denied);
            var parts = new List<string>();
            parts.Add(st.WebEnabled ? "Panel web aktif (port " + st.WebPort + ")" : "Panel web mati");
            parts.Add(st.BotEnabled ? "Bot Telegram aktif" : "Bot Telegram mati");
            add("remote", Theme.IcPhone, "Akses dari HP", string.Join(" · ", parts) + " · perangkat terhubung",
                n > 0 ? n + " perangkat" : null, Theme.Ok);
            add("look", Theme.IcEdit, "Nama kantor & warna", (string.IsNullOrEmpty(st.OrgName) ? "Nama kantor belum diisi" : st.OrgName) + " · warna " + Palette.Label(st.Accent), null, Theme.Ok);
            add("help", Theme.IcHelp, "Panduan", "Langkah membuat backup/restore job, akses HP, dan tips (F1)", null, Theme.Ok);
            if (modernAvailable) add("modern", Theme.IcRefresh, "Tampilan modern", "Kembali ke tampilan baru (mode terang/gelap)", "Baru", Theme.Ok);
            d.Finish(null);
            d.ShowDialog(owner);
            return pick;
        }

        // Nama kantor dan warna tema (tampilan klasik: warna berlaku setelah aplikasi dibuka ulang)
        public static bool Look(IWin32Window owner)
        {
            var s = Store.Settings();
            var d = new FormDialog("Nama kantor & warna", "Nama kantor tampil di menu samping, judul jendela, panel HP, dan pesan Telegram/email.", 560);
            var org = d.AddText("Nama kantor", s.OrgName ?? "", false, "Kosongkan bila tidak ingin ditampilkan.", 100);
            var acc = d.AddCombo("Warna tema", Palette.Labels, Math.Max(0, Array.IndexOf(Palette.Ids, Palette.Norm(s.Accent))));
            d.AddNote("Semua pilihan warna terbaca jelas di mode terang dan gelap. Tampilan klasik memakai warna baru setelah aplikasi dibuka ulang.");
            d.Finish("Simpan");
            if (d.ShowDialog(owner) != DialogResult.OK) return false;
            s.OrgName = org.Text.Trim(); s.Accent = Palette.Ids[Math.Max(0, acc.SelectedIndex)];
            Store.SaveSettings(s); Theme.ApplyAccent(s.Accent);
            return true;
        }

        public static string Ago(DateTime t)
        {
            if (t == DateTime.MinValue) return "–";
            var s = DateTime.Now - t;
            if (s.TotalSeconds < 60) return "baru saja";
            if (s.TotalMinutes < 60) return (int)s.TotalMinutes + " menit lalu";
            if (t.Date == DateTime.Today) return "hari ini " + t.ToString("HH:mm");
            return t.ToString("dd/MM HH:mm");
        }
        // Perangkat terhubung: list of web-panel sessions and Telegram chats, refreshed every 2 s
        static void AddDevices(FormDialog d, RemoteService svc)
        {
            d.AddSection("Perangkat terhubung");
            var lv = new ListView { View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, MultiSelect = false, Font = Theme.F(13), BorderStyle = BorderStyle.FixedSingle, HideSelection = true, ShowItemToolTips = true };
            lv.Columns.Add("Perangkat", Theme.S(240)); lv.Columns.Add("Lewat", Theme.S(82)); lv.Columns.Add("Alamat", Theme.S(165)); lv.Columns.Add("Terakhir aktif", Theme.S(140));
            d.AddFull(lv, Theme.S(132));
            var sum = d.AddNote("0 online · 0 login panel web · 0 chat Telegram · 0 ditolak. Daftar sejak aplikasi dibuka; login panel web berlaku 8 jam. Arahkan kursor ke baris untuk detail jaringan.");
            Action fill = () =>
            {
                var list = svc == null ? new List<DeviceInfo>() : svc.Devices();
                lv.BeginUpdate(); lv.Items.Clear();
                foreach (var x in list)
                {
                    var it = new ListViewItem(new[] { (x.Online ? "● " : "") + x.Name, x.Via, x.Address, x.Online ? "online · " + Ago(x.Last) : Ago(x.Last) });
                    it.ToolTipText = x.Detail; it.Tag = x;
                    if (x.Denied) it.ForeColor = Theme.Bad; else if (x.Online) it.ForeColor = Theme.Ok; else if (x.Last == DateTime.MinValue) it.ForeColor = Theme.Muted;
                    lv.Items.Add(it);
                }
                if (list.Count == 0) lv.Items.Add(new ListViewItem(new[] { "Belum ada perangkat terhubung", "", "", "" }) { ForeColor = Theme.Muted });
                lv.EndUpdate();
                int on = list.Count(x => x.Online), web = list.Count(x => x.Via == "Panel web"), tg = list.Count(x => x.Via == "Telegram" && x.Last != DateTime.MinValue), den = list.Count(x => x.Denied);
                sum.Text = on + " online · " + web + " login panel web · " + tg + " chat Telegram" + (den > 0 ? " · " + den + " ditolak" : "") +
                           ". Daftar sejak aplikasi dibuka; login panel web berlaku 8 jam. Arahkan kursor ke baris untuk detail jaringan; klik kanan untuk memutus/memblokir.";
            };
            fill();
            if (svc != null)
            {
                // right-click a row: end a phone login, block an IP, or remove/allow a Telegram chat
                var menu = new ContextMenuStrip();
                lv.MouseUp += (a, e) =>
                {
                    if (e.Button != MouseButtons.Right) return;
                    var hit = lv.HitTest(e.Location).Item; var x = hit == null ? null : hit.Tag as DeviceInfo;
                    if (x == null || string.IsNullOrEmpty(x.Kind)) return;
                    menu.Items.Clear();
                    Action<string, string, string> add = (text, act, ask) => menu.Items.Add(text, null, (s2, e2) =>
                    {
                        if (ask != null && MessageBox.Show(d, ask, AppInfo.Title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                        try { MessageBox.Show(d, svc.DeviceAction(x.Kind, x.Key, act), AppInfo.Title); } catch (Exception ex) { MessageBox.Show(d, ex.Message, AppInfo.Title); }
                        fill();
                    });
                    if (x.Kind == "web") { add("Putuskan koneksi " + x.Key, "kick", null); add("Blokir IP " + x.Key, "block", "Blokir " + x.Key + " dari panel web?"); }
                    else if (x.Kind == "web-blocked") add("Buka blokir " + x.Key, "unblock", null);
                    else if (x.Kind == "telegram") { if (x.Denied) add("Izinkan Chat ID " + x.Key, "allow", null); else add("Putuskan Chat ID " + x.Key, "revoke", "Hapus Chat ID " + x.Key + " dari daftar yang diizinkan?"); }
                    menu.Show(lv, e.Location);
                };
            }
            var t = new Timer { Interval = 2000 };
            t.Tick += (a, b) => { if (!lv.IsDisposed) fill(); };
            d.Shown += (a, b) => t.Start();
            d.FormClosed += (a, b) => { t.Stop(); t.Dispose(); };
            if (svc != null)
            {
                Action changed = null;
                changed = () => { try { if (!lv.IsDisposed && lv.IsHandleCreated) lv.BeginInvoke(fill); } catch { } };
                svc.Changed += changed;
                d.FormClosed += (a, b) => svc.Changed -= changed;
            }
        }

        // ---------- phone / remote ----------
        public static void Remote(MainForm owner, RemoteService svc)
        {
            var s = Store.Settings();
            var d = new FormDialog("Akses dari HP", "Pantau dan jalankan backup dari handphone lewat Wi-Fi kantor/VPN atau Telegram.", 700);
            AddDevices(d, svc);
            d.AddSection("Panel web untuk HP");
            var web = d.AddCheck("Aktifkan panel web (buka di browser HP)", s.WebEnabled, false);
            var port = d.AddNumber("Port", s.WebPort, 1024, 65535, null);
            var pin = d.AddText("PIN akses", "", true, string.IsNullOrEmpty(s.PinHash) ? "Minimal 6 digit. Wajib diisi saat pertama kali." : "PIN tersimpan. Kosongkan jika tidak berubah.", 12);
            var pub = d.AddCheck("Izinkan dari luar jaringan lokal/VPN (tidak disarankan)", s.WebAllowPublic);
            var urls = d.AddNote("Alamat di HP: " + string.Join("   atau   ", RemoteService.LocalUrls(s.WebPort)), Theme.Side, true);
            port.ValueChanged += (a, b) => urls.Text = "Alamat di HP: " + string.Join("   atau   ", RemoteService.LocalUrls((int)port.Value));
            d.AddNote("HP harus terhubung ke Wi-Fi kantor yang sama, atau lewat NetBird/Tailscale. Dari HP bisa menjalankan backup; restore wajib ketik Konfirmasi + PIN ulang dan hanya lewat Tailscale/NetBird (di Telegram: kode sekali pakai + PIN). Simpan ke layar utama HP agar terasa seperti aplikasi.");
            d.AddSection("Bot Telegram");
            var bot = d.AddCheck("Aktifkan perintah bot Telegram", s.BotEnabled, false);
            var tok = d.AddText("Token bot", "", true, string.IsNullOrEmpty(s.BotToken) ? "Buat bot khusus lewat @BotFather (jangan pakai bot yang dipakai aplikasi lain)." : "Token tersimpan. Kosongkan jika tidak berubah.");
            var chats = d.AddText("Chat ID diizinkan", s.BotChats, false, "Pisahkan dengan koma. Kirim /start ke bot untuk melihat Chat ID Anda. Perintah: /jobs /status /backup 1 /restore 1 /log 1 (ketik /help)");
            d.AddSection("Aplikasi");
            var tray = d.AddCheck("Tutup jendela = tetap berjalan di system tray", s.CloseToTray, false);
            var boot = d.AddCheck("Jalankan otomatis saat Windows login (di tray)", s.StartWithWindows, false);
            var status = d.AddStatus(); status.Text = svc.Status;
            d.AddFootButton("Izinkan di Firewall", Theme.IcLock, () =>
            {
                bool ok; var msg = AddFirewallRule((int)port.Value, out ok);
                status.ForeColor = ok ? Theme.Ok : Theme.Bad; status.Text = ok ? "✓ " + msg : msg;
            });
            d.AddFootButton("Buka panel", Theme.IcPhone, () => { try { Process.Start("http://localhost:" + (int)port.Value); } catch { } });
            d.OnOk = () =>
            {
                var err = ApplyRemote(s, svc, web.Checked, (int)port.Value, pin.Text, pub.Checked, bot.Checked, tok.Text, chats.Text, tray.Checked, boot.Checked,
                    () => MessageBox.Show(d, PublicWarning, AppInfo.Title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes);
                if (err != null) { if (err.Length > 0) d.Error(err); return false; }
                return true;
            };
            d.Finish("Simpan & terapkan");
            if (d.ShowDialog(owner) == DialogResult.OK && owner != null) owner.SetStatus(string.IsNullOrEmpty(svc.Status) ? "Pengaturan akses HP disimpan." : svc.Status);
        }
        public const string PublicWarning = "Panel akan menerima koneksi dari alamat publik. Pastikan port tidak diteruskan ke internet tanpa VPN. Lanjutkan?";
        // shared by the classic dialog and the modern UI: validate, save, restart the remote service.
        // returns null = saved, "" = cancelled by the user, otherwise the error message
        public static string ApplyRemote(AppSettings s, RemoteService svc, bool web, int port, string pin, bool pub, bool bot, string tok, string chats, bool tray, bool boot, Func<bool> confirmPublic)
        {
            pin = pin ?? ""; tok = (tok ?? "").Trim(); chats = (chats ?? "").Trim();
            if (port < 1024 || port > 65535) return "Port harus 1024-65535.";
            if (web && pin.Length == 0 && string.IsNullOrEmpty(s.PinHash)) return "Isi PIN akses untuk panel web.";
            if (pin.Length > 0 && (pin.Length < 6 || pin.Length > 12 || !pin.All(char.IsDigit))) return "PIN minimal 6 digit angka.";
            if (bot && tok.Length == 0 && string.IsNullOrEmpty(s.BotToken)) return "Isi token bot Telegram.";
            if (bot && chats.Length == 0) return "Isi minimal satu Chat ID yang diizinkan.";
            if (pub && !s.WebAllowPublic && !confirmPublic()) return "";
            s.WebEnabled = web; s.WebPort = port; s.WebAllowPublic = pub;
            if (pin.Length > 0) { s.PinSalt = Convert.ToBase64String(Guid.NewGuid().ToByteArray()); s.PinHash = Util.HashPin(pin, s.PinSalt); }
            s.BotEnabled = bot; if (tok.Length > 0) s.BotToken = Store.Protect(tok); s.BotChats = chats;
            s.CloseToTray = tray; s.StartWithWindows = boot;
            Store.SaveSettings(s);
            SetAutostart(s.StartWithWindows);
            svc.Start(s);
            return null;
        }
        // netsh rule for the phone panel port (UAC prompt); returns a message for the user
        public static string AddFirewallRule(int port, out bool ok)
        {
            ok = false;
            try
            {
                var args = "advfirewall firewall add rule name=\"" + AppInfo.Name + " Panel HP\" dir=in action=allow protocol=TCP localport=" + port + " profile=private,domain";
                var p = Process.Start(new ProcessStartInfo("netsh", args) { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden });
                p.WaitForExit(); ok = p.ExitCode == 0;
                return ok ? "Aturan firewall port " + port + " (jaringan Private/Domain) ditambahkan." : "netsh gagal (kode " + p.ExitCode + ").";
            }
            catch (Exception ex) { return "Dibatalkan: " + ex.Message; }
        }
        public static void SetAutostart(bool on)
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (on) k.SetValue(AppInfo.Name, "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\" --tray");
                    else if (k.GetValue(AppInfo.Name) != null) k.DeleteValue(AppInfo.Name);
                }
            }
            catch { }
        }

        // ---------- guide ----------
        public static void Help(IWin32Window owner)
        {
            var d = new FormDialog("Panduan " + AppInfo.Title, "Versi " + AppInfo.Version + " · pengganti SQLBackupAndFTP" + (string.IsNullOrEmpty(AppInfo.Org) ? "" : " · " + AppInfo.Org), 760);
            var box = d.AddFull(new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = Theme.F(14), BackColor = Color.White, BorderStyle = BorderStyle.None }, Theme.S(470));
            box.Text = string.Join("\r\n", new[] {
                "BACKUP JOB",
                "1. Klik  + Backup job, beri nama.",
                "2. Koneksi SQL Server → isi server, autentikasi, lalu Uji koneksi.",
                "3. Database → Muat dari server → centang database (atau Semua database pengguna).",
                "4. Backup Full → kompresi & verifikasi (setiap file berisi database utuh).",
                "5. Folder backup di server → folder yang ditulis SQL Server, mis. D:\\Backup. Bila SQL di komputer lain, isi juga share-nya (\\\\SERVER\\Backup).",
                "6. Kompresi & enkripsi → ZIP dan/atau AES-256 berkata sandi (opsional).",
                "7. Tujuan penyimpanan → tambah Folder/NAS/drive eksternal dan/atau FTP. Setiap salinan diverifikasi (SHA-256 / ukuran) dan bisa diberi retensi hari.",
                "8. Jadwal → backup Full harian/mingguan/per jam lewat Windows Task Scheduler.",
                "9. Notifikasi → Telegram dan/atau email.",
                "Klik Simpan, lalu Jalankan untuk uji pertama.",
                "",
                "RESTORE JOB (seperti SQLBackupAndFTP)",
                "• Klik  + Restore job, atau buka riwayat backup → Restore dari backup ini.",
                "• Sumber backup → folder/NAS/FTP tempat file disimpan; isi sandi bila file terenkripsi.",
                "• Titik restore → pilih database dan file backup yang terdeteksi di sumber.",
                "• Database tujuan → pilih dari daftar database server (otomatis terbaca) untuk ditimpa, atau ketik nama baru.",
                "• Opsi → backup pengaman, putus koneksi, DBCC CHECKDB, folder kerja untuk file FTP/ZIP/terenkripsi.",
                "• Klik Jalankan restore lalu ketik: Konfirmasi.",
                "",
                "BACKUP DARI HP",
                "• Klik Pengaturan (kiri bawah) → Akses dari HP. Aktifkan panel web, isi PIN, lalu buka alamat yang ditampilkan di browser HP (Wi-Fi kantor atau NetBird/Tailscale).",
                "• Bagian Perangkat terhubung menampilkan HP/browser yang sedang login ke panel web dan chat Telegram yang memakai bot (alamat, jaringan, terakhir aktif).",
                "• Atau aktifkan bot Telegram khusus: /jobs, /status, /backup 1 full, /log 1.",
                "• Aplikasi harus tetap berjalan (boleh di system tray). Aktifkan 'Jalankan otomatis saat Windows login'.",
                "",
                "TIPS",
                "• Jadwal berjalan walau aplikasi ditutup. Centang 'Jalankan walaupun pengguna belum login' untuk server.",
                "• Selalu uji restore ke database baru secara berkala, lalu periksa hasil DBCC CHECKDB.",
                "• Data profil: %LOCALAPPDATA%\\SQLBackupRestore. Kata sandi dilindungi Windows DPAPI per akun.",
                "",
                "TAMPILAN",
                "• Pengaturan → Tampilan: Terang, Gelap, atau Ikuti Windows. Ada kendala? Pengaturan → Gunakan tampilan klasik.",
                "",
                "UPDATE",
                "• Klik Pengaturan → Update aplikasi. Bila ada versi baru, tombol Pengaturan diberi tanda Update.",
                "",
                "PINTASAN: Ctrl+S simpan · F5 muat ulang · F1 panduan"
            });
            d.Finish(null);
            d.ShowDialog(owner);
        }
    }
}
