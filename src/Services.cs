// SQLBackupRestore - SQL access, storage transfer, notifications, Task Scheduler
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using System.Data.SqlClient;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Mail;
using System.Text;

namespace SQLBackupRestore
{
    public class DbInfo { public string Name; public string Recovery; public long SizeMb; }

    public class Sql : IDisposable
    {
        readonly DbConnection cn;
        readonly Action<string> info;
        public string Version = "";
        public int Major;

        public static string[] ProviderIds = { "sqlclient", "odbc18", "odbc17", "sncli11", "sqlsrv" };
        public static string[] ProviderNames = { "SqlClient bawaan .NET (disarankan)", "ODBC Driver 18 for SQL Server", "ODBC Driver 17 for SQL Server", "SQL Server Native Client 11.0", "SQL Server (driver lama Windows)" };

        public Sql(Job j, Action<string> infoSink)
        {
            var sinkRaw = infoSink ?? (s => { });
            info = m => { if (m != null && m.Contains("running the upgrade step")) return; sinkRaw(m); };
            string pass = j.Auth == "sql" ? Store.Unprotect(j.Pass) : "";
            if (j.Provider == null || j.Provider == "sqlclient")
            {
                var b = new SqlConnectionStringBuilder();
                b.DataSource = j.Server; b.InitialCatalog = "master"; b.ApplicationName = AppInfo.Name;
                if (j.Auth == "sql") { b.UserID = j.User; b.Password = pass; } else b.IntegratedSecurity = true;
                b.Encrypt = j.Encrypt; b.TrustServerCertificate = j.TrustCert; b.ConnectTimeout = j.Timeout > 0 ? j.Timeout : 15; b.Pooling = false;
                var sc = new SqlConnection(b.ConnectionString);
                sc.InfoMessage += (s, e) => { foreach (SqlError er in e.Errors) info(er.Message); };
                cn = sc;
            }
            else
            {
                string drv = j.Provider == "odbc18" ? "ODBC Driver 18 for SQL Server" : j.Provider == "odbc17" ? "ODBC Driver 17 for SQL Server" : j.Provider == "sncli11" ? "SQL Server Native Client 11.0" : "SQL Server";
                var sb = new StringBuilder();
                sb.Append("Driver={" + drv + "};Server={" + j.Server.Replace("}", "}}") + "};Database=master;APP=" + AppInfo.Name + ";");
                if (j.Auth == "sql") sb.Append("UID={" + j.User.Replace("}", "}}") + "};PWD={" + pass.Replace("}", "}}") + "};"); else sb.Append("Trusted_Connection=Yes;");
                if (j.Provider != "sqlsrv") sb.Append("Encrypt=" + (j.Encrypt ? "yes" : "no") + ";TrustServerCertificate=" + (j.TrustCert ? "yes" : "no") + ";");
                var oc = new OdbcConnection(sb.ToString());
                oc.ConnectionTimeout = j.Timeout > 0 ? j.Timeout : 15;
                oc.InfoMessage += (s, e) => { foreach (OdbcError er in e.Errors) info(Clean(er.Message)); };
                cn = oc;
            }
            try { cn.Open(); }
            catch (Exception ex) { throw new Exception("Koneksi ke SQL Server gagal: " + Clean(ex.Message)); }
            Version = Convert.ToString(Scalar("SELECT CONVERT(nvarchar(128),SERVERPROPERTY('Edition'))+N' '+CONVERT(nvarchar(128),SERVERPROPERTY('ProductVersion'))"));
            int.TryParse(Convert.ToString(Scalar("SELECT CONVERT(nvarchar(20),SERVERPROPERTY('ProductMajorVersion'))")), out Major);
            if (Major == 0) { var v = Version.Split(' ').LastOrDefault() ?? ""; int.TryParse(v.Split('.')[0], out Major); }
        }
        static string Clean(string m)
        {
            if (m == null) return "";
            int i = m.LastIndexOf("]");
            return (i >= 0 && i < m.Length - 1 ? m.Substring(i + 1) : m).Trim();
        }
        DbCommand Cmd(string sql) { var c = cn.CreateCommand(); c.CommandText = sql; c.CommandTimeout = 0; return c; }

