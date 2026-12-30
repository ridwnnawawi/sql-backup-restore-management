// SQLBackupRestore - backup and restore engines (run in their own process: --run / --restore)
using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace SQLBackupRestore
{
    public static class Engine
    {
        // ---------- validation ----------
        public static string Validate(Job j)
        {
            if (string.IsNullOrWhiteSpace(j.Name)) return "Isi nama job.";
            if (string.IsNullOrWhiteSpace(j.Server) || j.Server.IndexOfAny(new[] { ';', '{', '}' }) >= 0) return "Periksa alamat SQL Server.";
            if (j.Auth == "sql" && (string.IsNullOrWhiteSpace(j.User) || string.IsNullOrEmpty(j.Pass))) return "Isi pengguna dan kata sandi SQL.";
            if (j.IsRestore)
            {
                if (j.Source == null || (j.Source.Type == "folder" && !Util.IsAbsPath(j.Source.Path)) || (j.Source.Type == "ftp" && string.IsNullOrWhiteSpace(j.Source.Host))) return "Tentukan sumber backup (folder atau FTP).";
                if (string.IsNullOrWhiteSpace(j.TargetDb) || j.TargetDb.IndexOfAny(new[] { ']', '[', ';', '\'' }) >= 0 || j.TargetDb.Trim() != j.TargetDb) return "Nama database tujuan tidak valid.";
                if (!string.IsNullOrEmpty(j.DataDir) && !Util.IsAbsPath(j.DataDir)) return "Folder data tidak valid.";
                if (!string.IsNullOrEmpty(j.LogDir) && !Util.IsAbsPath(j.LogDir)) return "Folder log tidak valid.";
                if (!string.IsNullOrEmpty(j.WorkServer) && !Util.IsAbsPath(j.WorkServer)) return "Folder kerja di server tidak valid.";
                return null;
            }
            if (!j.AllDatabases && (j.Databases == null || j.Databases.Count == 0)) return "Pilih setidaknya satu database.";
            if (!Util.IsAbsPath(j.ServerFolder)) return "Folder backup di SQL Server harus berupa path absolut, misalnya D:\\Backup atau \\\\NAS\\Backup.";
            if (!string.IsNullOrEmpty(j.LocalView) && !Util.IsAbsPath(j.LocalView)) return "Folder 'dilihat dari PC ini' tidak valid.";
            if (j.EncryptFile && string.IsNullOrEmpty(j.FilePass)) return "Isi kata sandi enkripsi.";
            foreach (var d in j.Destinations.Where(x => x.Enabled))
            {
                if (d.Type == "folder" && !Util.IsAbsPath(d.Path)) return "Folder tujuan tidak valid: " + d.Path;
                if (d.Type == "ftp" && string.IsNullOrWhiteSpace(d.Host)) return "Host FTP kosong.";
            }
            if (j.DeleteServerBak && !j.Destinations.Any(x => x.Enabled)) return "Hapus .bak di server hanya boleh bila ada tujuan penyimpanan aktif.";
            if (j.Scheduled && !System.Text.RegularExpressions.Regex.IsMatch(j.FullTime ?? "", @"^([01]\d|2[0-3]):[0-5]\d$")) return "Format jam jadwal HH:MM, misalnya 23:00.";
            if (j.MailEnabled && (string.IsNullOrWhiteSpace(j.SmtpHost) || string.IsNullOrWhiteSpace(j.MailTo))) return "Lengkapi server SMTP dan alamat email penerima.";
            if (j.TgEnabled && (string.IsNullOrEmpty(j.TgToken) || string.IsNullOrWhiteSpace(j.TgChat))) return "Lengkapi token bot dan Chat ID Telegram.";
            return null;
        }

        // ---------- entry from command line ----------
        public static int RunFromCli(string jobId, string type, string trigger, string point, string asOf = null, string label = null)
        {
            var job = Store.LoadJob(jobId);
            if (job == null) return 4;
            using (var mx = new Mutex(false, "Local\\" + AppInfo.Name + "-job-" + job.Id))
            {
                bool got = false;
                try { got = mx.WaitOne(TimeSpan.FromMinutes(30)); } catch (AbandonedMutexException) { got = true; }
                if (!got) return 5;
                try { return job.IsRestore ? Restore(job, point, trigger) : Backup(job, type, trigger, ParseAsOf(asOf), label); }
                finally { mx.ReleaseMutex(); }
            }
        }

        // Starts a run in a separate process (UI / web / Telegram all use this path).
        static DateTime? ParseAsOf(string s)
        {
            DateTime t;
            if (!string.IsNullOrEmpty(s) && DateTime.TryParseExact(s, "yyyy-MM-ddTHH:mm:ss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out t)) return t;
            return null;
        }
        public static Process Launch(Job j, string type, string trigger, string point, DateTime? asOf = null, string label = null)
        {
            var exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
            string args = (j.IsRestore ? "--restore " : "--run ") + j.Id + " --trigger " + trigger;
            if (!j.IsRestore) args += " --type " + (type ?? "full");
            if (!string.IsNullOrEmpty(point)) args += " --point \"" + point.Replace("\"", "") + "\"";
            if (asOf.HasValue) args += " --as-of " + asOf.Value.ToString("yyyy-MM-ddTHH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
            var cl = BackupFile.CleanLabel(label); if (cl.Length > 0) args += " --label " + cl;
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(exe) };
            return Process.Start(psi);
        }

        [ThreadStatic] static DateTime? fileTime;
        [ThreadStatic] static TimeSpan nameShift;
        [ThreadStatic] static string fileLabel;
        static RunRecord NewRecord(Job j, string type, string trigger)
        {
            var r = new RunRecord
            {
                Id = Store.NewId(), JobId = j.Id, JobName = j.Name, Kind = j.Kind, Type = type, Trigger = trigger ?? "manual",
                Start = DateTime.Now.ToString("s"), State = "run", Server = j.Server, Pid = Process.GetCurrentProcess().Id
            };
            Store.SaveRun(r);
            return r;
        }
        static int Finish(Job j, RunRecord r, RunLog log)
        {
            r.End = DateTime.Now.ToString("s");
            log.Write(r.State == "ok" ? "OK" : r.State == "warn" ? "WARN" : "GAGAL", "Selesai · " + Util.StateName(r.State));
            Store.SaveRun(r);
            Notify.Send(j, r, log);
            return r.State == "ok" ? 0 : r.State == "warn" ? 3 : r.State == "partial" ? 2 : 1;
        }

        // ---------- BACKUP ----------
        // a second backup in the same minute with the same label gets _2, _3 ... (BACKUP ... WITH INIT would overwrite)
        static string UniqueLeaf(Sql sql, Job j, string db, DateTime when, string tag, string label, RunLog log)
        {
            var made = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try { foreach (var r in Store.Runs(j.Id, 40)) foreach (var it in r.Items) if (!string.IsNullOrEmpty(it.File)) made.Add(it.File); } catch { }
            string localDir = string.IsNullOrEmpty(j.LocalView) ? j.ServerFolder : j.LocalView;
            for (int n = 1; n < 100; n++)
            {
                var leaf = BackupFile.Make(db, when, tag, label, n);
                if (made.Contains(leaf) || made.Contains(leaf + ".zip") || made.Contains(leaf + ".hkenc") || made.Contains(leaf + ".zip.hkenc")) continue;
                bool exists = false;
                try { exists = File.Exists(Util.Join(localDir, leaf)); } catch { }
                if (!exists)
                    try
                    {
                        var t = sql.Table("EXEC master.dbo.xp_fileexist " + Util.Q(Util.Join(j.ServerFolder, leaf)));
                        exists = t.Rows.Count > 0 && Convert.ToInt32(t.Rows[0][0]) == 1;
                    }
                    catch { }
                if (!exists) return leaf;
            }
            return BackupFile.Make(db, when.AddSeconds(DateTime.Now.Second), tag, label, 100 + DateTime.Now.Second);
        }

        public static int Backup(Job j, string type, string trigger, DateTime? asOf = null, string label = null)
        {
            if (type == "diff" || type == "log")
            {
                // only Full backups are offered now; an old Diff/Log task removes itself
                try { Scheduler.RemoveExtra(j); } catch { }
                return 0;
            }
            type = "full";
            var r = NewRecord(j, type, trigger);
            label = BackupFile.CleanLabel(label);
            fileTime = asOf; fileLabel = label;
            if (asOf.HasValue || label.Length > 0) { r.FileDate = asOf.HasValue ? asOf.Value.ToString("s") : ""; r.FileLabel = label; Store.SaveRun(r); }
            var log = new RunLog(r.Id);
            log.Info(AppInfo.Title + " " + AppInfo.Version + " · memulai backup " + Util.ModeName(type) + " · job " + j.Name + " · " + Util.TriggerName(trigger));
            if (asOf.HasValue) log.Info("Tanggal di nama file: " + asOf.Value.ToString("dddd, dd MMMM yyyy HH:mm", Util.Id) + " (diatur manual; jam Windows " + DateTime.Now.ToString("dd/MM/yyyy HH:mm") + ")" + (label.Length > 0 ? " · " + BackupFile.LabelText(label) : ""));
            else if (label.Length > 0) log.Info("Keterangan di nama file: " + BackupFile.LabelText(label));
            int ok = 0, fail = 0, warn = 0;
            var err = Validate(j);
            if (err != null) { log.Error(err); r.State = "fail"; r.Error = err; return Finish(j, r, log); }
            try
            {
                using (var sql = new Sql(j, m => log.Info("SQL: " + m)))
                {
                    log.Ok("Terhubung ke " + j.Server + " · " + sql.Version);
                    // file names follow the SQL Server clock (same date as inside the backup)
                    DateTime sqlNow;
                    if (!DateTime.TryParse(Convert.ToString(sql.Scalar("SELECT CONVERT(varchar(23),GETDATE(),126)")), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out sqlNow)) sqlNow = DateTime.Now;
                    nameShift = sqlNow - DateTime.Now;
                    if (Math.Abs(nameShift.TotalMinutes) >= 2) log.Info("Jam SQL Server berbeda " + Util.Span(nameShift.Duration()) + " dari PC ini; nama file mengikuti jam SQL Server.");
                    if (!string.IsNullOrWhiteSpace(j.PreSql)) { log.Info("Menjalankan skrip sebelum backup."); sql.Exec(j.PreSql); }
                    var online = sql.Databases();
                    var dbs = j.AllDatabases ? online.Select(d => d.Name).ToList() : j.Databases;
                    foreach (var db in dbs)
                    {
                        try
                        {
                            var info = online.FirstOrDefault(d => d.Name == db);
                            if (info == null) throw new Exception("Database '" + db + "' tidak ditemukan atau tidak online.");
                            int res = BackupOne(j, sql, info, type, r, log);
                            if (res == 1) ok++; else if (res == 2) { ok++; warn++; } else warn++;
                        }
                        catch (Exception ex) { fail++; var m = Explain(ex); log.Error(db + ": " + m); r.Error = m; }
                        Store.SaveRun(r);
                    }
                    if (!string.IsNullOrWhiteSpace(j.PostSql))
                    {
                        try { log.Info("Menjalankan skrip sesudah backup."); sql.Exec(j.PostSql); }
                        catch (Exception ex) { warn++; log.Warn("Skrip sesudah backup gagal: " + ex.Message); }
                    }
                }
            }
            catch (Exception ex) { fail++; log.Error(ex.Message); r.Error = ex.Message; }
            r.Bytes = r.Items.Sum(i => i.Size);
            r.State = fail == 0 ? (warn == 0 ? "ok" : "warn") : (ok > 0 ? "partial" : "fail");
            return Finish(j, r, log);
        }

        // 1 = ok, 2 = backup ok but a destination/retention warning, 3 = skipped
        static int BackupOne(Job j, Sql sql, DbInfo db, string type, RunRecord rec, RunLog log)
        {
            string kind = type;
            if (kind == "log")
            {
                if (db.Recovery == "SIMPLE") { log.Warn(db.Name + ": recovery model SIMPLE, backup log dilewati."); return 3; }
                var lsn = sql.Scalar("SELECT CONVERT(nvarchar(40),last_log_backup_lsn) FROM sys.database_recovery_status WHERE database_id=DB_ID(" + Util.Q(db.Name) + ")");
                if (lsn == null) { log.Info(db.Name + ": belum ada basis Full untuk rantai log, membuat Full terlebih dahulu."); kind = "full"; }
            }
            if (kind == "diff")
            {
                var bas = sql.Scalar("SELECT CONVERT(nvarchar(40),differential_base_lsn) FROM sys.master_files WHERE database_id=DB_ID(" + Util.Q(db.Name) + ") AND file_id=1");
                if (bas == null) { log.Info(db.Name + ": belum ada basis Full untuk diferensial, membuat Full terlebih dahulu."); kind = "full"; }
            }
            string tag = kind == "copy" ? "COPY" : kind == "diff" ? "DIFF" : kind == "log" ? "LOG" : "FULL";
            // manual (closing) date: chosen date + minute; file names carry date + time without seconds
            var when = fileTime.HasValue ? fileTime.Value.Date.AddHours(fileTime.Value.Hour).AddMinutes(fileTime.Value.Minute).AddSeconds(DateTime.Now.Second) : DateTime.Now + nameShift;
            when = new DateTime(when.Year, when.Month, when.Day, when.Hour, when.Minute, when.Second);
            Transfer.StampTime = fileTime.HasValue ? (DateTime?)when : null;
            string leaf = UniqueLeaf(sql, j, db.Name, when, tag, fileLabel, log);
            string serverPath = Util.Join(j.ServerFolder, leaf);
            log.Info(db.Name + ": " + Util.ModeName(kind) + " → " + serverPath);
            string with = "INIT, NAME=" + Util.Q(AppInfo.Name + " " + db.Name + " " + tag) + ", CHECKSUM, STATS=10";
            if (kind == "copy") with += ", COPY_ONLY";
            if (kind == "diff") with += ", DIFFERENTIAL";
            string cmd = "BACKUP " + (kind == "log" ? "LOG " : "DATABASE ") + Util.B(db.Name) + " TO DISK=" + Util.Q(serverPath) + " WITH " + with;
            try { sql.Exec(cmd + (j.NativeCompression ? ", COMPRESSION" : "")); }
            catch (SqlFail ex)
            {
                if (!j.NativeCompression || ex.Message.IndexOf("COMPRESSION", StringComparison.OrdinalIgnoreCase) < 0) throw;
                log.Warn("Edisi SQL Server tidak mendukung kompresi native, backup diulang tanpa kompresi.");
                sql.Exec(cmd);
            }
            if (j.Verify)
            {
                sql.Exec("RESTORE VERIFYONLY FROM DISK=" + Util.Q(serverPath) + " WITH FILE=1, CHECKSUM");
                log.Ok(db.Name + ": RESTORE VERIFYONLY + CHECKSUM lolos.");
            }
            else log.Ok(db.Name + ": backup selesai.");
            var item = new RunItem { Db = db.Name, Type = kind, File = leaf, ServerPath = serverPath };
            var sz = sql.Scalar("SELECT TOP 1 CONVERT(nvarchar(30),ISNULL(compressed_backup_size,backup_size)) FROM msdb.dbo.backupset b JOIN msdb.dbo.backupmediafamily m ON m.media_set_id=b.media_set_id WHERE m.physical_device_name=" + Util.Q(serverPath) + " ORDER BY b.backup_set_id DESC");
            long sizeVal; if (sz != null && long.TryParse(Convert.ToString(sz).Split('.')[0], out sizeVal)) item.Size = sizeVal;
            rec.Items.Add(item);

            int result = 1;
            var dests = j.Destinations.Where(d => d.Enabled).ToList();
            string localDir = string.IsNullOrEmpty(j.LocalView) ? j.ServerFolder : j.LocalView;
            string localBak = Util.Join(localDir, leaf);
            bool needLocal = dests.Count > 0 || j.Zip || j.EncryptFile || j.ServerKeepDays > 0;
            if (!needLocal) return 1;
            if (!File.Exists(localBak))
            {
                item.Note = "tidak terlihat dari PC ini";
                log.Warn("File backup tidak terlihat dari PC ini: " + localBak + ". Isi 'Folder yang sama dilihat dari PC ini' (mis. \\\\SERVER\\Backup) agar bisa dikompres/disalin.");
                return 2;
            }
            if (item.Size <= 0) item.Size = new FileInfo(localBak).Length;
            if (Transfer.StampTime.HasValue) Transfer.Stamp(localBak, Transfer.StampTime.Value);
            var temps = new List<string>();
            try
            {
                string work = localBak, finalLeaf = leaf;
                if (j.Zip)
                {
                    var z = localBak + ".zip"; FileCrypt.Zip(work, z); temps.Add(z); work = z; finalLeaf += ".zip";
                    log.Ok("Dikompres ZIP · " + Util.Size(new FileInfo(z).Length));
                }
                if (j.EncryptFile)
                {
                    var e = work + ".hkenc"; FileCrypt.Encrypt(work, e, Store.Unprotect(j.FilePass)); temps.Add(e); work = e; finalLeaf += ".hkenc";
                    log.Ok("Dienkripsi AES-256 (HKENC).");
                }
                if (dests.Count > 0)
                {
                    var sha = Util.Sha256File(work); item.Sha256 = sha;
                    int sent = 0;
                    foreach (var d in dests)
                    {
                        try { Transfer.Upload(d, work, finalLeaf, sha, log); sent++; }
                        catch (Exception ex) { result = 2; log.Warn("Tujuan " + d.Label() + " gagal: " + ex.Message); }
                        try { Transfer.Retain(d, db.Name, d.KeepDays, log); }
                        catch (Exception ex) { log.Warn("Retensi di " + d.Label() + " gagal: " + ex.Message); }
                    }
                    item.Note = sent + "/" + dests.Count + " tujuan";
                    if (j.DeleteServerBak && sent == dests.Count) { File.Delete(localBak); item.Note += " · .bak server dihapus"; log.Info("File .bak di server dihapus karena sudah tersimpan di semua tujuan."); }
                }
                else if (temps.Count > 0)
                {
                    // no destinations: keep processed artifact next to the .bak
                    temps.Remove(work); item.Note = "tersimpan " + Path.GetFileName(work);
                    if (work != localBak) { File.Delete(localBak); }
                }
            }
            finally { foreach (var t in temps) { try { File.Delete(t); } catch { } } }
            if (j.ServerKeepDays > 0)
            {
                try { Transfer.Retain(new Destination { Type = "folder", Path = localDir }, db.Name, j.ServerKeepDays, log); }
                catch (Exception ex) { log.Warn("Retensi folder server gagal: " + ex.Message); }
            }
            return result;
        }

        static string Explain(Exception ex)
        {
            if (ex is UnauthorizedAccessException)
                return ex.Message + " Beri akun Windows " + Environment.UserDomainName + "\\" + Environment.UserName + " izin Modify pada folder itu (file .bak dibuat oleh akun layanan SQL Server), mis. icacls \"D:\\Backup\" /grant \"" + Environment.UserName + ":(OI)(CI)M\".";
            return ex.Message;
        }

        // ---------- RESTORE ----------
        public static List<BackupFile> Chain(List<BackupFile> all, BackupFile target, bool useChain)
        {
            var same = all.Where(f => string.Equals(f.Db, target.Db, StringComparison.OrdinalIgnoreCase)).OrderBy(f => f.Time).ToList();
            if (target.IsFullBase || !useChain || target.Tag == "?") return new List<BackupFile> { target };
            var chain = new List<BackupFile>();
            if (target.Tag == "DIFF")
            {
                var b = same.LastOrDefault(f => f.Tag == "FULL" && f.Time < target.Time);
                if (b == null) throw new Exception("Backup Full dasar untuk diferensial ini tidak ditemukan di sumber.");
                chain.Add(b); chain.Add(target); return chain;
            }
            // prefer a regular Full: copy-only files may carry a manual (closing) date in their name
            var bas = same.LastOrDefault(f => f.Tag == "FULL" && f.Time < target.Time) ?? same.LastOrDefault(f => f.Tag == "COPY" && string.IsNullOrEmpty(f.Label) && f.Time < target.Time);
            if (bas == null) throw new Exception("Backup Full dasar untuk log ini tidak ditemukan di sumber.");
            chain.Add(bas);
            DateTime from = bas.Time;
            if (bas.Tag == "FULL")
            {
                var diff = same.LastOrDefault(f => f.Tag == "DIFF" && f.Time > bas.Time && f.Time < target.Time);
                if (diff != null) { chain.Add(diff); from = diff.Time; }
            }
            chain.AddRange(same.Where(f => f.Tag == "LOG" && f.Time > from && f.Time <= target.Time));
            return chain;
        }

        // Files from other tools (SQLBackupAndFTP, SSMS): read the real database, type and time from the backup header.
        public static int ResolveHeaders(Sql sql, Job j, List<BackupFile> files, Action<string> warn)
        {
            int n = 0;
            if (j.Source.Type != "folder") return 0;
            foreach (var f in files.Where(x => x.Foreign && x.Plain && !x.HeaderRead).OrderByDescending(x => x.Time).Take(300))
            {
                try
                {
                    var t = sql.Table("RESTORE HEADERONLY FROM DISK=" + Util.Q(f.Location));
                    if (t.Rows.Count < 1) continue;
                    var h = t.Rows[t.Rows.Count - 1];
                    int bt = Convert.ToInt32(h["BackupType"]);
                    bool copy = t.Columns.Contains("IsCopyOnly") && h["IsCopyOnly"] != DBNull.Value && Convert.ToInt32(h["IsCopyOnly"]) == 1;
                    f.Tag = bt == 1 ? (copy ? "COPY" : "FULL") : bt == 5 ? "DIFF" : bt == 2 ? "LOG" : "?";
                    f.Db = Util.SafeName(Convert.ToString(h["DatabaseName"]));
                    if (h["BackupStartDate"] is DateTime) f.Time = (DateTime)h["BackupStartDate"];
                    f.HeaderRead = true; n++;
                    if (t.Rows.Count > 1 && warn != null) warn(f.Name + " berisi " + t.Rows.Count + " backup set; yang dipakai hanya set pertama.");
                }
                catch (Exception ex) { if (warn != null) warn("Header " + f.Name + " tidak terbaca oleh SQL Server: " + ex.Message); }
            }
            return n;
        }

        public static int Restore(Job j, string point, string trigger)
        {
            var r = NewRecord(j, "restore", trigger);
            var log = new RunLog(r.Id);
            log.Info(AppInfo.Title + " " + AppInfo.Version + " · memulai restore · job " + j.Name);
            var err = Validate(j);
            if (err == null && string.IsNullOrEmpty(point ?? j.PointFile)) err = "Pilih file / titik restore terlebih dahulu.";
            if (err != null) { log.Error(err); r.State = "fail"; r.Error = err; return Finish(j, r, log); }
            var staged = new List<string>();
            bool singleUser = false; Sql sql = null;
            try
            {
                sql = new Sql(j, m => log.Info("SQL: " + m));
                log.Ok("Terhubung ke " + j.Server + " · " + sql.Version);
                var all = Transfer.List(j.Source, true);
                var target = all.FirstOrDefault(f => f.Name == (point ?? j.PointFile));
                if (target == null) throw new Exception("File " + (point ?? j.PointFile) + " tidak ditemukan di sumber " + j.Source.Label());
                if (all.Any(f => f.Foreign))
                {
                    int got = ResolveHeaders(sql, j, all, m => log.Warn(m));
                    if (got > 0) log.Info(got + " file dari aplikasi lain (mis. SQLBackupAndFTP) dibaca dari header backup.");
                }
                var chain = Chain(all, target, j.UseChain);
                log.Info("Rantai restore: " + string.Join(" → ", chain.Select(c => (c.Tag == "?" ? "FILE" : c.Tag) + " " + c.Time.ToString("dd/MM HH:mm"))));
                string dataDir = j.DataDir, logDir = j.LogDir, dd, ld;
                sql.DefaultDirs(out dd, out ld);
                if (string.IsNullOrEmpty(dataDir)) dataDir = dd;
                if (string.IsNullOrEmpty(logDir)) logDir = ld;
                bool exists = sql.DbExists(j.TargetDb);
                if (exists && !j.Overwrite) throw new Exception("Database '" + j.TargetDb + "' sudah ada. Aktifkan opsi Timpa atau gunakan nama lain.");
                if (exists)
                {
                    int id = Convert.ToInt32(sql.Scalar("SELECT database_id FROM sys.databases WHERE name=" + Util.Q(j.TargetDb)));
                    if (id <= 4) throw new Exception("Database sistem tidak boleh ditimpa.");
                }
                string pass = Store.Unprotect(j.FilePass);
                for (int i = 0; i < chain.Count; i++)
                {
                    var f = chain[i]; bool last = i == chain.Count - 1;
                    string serverPath = Stage(j, f, pass, staged, log);
                    var head = sql.Table("RESTORE HEADERONLY FROM DISK=" + Util.Q(serverPath));
                    if (head.Rows.Count < 1) throw new Exception("Header backup kosong: " + f.Name);
                    var h = head.Rows[0];
                    int btype = Convert.ToInt32(h["BackupType"]);
                    string srcDb = Convert.ToString(h["DatabaseName"]);
                    log.Info(f.Name + " · database asal " + srcDb + " · jenis " + (btype == 1 ? "Full" : btype == 5 ? "Diferensial" : btype == 2 ? "Log" : btype.ToString()) + " · selesai " + (h["BackupFinishDate"] is DateTime ? ((DateTime)h["BackupFinishDate"]).ToString("dd/MM/yyyy HH:mm:ss") : Convert.ToString(h["BackupFinishDate"])));
                    if (i == 0)
                    {
                        if (btype != 1) throw new Exception("File pertama rantai harus backup Full.");
                        if (exists && j.SafetyBackup)
                        {
                            string safeDir = string.IsNullOrEmpty(j.WorkServer) ? Path.GetDirectoryName(serverPath) : j.WorkServer;
                            string safe = Util.Join(safeDir, BackupFile.Make(j.TargetDb, DateTime.Now, "COPY").Replace("_COPY.bak", "_SAFETY.bak"));
                            log.Info("Membuat backup pengaman sebelum ditimpa: " + safe);
                            sql.Exec("BACKUP DATABASE " + Util.B(j.TargetDb) + " TO DISK=" + Util.Q(safe) + " WITH COPY_ONLY, INIT, CHECKSUM, STATS=25");
                            log.Ok("Backup pengaman selesai.");
                        }
                        if (exists && j.CloseConnections)
                        {
                            log.Info("Memutus koneksi lain ke " + j.TargetDb + " (SINGLE_USER WITH ROLLBACK IMMEDIATE).");
                            sql.Exec("ALTER DATABASE " + Util.B(j.TargetDb) + " SET SINGLE_USER WITH ROLLBACK IMMEDIATE");
                            singleUser = true;
                        }
                        var files = sql.Table("RESTORE FILELISTONLY FROM DISK=" + Util.Q(serverPath) + " WITH FILE=1");
                        var moves = new List<string>(); int nd = 0, nl = 0, nx = 0;
                        foreach (DataRow fr in files.Rows)
                        {
                            string logical = Convert.ToString(fr["LogicalName"]), t = Convert.ToString(fr["Type"]).Trim();
                            string phys;
                            if (t == "L") phys = Util.Join(logDir, j.TargetDb + (nl++ == 0 ? "_log.ldf" : "_log" + nl + ".ldf"));
                            else if (t == "D") phys = Util.Join(dataDir, j.TargetDb + (nd++ == 0 ? ".mdf" : "_" + nd + ".ndf"));
                            else phys = Util.Join(dataDir, j.TargetDb + "_" + (t == "S" ? "fs" : "ft") + (++nx));
                            moves.Add("MOVE " + Util.Q(logical) + " TO " + Util.Q(phys));
                        }
                        log.Info("Lokasi file: data " + dataDir + " · log " + logDir);
                        string cmd = "RESTORE DATABASE " + Util.B(j.TargetDb) + " FROM DISK=" + Util.Q(serverPath) + " WITH FILE=1, " + (last ? "RECOVERY" : "NORECOVERY") + ", STATS=10" + (exists ? ", REPLACE" : "") + ", " + string.Join(", ", moves);
                        sql.Exec(cmd);
                    }
                    else if (btype == 5)
                        sql.Exec("RESTORE DATABASE " + Util.B(j.TargetDb) + " FROM DISK=" + Util.Q(serverPath) + " WITH FILE=1, " + (last ? "RECOVERY" : "NORECOVERY") + ", STATS=25");
                    else
                    {
                        try { sql.Exec("RESTORE LOG " + Util.B(j.TargetDb) + " FROM DISK=" + Util.Q(serverPath) + " WITH FILE=1, " + (last ? "RECOVERY" : "NORECOVERY")); }
                        catch (SqlFail ex)
                        {
                            if (ex.Number != 4326 || last) throw;
                            log.Info(f.Name + " sudah tercakup oleh backup sebelumnya, dilewati.");
                        }
                    }
                    log.Ok("Dipulihkan: " + f.Name);
                    r.Items.Add(new RunItem { Db = j.TargetDb, Type = f.Kind, File = f.Name, Size = f.Size });
                    Unstage(staged);
                    Store.SaveRun(r);
                }
                // the last log may have been skipped by 4326 handling only if not last; ensure DB is online
                var state = Convert.ToString(sql.Scalar("SELECT state_desc FROM sys.databases WHERE name=" + Util.Q(j.TargetDb)));
                if (state == "RESTORING") { sql.Exec("RESTORE DATABASE " + Util.B(j.TargetDb) + " WITH RECOVERY"); state = "ONLINE"; }
                { try { sql.Exec("ALTER DATABASE " + Util.B(j.TargetDb) + " SET MULTI_USER"); } catch { } singleUser = false; }
                log.Ok("Restore selesai · database " + j.TargetDb + " " + state);
                if (j.CheckDb)
                {
                    log.Info("Menjalankan DBCC CHECKDB...");
                    sql.Exec("DBCC CHECKDB(" + Util.B(j.TargetDb) + ") WITH NO_INFOMSGS");
                    log.Ok("DBCC CHECKDB tanpa kesalahan.");
                }
                r.State = "ok";
            }
            catch (Exception ex)
            {
                var m = Explain(ex); log.Error(m); r.Error = m; r.State = "fail";
                if (singleUser && sql != null) { try { sql.Exec("ALTER DATABASE " + Util.B(j.TargetDb) + " SET MULTI_USER"); } catch { } }
            }
            finally
            {
                Unstage(staged);
                if (sql != null) sql.Dispose();
            }
            r.Bytes = r.Items.Sum(i => i.Size);
            return Finish(j, r, log);
        }

        // Make a backup file readable by SQL Server. Returns path as seen by SQL Server.
        static string Stage(Job j, BackupFile f, string pass, List<string> staged, RunLog log)
        {
            bool plain = !f.Zip && !f.Enc;
            if (plain && j.Source.Type == "folder" && string.IsNullOrEmpty(j.WorkServer)) return f.Location;
            if (string.IsNullOrEmpty(j.WorkServer))
                throw new Exception("File ini perlu disiapkan (FTP/ZIP/terenkripsi). Isi 'Folder kerja di SQL Server' pada Opsi restore.");
            string localDir = string.IsNullOrEmpty(j.WorkLocal) ? j.WorkServer : j.WorkLocal;
            if (!Directory.Exists(localDir)) throw new Exception("Folder kerja tidak dapat diakses dari PC ini: " + localDir);
            string tag = "_hsb_" + Util.RandomHex(3) + "_";
            string cur = Util.Join(localDir, tag + f.Name);
            log.Info("Menyiapkan " + f.Name + (j.Source.Type == "ftp" ? " (unduh FTP)" : ""));
            Transfer.Download(j.Source, f, cur); staged.Add(cur);
            if (f.Enc)
            {
                var dec = cur.Substring(0, cur.Length - ".hkenc".Length); FileCrypt.Decrypt(cur, dec, pass); staged.Add(dec); File.Delete(cur); cur = dec;
                log.Ok("Dekripsi berhasil, HMAC cocok.");
            }
            if (f.Zip)
            {
                var unz = cur.Substring(0, cur.Length - ".zip".Length); FileCrypt.Unzip(cur, unz); staged.Add(unz); File.Delete(cur); cur = unz;
                log.Ok("ZIP diekstrak.");
            }
            return Util.Join(j.WorkServer, Path.GetFileName(cur));
        }
        static void Unstage(List<string> staged)
        {
            foreach (var s in staged) { try { if (File.Exists(s)) File.Delete(s); } catch { } }
            staged.Clear();
        }
    }
}
