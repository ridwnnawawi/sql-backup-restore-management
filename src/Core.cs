// SQLBackupRestore - core model, storage, crypto and helpers (.NET Framework 4.8, C# 5)
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

// Identitas file (Properties > Details) dan installer. Dipakai juga oleh Setup.exe yang mengompilasi Core.cs.
[assembly: System.Reflection.AssemblyCompany(SQLBackupRestore.AppInfo.Publisher)]
[assembly: System.Reflection.AssemblyCopyright("Copyright (c) 2026 " + SQLBackupRestore.AppInfo.Publisher)]
[assembly: System.Reflection.AssemblyProduct(SQLBackupRestore.AppInfo.Title)]
[assembly: System.Reflection.AssemblyTitle(SQLBackupRestore.AppInfo.Title)]
[assembly: System.Reflection.AssemblyFileVersion(SQLBackupRestore.AppInfo.Version + ".0.0")]
[assembly: System.Reflection.AssemblyInformationalVersion(SQLBackupRestore.AppInfo.Version)]

namespace SQLBackupRestore
{
    public static class AppInfo
    {
        // Name = identitas teknis (folder data, exe, registry, jadwal Windows). Title = nama yang dilihat pengguna.
        public const string Name = "SQLBackupRestore";
        public const string Title = "SQL Backup And Restore Management";
        public const string Version = "3.0";
        // GitHub "owner/repo" that publishes releases with SQLBackupRestore-Setup.exe + .sig (empty = updates off)
        public const string UpdateRepo = "ridwnnawawi/sql-backup-restore-management";
        // Nama kantor dari Pengaturan > Tampilan (kosong = tidak ditampilkan).
        public static string Org = "";
        public const string Publisher = "Ridwan Nawawi";
    }

    // ---------- Model ----------
    public class Destination
    {
        public string Type { get; set; }      // folder | ftp
        public bool Enabled { get; set; }
        public string Path { get; set; }      // folder path, or remote dir for FTP
        public string Host { get; set; }
        public int Port { get; set; }
        public string User { get; set; }
        public string Pass { get; set; }      // DPAPI protected
        public bool Ftps { get; set; }
        public bool Passive { get; set; }
        public int KeepDays { get; set; }     // 0 = keep all
        public string SubFolder { get; set; } // folder only: pattern like {yyyy}\{MM}. {MMMM}; empty = flat
        public static readonly string[][] SubFolderPresets = {
            new[] { "", "Tidak ada (file langsung di folder)" },
            new[] { "{yyyy}\\{MM}. {MMMM}", "Tahun\\Bulan  ·  2026\\12. Desember" },
            new[] { "{yyyy}\\{MM}", "Tahun\\Bulan  ·  2026\\12" },
            new[] { "{yyyy}-{MM}", "Tahun-Bulan  ·  2026-12" },
            new[] { "{yyyy}\\{MM}\\{dd}", "Tahun\\Bulan\\Tanggal  ·  2026\\12\\28" },
            new[] { "{db}\\{yyyy}\\{MM}. {MMMM}", "Database\\Tahun\\Bulan  ·  corebank\\2026\\12. Desember" },
        };
        static readonly System.Globalization.CultureInfo Id = new System.Globalization.CultureInfo("id-ID");
        public static string ExpandSub(string pattern, DateTime t, string db)
        {
            if (string.IsNullOrWhiteSpace(pattern)) return "";
            var s = pattern.Replace("{yyyy}", t.ToString("yyyy")).Replace("{yy}", t.ToString("yy"))
                .Replace("{MMMM}", Id.DateTimeFormat.GetMonthName(t.Month)).Replace("{MMM}", Id.DateTimeFormat.GetAbbreviatedMonthName(t.Month))
                .Replace("{MM}", t.ToString("MM")).Replace("{dd}", t.ToString("dd")).Replace("{db}", Util.SafeName(db ?? ""));
            foreach (var c in System.IO.Path.GetInvalidFileNameChars()) if (c != '\\') s = s.Replace(c.ToString(), "");
            return s.Replace('/', '\\').Trim('\\', ' ');
        }
        public Destination()
        {
            Type = "folder"; Enabled = true; Path = ""; Host = ""; Port = 21; User = ""; Pass = ""; Passive = true;
        }
        public string Label()
        {
            if (Type == "ftp") return (Ftps ? "FTPS " : "FTP ") + Host + (Port != 21 ? ":" + Port : "") + "/" + (Path ?? "").TrimStart('/');
            return Path;
        }
        public Destination Clone() { return Json.Read<Destination>(Json.Write(this)); }
    }