        // Executes and drains every result set (required for BACKUP/RESTORE over ODBC).
        public void Exec(string sql)
        {
            try
            {
                using (var c = Cmd(sql))
                using (var r = c.ExecuteReader()) { do { while (r.Read()) { } } while (r.NextResult()); }
            }
            catch (DbException ex) { throw new SqlFail(Clean(ex.Message), ErrNo(ex)); }
        }
        public object Scalar(string sql)
        {
            try { using (var c = Cmd(sql)) { var v = c.ExecuteScalar(); return v == DBNull.Value ? null : v; } }
            catch (DbException ex) { throw new SqlFail(Clean(ex.Message), ErrNo(ex)); }
        }
        public DataTable Table(string sql)
        {
            try
            {
                using (var c = Cmd(sql))
                using (var r = c.ExecuteReader())
                {
                    var t = new DataTable(); t.Load(r); return t;
                }
            }
            catch (DbException ex) { throw new SqlFail(Clean(ex.Message), ErrNo(ex)); }
        }
        static int ErrNo(DbException ex)
        {
            var se = ex as SqlException; if (se != null) return se.Number;
            var m = System.Text.RegularExpressions.Regex.Match(ex.Message ?? "", @"\((\d{3,5})\)");
            return m.Success ? int.Parse(m.Groups[1].Value) : 0;
        }

        public List<DbInfo> Databases()
        {
            var t = Table("SELECT name, recovery_model_desc, (SELECT SUM(CAST(size AS bigint))*8/1024 FROM sys.master_files f WHERE f.database_id=d.database_id) FROM sys.databases d WHERE database_id>4 AND state=0 AND source_database_id IS NULL ORDER BY name");
            return t.Rows.Cast<DataRow>().Select(r => new DbInfo { Name = Convert.ToString(r[0]), Recovery = Convert.ToString(r[1]), SizeMb = r[2] == DBNull.Value ? 0 : Convert.ToInt64(r[2]) }).ToList();
        }
        public bool DbExists(string db) { return Scalar("SELECT 1 FROM sys.databases WHERE name=" + Util.Q(db)) != null; }

        public void DefaultDirs(out string data, out string log)
        {
            data = Convert.ToString(Scalar("SELECT CONVERT(nvarchar(400),SERVERPROPERTY('InstanceDefaultDataPath'))") ?? "");
            log = Convert.ToString(Scalar("SELECT CONVERT(nvarchar(400),SERVERPROPERTY('InstanceDefaultLogPath'))") ?? "");
            if (string.IsNullOrEmpty(data)) data = Path.GetDirectoryName(Convert.ToString(Scalar("SELECT physical_name FROM sys.master_files WHERE database_id=1 AND type=0")) ?? "");
            if (string.IsNullOrEmpty(log)) log = Path.GetDirectoryName(Convert.ToString(Scalar("SELECT physical_name FROM sys.master_files WHERE database_id=1 AND type=1")) ?? "");
            data = (data ?? "").TrimEnd('\\'); log = (log ?? "").TrimEnd('\\');
        }
        public void Dispose() { try { cn.Close(); } catch { } cn.Dispose(); }
    }

    public class SqlFail : Exception
    {
        public int Number;
        public SqlFail(string m, int n) : base(m) { Number = n; }
    }

