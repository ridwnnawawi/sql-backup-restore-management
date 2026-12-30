// SQLBackupRestore - Telegram bot UI: menu with buttons, job cards, live progress, formatted results.
// Typed commands (/jobs, /backup 1, /restore 1 2, /konfirmasi <kode> <PIN>, /log 1) keep working.
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace SQLBackupRestore
{
    public class BotMsg
    {
        public string Html;
        public readonly List<List<string[]>> Keys = new List<List<string[]>>();
        public Action<long> AfterSend;      // receives the Telegram message_id (live progress edits it)
        public BotMsg(string html) { Html = html ?? ""; }
        public BotMsg Row(params string[] textData)
        {
            var r = new List<string[]>();
            for (int i = 0; i + 1 < textData.Length; i += 2) r.Add(new[] { textData[i], textData[i + 1] });
            if (r.Count > 0) Keys.Add(r);
            return this;
        }
        // text without markup (simulation, fallback when Telegram rejects the HTML)
        public string Plain()
        {
            var t = WebUtility.HtmlDecode(Regex.Replace(Html, "<[^>]+>", ""));
            if (Keys.Count > 0) t += "\n" + string.Join("\n", Keys.Select(r => string.Join(" ", r.Select(b => "[" + b[0] + "]"))));
            return t;
        }
    }

    public class BotReply
    {
        public BotMsg Edit;                                  // replaces the message whose button was pressed
        public readonly List<BotMsg> Send = new List<BotMsg>();
        public string Toast;                                 // small popup on the phone
    }

    // Telegram Bot API (HTML messages + inline keyboards)
    public static class Tg
    {
        public static string H(string s) { return WebUtility.HtmlEncode(s ?? ""); }
        static string Markup(BotMsg m)
        {
            if (m.Keys.Count == 0) return null;
            var rows = m.Keys.Select(r => (object)r.Select(b => (object)new Dictionary<string, object> { { "text", b[0] }, { "callback_data", b[1] } }).ToList()).ToList();
            return Json.Write(new Dictionary<string, object> { { "inline_keyboard", rows } });
        }
        static Dictionary<string, object> Call(string token, string method, NameValueCollection form)
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
            using (var wc = new WebClient())
            {
                wc.Encoding = Encoding.UTF8;
                var bytes = wc.UploadValues("https://api.telegram.org/bot" + token + "/" + method, form);
                var root = Json.Parse(Encoding.UTF8.GetString(bytes)) as Dictionary<string, object>;
                return root != null && root.ContainsKey("result") ? root["result"] as Dictionary<string, object> : null;
            }
        }
        static string Body(string html) { return html.Length > 3900 ? html.Substring(0, 3900) + "\n…" : html; }
        static NameValueCollection Form(string chat, BotMsg m, bool html)
        {
            var f = new NameValueCollection();
            f["chat_id"] = chat;
            f["text"] = html ? Body(m.Html) : Body(m.Plain());
            if (html) f["parse_mode"] = "HTML";
            f["disable_web_page_preview"] = "true";
            var mk = Markup(m); if (mk != null) f["reply_markup"] = mk;
            return f;
        }
        static bool BadRequest(WebException ex) { var r = ex.Response as HttpWebResponse; return r != null && (int)r.StatusCode == 400; }
        public static long Send(string token, string chat, BotMsg m)
        {
            Dictionary<string, object> r;
            try { r = Call(token, "sendMessage", Form(chat, m, true)); }
            catch (WebException ex) { if (!BadRequest(ex)) throw; r = Call(token, "sendMessage", Form(chat, m, false)); }
            object id; return r != null && r.TryGetValue("message_id", out id) ? Convert.ToInt64(id) : 0;
        }
        public static void Delete(string token, string chat, long messageId)
        {
            var f = new NameValueCollection(); f["chat_id"] = chat; f["message_id"] = messageId.ToString(CultureInfo.InvariantCulture);
            Call(token, "deleteMessage", f);
        }
        public static void Edit(string token, string chat, long messageId, BotMsg m)
        {
            var f = Form(chat, m, true); f["message_id"] = messageId.ToString(CultureInfo.InvariantCulture);
            if (f["reply_markup"] == null) f["reply_markup"] = "{\"inline_keyboard\":[]}";
            try { Call(token, "editMessageText", f); }
            catch (WebException ex)
            {
                if (!BadRequest(ex)) throw;   // 400 also = "message is not modified": nothing to do
                try { f["text"] = Body(m.Plain()); f.Remove("parse_mode"); Call(token, "editMessageText", f); } catch { }
            }
        }
        public static void Answer(string token, string callbackId, string text)
        {
            var f = new NameValueCollection(); f["callback_query_id"] = callbackId;
            if (!string.IsNullOrEmpty(text)) f["text"] = text.Length > 190 ? text.Substring(0, 190) : text;
            try { Call(token, "answerCallbackQuery", f); } catch { }
        }
        public static void SetCommands(string token)
        {
            var cmds = new[] { new[] { "start", "Menu utama dan ringkasan hari ini" }, new[] { "status", "Status terakhir semua job" }, new[] { "jobs", "Daftar job backup" },
                new[] { "backup", "Jalankan backup: /backup <no>" }, new[] { "restorejobs", "Daftar job restore" }, new[] { "restore", "Pilih file untuk restore" },
                new[] { "log", "Log terakhir: /log <no>" }, new[] { "help", "Bantuan" } };
            var f = new NameValueCollection();
            f["commands"] = Json.Write(cmds.Select(c => (object)new Dictionary<string, object> { { "command", c[0] }, { "description", c[1] } }).ToList());
            try { Call(token, "setMyCommands", f); } catch { }
        }
    }

    public partial class RemoteService
    {
        class Pending { public string JobId, File, Code; public DateTime Expires; }
        readonly Dictionary<string, Pending> pending = new Dictionary<string, Pending>();
        static string H(string s) { return Tg.H(s); }

        // ---------------- formatting helpers ----------------
        static string Icon(string state)
        {
            switch (state)
            {
                case "ok": return "✅";
                case "warn": return "⚠️";
                case "run": return "⏳";
                case null: case "": return "⚪";
                default: return "❌";
            }
        }
        static DateTime T(string s) { DateTime t; return DateTime.TryParse(s, out t) ? t : DateTime.MinValue; }
        static string When(DateTime t)
        {
            if (t == DateTime.MinValue) return "";
            if (t.Date == DateTime.Today) return "hari ini " + t.ToString("HH.mm");
            if (t.Date == DateTime.Today.AddDays(-1)) return "kemarin " + t.ToString("HH.mm");
            if (t.Date == DateTime.Today.AddDays(1)) return "besok " + t.ToString("HH.mm");
            return t.ToString(t.Year == DateTime.Today.Year ? "ddd d MMM HH.mm" : "d MMM yyyy HH.mm", Util.Id);
        }
        static string Span(TimeSpan d)
        {
            if (d.TotalSeconds < 0) d = TimeSpan.Zero;
            if (d.TotalMinutes < 1) return (int)d.TotalSeconds + " dtk";
            if (d.TotalHours < 1) return (int)d.TotalMinutes + " mnt " + d.Seconds + " dtk";
            return (int)d.TotalHours + " jam " + d.Minutes + " mnt";
        }
        static string Dur(RunRecord r)
        {
            var s = T(r.Start); if (s == DateTime.MinValue) return "";
            var e = r.State == "run" ? DateTime.Now : T(r.End); if (e == DateTime.MinValue) return "";
            return Span(e - s);
        }
        static string Cut(string s, int n) { s = s ?? ""; return s.Length > n ? s.Substring(0, n) + "…" : s; }
        static string Dbs(Job j) { return j.AllDatabases ? "semua database pengguna" : j.Databases.Count == 0 ? "belum dipilih" : string.Join(", ", j.Databases.Take(8)) + (j.Databases.Count > 8 ? " +" + (j.Databases.Count - 8) : ""); }
        static string Sched(Job j)
        {
            if (j.IsRestore || !j.Scheduled) return "tanpa jadwal (manual)";
            return j.FullFreq == "weekly" ? "mingguan " + string.Join(",", j.FullDays.Select(DayId)) + " " + j.FullTime.Replace(':', '.') : j.FullFreq == "hourly" ? "tiap " + j.FullHours + " jam" : "harian " + j.FullTime.Replace(':', '.');
        }
        static string DayId(string c)
        {
            switch (c) { case "MON": return "Sen"; case "TUE": return "Sel"; case "WED": return "Rab"; case "THU": return "Kam"; case "FRI": return "Jum"; case "SAT": return "Sab"; default: return "Min"; }
        }
        static string Bar(int p) { int n = Math.Max(0, Math.Min(10, (int)Math.Round(p / 10.0))); return new string('▓', n) + new string('░', 10 - n); }
        // plain-language hint for common failures
        public static string Explain(string err)
        {
            var e = (err ?? "").ToLowerInvariant();
            if (e.Length == 0) return null;
            if (e.Contains("network path was not found") || e.Contains("jalur jaringan")) return "Folder share jaringan tidak bisa dibuka (berbagi file/port 445 di server tertutup).";
            if (e.Contains("login failed")) return "Login SQL ditolak. Cek pengguna dan kata sandi di Koneksi.";
            if (e.Contains("access is denied") || e.Contains("akses ditolak") || e.Contains("denied")) return "Akun Windows/SQL tidak punya izin ke folder atau file tersebut.";
            if (e.Contains("not enough space") || e.Contains("disk is full") || e.Contains("ruang")) return "Ruang disk tujuan penuh.";
            if (e.Contains("operating system error 3") || e.Contains("cannot find the path") || e.Contains("tidak ditemukan")) return "Folder tidak ditemukan. Cek path di pengaturan job.";
            if (e.Contains("unable to connect") || e.Contains("timed out") || e.Contains("timeout") || e.Contains("could not open a connection") || e.Contains("tidak dapat terhubung"))
                return "Server tujuan tidak bisa dihubungi. Cek jaringan atau server tersebut.";
            return null;
        }

        // ---------------- screens ----------------
        BotMsg Menu()
        {
            var runs = Store.Runs(null, 300);
            var today = runs.Where(r => T(r.Start).Date == DateTime.Today).ToList();
            int ok = today.Count(r => r.State == "ok"), warn = today.Count(r => r.State == "warn"), fail = today.Count(r => r.State == "fail" || r.State == "partial" || r.State == "lost");
            long bytes = today.Where(r => r.Kind == "backup" && r.State != "fail").Sum(r => r.Bytes);
            var sb = new StringBuilder();
            sb.Append("🗄 <b>SQLBackupRestore · " + H(Environment.MachineName) + "</b>\n");
            sb.Append("<i>Ringkasan " + DateTime.Now.ToString("dddd, d MMM yyyy HH.mm", Util.Id) + "</i>\n\n");
            if (today.Count == 0) sb.Append("Belum ada proses hari ini.\n");
            else
            {
                sb.Append("✅ <b>" + ok + "</b> berhasil · ⚠️ <b>" + warn + "</b> peringatan · ❌ <b>" + fail + "</b> gagal\n");
                if (bytes > 0) sb.Append("💾 Total backup hari ini: <b>" + H(Util.Size(bytes)) + "</b>\n");
            }
            var jobs = Store.Jobs();
            var next = jobs.Where(j => !j.IsRestore && j.Scheduled).Select(j => new { j, t = Scheduler.NextRunTime(j) }).Where(x => x.t.HasValue).OrderBy(x => x.t.Value).FirstOrDefault();
            sb.Append(next != null ? "⏰ Jadwal berikutnya: <b>" + H(next.j.Name) + "</b> · " + When(next.t.Value) + "\n" : "⏰ Tidak ada jadwal aktif\n");
            var running = runs.Where(r => r.State == "run").Select(r => r.JobName).Distinct().ToList();
            sb.Append(running.Count > 0 ? "⏳ Sedang berjalan: <b>" + H(string.Join(", ", running)) + "</b>" : "🟢 Tidak ada proses berjalan");
            var lastBad = runs.FirstOrDefault(r => r.State == "fail" || r.State == "partial" || r.State == "lost");
            if (lastBad != null && T(lastBad.Start) > DateTime.Now.AddDays(-2))
                sb.Append("\n\n❗ Terakhir bermasalah: <b>" + H(lastBad.JobName) + "</b> · " + When(T(lastBad.Start)));
            return new BotMsg(sb.ToString()).Row("📊 Status", "st", "💾 Backup", "bl").Row("♻️ Restore", "rl", "📄 Log", "lg").Row("❓ Bantuan", "hp");
        }

        BotMsg StatusMsg()
        {
            var runs = Store.Runs(null, 300);
            var all = Store.Jobs();
            var sb = new StringBuilder("📊 <b>Status job</b> · " + DateTime.Now.ToString("HH.mm") + "\n");
            Action<Job, int> line = (j, i) =>
            {
                var l = runs.FirstOrDefault(x => x.JobId == j.Id);
                sb.Append("\n" + Icon(l == null ? null : l.State) + " <b>" + i + ". " + H(j.Name) + "</b>\n");
                sb.Append("    " + (l == null ? "belum pernah dijalankan" : Util.StateName(l.State) + " · " + When(T(l.Start)) + (l.Bytes > 0 ? " · " + H(Util.Size(l.Bytes)) : "")) + "\n");
                if (l != null && l.State != "ok" && l.State != "run" && !string.IsNullOrEmpty(l.Error)) sb.Append("    <i>" + H(Cut(l.Error, 110)) + "</i>\n");
                if (!j.IsRestore && j.Scheduled) { var n = Scheduler.NextRunTime(j); if (n.HasValue) sb.Append("    ⏰ berikutnya " + When(n.Value) + "\n"); }
            };
            var b = all.Where(j => !j.IsRestore).ToList(); var r = all.Where(j => j.IsRestore).ToList();
            if (b.Count == 0) sb.Append("\nBelum ada job backup.\n");
            for (int i = 0; i < b.Count; i++) line(b[i], i + 1);
            if (r.Count > 0) { sb.Append("\n<b>Restore job</b>\n"); for (int i = 0; i < r.Count; i++) line(r[i], i + 1); }
            return new BotMsg(sb.ToString()).Row("🔄 Perbarui", "st", "« Menu", "m");
        }

        BotMsg BackupList()
        {
            var runs = Store.Runs(null, 300);
            var jobs = Store.Jobs().Where(j => !j.IsRestore).ToList();
            if (jobs.Count == 0) return new BotMsg("Belum ada job backup. Buat di aplikasi desktop.").Row("« Menu", "m");
            var sb = new StringBuilder("💾 <b>Pilih job backup</b>\n");
            var m = new BotMsg("");
            for (int i = 0; i < jobs.Count; i++)
            {
                var j = jobs[i]; var l = runs.FirstOrDefault(x => x.JobId == j.Id);
                sb.Append("\n" + (i + 1) + ". " + H(j.Name) + " · " + H(j.Server) + " · " + (j.AllDatabases ? "semua DB" : j.Databases.Count + " DB"));
                m.Row(Icon(l == null ? null : l.State) + " " + j.Name + " · " + (l == null ? "belum pernah" : When(T(l.Start)) + (l.Bytes > 0 ? " · " + Util.Size(l.Bytes) : "")), "j:" + j.Id);
            }
            sb.Append("\n\nKetuk job untuk melihat detail dan menjalankan backup.");
            m.Html = sb.ToString();
            return m.Row("« Menu", "m");
        }

        BotMsg JobCard(Job j)
        {
            var runs = Store.Runs(j.Id, 7);
            var l = runs.FirstOrDefault();
            var sb = new StringBuilder("📦 <b>" + H(j.Name) + "</b>\n");
            sb.Append("🖥 Server: <code>" + H(j.Server) + "</code>\n");
            sb.Append("🗃 Database: " + H(Dbs(j)) + "\n");
            var nx = j.Scheduled ? Scheduler.NextRunTime(j) : null;
            sb.Append("⏰ Jadwal: " + H(Sched(j)) + (nx.HasValue ? " · berikutnya " + When(nx.Value) : "") + "\n");
            var dest = j.Destinations.Where(d => d.Enabled).Select(d => d.Type == "ftp" ? "FTP" + (d.Ftps ? "S" : "") + " " + d.Host : d.Path).ToList();
            sb.Append("📁 Tujuan: " + (dest.Count == 0 ? "hanya folder server <code>" + H(j.ServerFolder) + "</code>" : "<code>" + H(string.Join(", ", dest)) + "</code>") + "\n");
            if (j.Zip || j.EncryptFile) sb.Append("🔒 " + (j.Zip ? "ZIP" : "") + (j.Zip && j.EncryptFile ? " + " : "") + (j.EncryptFile ? "enkripsi AES-256" : "") + "\n");
            sb.Append("\n");
            if (l == null) sb.Append("<b>Terakhir:</b> belum pernah dijalankan\n");
            else
            {
                sb.Append("<b>Terakhir:</b> " + Icon(l.State) + " " + Util.StateName(l.State) + (string.IsNullOrEmpty(l.FileLabel) ? "" : " · " + H(BackupFile.LabelText(l.FileLabel))) + " · " + When(T(l.Start)) + "\n");
                sb.Append("<i>" + H((l.Bytes > 0 ? Util.Size(l.Bytes) + " · " : "") + Dur(l) + (l.Items.Count > 0 ? " · " + l.Items.Count + " database" : "") + " · " + Util.TriggerName(l.Trigger)) + "</i>\n");
                if (l.State != "ok" && l.State != "run" && !string.IsNullOrEmpty(l.Error)) sb.Append("Penyebab: " + H(Cut(l.Error, 200)) + "\n");
            }
            if (runs.Count > 1) sb.Append("<b>" + runs.Count + " run terakhir:</b> " + string.Concat(runs.AsEnumerable().Reverse().Select(r => Icon(r.State))) + "\n");
            var m = new BotMsg(sb.ToString());
            if (IsRunning(j.Id)) m.Row("⏳ Sedang berjalan · perbarui", "j:" + j.Id);
            else m.Row("▶️ Jalankan backup sekarang", "r:" + j.Id);
            return m.Row("📄 Log terakhir", "l:" + j.Id, "« Kembali", "bl");
        }

        static string LabelOf(string code)
        {
            code = (code ?? "").ToUpperInvariant();
            return code == "BC" ? "Before Closing" : code == "AC" ? "After Closing" : null;
        }
        static string BackupName(string label)
        {
            var c = BackupFile.FileCode(label);
            return string.IsNullOrEmpty(c) ? "Backup" : "Backup " + BackupFile.LabelText(BackupFile.CleanLabel(label)) + " (" + c + ")";
        }
        BotMsg ConfirmRun(Job j)
        {
            var lastOk = Store.Runs(j.Id, 10).FirstOrDefault(r => r.State == "ok");
            var est = lastOk != null ? "Perkiraan ± " + Dur(lastOk) + " (dari run terakhir)." : "";
            var db0 = j.AllDatabases || j.Databases.Count == 0 ? "namadb" : j.Databases[0];
            var now = DateTime.Now;
            return new BotMsg("▶️ <b>Pilih jenis backup · " + H(j.Name) + "</b>\n" + H(Dbs(j)) + " di <code>" + H(j.Server) + "</code>. " + H(est) + "\n\n" +
                "💾 Backup → <code>" + H(BackupFile.Make(db0, now, "FULL")) + "</code>\n" +
                "🌙 Before Closing → <code>" + H(BackupFile.Make(db0, now, "FULL", "Before Closing")) + "</code>\n" +
                "🌅 After Closing → <code>" + H(BackupFile.Make(db0, now, "FULL", "After Closing")) + "</code>")
                .Row("💾 Backup", "go:" + j.Id)
                .Row("🌙 Before Closing (BC)", "go:" + j.Id + ":BC", "🌅 After Closing (AC)", "go:" + j.Id + ":AC")
                .Row("✖️ Batal", "j:" + j.Id);
        }

        BotMsg RestoreList()
        {
            var rjobs = Store.Jobs().Where(j => j.IsRestore).ToList();
            if (rjobs.Count == 0) return new BotMsg("Belum ada job restore. Buat di aplikasi desktop.").Row("« Menu", "m");
            var sb = new StringBuilder("♻️ <b>Pilih job restore</b>\n");
            var m = new BotMsg("");
            for (int i = 0; i < rjobs.Count; i++)
            {
                var j = rjobs[i];
                sb.Append("\n" + (i + 1) + ". " + H(j.Name) + " → " + H(j.TargetDb) + " @ " + H(j.Server) + (j.Overwrite ? " (TIMPA)" : ""));
                m.Row("♻️ " + j.Name + " → " + j.TargetDb + (j.Overwrite ? " (TIMPA)" : ""), "rj:" + j.Id);
            }
            sb.Append("\n\nKetuk job untuk memilih file backup.");
            m.Html = sb.ToString();
            return m.Row("« Menu", "m");
        }

        BotMsg RestoreFiles(Job j, int no)
        {
            List<BackupFile> pts;
            try { pts = Points(j, 8); } catch (Exception ex) { return new BotMsg("Sumber backup tidak terbaca: " + H(ex.Message)).Row("« Kembali", "rl"); }
            if (pts.Count == 0) return new BotMsg("Tidak ada file backup di " + H(j.Source.Label())).Row("« Kembali", "rl");
            var sb = new StringBuilder("♻️ <b>" + H(j.Name) + "</b>\n");
            sb.Append("Sumber: <code>" + H(j.Source.Label()) + "</code>\n");
            sb.Append("Tujuan: <b>" + H(j.TargetDb) + "</b> @ <code>" + H(j.Server) + "</code>" + (j.Overwrite ? " · ⚠️ DITIMPA" : " · database baru") + "\n\n");
            sb.Append("<b>File backup terbaru · " + H(j.Name) + "</b>\n");
            var m = new BotMsg("");
            for (int i = 0; i < pts.Count; i++)
            {
                var f = pts[i];
                var lbl = f.Time.ToString("dd/MM/yyyy HH:mm") + " · " + f.Db + " · " + Util.ModeName(f.Kind) + (f.Size > 0 ? " · " + Util.Size(f.Size) : "");
                sb.Append((i + 1) + ". " + H(lbl) + "\n");
                m.Row((i + 1) + ". " + lbl, "rf:" + j.Id + ":" + (i + 1));
            }
            sb.Append("\nKetuk file, atau ketik: /restore " + no + " <nomor file>");
            m.Html = sb.ToString();
            return m.Row("« Kembali", "rl");
        }

        BotMsg RestoreConfirm(string chat, Job j, int k)
        {
            List<BackupFile> pts;
            try { pts = Points(j, 8); } catch (Exception ex) { return new BotMsg("Sumber backup tidak terbaca: " + H(ex.Message)); }
            if (k < 1 || k > pts.Count) return new BotMsg("Nomor file 1-" + pts.Count + ".");
            var f0 = pts[k - 1];
            if (string.IsNullOrEmpty(cfg.PinHash)) return new BotMsg("Restore lewat Telegram butuh PIN panel. Atur PIN di SQLBackupRestore → Pengaturan → Akses dari HP.");
            var code = Util.RandomDigits(6);
            lock (pending) pending[chat] = new Pending { JobId = j.Id, File = f0.Name, Code = code, Expires = DateTime.UtcNow.AddMinutes(3) };
            return new BotMsg("⚠️ <b>KONFIRMASI RESTORE</b>\nFile: <code>" + H(f0.Name) + "</code> (" + f0.Time.ToString("dd/MM/yyyy HH:mm") + ")\nServer: <code>" + H(j.Server) + "</code>\nDatabase tujuan: <b>" + H(j.TargetDb) + "</b>"
                + (j.Overwrite ? "\n❗ Database ini akan DITIMPA" + (j.SafetyBackup ? " (backup pengaman dibuat dulu)." : " TANPA backup pengaman!") : "\n(database baru)")
                + "\n\nUntuk keamanan, ketik dalam 3 menit kode ini diikuti PIN panel:\n/konfirmasi " + code + " &lt;PIN&gt;\n<i>Pesan berisi PIN dihapus otomatis dari chat.</i>");
        }

        BotMsg LogList()
        {
            var jobs = Store.Jobs();
            if (jobs.Count == 0) return new BotMsg("Belum ada job.").Row("« Menu", "m");
            var m = new BotMsg("📄 <b>Log terakhir job mana?</b>");
            foreach (var j in jobs) m.Row((j.IsRestore ? "♻️ " : "💾 ") + j.Name, "l:" + j.Id);
            return m.Row("« Menu", "m");
        }

        BotMsg LogOf(Job j)
        {
            var rec = Store.Runs(j.Id, 1).FirstOrDefault();
            if (rec == null) return new BotMsg("Belum ada riwayat untuk " + H(j.Name) + ".").Row("« Menu", "m");
            var lines = (Store.ReadLog(rec.Id) ?? "").Replace("\r", "").TrimStart('\uFEFF').Split('\n').Where(x => x.Trim().Length > 0).ToList();
            var tail = string.Join("\n", lines.Skip(Math.Max(0, lines.Count - 25)));
            if (tail.Length > 3000) tail = "…" + tail.Substring(tail.Length - 3000);
            var m = new BotMsg("📄 <b>" + H(j.Name) + "</b> · " + Icon(rec.State) + " " + Util.StateName(rec.State) + " · " + When(T(rec.Start)) + "\n<pre>" + H(tail) + "</pre>");
            return m.Row("🔄 Perbarui", "l:" + j.Id, j.IsRestore ? "♻️ Job" : "📦 Job", (j.IsRestore ? "rj:" : "j:") + j.Id).Row("« Menu", "m");
        }

        BotMsg Help()
        {
            return new BotMsg("❓ <b>Bantuan SQLBackupRestore</b>\n\nKetuk tombol di menu. Perintah ketik juga bisa:\n\n" +
                "/start – menu utama dan ringkasan\n/status – status semua job\n/jobs – daftar job backup\n/backup &lt;no&gt; – jalankan Backup\n/backup &lt;no&gt; bc – Backup Before Closing\n/backup &lt;no&gt; ac – Backup After Closing\n/log &lt;no&gt; – log terakhir job\n\n" +
                "<b>RESTORE</b>\n/restorejobs – daftar job restore\n/restore &lt;no&gt; – lihat file backup terbaru\n/restore &lt;no&gt; &lt;file&gt; – siapkan restore file itu\n/konfirmasi &lt;kode&gt; &lt;PIN&gt; – jalankan restore\n\n" +
                "Contoh: /backup 1\n<i>Restore meminta kode 6 digit dan PIN panel; pesan berisi PIN dihapus otomatis.</i>").Row("« Menu", "m");
        }

        // ---------------- results & live progress ----------------
        public static string ResultHtml(Job j, RunRecord r)
        {
            bool restore = r.Kind == "restore";
            string what = restore ? "Restore" : string.IsNullOrEmpty(r.FileLabel) ? "Backup" : "Backup " + BackupFile.LabelText(r.FileLabel);
            var sb = new StringBuilder();
            sb.Append(Icon(r.State) + " <b>" + what + " " + Util.StateName(r.State).ToLowerInvariant() + " · " + H(j.Name) + "</b>\n");
            var s = T(r.Start); var e = T(r.End);
            sb.Append("<i>" + H(Util.ModeName(r.Type) + " · " + Util.TriggerName(r.Trigger) + (s != DateTime.MinValue ? " · " + When(s) + (e != DateTime.MinValue ? "–" + e.ToString("HH.mm") : "") : "") + (Dur(r).Length > 0 ? " (" + Dur(r) + ")" : "")) + "</i>\n");
            sb.Append("🖥 <code>" + H(r.Server) + "</code>\n");
            if (r.Items.Count > 0)
            {
                sb.Append("\n");
                foreach (var it in r.Items.Take(15))
                    sb.Append("• " + H(it.Db) + (restore && !string.IsNullOrEmpty(j.TargetDb) ? " → " + H(j.TargetDb) : "") + (it.Size > 0 ? " · <b>" + H(Util.Size(it.Size)) + "</b>" : "") + (string.IsNullOrEmpty(it.Note) ? "" : " · " + H(Cut(it.Note, 80))) + "\n");
                if (r.Items.Count > 15) sb.Append("… dan " + (r.Items.Count - 15) + " lainnya\n");
            }
            if (!string.IsNullOrEmpty(r.Error))
            {
                sb.Append("\n<b>" + (r.State == "warn" ? "Catatan" : "Penyebab") + ":</b> " + H(Cut(r.Error, 600)) + "\n");
                var ex = Explain(r.Error); if (ex != null) sb.Append("💡 " + H(ex) + "\n");
            }
            if (!restore && r.Bytes > 0) sb.Append("\nTotal <b>" + H(Util.Size(r.Bytes)) + "</b>");
            sb.Append("\n<i>SQLBackupRestore · " + H(Environment.MachineName) + "</i>");
            return sb.ToString();
        }
        static BotMsg Result(Job j, RunRecord r)
        {
            var m = new BotMsg(ResultHtml(j, r));
            bool bad = r.State != "ok" && r.State != "warn";
            if (bad && !j.IsRestore) m.Row("🔁 Coba lagi", "r:" + j.Id, "📄 Lihat log", "l:" + j.Id);
            else m.Row("📄 Lihat log", "l:" + j.Id, "📊 Status", "st");
            return m;
        }

        static BotMsg ProgressMsg(Job job, RunRecord rec, bool restore, string file)
        {
            var log = Store.ReadLog(rec.Id) ?? "";
            var lp = LogProgress.Parse(log);
            var seen = new List<string>(); var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!restore)
                foreach (var raw in log.Replace("\r", "").Split('\n'))
                {
                    if (raw.Length < 12) continue;
                    var rest = raw.Substring(10).TrimStart(); int sp = rest.IndexOf(' '); if (sp < 0) continue;
                    var level = rest.Substring(0, sp); var msg = rest.Substring(sp).Trim();
                    var mm = Regex.Match(msg, @"^([^:]+): Full →");
                    if (level == "INFO" && mm.Success)
                    {
                        var db = mm.Groups[1].Value.Trim();
                        if (!seen.Contains(db)) { if (seen.Count > 0) done.Add(seen[seen.Count - 1]); seen.Add(db); }
                    }
                    else if (level == "OK") foreach (var d in seen) if (msg.StartsWith(d + ":")) done.Add(d);
                }
            var all = job.AllDatabases ? seen : job.Databases.Concat(seen.Where(x => !job.Databases.Contains(x))).ToList();
            int overall;
            if (restore) overall = lp.Percent;
            else
            {
                int total = Math.Max(1, all.Count), dn = all.Count(d => done.Contains(d));
                bool inStep = seen.Count > dn && lp.Percent >= 0;
                overall = Math.Min(99, (int)Math.Round((dn + (inStep ? lp.Percent / 100.0 : 0)) * 100.0 / total));
            }
            var sb = new StringBuilder("⏳ <b>" + (restore ? "Restore " : (string.IsNullOrEmpty(rec.FileLabel) ? "Backup " : "Backup " + BackupFile.LabelText(rec.FileLabel) + " ")) + H(job.Name) + (overall >= 0 ? " · " + overall + "%" : "") + "</b>\n");
            if (overall >= 0) sb.Append("<code>" + Bar(overall) + "</code>\n");
            if (restore && !string.IsNullOrEmpty(file)) sb.Append("File: <code>" + H(file) + "</code> → <b>" + H(job.TargetDb) + "</b>\n");
            sb.Append("Langkah: " + H(Cut(string.IsNullOrEmpty(lp.Step) ? "Menyiapkan…" : lp.Step, 140)) + "\n");
            if (!restore && all.Count > 1) sb.Append(string.Join("  ", all.Take(12).Select(d => (done.Contains(d) ? "✅ " : seen.Contains(d) ? "⏳ " : "⚪ ") + H(d))) + "\n");
            if (lp.Errors + lp.Warnings > 0) sb.Append("⚠️ " + (lp.Errors > 0 ? lp.Errors + " kesalahan " : "") + (lp.Warnings > 0 ? lp.Warnings + " peringatan " : "") + "sejauh ini\n");
            var st = T(rec.Start);
            sb.Append("<i>Mulai " + (st == DateTime.MinValue ? "" : st.ToString("HH.mm")) + " · berjalan " + Dur(rec) + " · diperbarui otomatis</i>");
            return new BotMsg(sb.ToString());
        }

        // edits the "started" message with progress, then posts the result as a new message (so the phone notifies)
        void Track(string token, string chat, long msgId, Job job, Process p, string trigger, bool restore, string file)
        {
            if (string.IsNullOrEmpty(token)) return;   // simulation
            new Thread(() =>
            {
                try
                {
                    RunRecord rec = null; string last = null; var since = DateTime.Now;
                    while (!p.HasExited)
                    {
                        Thread.Sleep(3500);
                        if (rec == null) rec = Store.Runs(job.Id, 5).FirstOrDefault(x => x.Trigger == trigger && x.State == "run" && T(x.Start) >= since.AddMinutes(-1));
                        if (rec == null || msgId == 0) continue;
                        var m = ProgressMsg(job, rec, restore, file);
                        if (m.Html == last) continue;
                        try { Tg.Edit(token, chat, msgId, m); last = m.Html; } catch { }
                    }
                    p.WaitForExit();
                    var fin = rec != null ? (Store.LoadRun(rec.Id) ?? rec) : Store.Runs(job.Id, 5).FirstOrDefault(x => x.Trigger == trigger);
                    if (fin != null)
                    {
                        if (msgId != 0) try { Tg.Edit(token, chat, msgId, new BotMsg(Icon(fin.State) + " <b>" + (restore ? "Restore " : "Backup ") + H(job.Name) + "</b> selesai · " + Util.StateName(fin.State) + " (" + Dur(fin) + "). Ringkasan di bawah.")); } catch { }
                        if (!SameTarget(job, chat, token)) Deliver(token, chat, Result(job, fin));
                    }
                    Fire();
                }
                catch (Exception ex) { Program.LogError("bot track: " + ex.Message); }
            }) { IsBackground = true, Name = "bot-progress" }.Start();
        }

        // the job's own notification already goes to this chat with this bot: do not send the result twice
        static bool SameTarget(Job job, string chat, string token)
        {
            if (!job.TgEnabled || job.TgChat != chat || string.IsNullOrEmpty(job.TgToken)) return false;
            try { return Store.Unprotect(job.TgToken) == token; } catch { return false; }
        }
        void Deliver(string token, string chat, BotMsg m)
        {
            if (m == null || string.IsNullOrEmpty(token)) return;
            long id = 0;
            try { id = Tg.Send(token, chat, m); } catch (Exception ex) { Program.LogError("bot send: " + ex.Message); }
            if (m.AfterSend != null) try { m.AfterSend(id); } catch { }
        }

        // checks + launch a backup; returns the message that becomes the live progress message
        BotMsg StartBackup(string token, string chat, Job job, string label = null)
        {
            if (IsRunning(job.Id)) return new BotMsg("⏳ Job " + H(job.Name) + " sedang berjalan.").Row("📦 Lihat job", "j:" + job.Id);
            var err = Engine.Validate(job); if (err != null) return new BotMsg("Tidak bisa dijalankan: " + H(err)).Row("📦 Lihat job", "j:" + job.Id);
            var p = Engine.Launch(job, "full", "telegram", null, null, label);
            Fire();
            var m = new BotMsg("⏳ <b>" + H(BackupName(label)) + " job " + H(job.Name) + " dimulai</b> di " + H(Environment.MachineName) + ".\nProgres tampil di pesan ini; hasil dikirim setelah selesai.");
            m.AfterSend = id => Track(token, chat, id, job, p, "telegram", false, null);
            return m;
        }

        // ---------------- typed commands ----------------
        BotMsg Command(string token, string chat, string text)
        {
            var parts = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return Menu();
            var cmd = parts[0].ToLowerInvariant(); int at = cmd.IndexOf('@'); if (at > 0) cmd = cmd.Substring(0, at);
            var jobs = Store.Jobs().Where(j => !j.IsRestore).ToList();
            var rjobs = Store.Jobs().Where(j => j.IsRestore).ToList();
            Func<string, Job> findR = key =>
            {
                int n; if (int.TryParse(key, out n) && n >= 1 && n <= rjobs.Count) return rjobs[n - 1];
                return rjobs.FirstOrDefault(j => j.Name.Equals(key, StringComparison.CurrentCultureIgnoreCase));
            };
            Func<string, Job> find = key =>
            {
                int n; if (int.TryParse(key, out n) && n >= 1 && n <= jobs.Count) return jobs[n - 1];
                return jobs.FirstOrDefault(j => j.Name.Equals(key, StringComparison.CurrentCultureIgnoreCase));
            };
            switch (cmd)
            {
                case "/start": case "/menu": return Menu();
                case "/help": return Help();
                case "/status": return StatusMsg();
                case "/jobs": return BackupList();
                case "/backup":
                    {
                        if (parts.Length < 2) return BackupList();
                        var job = find(parts[1]); if (job == null) return new BotMsg("Job tidak ditemukan.").Row("💾 Daftar job", "bl");
                        string lbl = null;
                        if (parts.Length > 2) { lbl = LabelOf(parts[2]); if (lbl == null) return new BotMsg("Kode tidak dikenal. Pakai /backup " + H(parts[1]) + " (Backup), /backup " + H(parts[1]) + " bc (Before Closing) atau /backup " + H(parts[1]) + " ac (After Closing)."); }
                        return StartBackup(token, chat, job, lbl);
                    }
                case "/restorejobs": return RestoreList();
                case "/restore":
                    {
                        if (parts.Length < 2) return RestoreList();
                        var job = findR(parts[1]); if (job == null) return new BotMsg("Job restore tidak ditemukan.").Row("♻️ Daftar restore", "rl");
                        if (parts.Length < 3) return RestoreFiles(job, rjobs.IndexOf(job) + 1);
                        int k; if (!int.TryParse(parts[2], out k)) return new BotMsg("Nomor file harus angka.");
                        return RestoreConfirm(chat, job, k);
                    }
                case "/konfirmasi":
                    {
                        Pending pd;
                        lock (pending) { if (!pending.TryGetValue(chat, out pd)) pd = null; pending.Remove(chat); }
                        if (pd == null || pd.Expires < DateTime.UtcNow) return new BotMsg("Tidak ada restore yang menunggu atau waktunya habis. Ulangi /restore.");
                        if (parts.Length < 2 || parts[1] != pd.Code) return new BotMsg("Kode salah. Restore dibatalkan, ulangi /restore.");
                        // faktor kedua: PIN panel, yang tidak pernah muncul di chat (melindungi bila akun Telegram diambil alih)
                        if (LockedOut("tg:" + chat)) return new BotMsg("Terlalu banyak PIN salah. Tunggu 10 menit.");
                        if (parts.Length < 3 || !Util.PinOk(cfg, parts[2])) { Fail("tg:" + chat); return new BotMsg("PIN salah atau belum diketik. Restore dibatalkan, ulangi /restore."); }
                        var job = Store.LoadJob(pd.JobId); if (job == null) return new BotMsg("Job restore sudah dihapus.");
                        Process proc;
                        var err = StartRestore(job, pd.File, "telegram", null, out proc);
                        if (err != null) return new BotMsg("Tidak bisa dijalankan: " + H(err));
                        var file = pd.File;
                        var m = new BotMsg("⏳ <b>Restore " + H(file) + " → " + H(job.TargetDb) + " dimulai.</b>\nProgres tampil di pesan ini; hasil dikirim setelah selesai.");
                        m.AfterSend = id => Track(token, chat, id, job, proc, "telegram", true, file);
                        return m;
                    }
                case "/log":
                    {
                        if (parts.Length < 2) return LogList();
                        var job = find(parts[1]); if (job == null) return new BotMsg("Job tidak ditemukan.");
                        return LogOf(job);
                    }
                default:
                    return new BotMsg("Perintah tidak dikenal. Ketuk tombol di bawah atau ketik /help.").Row("🏠 Menu", "m", "❓ Bantuan", "hp");
            }
        }

        // ---------------- buttons ----------------
        BotReply Callback(string token, string chat, string data)
        {
            var r = new BotReply();
            var p = (data ?? "").Split(':');
            Func<string, Job> job = id => Store.LoadJob(id);
            switch (p[0])
            {
                case "m": r.Edit = Menu(); break;
                case "st": r.Edit = StatusMsg(); r.Toast = "Diperbarui " + DateTime.Now.ToString("HH.mm.ss"); break;
                case "bl": r.Edit = BackupList(); break;
                case "rl": r.Edit = RestoreList(); break;
                case "lg": r.Edit = LogList(); break;
                case "hp": r.Edit = Help(); break;
                case "j": { var j = p.Length > 1 ? job(p[1]) : null; if (j == null) { r.Toast = "Job tidak ditemukan."; r.Edit = BackupList(); } else r.Edit = JobCard(j); break; }
                case "r": { var j = p.Length > 1 ? job(p[1]) : null; if (j == null) r.Toast = "Job tidak ditemukan."; else r.Edit = ConfirmRun(j); break; }
                case "go":
                    {
                        var j = p.Length > 1 ? job(p[1]) : null;
                        if (j == null) { r.Toast = "Job tidak ditemukan."; break; }
                        if (IsRunning(j.Id)) { r.Toast = "Job ini sedang berjalan."; r.Edit = JobCard(j); break; }
                        var lbl = LabelOf(p.Length > 2 ? p[2] : null);
                        r.Edit = new BotMsg("▶️ " + H(BackupName(lbl)) + " <b>" + H(j.Name) + "</b> dijalankan pukul " + DateTime.Now.ToString("HH.mm") + " di " + H(Environment.MachineName) + ".");
                        r.Send.Add(StartBackup(token, chat, j, lbl)); r.Toast = BackupName(lbl) + " dimulai";
                        break;
                    }
                case "l": { var j = p.Length > 1 ? job(p[1]) : null; if (j == null) r.Toast = "Job tidak ditemukan."; else { r.Edit = LogOf(j); r.Toast = "Log " + DateTime.Now.ToString("HH.mm.ss"); } break; }
                case "rj":
                    {
                        var j = p.Length > 1 ? job(p[1]) : null; if (j == null || !j.IsRestore) { r.Toast = "Job restore tidak ditemukan."; break; }
                        var rj = Store.Jobs().Where(x => x.IsRestore).ToList();
                        r.Edit = RestoreFiles(j, rj.FindIndex(x => x.Id == j.Id) + 1); break;
                    }
                case "rf":
                    {
                        var j = p.Length > 1 ? job(p[1]) : null; int k;
                        if (j == null || !j.IsRestore || p.Length < 3 || !int.TryParse(p[2], out k)) { r.Toast = "Pilihan tidak valid."; break; }
                        r.Send.Add(RestoreConfirm(chat, j, k)); r.Toast = "Ketik kode konfirmasi";
                        break;
                    }
                default: r.Toast = "Tombol tidak dikenal."; break;
            }
            return r;
        }
    }
}