    public class Job
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Kind { get; set; }          // backup | restore
        // Connection
        public string Server { get; set; }
        public string Provider { get; set; }      // sqlclient | odbc18 | odbc17 | sncli11 | sqlsrv
        public string Auth { get; set; }          // win | sql
        public string User { get; set; }
        public string Pass { get; set; }          // protected
        public bool Encrypt { get; set; }
        public bool TrustCert { get; set; }
        public int Timeout { get; set; }
        // Backup
        public bool AllDatabases { get; set; }
        public List<string> Databases { get; set; }
        public string FullType { get; set; }      // full | copy
        public bool NativeCompression { get; set; }
        public bool Verify { get; set; }
        public string ServerFolder { get; set; }  // path as seen by SQL Server
        public string LocalView { get; set; }     // same folder as seen by this PC (blank = same path)
        public int ServerKeepDays { get; set; }
        public bool DeleteServerBak { get; set; } // delete .bak on server after every destination succeeded
        public bool Zip { get; set; }
        public bool EncryptFile { get; set; }
        public string FilePass { get; set; }      // protected (backup: encrypt, restore: decrypt)
        public List<Destination> Destinations { get; set; }
        // Schedule
        public bool Scheduled { get; set; }
        public string FullFreq { get; set; }      // daily | weekly | hourly
        public string FullTime { get; set; }      // HH:mm
        public List<string> FullDays { get; set; }// MON..SUN
        public int FullHours { get; set; }
        public bool DiffEnabled { get; set; }
        public int DiffHours { get; set; }
        public bool LogEnabled { get; set; }
        public int LogMinutes { get; set; }
        public bool RunLoggedOff { get; set; }
        public string WinUser { get; set; }
        // Notification
        public bool MailEnabled { get; set; }
        public bool MailOnlyFail { get; set; }
        public string SmtpHost { get; set; }
        public int SmtpPort { get; set; }
        public bool SmtpSsl { get; set; }
        public string SmtpUser { get; set; }
        public string SmtpPass { get; set; }      // protected
        public string MailFrom { get; set; }
        public string MailTo { get; set; }
        public bool TgEnabled { get; set; }
        public bool TgOnlyFail { get; set; }
        public string TgToken { get; set; }       // protected
        public string TgChat { get; set; }
        // Advanced
        public string PreSql { get; set; }
        public string PostSql { get; set; }
        // Restore
        public Destination Source { get; set; }
        public string SourceDb { get; set; }
        public string PointFile { get; set; }
        public string TargetDb { get; set; }
        public bool Overwrite { get; set; }
        public bool CloseConnections { get; set; }
        public bool SafetyBackup { get; set; }
        public string DataDir { get; set; }
        public string LogDir { get; set; }
        public bool UseChain { get; set; }
        public bool CheckDb { get; set; }
        public string WorkServer { get; set; }    // staging folder as seen by SQL Server
        public string WorkLocal { get; set; }     // same staging folder as seen by this PC
        public string Created { get; set; }