    // ---------- Folder / FTP transfer ----------
    public static class Transfer
    {
        static Transfer()
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
        }
        static string FtpUrl(Destination d, string leaf)
        {
            var dir = (d.Path ?? "").Replace('\\', '/').Trim('/');
            return "ftp://" + d.Host + ":" + (d.Port > 0 ? d.Port : 21) + "/" + (dir.Length > 0 ? dir + "/" : "") + (leaf ?? "");
        }
        static FtpWebRequest Ftp(Destination d, string url, string method)
        {
            var r = (FtpWebRequest)WebRequest.Create(url);
            r.Method = method; r.UsePassive = d.Passive; r.UseBinary = true; r.EnableSsl = d.Ftps; r.KeepAlive = false;
            r.Timeout = 60000; r.ReadWriteTimeout = 300000;
            r.Credentials = new NetworkCredential(string.IsNullOrEmpty(d.User) ? "anonymous" : d.User, Store.Unprotect(d.Pass));
            return r;
        }
        static void FtpSimple(Destination d, string url, string method, string renameTo)
        {
            var r = Ftp(d, url, method); if (renameTo != null) r.RenameTo = renameTo;
            using (r.GetResponse()) { }
        }
        static void FtpMkdirs(Destination d)
        {
            var parts = (d.Path ?? "").Replace('\\', '/').Trim('/').Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            var acc = "";
            foreach (var p in parts)
            {
                acc += "/" + p;
                try { FtpSimple(d, "ftp://" + d.Host + ":" + d.Port + acc, WebRequestMethods.Ftp.MakeDirectory, null); } catch { }
            }
        }

        public static void Upload(Destination d, string localFile, string leaf, string sha, RunLog log)
        {
            if (d.Type == "ftp")
            {
                FtpMkdirs(d);
                var part = leaf + ".partial";
                var r = Ftp(d, FtpUrl(d, part), WebRequestMethods.Ftp.UploadFile);
                using (var s = r.GetRequestStream())
                using (var f = new FileStream(localFile, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20)) f.CopyTo(s, 1 << 20);
                using (r.GetResponse()) { }
                try { FtpSimple(d, FtpUrl(d, leaf), WebRequestMethods.Ftp.DeleteFile, null); } catch { }
                FtpSimple(d, FtpUrl(d, part), WebRequestMethods.Ftp.Rename, leaf);
                long remote = -1;
                try { var sr = Ftp(d, FtpUrl(d, leaf), WebRequestMethods.Ftp.GetFileSize); using (var resp = (FtpWebResponse)sr.GetResponse()) remote = resp.ContentLength; } catch { }
                long local = new FileInfo(localFile).Length;
                if (remote >= 0 && remote != local) throw new Exception("Ukuran file di FTP (" + remote + ") tidak sama dengan lokal (" + local + ").");
                log.Ok("Terkirim ke " + d.Label() + (remote >= 0 ? " · ukuran cocok" : " · server FTP tidak mendukung SIZE"));
                return;
            }
            if (!Directory.Exists(d.Path)) throw new Exception("Folder tujuan tidak ditemukan / tidak dapat diakses: " + d.Path);
            var dir = d.Path;
            var meta = BackupFile.Parse(leaf);
            var sub = Destination.ExpandSub(d.SubFolder, meta != null ? meta.Time : DateTime.Now, meta != null ? meta.Db : "");
            if (sub.Length > 0) { dir = Util.Join(d.Path, sub); Directory.CreateDirectory(dir); }
            var dest = Util.Join(dir, leaf);
            var tmp = dest + ".partial-" + Util.RandomHex(4);
            try
            {
                File.Copy(localFile, tmp, false);
                var h = Util.Sha256File(tmp);
                if (!string.IsNullOrEmpty(sha) && h != sha) throw new Exception("SHA-256 salinan tidak cocok.");
                if (File.Exists(dest)) File.Delete(dest);
                File.Move(tmp, dest);
                if (StampTime.HasValue) Stamp(dest, StampTime.Value);
            }
            catch { try { File.Delete(tmp); } catch { } throw; }
            log.Ok("Tersalin ke " + dir + " · SHA-256 cocok");
        }

