// SQLBackupRestore - remote control from a phone: LAN web panel + Telegram bot commands
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace SQLBackupRestore
{
    // A phone/browser/Telegram chat that talks to this PC (shown in Akses dari HP -> Perangkat terhubung)
    public class DeviceInfo
    {
        public string Via, Name, Address, Detail;
        public string Kind, Key;       // web | web-blocked | telegram ; ip or chat id (for the disconnect buttons)
        public DateTime First, Last;   // local time; Last = MinValue -> never seen
        public bool Online, Denied;
    }

    public partial class RemoteService
    {
        TcpListener listener;
        Thread webThread, botThread;
        volatile bool stopping;
        class WebSession { public DateTime Expires, Login, Last; public string Ip, Agent, Host; }
        readonly Dictionary<string, WebSession> sessions = new Dictionary<string, WebSession>();
        class ChatSeen { public string Chat, Name, LastCmd; public DateTime First, Last; public bool Allowed; }
        readonly Dictionary<string, ChatSeen> chats = new Dictionary<string, ChatSeen>();
        readonly Dictionary<string, List<DateTime>> failures = new Dictionary<string, List<DateTime>>();
        AppSettings cfg;
        public string Status = "";
        public event Action Changed;
        // tests: run bot commands without Telegram ("{code}" = last confirmation code)
        public List<string> Simulate(IEnumerable<string> commands)
        {
            cfg = Store.Settings(); var outp = new List<string>(); string code = "";
            foreach (var c in commands)
            {
                SeenChat("sim", "Simulasi (--bot-sim)", c, true);
                string reply;
                if (c.StartsWith("#prog:"))   // tests: live progress text of a run (#prog:<jobId>:<runId>)
                {
                    var q = c.Split(':'); var pj = Store.LoadJob(q[1]); var pr = Store.LoadRun(q[2]);
                    reply = pj == null || pr == null ? "?" : q.Length > 3 ? Result(pj, pr).Html : ProgressMsg(pj, pr, pr.Kind == "restore", null).Html;
                }
                else if (c.StartsWith("#"))   // tests: press an inline button (callback data)
                {
                    var br = Callback("", "sim", c.Substring(1));
                    reply = (br.Edit != null ? br.Edit.Plain() : "") + string.Concat(br.Send.Select(x => "\n--\n" + x.Plain())) + (br.Toast != null ? "\n(toast: " + br.Toast + ")" : "");
                    if (Environment.GetEnvironmentVariable("SQLBACKUPRESTORE_BOT_HTML") == "1") reply += "\n@@HTML@@" + (br.Edit != null ? br.Edit.Html : "") + string.Concat(br.Send.Select(x => "@@HTML@@" + x.Html));
                }
                else
                {
                    var msg = Command("", "sim", c.Replace("{code}", code));
                    reply = msg == null ? "" : msg.Plain();
                    if (msg != null && Environment.GetEnvironmentVariable("SQLBACKUPRESTORE_BOT_HTML") == "1") reply += "\n@@HTML@@" + msg.Html;
                }
                var m = System.Text.RegularExpressions.Regex.Match(reply, @"/konfirmasi (\d{6})"); if (m.Success) code = m.Groups[1].Value;
                outp.Add(reply);
            }
            return outp;
        }

        public void Start(AppSettings s)
        {
            Stop();
            cfg = s; stopping = false; Status = "";
            if (s.WebEnabled && !string.IsNullOrEmpty(s.PinHash))
            {
                try
                {
                    var bindEnv = Environment.GetEnvironmentVariable("SQLBACKUPRESTORE_BIND");
                    listener = new TcpListener(string.IsNullOrEmpty(bindEnv) ? IPAddress.Any : IPAddress.Parse(bindEnv), s.WebPort);
                    listener.Start();
                    webThread = new Thread(WebLoop) { IsBackground = true, Name = "web" }; webThread.Start();
                    Status = "Panel web aktif di port " + s.WebPort + ".";
                }
                catch (Exception ex) { Status = "Panel web gagal dibuka: " + ex.Message; listener = null; }
            }
            if (s.BotEnabled && !string.IsNullOrEmpty(s.BotToken))
            {
                botThread = new Thread(BotLoop) { IsBackground = true, Name = "bot" }; botThread.Start();
                Status += (Status.Length > 0 ? " " : "") + "Bot Telegram aktif.";
            }
        }
        public void Stop()
        {
            stopping = true;
            try { if (listener != null) listener.Stop(); } catch { }
            listener = null;
        }
        void Fire() { var h = Changed; if (h != null) try { h(); } catch { } }

        public static List<string> LocalUrls(int port)
        {
            var list = new List<string>();
            try
            {
                foreach (var ip in Dns.GetHostAddresses(Dns.GetHostName()))
                    if (ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip)) list.Add("http://" + ip + ":" + port);
            }
            catch { }
            if (list.Count == 0) list.Add("http://localhost:" + port);
            return list;
        }

        // ---------------- Web ----------------
        void WebLoop()
        {
            while (!stopping)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); } catch { if (stopping) return; Thread.Sleep(200); continue; }
                // batasi koneksi bersamaan agar koneksi lambat tidak menghabiskan thread
                if (!slots.Wait(0)) { try { c.Close(); } catch { } continue; }
                ThreadPool.QueueUserWorkItem(_ => { try { Handle(c); } catch { } finally { try { c.Close(); } catch { } slots.Release(); } });
            }
        }

        readonly SemaphoreSlim slots = new SemaphoreSlim(16);
        readonly List<DateTime> allFailures = new List<DateTime>();
        class Req { public string Method, Path, Query, Body, Ip; public Dictionary<string, string> H = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); }

        static Req Parse(NetworkStream ns)
        {
            var buf = new MemoryStream(); var one = new byte[1]; int crlf = 0;
            var deadline = DateTime.UtcNow.AddSeconds(15);   // batas total per permintaan (bukan per byte)
            while (buf.Length < 16384)
            {
                if (DateTime.UtcNow > deadline) return null;
                int n = ns.Read(one, 0, 1); if (n <= 0) return null;
                buf.WriteByte(one[0]);
                crlf = (one[0] == '\r' || one[0] == '\n') ? crlf + 1 : 0;
                if (crlf == 4) break;
            }
            var head = Encoding.UTF8.GetString(buf.ToArray()).Split(new[] { "\r\n" }, StringSplitOptions.None);
            var first = head[0].Split(' '); if (first.Length < 2) return null;
            var r = new Req { Method = first[0], Path = first[1], Query = "" };
            int q = r.Path.IndexOf('?'); if (q >= 0) { r.Query = r.Path.Substring(q + 1); r.Path = r.Path.Substring(0, q); }
            foreach (var l in head.Skip(1)) { int i = l.IndexOf(':'); if (i > 0) r.H[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim(); }
            int len; string cl;
            if (r.H.TryGetValue("Content-Length", out cl) && int.TryParse(cl, out len) && len > 0)
            {
                if (len > 65536) return null;
                var body = new byte[len]; int got = 0;
                while (got < len) { if (DateTime.UtcNow > deadline) return null; int n = ns.Read(body, got, len - got); if (n <= 0) break; got += n; }
                if (got < len) return null;   // body terpotong tidak diproses
                r.Body = Encoding.UTF8.GetString(body, 0, got);
            }
            return r;
        }

        static void Send(NetworkStream ns, int code, string type, string body, string extraHeaders)
        {
            var b = Encoding.UTF8.GetBytes(body ?? "");
            var h = "HTTP/1.1 " + code + " " + (code == 200 ? "OK" : code == 401 ? "Unauthorized" : code == 403 ? "Forbidden" : code == 404 ? "Not Found" : code == 429 ? "Too Many Requests" : "Error") + "\r\n" +
                    "Content-Type: " + type + "; charset=utf-8\r\nContent-Length: " + b.Length + "\r\nConnection: close\r\nCache-Control: no-store\r\n" +
                    "X-Content-Type-Options: nosniff\r\nX-Frame-Options: DENY\r\nReferrer-Policy: no-referrer\r\n" +
                    "Content-Security-Policy: default-src 'self'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src data:\r\n" + (extraHeaders ?? "") + "\r\n";
            var hb = Encoding.ASCII.GetBytes(h);
            ns.Write(hb, 0, hb.Length); ns.Write(b, 0, b.Length);
        }
        static string Field(string json, string key)
        {
            try { var d = Json.Parse(json ?? "{}") as Dictionary<string, object>; object v; return d != null && d.TryGetValue(key, out v) && v != null ? Convert.ToString(v) : ""; }
            catch { return ""; }
        }

        bool Authed(Req r, out string token)
        {
            token = null;
            string ck; if (!r.H.TryGetValue("Cookie", out ck)) return false;
            foreach (var part in ck.Split(';'))
            {
                var kv = part.Trim(); if (!kv.StartsWith("hsb=")) continue;
                var tok = kv.Substring(4);
                lock (sessions)
                {
                    WebSession ws;
                    if (sessions.TryGetValue(tok, out ws) && ws.Expires > DateTime.UtcNow)
                    {
                        ws.Expires = DateTime.UtcNow.AddHours(8); ws.Last = DateTime.Now; ws.Ip = r.Ip;
                        string ua; if (r.H.TryGetValue("User-Agent", out ua)) ws.Agent = ua;
                        token = tok; return true;
                    }
                }
            }
            return false;
        }
        // 5 salah per perangkat per 10 menit, dan 20 salah dari semua perangkat per jam (mencegah tebak PIN dari banyak IP)
        bool LockedOut(string ip)
        {
            lock (failures)
            {
                allFailures.RemoveAll(t => t < DateTime.UtcNow.AddHours(-1));
                if (allFailures.Count >= 20) return true;
                foreach (var k in failures.Keys.ToList()) { failures[k].RemoveAll(t => t < DateTime.UtcNow.AddMinutes(-10)); if (failures[k].Count == 0) failures.Remove(k); }
                List<DateTime> l; return failures.TryGetValue(ip, out l) && l.Count >= 5;
            }
        }
        void Fail(string ip) { lock (failures) { List<DateTime> l; if (!failures.TryGetValue(ip, out l)) failures[ip] = l = new List<DateTime>(); l.Add(DateTime.UtcNow); allFailures.Add(DateTime.UtcNow); } }
        const string TailscaleOnly = "Restore dari HP hanya lewat Tailscale/NetBird (VPN terenkripsi). Lewat Wi-Fi kantor panel hanya untuk status dan backup.";

        void Handle(TcpClient c)
        {
            c.ReceiveTimeout = 10000; c.SendTimeout = 10000;
            var ns = c.GetStream();
            var ep = (IPEndPoint)c.Client.RemoteEndPoint;
            if (!cfg.WebAllowPublic && !Util.IsPrivate(ep.Address)) { Send(ns, 403, "text/plain", "Hanya jaringan lokal/VPN.", null); return; }
            var r = Parse(ns); if (r == null) return;
            if (Blocked().Contains(ep.Address.ToString())) { Send(ns, 403, "text/plain; charset=utf-8", "Perangkat ini diblokir oleh admin SQLBackupRestore.", null); return; }
            r.Ip = ep.Address.ToString();
            bool secure = Util.IsTailscale(ep.Address);
            if (r.Method == "GET" && (r.Path == "/" || r.Path == "/index.html")) { Send(ns, 200, "text/html", WebPage.Render(), null); return; }
            if (r.Method == "GET" && r.Path == "/manifest.json") { Send(ns, 200, "application/json", WebPage.Manifest(), null); return; }
            if (!r.Path.StartsWith("/api/")) { Send(ns, 404, "text/plain", "Tidak ada.", null); return; }
            // CSRF guard: API calls must carry the custom header (cannot be sent cross-site without CORS)
            string hx; if (!r.H.TryGetValue("X-HSB", out hx) || hx != "1") { Send(ns, 403, "application/json", "{\"error\":\"header\"}", null); return; }
            if (r.Path == "/api/login" && r.Method == "POST")
            {
                if (LockedOut(r.Ip)) { Send(ns, 429, "application/json", "{\"error\":\"Terlalu banyak percobaan. Tunggu 10 menit.\"}", null); return; }
                var pin = Field(r.Body, "pin");
                bool ok = Util.PinOk(cfg, pin);
                if (!ok) { Fail(r.Ip); Thread.Sleep(800); Send(ns, 401, "application/json", "{\"error\":\"PIN salah.\"}", null); return; }
                var tok = Util.RandomHex(24);
                string agent; r.H.TryGetValue("User-Agent", out agent);
                var sess = new WebSession { Expires = DateTime.UtcNow.AddHours(8), Login = DateTime.Now, Last = DateTime.Now, Ip = r.Ip, Agent = agent ?? "" };
                lock (sessions)
                {
                    foreach (var k in sessions.Where(x => x.Value.Expires <= DateTime.UtcNow).Select(x => x.Key).ToList()) sessions.Remove(k);
                    sessions[tok] = sess;
                }
                var ipForDns = r.Ip;
                ThreadPool.QueueUserWorkItem(_ => { try { var he = Dns.GetHostEntry(ipForDns); if (he != null && he.HostName != ipForDns) sess.Host = he.HostName; Fire(); } catch { } });
                Fire();
                Send(ns, 200, "application/json", "{\"ok\":true}", "Set-Cookie: hsb=" + tok + "; HttpOnly; SameSite=Strict; Path=/; Max-Age=28800\r\n");
                return;
            }
            string sessTok;
            if (!Authed(r, out sessTok)) { Send(ns, 401, "application/json", "{\"error\":\"login\"}", null); return; }
            if (r.Path == "/api/logout") { lock (sessions) sessions.Remove(sessTok); Fire(); }
            if (r.Path == "/api/logout") { Send(ns, 200, "application/json", "{\"ok\":true}", "Set-Cookie: hsb=; Max-Age=0; Path=/\r\n"); return; }
            if (r.Path == "/api/state" && r.Method == "GET") { Send(ns, 200, "application/json", StateJson(secure), null); return; }
            if (r.Path == "/api/log" && r.Method == "GET")
            {
                var id = r.Query.StartsWith("id=") ? Uri.UnescapeDataString(r.Query.Substring(3)) : "";
                var rec = Store.LoadRun(id);
                Send(ns, 200, "application/json", rec == null ? "{\"error\":\"tidak ada\"}" : "{\"log\":" + Json.Esc(Store.ReadLog(id)) + ",\"state\":" + Json.Esc(rec.State) + "}", null);
                return;
            }
            if (r.Path == "/api/points" && r.Method == "GET")
            {
                var id = r.Query.StartsWith("id=") ? Uri.UnescapeDataString(r.Query.Substring(3)) : "";
                var job = Store.LoadJob(id);
                if (job == null || !job.IsRestore) { Send(ns, 404, "application/json", "{\"error\":\"Job restore tidak ditemukan.\"}", null); return; }
                if (!secure) { Send(ns, 403, "application/json", "{\"error\":" + Json.Esc(TailscaleOnly) + "}", null); return; }
                try
                {
                    var pts = Points(job, 40);
                    Send(ns, 200, "application/json", "{\"points\":[" + string.Join(",", pts.Select(f => "{\"file\":" + Json.Esc(f.Name) + ",\"time\":" + Json.Esc(f.Time.ToString("s")) + ",\"db\":" + Json.Esc(f.Db) +
                        ",\"kind\":" + Json.Esc(Util.ModeName(f.Kind)) + ",\"size\":" + Json.Esc(f.Size > 0 ? Util.Size(f.Size) : "") + ",\"enc\":" + (f.Enc ? "true" : "false") + ",\"foreign\":" + (f.Foreign ? "true" : "false") + "}")) + "]}", null);
                }
                catch (Exception ex) { Send(ns, 200, "application/json", "{\"error\":" + Json.Esc("Sumber backup tidak terbaca: " + ex.Message) + "}", null); }
                return;
            }
            if (r.Path == "/api/restore" && r.Method == "POST")
            {
                // destructive: needs the typed word AND the PIN again (a stolen/forgotten open session is not enough)
                if (!secure) { Send(ns, 403, "application/json", "{\"error\":" + Json.Esc(TailscaleOnly) + "}", null); return; }
                if (LockedOut(r.Ip)) { Send(ns, 429, "application/json", "{\"error\":\"Terlalu banyak percobaan. Tunggu 10 menit.\"}", null); return; }
                var job = Store.LoadJob(Field(r.Body, "id")); var file = Field(r.Body, "file");
                if (job == null || !job.IsRestore) { Send(ns, 404, "application/json", "{\"error\":\"Job restore tidak ditemukan.\"}", null); return; }
                if (!string.Equals(Field(r.Body, "confirm").Trim(), "Konfirmasi", StringComparison.OrdinalIgnoreCase)) { Send(ns, 200, "application/json", "{\"error\":\"Ketik kata Konfirmasi.\"}", null); return; }
                var pin = Field(r.Body, "pin");
                if (!Util.PinOk(cfg, pin)) { Fail(r.Ip); Thread.Sleep(800); Send(ns, 200, "application/json", "{\"error\":\"PIN salah.\"}", null); return; }
                string err = StartRestore(job, file, "web", null);
                Send(ns, 200, "application/json", err == null ? "{\"ok\":true}" : "{\"error\":" + Json.Esc(err) + "}", null);
                return;
            }
            if (r.Path == "/api/run" && r.Method == "POST")
            {
                var job = Store.LoadJob(Field(r.Body, "id"));
                var type = Field(r.Body, "type");
                if (job == null || job.IsRestore) { Send(ns, 404, "application/json", "{\"error\":\"Job backup tidak ditemukan. Restore hanya dari aplikasi desktop.\"}", null); return; }
                type = "full";
                if (IsRunning(job.Id)) { Send(ns, 200, "application/json", "{\"error\":\"Job ini sedang berjalan.\"}", null); return; }
                var err = Engine.Validate(job);
                if (err != null) { Send(ns, 200, "application/json", "{\"error\":" + Json.Esc(err) + "}", null); return; }
                Engine.Launch(job, type, "web", null);
                Fire();
                Send(ns, 200, "application/json", "{\"ok\":true}", null);
                return;
            }
            Send(ns, 404, "application/json", "{\"error\":\"rute\"}", null);
        }

        static bool IsRunning(string jobId) { return Store.Runs(jobId, 3).Any(x => x.State == "run"); }

        // backup files a restore job can use, newest first (same list as the desktop "Titik restore" dialog)
        static List<BackupFile> Points(Job j, int max)
        {
            var list = Transfer.List(j.Source, true);
            if (list.Any(x => x.Foreign && x.Plain)) { try { using (var s = new Sql(j, null)) Engine.ResolveHeaders(s, j, list, null); } catch { } }
            var db = Util.SafeName(j.SourceDb ?? "");
            var mine = db.Length > 0 ? list.Where(f => string.Equals(f.Db, db, StringComparison.OrdinalIgnoreCase)).ToList() : list;
            if (mine.Count == 0) mine = list;
            return mine.OrderByDescending(f => f.Time).Take(max).ToList();
        }

        // checks + launch; null = started
        string StartRestore(Job job, string file, string trigger, Action<RunRecord> done)
        {
            System.Diagnostics.Process p; return StartRestore(job, file, trigger, done, out p);
        }
        string StartRestore(Job job, string file, string trigger, Action<RunRecord> done, out System.Diagnostics.Process proc)
        {
            proc = null;
            if (IsRunning(job.Id)) return "Job ini sedang berjalan.";
            var err = Engine.Validate(job); if (err != null) return err;
            if (string.IsNullOrEmpty(file)) return "Pilih file backup.";
            List<BackupFile> pts;
            try { pts = Transfer.List(job.Source, true); } catch (Exception ex) { return "Sumber backup tidak terbaca: " + ex.Message; }
            if (!pts.Any(f => f.Name == file)) return "File " + file + " tidak ada di sumber backup.";
            var p = Engine.Launch(job, null, trigger, file);
            proc = p;
            Fire();
            var jobId = job.Id;
            new Thread(() =>
            {
                try
                {
                    p.WaitForExit();
                    var rec = Store.Runs(jobId, 5).FirstOrDefault(x => x.Trigger == trigger);
                    if (rec != null && done != null) done(rec);
                    Fire();
                }
                catch { }
            }) { IsBackground = true }.Start();
            return null;
        }

        static string RestoreJobJson(Job j, List<RunRecord> runs)
        {
            var last = runs.FirstOrDefault(x => x.JobId == j.Id);
            return "{\"id\":" + Json.Esc(j.Id) + ",\"name\":" + Json.Esc(j.Name) + ",\"server\":" + Json.Esc(j.Server) + ",\"target\":" + Json.Esc(j.TargetDb) +
                   ",\"overwrite\":" + (j.Overwrite ? "true" : "false") + ",\"safety\":" + (j.SafetyBackup ? "true" : "false") + ",\"source\":" + Json.Esc(j.Source == null ? "" : j.Source.Label()) +
                   ",\"sourceDb\":" + Json.Esc(j.SourceDb) + ",\"last\":" + (last == null ? "null" : RunJson(last)) + "}";
        }

        static string StateJson(bool secure)
        {
            var all = Store.Jobs();
            var jobs = all.Where(j => !j.IsRestore).ToList();
            var runs = Store.Runs(null, 30);
            var sb = new StringBuilder("{\"host\":" + Json.Esc(Environment.MachineName) + ",\"secure\":" + (secure ? "true" : "false") + ",\"restores\":[" + string.Join(",", all.Where(j => j.IsRestore).Select(j => RestoreJobJson(j, runs))) + "],\"jobs\":[");
            bool first = true;
            foreach (var j in jobs)
            {
                if (!first) sb.Append(','); first = false;
                var last = runs.FirstOrDefault(x => x.JobId == j.Id);
                sb.Append("{\"id\":" + Json.Esc(j.Id) + ",\"name\":" + Json.Esc(j.Name) + ",\"server\":" + Json.Esc(j.Server) +
                    ",\"dbs\":" + Json.Esc(j.AllDatabases ? "Semua database pengguna" : string.Join(", ", j.Databases)) +
                    ",\"sched\":" + Json.Esc(j.Scheduled ? (j.FullFreq == "weekly" ? "Mingguan " : j.FullFreq == "hourly" ? "Tiap " + j.FullHours + " jam" : "Harian ") + (j.FullFreq == "hourly" ? "" : j.FullTime) : "Tanpa jadwal") +
                    ",\"last\":" + (last == null ? "null" : RunJson(last)) + "}");
            }
            sb.Append("],\"runs\":[");
            sb.Append(string.Join(",", runs.Take(15).Select(RunJson)));
            sb.Append("]}");
            return sb.ToString();
        }
        static string RunJson(RunRecord r)
        {
            return "{\"id\":" + Json.Esc(r.Id) + ",\"job\":" + Json.Esc(r.JobName) + ",\"type\":" + Json.Esc(Util.ModeName(r.Type)) + ",\"state\":" + Json.Esc(r.State) +
                   ",\"stateName\":" + Json.Esc(Util.StateName(r.State)) + ",\"start\":" + Json.Esc(r.Start) + ",\"size\":" + Json.Esc(Util.Size(r.Bytes)) + ",\"trigger\":" + Json.Esc(Util.TriggerName(r.Trigger)) + "}";
        }

        // ---------------- Telegram bot ----------------
        void BotLoop()
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
            string token;
            try { token = Store.Unprotect(cfg.BotToken); } catch (Exception ex) { Status = ex.Message; Fire(); return; }
            HashSet<string> allowed;
            long offset = 0; int backoff = 2;
            Tg.SetCommands(token);
            while (!stopping)
            {
                // re-read every poll: "Putuskan"/"Izinkan" in Akses dari HP takes effect immediately
                allowed = new HashSet<string>((cfg.BotChats ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()));
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create("https://api.telegram.org/bot" + token + "/getUpdates?timeout=25&offset=" + offset);
                    req.Timeout = 40000; req.ReadWriteTimeout = 40000;
                    string text;
                    using (var resp = req.GetResponse()) using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) text = sr.ReadToEnd();
                    var root = Json.Parse(text) as Dictionary<string, object>;
                    var result = root != null && root.ContainsKey("result") ? root["result"] as object[] : null;
                    if (result != null)
                        foreach (Dictionary<string, object> u in result)
                        {
                            offset = Math.Max(offset, Convert.ToInt64(u["update_id"]) + 1);
                            if (u.ContainsKey("callback_query")) { OnButton(token, allowed, u["callback_query"] as Dictionary<string, object>); continue; }
                            if (!u.ContainsKey("message")) continue;
                            var m = u["message"] as Dictionary<string, object>;
                            if (m == null || !m.ContainsKey("text")) continue;
                            var chat = Convert.ToString(((Dictionary<string, object>)m["chat"])["id"]);
                            var t = Convert.ToString(m["text"]).Trim();
                            bool okChat = Allowed(allowed, chat, m);
                            SeenChat(chat, ChatName(m), t.StartsWith("/konfirmasi", StringComparison.OrdinalIgnoreCase) ? "/konfirmasi ***" : t, okChat);
                            // pesan berisi PIN dihapus dari chat setelah dibaca
                            if (okChat && t.StartsWith("/konfirmasi", StringComparison.OrdinalIgnoreCase) && m.ContainsKey("message_id"))
                                try { Tg.Delete(token, chat, Convert.ToInt64(m["message_id"])); } catch { }
                            BotMsg reply;
                            try { reply = okChat ? Command(token, chat, t) : new BotMsg("Chat ID " + chat + " belum diizinkan. Tambahkan ID ini di SQLBackupRestore → Pengaturan → Akses dari HP."); }
                            catch (Exception ex) { reply = new BotMsg("Kesalahan: " + Tg.H(ex.Message)); }
                            Deliver(token, chat, reply);
                        }
                    backoff = 2;
                }
                catch (Exception ex)
                {
                    if (stopping) return;
                    var we = ex as WebException; var hr = we != null ? we.Response as HttpWebResponse : null;
                    if (hr != null && (int)hr.StatusCode == 401) { Status = "Token bot Telegram ditolak."; Fire(); return; }
                    if (hr != null && (int)hr.StatusCode == 409) Status = "Bot Telegram dipakai aplikasi lain (409). Gunakan bot khusus.";
                    Thread.Sleep(TimeSpan.FromSeconds(backoff)); backoff = Math.Min(backoff * 2, 60);
                }
            }
        }

        // Hanya chat pribadi (ID positif) yang diizinkan, dan pengirimnya harus pemilik chat itu (grup ditolak).
        static bool Allowed(HashSet<string> allowed, string chat, Dictionary<string, object> m)
        {
            if (!allowed.Contains(chat) || chat.StartsWith("-")) return false;
            var from = m.ContainsKey("from") ? m["from"] as Dictionary<string, object> : null;
            return from != null && from.ContainsKey("id") && Convert.ToString(from["id"]) == chat;
        }
        void OnButton(string token, HashSet<string> allowed, Dictionary<string, object> cq)
        {
            if (cq == null) return;
            var cid = Convert.ToString(cq["id"]);
            var data = cq.ContainsKey("data") ? Convert.ToString(cq["data"]) : "";
            var msg = cq.ContainsKey("message") ? cq["message"] as Dictionary<string, object> : null;
            if (msg == null) { Tg.Answer(token, cid, null); return; }
            var chat = Convert.ToString(((Dictionary<string, object>)msg["chat"])["id"]);
            long mid = Convert.ToInt64(msg["message_id"]);
            bool ok = Allowed(allowed, chat, cq);
            SeenChat(chat, ChatName(cq), "[" + data.Split(':')[0] + "]", ok);
            if (!ok) { Tg.Answer(token, cid, "Chat ini belum diizinkan."); return; }
            BotReply r;
            try { r = Callback(token, chat, data); }
            catch (Exception ex) { r = new BotReply { Toast = "Kesalahan: " + ex.Message }; }
            Tg.Answer(token, cid, r.Toast);
            if (r.Edit != null) try { Tg.Edit(token, chat, mid, r.Edit); } catch (Exception ex) { Program.LogError("bot edit: " + ex.Message); }
            foreach (var m in r.Send) Deliver(token, chat, m);
        }

        // ---------------- connected devices ----------------
        static string ChatName(Dictionary<string, object> m)
        {
            try
            {
                var who = (m.ContainsKey("from") ? m["from"] : m["chat"]) as Dictionary<string, object>;
                if (who == null) return "";
                Func<string, string> f = k => who.ContainsKey(k) && who[k] != null ? Convert.ToString(who[k]) : "";
                var n = (f("first_name") + " " + f("last_name")).Trim();
                if (f("username").Length > 0) n += (n.Length > 0 ? " " : "") + "@" + f("username");
                if (n.Length == 0) n = f("title");
                return n;
            }
            catch { return ""; }
        }
        void SeenChat(string chat, string name, string text, bool allowedChat)
        {
            var cmd = (text ?? "").Split(' ')[0];
            if (cmd.Length > 24) cmd = cmd.Substring(0, 24);
            lock (chats)
            {
                ChatSeen c; if (!chats.TryGetValue(chat, out c)) chats[chat] = c = new ChatSeen { Chat = chat, First = DateTime.Now };
                if (!string.IsNullOrEmpty(name)) c.Name = name;
                c.Last = DateTime.Now; c.LastCmd = cmd; c.Allowed = allowedChat;
            }
            Fire();
        }
        // "HP Android · Chrome", "iPhone · Safari", "Windows · Edge"
        public static string DeviceName(string ua)
        {
            ua = ua ?? "";
            string dev, br;
            var am = System.Text.RegularExpressions.Regex.Match(ua, @"Android[^;)]*;\s*([^;)]+)");
            if (ua.Contains("iPhone")) dev = "iPhone";
            else if (ua.Contains("iPad")) dev = "iPad";
            else if (ua.Contains("Android"))
            {
                var model = am.Success ? am.Groups[1].Value.Trim() : "";
                if (model.StartsWith("wv")) model = "";
                model = System.Text.RegularExpressions.Regex.Replace(model, @"\s*Build/.*$", "");
                dev = "HP Android" + (model.Length > 1 && model != "K" ? " " + model : "");
            }
            else if (ua.Contains("Windows")) dev = "PC Windows";
            else if (ua.Contains("Macintosh")) dev = "Mac";
            else if (ua.Contains("Linux")) dev = "Linux";
            else dev = ua.Length == 0 ? "Perangkat tidak dikenal" : "Browser";
            if (ua.Contains("SamsungBrowser")) br = "Samsung Internet";
            else if (ua.Contains("EdgA") || ua.Contains("Edg/")) br = "Edge";
            else if (ua.Contains("OPR/") || ua.Contains("Opera")) br = "Opera";
            else if (ua.Contains("Firefox") || ua.Contains("FxiOS")) br = "Firefox";
            else if (ua.Contains("CriOS") || ua.Contains("Chrome")) br = "Chrome";
            else if (ua.Contains("Safari")) br = "Safari";
            else br = "";
            return br.Length > 0 ? dev + " · " + br : dev;
        }
        static string Network(string ip)
        {
            IPAddress a; if (!IPAddress.TryParse(ip ?? "", out a)) return "";
            if (IPAddress.IsLoopback(a)) return "PC ini";
            var b = a.GetAddressBytes();
            if (b.Length == 4 && b[0] == 100 && b[1] >= 64 && b[1] <= 127) return "VPN Tailscale/NetBird";
            return Util.IsPrivate(a) ? "Wi-Fi/LAN kantor" : "Internet";
        }
        // everything that has talked to this PC since the app started (web sessions still valid + Telegram chats)
        public List<DeviceInfo> Devices()
        {
            var list = new List<DeviceInfo>();
            lock (sessions)
                foreach (var w in sessions.Values.Where(x => x.Expires > DateTime.UtcNow))
                    list.Add(new DeviceInfo
                    {
                        Kind = "web", Key = w.Ip,
                        Via = "Panel web", Name = DeviceName(w.Agent), First = w.Login, Last = w.Last,
                        Address = w.Ip + (string.IsNullOrEmpty(w.Host) ? "" : " (" + w.Host + ")"),
                        Detail = Network(w.Ip) + " · login " + w.Login.ToString("dd/MM HH:mm"),
                        Online = (DateTime.Now - w.Last).TotalSeconds < 20
                    });
            var allowedIds = new HashSet<string>(((cfg != null ? cfg.BotChats : null) ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()));
            lock (chats)
            {
                foreach (var c in chats.Values)
                    list.Add(new DeviceInfo
                    {
                        Kind = "telegram", Key = c.Chat,
                        Via = "Telegram", Name = string.IsNullOrEmpty(c.Name) ? "Chat " + c.Chat : c.Name, First = c.First, Last = c.Last,
                        Address = "Chat ID " + c.Chat, Denied = !allowedIds.Contains(c.Chat),
                        Detail = (allowedIds.Contains(c.Chat) ? "diizinkan" : "DITOLAK (belum diizinkan)") + " · perintah terakhir " + c.LastCmd,
                        Online = (DateTime.Now - c.Last).TotalMinutes < 2
                    });
                if (cfg != null && cfg.BotEnabled)
                    foreach (var id in allowedIds.Where(x => !chats.ContainsKey(x)))
                        list.Add(new DeviceInfo { Kind = "telegram", Key = id, Via = "Telegram", Name = "Chat " + id, Address = "Chat ID " + id, Detail = "diizinkan · belum ada pesan sejak aplikasi dibuka", Last = DateTime.MinValue });
            }
            foreach (var ip in Blocked())
                list.Add(new DeviceInfo { Kind = "web-blocked", Key = ip, Via = "Panel web", Name = "IP diblokir", Address = ip, Denied = true, Detail = "DIBLOKIR · tidak bisa membuka panel web", Last = DateTime.MinValue });
            return list.OrderByDescending(x => x.Online).ThenByDescending(x => x.Last).ToList();
        }

        // ---------------- disconnect / block (buttons in Akses dari HP) ----------------
        HashSet<string> Blocked()
        {
            var s = cfg != null ? cfg.WebBlockedIps : null;
            return new HashSet<string>((s ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()));
        }
        // act: kick (end web login) | block | unblock | revoke (remove Telegram chat) | allow ; returns a message for the user
        public string DeviceAction(string kind, string key, string act)
        {
            key = (key ?? "").Trim();
            if (key.Length == 0 || key.Length > 64) throw new InvalidOperationException("Perangkat tidak valid.");
            var s = Store.Settings();
            if (cfg == null) cfg = s;
            if (kind == "web" || kind == "web-blocked")
            {
                IPAddress ipa; if (!IPAddress.TryParse(key, out ipa)) throw new InvalidOperationException("Alamat IP tidak valid.");
                if (act != "kick" && act != "block" && act != "unblock") throw new InvalidOperationException("Aksi tidak dikenal.");
                int n;
                lock (sessions) { var ks = sessions.Where(x => x.Value.Ip == key).Select(x => x.Key).ToList(); foreach (var k in ks) sessions.Remove(k); n = ks.Count; }
                var bl = Blocked();
                if (act == "block") bl.Add(key); else if (act == "unblock") bl.Remove(key); else if (act != "kick") throw new InvalidOperationException("Aksi tidak dikenal.");
                if (act != "kick") { s.WebBlockedIps = string.Join(",", bl); Store.SaveSettings(s); cfg.WebBlockedIps = s.WebBlockedIps; }
                Fire();
                return act == "block" ? "IP " + key + " diblokir dari panel web" + (n > 0 ? " dan " + n + " login diputus." : ".")
                     : act == "unblock" ? "Blokir IP " + key + " dibuka. Perangkat bisa login lagi dengan PIN."
                     : n > 0 ? "Koneksi " + key + " diputus (" + n + " login). Perangkat harus memasukkan PIN lagi." : "Tidak ada login aktif dari " + key + ".";
            }
            if (kind == "telegram")
            {
                long chatNum; if (!long.TryParse(key, out chatNum)) throw new InvalidOperationException("Chat ID tidak valid.");
                var ids = (s.BotChats ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).ToList();
                if (act == "revoke") ids.RemoveAll(x => x == key); else if (act == "allow") { if (!ids.Contains(key)) ids.Add(key); } else throw new InvalidOperationException("Aksi tidak dikenal.");
                s.BotChats = string.Join(",", ids); Store.SaveSettings(s); cfg.BotChats = s.BotChats;
                lock (pending) pending.Remove(key);
                if (!string.IsNullOrEmpty(s.BotToken) && s.BotEnabled)
                {
                    var tokEnc = s.BotToken; var chat = key; bool revoke = act == "revoke";
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        try { Tg.Send(Store.Unprotect(tokEnc), chat, new BotMsg(revoke ? "🔌 Akses Telegram ke SQLBackupRestore di " + Tg.H(Environment.MachineName) + " diputus oleh admin." : "✅ Akses Telegram ke SQLBackupRestore di " + Tg.H(Environment.MachineName) + " diizinkan. Kirim /start.")); } catch { }
                    });
                }
                Fire();
                return act == "revoke" ? "Chat ID " + key + " diputus dan dihapus dari daftar yang diizinkan." : "Chat ID " + key + " diizinkan memakai bot.";
            }
            throw new InvalidOperationException("Jenis perangkat tidak dikenal.");
        }

    }
}