        public Job()
        {
            Id = ""; Name = "Backup baru"; Kind = "backup"; Server = "localhost"; Provider = "sqlclient"; Auth = "win"; User = ""; Pass = "";
            Timeout = 15; Databases = new List<string>(); FullType = "full"; NativeCompression = true; Verify = true;
            ServerFolder = "C:\\Backup"; LocalView = ""; Zip = false; FilePass = ""; Destinations = new List<Destination>();
            FullFreq = "daily"; FullTime = "23:00"; FullDays = new List<string> { "MON", "TUE", "WED", "THU", "FRI" }; FullHours = 6;
            DiffHours = 4; LogMinutes = 60; WinUser = ""; SmtpHost = ""; SmtpPort = 587; SmtpSsl = true; SmtpUser = ""; SmtpPass = "";
            MailFrom = ""; MailTo = ""; TgToken = ""; TgChat = ""; PreSql = ""; PostSql = "";
            Source = new Destination(); SourceDb = ""; PointFile = ""; TargetDb = ""; CloseConnections = false; SafetyBackup = true;
            DataDir = ""; LogDir = ""; UseChain = true; CheckDb = true; WorkServer = ""; WorkLocal = "";
            Created = DateTime.Now.ToString("s");
        }
        public bool IsRestore { get { return Kind == "restore"; } }
        public Job Clone() { return Json.Read<Job>(Json.Write(this)); }
    }

    public class AppSettings
    {
        public bool WebEnabled { get; set; }
        public int WebPort { get; set; }
        public string PinHash { get; set; }
        public string PinSalt { get; set; }
        public bool WebAllowPublic { get; set; }
        public bool BotEnabled { get; set; }
        public string BotToken { get; set; }      // protected
        public string BotChats { get; set; }      // comma separated chat IDs
        public bool StartWithWindows { get; set; }
        public bool CloseToTray { get; set; }
        public bool AutoUpdateCheck { get; set; }
        public string UiTheme { get; set; }       // light | dark | system (modern UI)
        public bool ClassicUi { get; set; }       // true = old WinForms UI
        public string SkipVersion { get; set; }
        public string LastFileDate { get; set; }   // last manual file date (closing), ISO
        public string LastFileLabel { get; set; }
        public string WebBlockedIps { get; set; }   // comma separated, blocked from the phone web panel
        public string LastFileDateSetAt { get; set; } // real time when it was used
        public string OrgName { get; set; }          // nama kantor (Pengaturan > Tampilan); kosong = tidak ditampilkan
        public string Accent { get; set; }           // warna tema: lihat Palette.Ids
        public string LegacyTaskPrefix { get; set; } // nama jadwal Windows dari instalasi lama yang dipindahkan (kosong = tidak ada)
        public AppSettings() { UiTheme = "light"; AutoUpdateCheck = true; SkipVersion = ""; WebPort = 8585; PinHash = ""; PinSalt = ""; BotToken = ""; BotChats = ""; CloseToTray = true; }
    }

    // Warna tema. Semua pasangan lulus WCAG AA (>= 4.5:1) di mode terang dan gelap.
    // light/dark: brand, brandHover, brandSoft, brandSoftOn, brandOn. side: sidebar klasik (3 tingkat) + aksen tengah.
    public static class Palette
    {
        public const string Default = "biru";
        public static readonly string[] Ids = { "hijau", "biru", "merah", "oranye", "ungu", "grafit" };
        public static readonly string[] Labels = { "Hijau", "Biru", "Merah", "Oranye", "Ungu", "Grafit" };
        static readonly Dictionary<string, string[][]> Map = new Dictionary<string, string[][]>
        {
            { "hijau",  new[] { new[] { "#006853", "#005543", "#E3F1EC", "#00513F", "#FFFFFF" }, new[] { "#3FBF9A", "#5ED1AE", "#0F3A2F", "#A9EBD5", "#032B21" }, new[] { "#1B4D3E", "#225A49", "#2C6D59", "#3BAA78" } } },
            { "biru",   new[] { new[] { "#1D5B9E", "#174C84", "#E5EEF8", "#16477C", "#FFFFFF" }, new[] { "#6FA8E8", "#93BFF0", "#132F4F", "#C4DBF6", "#0A2340" }, new[] { "#1B3A5C", "#22466E", "#2C5682", "#3B7FD0" } } },
            { "merah",  new[] { new[] { "#B42318", "#912018", "#FDECEA", "#8A1C13", "#FFFFFF" }, new[] { "#F97066", "#FDA29B", "#3D1411", "#FECDCA", "#3A0A06" }, new[] { "#5C1D18", "#6E241E", "#832C25", "#D9453B" } } },
            { "oranye", new[] { new[] { "#B54708", "#93370D", "#FEF0E6", "#8A3A0B", "#FFFFFF" }, new[] { "#F5A05A", "#F8B57A", "#3B2410", "#FED7AA", "#3A1A04" }, new[] { "#5C3216", "#6E3C1B", "#834822", "#E07B2A" } } },
            { "ungu",   new[] { new[] { "#6941C6", "#53389E", "#F1ECFB", "#4A2F8F", "#FFFFFF" }, new[] { "#A78BFA", "#C4B5FD", "#2A1E4A", "#DDD6FE", "#1E1240" }, new[] { "#3B2A6B", "#46327E", "#533C94", "#8B5CF6" } } },
            { "grafit", new[] { new[] { "#344054", "#1D2939", "#EEF1F5", "#263042", "#FFFFFF" }, new[] { "#98A2B3", "#B8C0CC", "#222B38", "#D0D5DD", "#101828" }, new[] { "#263042", "#2E3A4E", "#38465C", "#64748B" } } },
        };
        public static string Norm(string id) { return id != null && Map.ContainsKey(id) ? id : Default; }
        public static string[] Light(string id) { return Map[Norm(id)][0]; }
        public static string[] Dark(string id) { return Map[Norm(id)][1]; }
        public static string[] Side(string id) { return Map[Norm(id)][2]; }
        public static string Label(string id) { return Labels[Array.IndexOf(Ids, Norm(id))]; }
    }

    public class RunItem
    {
        public string Db { get; set; }
        public string Type { get; set; }
        public string File { get; set; }
        public string ServerPath { get; set; }
        public long Size { get; set; }
        public string Sha256 { get; set; }
        public string Note { get; set; }
        public RunItem() { Db = ""; Type = ""; File = ""; ServerPath = ""; Sha256 = ""; Note = ""; }
    }

    public class RunRecord
    {
        public string Id { get; set; }
        public string JobId { get; set; }
        public string JobName { get; set; }
        public string Kind { get; set; }      // backup | restore
        public string Type { get; set; }      // full | copy | diff | log | restore
        public string Trigger { get; set; }   // manual | schedule | web | telegram
        public string Start { get; set; }
        public string End { get; set; }
        public string State { get; set; }     // run | ok | warn | partial | fail
        public string Server { get; set; }
        public long Bytes { get; set; }
        public string Error { get; set; }
        public int Pid { get; set; }
        public string FileDate { get; set; }   // manual date used in file names (closing), empty = real time
        public string FileLabel { get; set; }  // e.g. BEFORE-CLOSING
        public List<RunItem> Items { get; set; }
        public RunRecord() { Items = new List<RunItem>(); Error = ""; End = ""; State = "run"; Trigger = "manual"; }
        public DateTime StartTime { get { DateTime t; return DateTime.TryParse(Start, out t) ? t : DateTime.MinValue; } }
    }

    // ---------- JSON ----------
    public static class Json
    {
        static JavaScriptSerializer Ser() { var s = new JavaScriptSerializer(); s.MaxJsonLength = int.MaxValue; return s; }
        public static string Write(object o) { return Ser().Serialize(o); }
        public static T Read<T>(string s) { return Ser().Deserialize<T>(s); }
        public static object Parse(string s) { return Ser().DeserializeObject(s); }
        public static string Esc(string s)
        {
            return Ser().Serialize(s ?? "");
        }
    }

    // ---------- Pindah dari instalasi lama ----------
    // Penghubung (bridge) instalasi lama menulis import.json di folder data aplikasi ini, lalu aplikasi ini
    // menyalin job, riwayat, log dan pengaturan saat pertama berjalan di akun Windows pemiliknya.
    public class ImportSpec
    {
        public string From { get; set; }        // folder data lama
        public string Entropy { get; set; }     // entropy DPAPI aplikasi lama
        public string Org { get; set; }
        public string Accent { get; set; }
        public string TaskPrefix { get; set; }  // awalan nama jadwal Windows lama
        public bool Autostart { get; set; }
        public string Result { get; set; }
    }
    public static class Migration
    {
        public static void ImportIfPending()
        {
            var spec = Store.P("import.json");
            if (!File.Exists(spec)) return;
            using (var mx = new System.Threading.Mutex(false, "Local\\" + AppInfo.Name + "-import"))
            {
                try { mx.WaitOne(TimeSpan.FromMinutes(2)); } catch (System.Threading.AbandonedMutexException) { }
                try
                {
                    if (!File.Exists(spec)) return;
                    var s = Json.Read<ImportSpec>(File.ReadAllText(spec)) ?? new ImportSpec();
                    s.Result = Run(s);
                    Store.WriteAtomic(Store.P("import.done.json"), Json.Write(s));
                    File.Delete(spec);
                }
                finally { try { mx.ReleaseMutex(); } catch { } }
            }
        }
        static string Run(ImportSpec s)
        {
            var copied = 0;
            var fresh = !File.Exists(Store.P("settings.json")) && !Directory.EnumerateFiles(Store.P("jobs"), "*.json").Any();
            if (fresh && !string.IsNullOrEmpty(s.From) && Directory.Exists(s.From))
            {
                var ent = Encoding.UTF8.GetBytes(s.Entropy ?? "");
                foreach (var f in Directory.GetFiles(s.From, "*", SearchOption.AllDirectories))
                {
                    var rel = f.Substring(s.From.TrimEnd('\\').Length).TrimStart('\\');
                    var top = rel.Split('\\')[0].ToLowerInvariant();
                    if (top == "bin" || top == "webview2" || rel.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;
                    var dst = Store.P(rel);
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(dst));
                    bool secrets = rel.Equals("settings.json", StringComparison.OrdinalIgnoreCase) || top == "jobs";
                    if (secrets && rel.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) File.WriteAllText(dst, Store.Reprotect(File.ReadAllText(f), ent), new UTF8Encoding(false));
                    else File.Copy(f, dst, true);
                    copied++;
                }
            }
            var st = Store.Settings();
            if (!string.IsNullOrEmpty(s.Org)) st.OrgName = s.Org.Trim();
            if (!string.IsNullOrEmpty(s.Accent)) st.Accent = Palette.Norm(s.Accent);
            if (!string.IsNullOrEmpty(s.TaskPrefix)) st.LegacyTaskPrefix = s.TaskPrefix;
            if (s.Autostart)
            {
                st.StartWithWindows = true;
                try
                {
                    using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                        if (k != null) k.SetValue(AppInfo.Name, "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\" --tray");
                }
                catch { }
            }
            Store.SaveSettings(st);
            return (fresh ? copied + " file dipindahkan" : "folder data sudah berisi, file lama tidak disalin") + " · " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        }
    }

    // ---------- Storage ----------
    public static class Store
    {
        public static string Root;
        static readonly byte[] Entropy = Encoding.UTF8.GetBytes("SQLBackupRestore/2");
        public static void Init()
        {
            Root = Environment.GetEnvironmentVariable("SQLBACKUPRESTORE_DATA");
            if (string.IsNullOrEmpty(Root)) Root = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.Name);
            Directory.CreateDirectory(Root);
            foreach (var d in new[] { "jobs", "runs", "logs" }) Directory.CreateDirectory(System.IO.Path.Combine(Root, d));
            try { Migration.ImportIfPending(); } catch { }
            AppInfo.Org = (Settings().OrgName ?? "").Trim();
        }
        public static string P(params string[] parts) { return System.IO.Path.Combine(new[] { Root }.Concat(parts).ToArray()); }

        public static string Protect(string plain)
        {
            if (string.IsNullOrEmpty(plain)) return "";
            var b = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser);
            return "dpapi:" + Convert.ToBase64String(b);
        }
        public static string Unprotect(string stored)
        {
            if (string.IsNullOrEmpty(stored)) return "";
            if (!stored.StartsWith("dpapi:")) return stored;
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored.Substring(6)), Entropy, DataProtectionScope.CurrentUser)); }
            catch { throw new Exception("Rahasia tersimpan tidak dapat dibuka dengan akun Windows ini. Isi ulang kata sandi/token."); }
        }

        public static void WriteAtomic(string path, string text)
        {
            var tmp = path + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
            File.WriteAllText(tmp, text, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
        }

        public static List<Job> Jobs()
        {
            var list = new List<Job>();
            foreach (var f in Directory.GetFiles(P("jobs"), "*.json"))
            {
                try { var j = Json.Read<Job>(File.ReadAllText(f)); if (j != null && !string.IsNullOrEmpty(j.Id)) list.Add(j); } catch { }
            }
            return list.OrderBy(j => j.Kind).ThenBy(j => j.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        public static Job LoadJob(string id)
        {
            if (!IsId(id)) return null;
            var f = P("jobs", id + ".json");
            return File.Exists(f) ? Json.Read<Job>(File.ReadAllText(f)) : null;
        }
        public static void SaveJob(Job j)
        {
            if (string.IsNullOrEmpty(j.Id)) j.Id = NewId();
            WriteAtomic(P("jobs", j.Id + ".json"), Json.Write(j));
        }
        public static void DeleteJob(string id) { if (IsId(id)) File.Delete(P("jobs", id + ".json")); }

        public static AppSettings Settings()
        {
            var f = P("settings.json");
            try { if (File.Exists(f)) return Json.Read<AppSettings>(File.ReadAllText(f)) ?? new AppSettings(); } catch { }
            return new AppSettings();
        }
        public static void SaveSettings(AppSettings s) { WriteAtomic(P("settings.json"), Json.Write(s)); AppInfo.Org = (s.OrgName ?? "").Trim(); }
        // Data dari instalasi lama: rahasia DPAPI dibuka dengan entropy lama lalu dikunci ulang dengan entropy aplikasi ini.
        public static string Reprotect(string json, byte[] oldEntropy)
        {
            return Regex.Replace(json, "\"dpapi:([A-Za-z0-9+/=]+)\"", m =>
            {
                try
                {
                    var plain = ProtectedData.Unprotect(Convert.FromBase64String(m.Groups[1].Value), oldEntropy, DataProtectionScope.CurrentUser);
                    return "\"dpapi:" + Convert.ToBase64String(ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser)) + "\"";
                }
                catch { return m.Value; }
            });
        }

        public static void SaveRun(RunRecord r) { WriteAtomic(P("runs", r.Id + ".json"), Json.Write(r)); }
        public static RunRecord LoadRun(string id)
        {
            if (!IsId(id)) return null;
            var f = P("runs", id + ".json");
            try { return File.Exists(f) ? Json.Read<RunRecord>(File.ReadAllText(f)) : null; } catch { return null; }
        }
        // every run that started in [from, to) - for log export (no 2000-file cap)
        public static List<RunRecord> RunsBetween(string jobId, DateTime from, DateTime to)
        {
            var list = new List<RunRecord>();
            var dir = new DirectoryInfo(P("runs")); if (!dir.Exists) return list;
            foreach (var f in dir.GetFiles("*.json"))
            {
                try
                {
                    var r = Json.Read<RunRecord>(File.ReadAllText(f.FullName)); DateTime st;
                    if (r == null || (jobId != null && r.JobId != jobId) || !DateTime.TryParse(r.Start, out st) || st < from || st >= to) continue;
                    if (r.State == "run" && !ProcessAlive(r.Pid)) r.State = "lost";
                    list.Add(r);
                }
                catch { }
            }
            return list.OrderBy(r => r.Start).ToList();
        }
        public static List<RunRecord> Runs(string jobId, int max)
        {
            var files = new DirectoryInfo(P("runs")).GetFiles("*.json").OrderByDescending(f => f.Name).Take(2000);
            var list = new List<RunRecord>();
            foreach (var f in files)
            {
                if (list.Count >= max) break;
                try
                {
                    var r = Json.Read<RunRecord>(File.ReadAllText(f.FullName));
                    if (r == null || (jobId != null && r.JobId != jobId)) continue;
                    if (r.State == "run" && !ProcessAlive(r.Pid)) r.State = "lost";
                    list.Add(r);
                }
                catch { }
            }
            return list;
        }
        public static string ReadLog(string runId)
        {
            if (!IsId(runId)) return "";
            var f = P("logs", runId + ".log");
            try
            {
                using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var sr = new StreamReader(fs, Encoding.UTF8)) return sr.ReadToEnd();
            }
            catch { return ""; }
        }
        static bool ProcessAlive(int pid)
        {
            if (pid <= 0) return false;
            try { var p = System.Diagnostics.Process.GetProcessById(pid); return !p.HasExited; } catch { return false; }
        }
        // Sortable ID: time prefix + random suffix
        public static string NewId()
        {
            return DateTime.UtcNow.ToString("yyyyMMddHHmmssfff") + Util.RandomHex(4);
        }
        public static bool IsId(string id) { return !string.IsNullOrEmpty(id) && id.Length <= 40 && id.All(c => char.IsLetterOrDigit(c)); }
    }

    // ---------- Per-run log ----------
    public class RunLog
    {
        readonly string path;
        public event Action<string> Line;
        public RunLog(string runId) { path = Store.P("logs", runId + ".log"); }
        public void Write(string level, string msg)
        {
            var line = DateTime.Now.ToString("HH:mm:ss") + "  " + level.PadRight(6) + " " + msg.Replace("\r", " ").Replace("\n", " ") + Environment.NewLine;
            lock (this)
            {
                for (int i = 0; i < 5; i++)
                {
                    try { File.AppendAllText(path, line, Encoding.UTF8); break; } catch (IOException) { System.Threading.Thread.Sleep(50); }
                }
            }
            var h = Line; if (h != null) h(line);
        }
        public void Info(string m) { Write("INFO", m); }
        public void Ok(string m) { Write("OK", m); }
        public void Warn(string m) { Write("WARN", m); }
        public void Error(string m) { Write("GAGAL", m); }
    }

    // ---------- Utilities ----------
    public static class Util
    {
        public static readonly System.Globalization.CultureInfo Id = new System.Globalization.CultureInfo("id-ID");
        public static string RandomHex(int bytes)
        {
            var b = new byte[bytes]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
            return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant();
        }
        public static string Span(TimeSpan t)
        {
            if (t.TotalDays >= 1) return ((int)t.TotalDays) + " hari" + (t.Hours > 0 ? " " + t.Hours + " jam" : "");
            if (t.TotalHours >= 1) return ((int)t.TotalHours) + " jam" + (t.Minutes > 0 ? " " + t.Minutes + " menit" : "");
            return Math.Max(1, (int)t.TotalMinutes) + " menit";
        }
        public static string Size(long n)
        {
            if (n <= 0) return "—";
            string[] u = { "B", "KB", "MB", "GB", "TB" }; double d = n; int i = 0;
            while (d >= 1024 && i < u.Length - 1) { d /= 1024; i++; }
            return d.ToString(i == 0 ? "0" : "0.0#") + " " + u[i];
        }
        public static string Sha256File(string path)
        {
            using (var sha = SHA256.Create())
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
                return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
        }
        public static string SafeName(string s)
        {
            var bad = System.IO.Path.GetInvalidFileNameChars();
            var sb = new StringBuilder();
            foreach (var c in s) sb.Append(bad.Contains(c) || c == ' ' ? '_' : c);
            return sb.ToString();
        }
        public static string Join(string dir, string leaf)
        {
            if (string.IsNullOrEmpty(dir)) return leaf;
            return dir.TrimEnd('\\', '/') + "\\" + leaf;
        }
        // SQL literal helpers. Identifiers in [..], strings in N'..'
        public static string Q(string s) { return "N'" + (s ?? "").Replace("'", "''") + "'"; }
        public static string B(string s) { return "[" + (s ?? "").Replace("]", "]]") + "]"; }
        public static bool IsAbsPath(string s)
        {
            if (string.IsNullOrWhiteSpace(s) || s.Length > 500) return false;
            if (s.IndexOfAny(new[] { '"', '*', '?', '<', '>', '|', '\n', '\r', '\t' }) >= 0) return false;
            if (Regex.IsMatch(s, @"^[A-Za-z]:\\")) return true;
            return Regex.IsMatch(s, @"^\\\\[^\\.?][^\\]*\\.+");
        }
        public static bool IsPrivate(IPAddress ip)
        {
            if (IPAddress.IsLoopback(ip)) return true;
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6) return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || (ip.GetAddressBytes()[0] & 0xfe) == 0xfc;
            var b = ip.GetAddressBytes();
            return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254) || (b[0] == 100 && b[1] >= 64 && b[1] <= 127);
        }
        // Jaringan terenkripsi untuk aksi berbahaya (restore): Tailscale (100.64.0.0/10, fd7a:115c:a1e0::/48) atau PC ini sendiri.
        public static bool IsTailscale(IPAddress ip)
        {
            if (IPAddress.IsLoopback(ip)) return true;
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            var b = ip.GetAddressBytes();
            if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6) return b[0] == 0xfd && b[1] == 0x7a && b[2] == 0x11 && b[3] == 0x5c && b[4] == 0xa1 && b[5] == 0xe0;
            return b[0] == 100 && b[1] >= 64 && b[1] <= 127;
        }
        // Kode angka acak kriptografis (bukan System.Random).
        public static string RandomDigits(int n)
        {
            var sb = new StringBuilder(); var one = new byte[1];
            using (var rng = RandomNumberGenerator.Create())
                while (sb.Length < n) { rng.GetBytes(one); if (one[0] < 250) sb.Append((char)('0' + one[0] % 10)); }
            return sb.ToString();
        }
        public static bool PinOk(AppSettings s, string pin)
        {
            if (string.IsNullOrEmpty(s.PinHash) || string.IsNullOrEmpty(pin) || pin.Length < 4) return false;
            try { return SlowEquals(Convert.FromBase64String(HashPin(pin, s.PinSalt)), Convert.FromBase64String(s.PinHash)); } catch { return false; }
        }
        public static string HashPin(string pin, string salt)
        {
            using (var k = new Rfc2898DeriveBytes(pin, Convert.FromBase64String(salt), 100000, HashAlgorithmName.SHA256))
                return Convert.ToBase64String(k.GetBytes(32));
        }
        public static bool SlowEquals(byte[] a, byte[] b)
        {
            if (a == null || b == null) return false;
            int diff = a.Length ^ b.Length;
            for (int i = 0; i < a.Length && i < b.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }
        public static string ModeName(string t)
        {
            switch (t)
            {
                case "full": return "Full";
                case "copy": return "Full Copy-only";
                case "diff": return "Diferensial";
                case "log": return "Log transaksi";
                case "restore": return "Restore";
                case "unknown": return "Belum terbaca";
                default: return t ?? "";
            }
        }
        public static string StateName(string s)
        {
            switch (s)
            {
                case "ok": return "Berhasil";
                case "run": return "Berjalan";
                case "warn": return "Peringatan";
                case "partial": return "Sebagian gagal";
                case "fail": return "Gagal";
                case "lost": return "Terputus";
                default: return s ?? "";
            }
        }
        public static string TriggerName(string s)
        {
            switch (s)
            {
                case "schedule": return "Terjadwal";
                case "web": return "Dari HP (web)";
                case "telegram": return "Dari HP (Telegram)";
                default: return "Manual";
            }
        }
    }

    // ---------- Backup file names ----------
    public class BackupFile
    {
        public string Name;       // file name incl. extensions
        public string Location;   // full path (folder) or remote dir (ftp)
        public string Db;         // db label from file name
        public DateTime Time;
        public string Tag;        // FULL | COPY | DIFF | LOG | ? (unknown, read from header)
        public long Size;
        public bool Foreign;      // not created by SQLBackupRestore (e.g. SQLBackupAndFTP, SSMS)
        public bool HeaderRead;
        public bool Zip { get { return Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || Name.EndsWith(".zip.hkenc", StringComparison.OrdinalIgnoreCase); } }
        public bool Enc { get { return Name.EndsWith(".hkenc", StringComparison.OrdinalIgnoreCase); } }
        public bool Plain { get { return !Zip && !Enc; } }
        public string Kind { get { return Tag == "FULL" ? "full" : Tag == "COPY" ? "copy" : Tag == "DIFF" ? "diff" : Tag == "LOG" ? "log" : "unknown"; } }
        public bool IsFullBase { get { return Tag == "FULL" || Tag == "COPY"; } }

        // v2.10+: db_yyyyMMdd_HHmm[_BC|_AC|_LABEL][_n].bak (Full only; n = 2,3.. when the same minute already exists)
        static readonly Regex Pattern2 = new Regex(@"^(?<db>.+)_(?<d>\d{8})_(?<t>\d{4})(?:_(?<lbl>[A-Za-z][A-Za-z0-9-]{0,39}))?(?:_(?<n>\d{1,3}))?\.bak(\.zip)?(\.hkenc)?$", RegexOptions.IgnoreCase);
        static readonly Regex Pattern = new Regex(@"^(?<db>.+)_(?<d>\d{8})_(?<t>\d{6})_(?<k>FULL|COPY|DIFF|LOG)(?:-(?<lbl>[A-Za-z0-9-]{1,40}))?\.(bak|trn)(\.zip)?(\.hkenc)?$", RegexOptions.IgnoreCase);
        // SQLBackupAndFTP style: dbname + yyyyMMddHHmm[ss] [+ suffix] .bak/.trn/.zip, e.g. corebank202612231656.bak
        static readonly Regex Foreign12 = new Regex(@"^(?<db>.+?)_?(?<ts>\d{12}(\d{2})?)(?<rest>[^.\\/]*)\.(?<ext>bak|trn|zip)$", RegexOptions.IgnoreCase);
        static readonly Regex AnyBackup = new Regex(@"\.(bak|trn)$", RegexOptions.IgnoreCase);
        public static string Make(string db, DateTime when, string tag, string label = null, int n = 1)
        {
            var lbl = CleanLabel(label);
            if (tag == "FULL")
            {
                var code = FileCode(lbl);
                return Util.SafeName(db) + "_" + when.ToString("yyyyMMdd_HHmm", System.Globalization.CultureInfo.InvariantCulture) + (code.Length > 0 ? "_" + code : "") + (n > 1 ? "_" + n : "") + ".bak";
            }
            return Util.SafeName(db) + "_" + when.ToString("yyyyMMdd_HHmmss", System.Globalization.CultureInfo.InvariantCulture) + "_" + tag + (lbl.Length > 0 ? "-" + lbl : "") + (tag == "LOG" ? ".trn" : ".bak");
        }
        // label in the file name: BEFORE-CLOSING -> BC, AFTER-CLOSING -> AC, others unchanged
        public static string FileCode(string clean)
        {
            clean = CleanLabel(clean);
            return clean == "BEFORE-CLOSING" ? "BC" : clean == "AFTER-CLOSING" ? "AC" : clean;
        }
        static string FromCode(string code)
        {
            code = (code ?? "").ToUpperInvariant();
            return code == "BC" ? "BEFORE-CLOSING" : code == "AC" ? "AFTER-CLOSING" : code;
        }
        // "Before Closing" -> "BEFORE-CLOSING" (letters, digits and dashes only)
        public static string CleanLabel(string label)
        {
            var s = Regex.Replace((label ?? "").Trim().ToUpperInvariant(), @"[^A-Z0-9]+", "-").Trim('-');
            return s.Length > 40 ? s.Substring(0, 40).Trim('-') : s;
        }
        public static string LabelText(string clean)
        {
            if (string.IsNullOrEmpty(clean)) return "";
            var ti = System.Globalization.CultureInfo.InvariantCulture.TextInfo;
            return ti.ToTitleCase(clean.Replace('-', ' ').ToLowerInvariant());
        }
        public string Label;      // optional label from the file name, e.g. BEFORE-CLOSING
        public DateTime Created;  // file system creation time (folders only)
        // Files from other tools. Time falls back to file time; type is read later via RESTORE HEADERONLY.
        public static BackupFile ParseForeign(string name, DateTime fileTime)
        {
            if (Parse(name) != null) return null;
            var m = Foreign12.Match(name);
            if (m.Success)
            {
                DateTime t; var ts = m.Groups["ts"].Value;
                if (DateTime.TryParseExact(ts, ts.Length == 14 ? "yyyyMMddHHmmss" : "yyyyMMddHHmm", null, System.Globalization.DateTimeStyles.None, out t) && t.Year > 2000)
                {
                    var rest = (m.Groups["rest"].Value + "").ToLowerInvariant(); var ext = m.Groups["ext"].Value.ToLowerInvariant();
                    string tag = rest.Contains("diff") ? "DIFF" : (rest.Contains("log") || ext == "trn") ? "LOG" : "?";
                    return new BackupFile { Name = name, Db = m.Groups["db"].Value.TrimEnd('_', '-'), Time = t, Tag = tag, Foreign = true };
                }
            }
            if (!AnyBackup.IsMatch(name)) return null;
            return new BackupFile { Name = name, Db = System.IO.Path.GetFileNameWithoutExtension(name), Time = fileTime, Tag = "?", Foreign = true };
        }
        public static BackupFile Parse(string name)
        {
            var m = Pattern.Match(name);
            if (!m.Success)
            {
                var m2 = Pattern2.Match(name);
                if (!m2.Success) return null;
                DateTime t2;
                if (!DateTime.TryParseExact(m2.Groups["d"].Value + m2.Groups["t"].Value, "yyyyMMddHHmm", null, System.Globalization.DateTimeStyles.None, out t2)) return null;
                int n; if (m2.Groups["n"].Success && int.TryParse(m2.Groups["n"].Value, out n) && n > 1) t2 = t2.AddSeconds(Math.Min(59, n - 1));   // keep order inside a minute
                return new BackupFile { Name = name, Db = m2.Groups["db"].Value, Time = t2, Tag = "FULL", Label = m2.Groups["lbl"].Success ? FromCode(m2.Groups["lbl"].Value) : "" };
            }
            DateTime t;
            if (!DateTime.TryParseExact(m.Groups["d"].Value + m.Groups["t"].Value, "yyyyMMddHHmmss", null, System.Globalization.DateTimeStyles.None, out t)) return null;
            return new BackupFile { Name = name, Db = m.Groups["db"].Value, Time = t, Tag = m.Groups["k"].Value.ToUpperInvariant(), Label = m.Groups["lbl"].Success ? m.Groups["lbl"].Value.ToUpperInvariant() : "" };
        }
        public static bool Ours(string name, string db)
        {
            var f = Parse(name);
            return f != null && (db == null || string.Equals(f.Db, Util.SafeName(db), StringComparison.OrdinalIgnoreCase));
        }
    }

    // ---------- Archive + encryption ----------
    public static class FileCrypt
    {
        static readonly byte[] Magic = Encoding.ASCII.GetBytes("HKENC01\n");
        const int Iter = 200000;

        static void Keys(string pass, byte[] salt, int iter, out byte[] enc, out byte[] mac)
        {
            using (var k = new Rfc2898DeriveBytes(pass, salt, iter, HashAlgorithmName.SHA256))
            {
                var all = k.GetBytes(64); enc = all.Take(32).ToArray(); mac = all.Skip(32).ToArray();
            }
        }
        class MacStream : Stream
        {
            readonly Stream inner; readonly HMAC mac;
            public MacStream(Stream s, HMAC h) { inner = s; mac = h; }
            public override void Write(byte[] b, int o, int c) { mac.TransformBlock(b, o, c, null, 0); inner.Write(b, o, c); }
            public override bool CanRead { get { return false; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return true; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
            public override void Flush() { inner.Flush(); }
            public override int Read(byte[] b, int o, int c) { throw new NotSupportedException(); }
            public override long Seek(long o, SeekOrigin s) { throw new NotSupportedException(); }
            public override void SetLength(long v) { throw new NotSupportedException(); }
        }
        class Slice : Stream
        {
            readonly Stream inner; long left;
            public Slice(Stream s, long n) { inner = s; left = n; }
            public override int Read(byte[] b, int o, int c)
            {
                if (left <= 0) return 0;
                int n = inner.Read(b, o, (int)Math.Min(c, left)); left -= n; return n;
            }
            public override bool CanRead { get { return true; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return false; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
            public override void Flush() { }
            public override long Seek(long o, SeekOrigin s) { throw new NotSupportedException(); }
            public override void SetLength(long v) { throw new NotSupportedException(); }
            public override void Write(byte[] b, int o, int c) { throw new NotSupportedException(); }
        }

        public static void Encrypt(string src, string dst, string pass)
        {
            if (string.IsNullOrEmpty(pass)) throw new Exception("Kata sandi enkripsi kosong.");
            var salt = new byte[16]; var iv = new byte[16];
            using (var rng = RandomNumberGenerator.Create()) { rng.GetBytes(salt); rng.GetBytes(iv); }
            byte[] ek, mk; Keys(pass, salt, Iter, out ek, out mk);
            var header = new MemoryStream();
            header.Write(Magic, 0, 8); header.Write(BitConverter.GetBytes(Iter), 0, 4); header.Write(salt, 0, 16); header.Write(iv, 0, 16);
            var hb = header.ToArray();
            using (var hmac = new HMACSHA256(mk))
            using (var aes = Aes.Create())
            using (var outFs = new FileStream(dst, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20))
            {
                aes.Key = ek; aes.IV = iv; aes.Mode = CipherMode.CBC; aes.Padding = PaddingMode.PKCS7;
                outFs.Write(hb, 0, hb.Length); hmac.TransformBlock(hb, 0, hb.Length, null, 0);
                var ms = new MacStream(outFs, hmac);
                using (var inp = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
                using (var cs = new CryptoStream(ms, aes.CreateEncryptor(), CryptoStreamMode.Write))
                {
                    inp.CopyTo(cs, 1 << 20);
                    cs.FlushFinalBlock();
                    hmac.TransformFinalBlock(new byte[0], 0, 0);
                    outFs.Write(hmac.Hash, 0, 32);
                    outFs.Flush(true);
                }
            }
        }

        public static void Decrypt(string src, string dst, string pass)
        {
            if (string.IsNullOrEmpty(pass)) throw new Exception("File terenkripsi. Isi kata sandi enkripsi di job restore.");
            using (var fs = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
            {
                var hb = new byte[44];
                if (fs.Length < 44 + 32 + 16 || fs.Read(hb, 0, 44) != 44 || !hb.Take(8).SequenceEqual(Magic)) throw new Exception("Bukan file terenkripsi SQLBackupRestore.");
                int iter = BitConverter.ToInt32(hb, 8);
                if (iter < 1000 || iter > 10000000) throw new Exception("Header enkripsi tidak valid.");
                byte[] ek, mk; Keys(pass, hb.Skip(12).Take(16).ToArray(), iter, out ek, out mk);
                long body = fs.Length - 44 - 32;
                using (var hmac = new HMACSHA256(mk))
                {
                    hmac.TransformBlock(hb, 0, 44, null, 0);
                    var buf = new byte[1 << 20]; long left = body;
                    while (left > 0) { int n = fs.Read(buf, 0, (int)Math.Min(buf.Length, left)); if (n <= 0) throw new Exception("File terpotong."); hmac.TransformBlock(buf, 0, n, null, 0); left -= n; }
                    hmac.TransformFinalBlock(new byte[0], 0, 0);
                    var tag = new byte[32]; fs.Read(tag, 0, 32);
                    if (!Util.SlowEquals(tag, hmac.Hash)) throw new Exception("Kata sandi enkripsi salah atau file rusak (HMAC tidak cocok).");
                }
                fs.Position = 44;
                using (var aes = Aes.Create())
                {
                    aes.Key = ek; aes.IV = hb.Skip(28).Take(16).ToArray(); aes.Mode = CipherMode.CBC; aes.Padding = PaddingMode.PKCS7;
                    using (var cs = new CryptoStream(new Slice(fs, body), aes.CreateDecryptor(), CryptoStreamMode.Read))
                    using (var outFs = new FileStream(dst, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20))
                    { cs.CopyTo(outFs, 1 << 20); outFs.Flush(true); }
                }
            }
        }

        public static void Zip(string src, string dst)
        {
            using (var fs = new FileStream(dst, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20))
            using (var za = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                var e = za.CreateEntry(System.IO.Path.GetFileName(src), CompressionLevel.Optimal);
                e.LastWriteTime = File.GetLastWriteTime(src);
                using (var es = e.Open())
                using (var inp = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20)) inp.CopyTo(es, 1 << 20);
            }
        }
        public static void Unzip(string src, string dst)
        {
            using (var za = ZipFile.OpenRead(src))
            {
                var e = za.Entries.FirstOrDefault(x => x.Name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase) || x.Name.EndsWith(".trn", StringComparison.OrdinalIgnoreCase));
                if (e == null) throw new Exception("ZIP tidak berisi file .bak/.trn.");
                using (var es = e.Open())
                using (var outFs = new FileStream(dst, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20)) es.CopyTo(outFs, 1 << 20);
            }
        }
    }
}