        public static List<BackupFile> List(Destination d, bool foreign = false)
        {
            var list = new List<BackupFile>();
            if (d.Type == "ftp")
            {
                var r = Ftp(d, FtpUrl(d, ""), WebRequestMethods.Ftp.ListDirectory);
                using (var resp = r.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream()))
                {
                    string line;
                    while ((line = sr.ReadLine()) != null)
                    {
                        var name = line.Trim().Replace('\\', '/'); name = name.Substring(name.LastIndexOf('/') + 1);
                        var f = BackupFile.Parse(name) ?? (foreign ? BackupFile.ParseForeign(name, DateTime.MinValue) : null);
                        if (f != null && f.Time > DateTime.MinValue) { f.Location = d.Path; list.Add(f); }
                    }
                }
                return list;
            }
            if (!Directory.Exists(d.Path)) throw new Exception("Folder sumber tidak ditemukan: " + d.Path);
            // Subfolders are scanned for dated folder layouts and for restore sources (e.g. SQLBackupAndFTP monthly folders).
            bool deep = foreign || !string.IsNullOrWhiteSpace(d.SubFolder);
            foreach (var fi in deep ? EnumerateSafe(new DirectoryInfo(d.Path), 0) : new DirectoryInfo(d.Path).GetFiles())
            {
                var f = BackupFile.Parse(fi.Name) ?? (foreign ? BackupFile.ParseForeign(fi.Name, fi.LastWriteTime) : null);
                if (f != null) { f.Location = fi.FullName; f.Size = fi.Length; f.Created = fi.CreationTime; list.Add(f); }
            }
            return list;
        }

        static IEnumerable<FileInfo> EnumerateSafe(DirectoryInfo dir, int depth)
        {
            FileInfo[] files; DirectoryInfo[] subs;
            try { files = dir.GetFiles(); } catch { files = new FileInfo[0]; }
            foreach (var f in files) yield return f;
            if (depth >= 4) yield break;
            try { subs = dir.GetDirectories(); } catch { subs = new DirectoryInfo[0]; }
            foreach (var s in subs)
            {
                if ((s.Attributes & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0) continue;
                foreach (var f in EnumerateSafe(s, depth + 1)) yield return f;
            }
        }

        public static void Download(Destination d, BackupFile f, string localFile)
        {
            if (d.Type == "ftp")
            {
                var r = Ftp(d, FtpUrl(d, f.Name), WebRequestMethods.Ftp.DownloadFile);
                using (var resp = r.GetResponse())
                using (var s = resp.GetResponseStream())
                using (var o = new FileStream(localFile, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20)) s.CopyTo(o, 1 << 20);
                return;
            }
            File.Copy(f.Location, localFile, false);
        }

        public static void Delete(Destination d, BackupFile f)
        {
            if (d.Type == "ftp") FtpSimple(d, FtpUrl(d, f.Name), WebRequestMethods.Ftp.DeleteFile, null);
            else File.Delete(f.Location);
        }

        // Manual (closing) date: Windows "Date created/modified" of the produced files follow it too.
        public static DateTime? StampTime;
        public static void Stamp(string path, DateTime t)
        {
            // only "Date modified": "Date created" keeps the real moment so retention never deletes a freshly made back-dated file
            try { File.SetLastWriteTime(path, t); } catch { }
        }

        // Delete our own files of one database older than keepDays. The newest full base is always kept.
        public static int Retain(Destination d, string db, int keepDays, RunLog log)
        {
            if (keepDays <= 0) return 0;
            var files = List(d).Where(f => string.Equals(f.Db, Util.SafeName(db), StringComparison.OrdinalIgnoreCase)).OrderByDescending(f => f.Time).ToList();
            // the newest regular Full is the base of the Diff/Log chain; copy-only (closing) fulls must not replace it
            var newestRegular = files.FirstOrDefault(f => f.Tag == "FULL");
            bool chainLive = newestRegular != null && files.Any(f => (f.Tag == "DIFF" || f.Tag == "LOG") && f.Time > newestRegular.Time);
            var newestFull = chainLive ? newestRegular : files.FirstOrDefault(f => f.IsFullBase);
            var cutoff = DateTime.Now.AddDays(-keepDays);
            // keep every file newer than the oldest still-needed full base
            int n = 0;
            foreach (var f in files)
            {
                if (f.Time >= cutoff || f == newestFull) continue;
                if ((f.Tag == "COPY" || !string.IsNullOrEmpty(f.Label)) && f.Created > DateTime.MinValue && f.Created >= cutoff) continue;   // closing backup made recently with a past date
                if (newestFull != null && f.Time > newestFull.Time) continue;
                try { Delete(d, f); n++; } catch (Exception ex) { log.Warn("Retensi: gagal menghapus " + f.Name + " · " + ex.Message); }
            }
            if (n > 0 && d.Type != "ftp" && !string.IsNullOrWhiteSpace(d.SubFolder)) RemoveEmptyDirs(d.Path, true);
            if (n > 0) log.Info("Retensi " + keepDays + " hari: " + n + " file lama " + db + " dihapus dari " + d.Label());
            return n;
        }

        static void RemoveEmptyDirs(string dir, bool root)
        {
            try
            {
                foreach (var s in Directory.GetDirectories(dir)) RemoveEmptyDirs(s, false);
                if (!root && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
            }
            catch { }
        }

        public static void Test(Destination d)
        {
            if (d.Type == "ftp")
            {
                FtpMkdirs(d);
                var leaf = "sqlbackuprestore-test-" + Util.RandomHex(3) + ".txt";
                var r = Ftp(d, FtpUrl(d, leaf), WebRequestMethods.Ftp.UploadFile);
                var data = Encoding.UTF8.GetBytes("SQLBackupRestore test " + DateTime.Now.ToString("s"));
                using (var s = r.GetRequestStream()) s.Write(data, 0, data.Length);
                using (r.GetResponse()) { }
                FtpSimple(d, FtpUrl(d, leaf), WebRequestMethods.Ftp.DeleteFile, null);
                return;
            }
            if (!Directory.Exists(d.Path)) throw new Exception("Folder tidak ditemukan: " + d.Path);
            var t = Util.Join(d.Path, "sqlbackuprestore-test-" + Util.RandomHex(3) + ".tmp");
            File.WriteAllText(t, "test"); File.Delete(t);
        }
    }

    // ---------- Notifications ----------
    public static class Notify
    {
        public static void Telegram(string token, string chat, string text)
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
            using (var wc = new WebClient())
            {
                wc.Encoding = Encoding.UTF8;
                var form = new System.Collections.Specialized.NameValueCollection();
                form["chat_id"] = chat; form["text"] = text.Length > 4000 ? text.Substring(0, 4000) + "\n…" : text; form["disable_web_page_preview"] = "true";
                wc.UploadValues("https://api.telegram.org/bot" + token + "/sendMessage", form);
            }
        }
        public static void Mail(Job j, string subject, string body)
        {
            using (var m = new MailMessage())
            {
                m.From = new MailAddress(string.IsNullOrEmpty(j.MailFrom) ? j.SmtpUser : j.MailFrom, AppInfo.Title);
                foreach (var to in (j.MailTo ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)) m.To.Add(to.Trim());
                m.Subject = subject; m.Body = body; m.BodyEncoding = Encoding.UTF8; m.SubjectEncoding = Encoding.UTF8;
                using (var c = new SmtpClient(j.SmtpHost, j.SmtpPort > 0 ? j.SmtpPort : 587))
                {
                    c.EnableSsl = j.SmtpSsl; c.Timeout = 30000; c.DeliveryMethod = SmtpDeliveryMethod.Network;
                    if (!string.IsNullOrEmpty(j.SmtpUser)) c.Credentials = new NetworkCredential(j.SmtpUser, Store.Unprotect(j.SmtpPass));
                    c.Send(m);
                }
            }
        }
        public static string Summary(Job j, RunRecord r)
        {
            var sb = new StringBuilder();
            string icon = r.State == "ok" ? "✅" : r.State == "warn" ? "⚠️" : "❌";
            sb.AppendLine(icon + " " + AppInfo.Title + (string.IsNullOrEmpty(AppInfo.Org) ? "" : " · " + AppInfo.Org) + " · " + j.Name);
            sb.AppendLine(Util.ModeName(r.Type) + " · " + Util.StateName(r.State) + " · " + Util.TriggerName(r.Trigger));
            sb.AppendLine("Server: " + r.Server);
            sb.AppendLine("Mulai: " + r.Start.Replace("T", " ") + "  Selesai: " + (r.End ?? "").Replace("T", " "));
            foreach (var it in r.Items.Take(20)) sb.AppendLine("• " + it.Db + " · " + Util.ModeName(it.Type) + " · " + Util.Size(it.Size) + (string.IsNullOrEmpty(it.Note) ? "" : " · " + it.Note));
            if (!string.IsNullOrEmpty(r.Error)) sb.AppendLine("Catatan: " + r.Error);
            return sb.ToString();
        }
        public static void Send(Job j, RunRecord r, RunLog log)
        {
            bool failed = r.State != "ok";
            var text = Summary(j, r);
            if (j.TgEnabled && (!j.TgOnlyFail || failed))
            {
                try { Tg.Send(Store.Unprotect(j.TgToken), j.TgChat, new BotMsg(RemoteService.ResultHtml(j, r))); log.Ok("Notifikasi Telegram terkirim."); }
                catch (Exception ex) { log.Warn("Notifikasi Telegram gagal: " + ex.Message); }
            }
            if (j.MailEnabled && (!j.MailOnlyFail || failed))
            {
                try { Mail(j, "[" + AppInfo.Title + "] " + Util.StateName(r.State) + " · " + j.Name, text); log.Ok("Email konfirmasi terkirim."); }
                catch (Exception ex) { log.Warn("Email gagal dikirim: " + ex.Message); }
            }
        }
    }

    // ---------- Windows Task Scheduler (COM) ----------
    public static class Scheduler
    {
        static string TaskName(Job j, string type) { return AppInfo.Name + "-" + j.Id + "-" + type; }
        // Jadwal dari instalasi lama yang dipindahkan (Pengaturan LegacyTaskPrefix); null = tidak ada.
        static string LegacyName(Job j, string type)
        {
            var p = Store.Settings().LegacyTaskPrefix;
            return string.IsNullOrEmpty(p) || p == AppInfo.Name ? null : p + "-" + j.Id + "-" + type;
        }
        static IEnumerable<string> Names(Job j, string type) { yield return TaskName(j, type); var l = LegacyName(j, type); if (l != null) yield return l; }
        static dynamic Service()
        {
            dynamic svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            svc.Connect();
            return svc;
        }
        // Diff/Log are no longer offered: drop their tasks (no password needed)
        public static void RemoveExtra(Job j)
        {
            dynamic folder = Service().GetFolder("\\");
            foreach (var t in new[] { "diff", "log" }) foreach (var n in Names(j, t)) { try { folder.DeleteTask(n, 0); } catch { } }
        }
        public static void Remove(Job j)
        {
            dynamic folder = Service().GetFolder("\\");
            foreach (var t in new[] { "full", "diff", "log" }) foreach (var n in Names(j, t)) { try { folder.DeleteTask(n, 0); } catch { } }
        }
        static string Boundary(string hhmm)
        {
            var parts = (hhmm ?? "23:00").Split(':');
            var d = DateTime.Today.AddHours(int.Parse(parts[0])).AddMinutes(int.Parse(parts[1]));
            return d.ToString("yyyy-MM-ddTHH:mm:ss");
        }
        public static void Apply(Job j, string winPassword)
        {
            Remove(j);
            if (!j.Scheduled || j.IsRestore) return;
            var exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
            Register(j, "full", exe, winPassword);
        }
        static void Register(Job j, string type, string exe, string winPassword)
        {
            dynamic svc = Service();
            dynamic folder = svc.GetFolder("\\");
            dynamic def = svc.NewTask(0);
            def.RegistrationInfo.Description = AppInfo.Title + " · " + j.Name + " · " + Util.ModeName(type == "full" ? j.FullType : type);
            def.RegistrationInfo.Author = AppInfo.Name;
            def.Settings.Enabled = true;
            def.Settings.StartWhenAvailable = true;
            def.Settings.DisallowStartIfOnBatteries = false;
            def.Settings.StopIfGoingOnBatteries = false;
            def.Settings.ExecutionTimeLimit = "PT23H";
            def.Settings.MultipleInstances = 1; // queue
            def.Settings.WakeToRun = false;
            if (type == "full")
            {
                if (j.FullFreq == "weekly")
                {
                    dynamic t = def.Triggers.Create(3);
                    t.StartBoundary = Boundary(j.FullTime); t.WeeksInterval = 1;
                    int mask = 0; string[] names = { "SUN", "MON", "TUE", "WED", "THU", "FRI", "SAT" };
                    for (int i = 0; i < 7; i++) if (j.FullDays.Contains(names[i])) mask |= 1 << i;
                    t.DaysOfWeek = (short)(mask == 0 ? 2 : mask);
                }
                else
                {
                    dynamic t = def.Triggers.Create(2);
                    t.StartBoundary = Boundary(j.FullFreq == "hourly" ? "00:00" : j.FullTime); t.DaysInterval = 1;
                    if (j.FullFreq == "hourly") { t.Repetition.Interval = "PT" + Math.Max(1, j.FullHours) + "H"; t.Repetition.Duration = "P1D"; }
                }
            }
            else
            {
                dynamic t = def.Triggers.Create(2);
                t.DaysInterval = 1;
                if (type == "diff") { t.StartBoundary = Boundary("00:30"); t.Repetition.Interval = "PT" + Math.Max(1, j.DiffHours) + "H"; }
                else { t.StartBoundary = Boundary("00:15"); t.Repetition.Interval = "PT" + Math.Max(5, j.LogMinutes) + "M"; }
                t.Repetition.Duration = "P1D";
            }
            dynamic a = def.Actions.Create(0);
            a.Path = exe; a.Arguments = "--run " + j.Id + " --type " + type + " --trigger schedule"; a.WorkingDirectory = Path.GetDirectoryName(exe);
            string name = TaskName(j, type);
            if (j.RunLoggedOff && !string.IsNullOrEmpty(winPassword))
            {
                string user = string.IsNullOrEmpty(j.WinUser) ? Environment.UserDomainName + "\\" + Environment.UserName : j.WinUser;
                folder.RegisterTaskDefinition(name, def, 6, user, winPassword, 1, null);
            }
            else folder.RegisterTaskDefinition(name, def, 6, null, null, 3, null);
        }
        // After moving/installing the EXE, scheduled tasks may still point to the old location.
        public static string RepairPaths(List<Job> jobs)
        {
            var exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
            int fixedN = 0; var manual = new List<string>();
            dynamic folder;
            try { folder = Service().GetFolder("\\"); } catch { return ""; }
            foreach (var j in jobs.Where(x => x.Scheduled && !x.IsRestore))
            {
                bool stale = false;
                foreach (var t in new[] { "full", "diff", "log" })
                    foreach (var n in Names(j, t))
                    {
                        try
                        {
                            dynamic task = folder.GetTask(n);
                            string path = task.Definition.Actions[1].Path;
                            // jadwal lama (nama dari instalasi sebelumnya) selalu didaftarkan ulang dengan nama baru
                            if (n != TaskName(j, t) || !string.Equals(path, exe, StringComparison.OrdinalIgnoreCase)) stale = true;
                        }
                        catch { }
                    }
                if (!stale) continue;
                if (j.RunLoggedOff) { manual.Add(j.Name); continue; }
                try { Apply(j, null); fixedN++; } catch { manual.Add(j.Name); }
            }
            var msg = "";
            if (fixedN > 0) msg = fixedN + " jadwal diarahkan ke lokasi aplikasi baru.";
            if (manual.Count > 0) msg += (msg.Length > 0 ? " " : "") + "Buka Jadwal lalu Terapkan ulang untuk: " + string.Join(", ", manual) + " (perlu sandi Windows).";
            return msg;
        }
        public static string NextRun(Job j)
        {
            var n = NextRunTime(j);
            return n.HasValue ? n.Value.ToString("dd MMM HH:mm") : "";
        }
        public static DateTime? NextRunTime(Job j)
        {
            try
            {
                dynamic folder = Service().GetFolder("\\");
                DateTime best = DateTime.MaxValue;
                foreach (var t in new[] { "full", "diff", "log" })
                {
                    foreach (var name in Names(j, t)) { try { dynamic task = folder.GetTask(name); DateTime n = task.NextRunTime; if (n.Year > 2000 && n < best) best = n; } catch { } }
                }
                return best == DateTime.MaxValue ? (DateTime?)null : best;
            }
            catch { return null; }
        }
    }
}
