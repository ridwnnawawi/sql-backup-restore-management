// SQLBackupRestore - entry point
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace SQLBackupRestore
{
    public static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        static string Arg(string[] a, string name)
        {
            for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
            return null;
        }
        static bool Has(string[] a, string name) { return Array.IndexOf(a, name) >= 0; }

        [STAThread]
        public static int Main(string[] args)
        {
            WebAssets.Install();
            Store.Init();
            Theme.ApplyAccent(Store.Settings().Accent);
            if (Has(args, "--export-logs"))
            {
                // --export-logs day|week|month|year yyyy-MM-dd out.txt|out.csv [--job id]
                var per = Arg(args, "--export-logs"); var i = Array.IndexOf(args, "--export-logs");
                DateTime t; if (args.Length < i + 4 || !DateTime.TryParse(args[i + 2], out t)) { Console.WriteLine("Format: --export-logs day|week|month|year yyyy-MM-dd file.txt|file.csv [--job id]"); return 1; }
                t = t.Date; DateTime a = t, b = t.AddDays(1);
                if (per == "week") { a = t.AddDays(-(((int)t.DayOfWeek + 6) % 7)); b = a.AddDays(7); }
                else if (per == "month") { a = new DateTime(t.Year, t.Month, 1); b = a.AddMonths(1); }
                else if (per == "year") { a = new DateTime(t.Year, 1, 1); b = a.AddYears(1); }
                var list = Store.RunsBetween(Arg(args, "--job"), a, b); var outFile = args[i + 3];
                File.WriteAllText(outFile, outFile.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) ? Windows2.LogsCsv(list) : Windows2.LogsText(list, a.ToString("dd/MM/yyyy") + " – " + b.AddDays(-1).ToString("dd/MM/yyyy")), System.Text.Encoding.UTF8);
                Console.WriteLine(list.Count + " proses " + a.ToString("yyyy-MM-dd") + " .. " + b.AddDays(-1).ToString("yyyy-MM-dd") + " -> " + outFile);
                return 0;
            }
            var run = Arg(args, "--run"); var restore = Arg(args, "--restore");
            if (run != null || restore != null)
            {
                try { return Engine.RunFromCli(run ?? restore, Arg(args, "--type"), Arg(args, "--trigger") ?? "manual", Arg(args, "--point"), Arg(args, "--as-of"), Arg(args, "--label")); }
                catch { return 9; }
            }
            if (Has(args, "--bot-sim"))
            {
                try { Console.SetOut(new System.IO.StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false)) { AutoFlush = true }); } catch { }
                var cmds = args.SkipWhile(a => a != "--bot-sim").Skip(1).ToList();
                foreach (var reply in new RemoteService().Simulate(cmds)) Console.WriteLine("<<" + reply.Replace("\n", " | ") + ">>");
                Thread.Sleep(1500);
                return 0;
            }
            var dev = Array.IndexOf(args, "--device-action");   // tests: --device-action <web|telegram> <ip|chat> <kick|block|unblock|revoke|allow>
            if (dev >= 0 && args.Length > dev + 3)
            {
                try { Console.WriteLine(new RemoteService().DeviceAction(args[dev + 1], args[dev + 2], args[dev + 3])); return 0; }
                catch (Exception ex) { Console.WriteLine("ERR " + ex.Message); return 1; }
            }
            if (Has(args, "--serve"))
            {
                // headless remote service (web panel + Telegram bot) without the desktop window
                var svc = new RemoteService(); svc.Start(Store.Settings());
                Console.WriteLine(svc.Status);
                Thread.Sleep(Timeout.Infinite);
            }
            var sched = Arg(args, "--apply-schedule") ?? Arg(args, "--remove-schedule");
            if (sched != null)
            {
                var j = Store.LoadJob(sched); if (j == null) return 4;
                try { if (Has(args, "--remove-schedule")) Scheduler.Remove(j); else Scheduler.Apply(j, null); Console.WriteLine(Scheduler.NextRun(j)); return 0; }
                catch (Exception ex) { Console.WriteLine(ex.Message); return 1; }
            }
            if (Has(args, "--check-update") || Has(args, "--download-update"))
            {
                try
                {
                    var u = Updater.Check();
                    if (u == null) { Console.WriteLine("UP-TO-DATE " + AppInfo.Version); return 0; }
                    Console.WriteLine("AVAILABLE " + u.Version + " " + u.SetupUrl);
                    if (Has(args, "--download-update")) Console.WriteLine("VERIFIED " + Updater.Download(u, null));
                    if (Has(args, "--apply-update")) Updater.Launch(Updater.Download(u, null));
                    return 0;
                }
                catch (Exception ex) { Console.WriteLine("ERROR " + ex.Message); return 1; }
            }
            if (Has(args, "--repair-schedules")) { Console.WriteLine(Scheduler.RepairPaths(Store.Jobs())); return 0; }
            var ico = Arg(args, "--make-icon");
            if (ico != null) { MakeIcon(ico); return 0; }

            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) Theme.K = g.DpiX / 96f;

            var dshots = Arg(args, "--shot-dialogs");
            if (dshots != null)
            {
                var all = Store.Jobs(); var b = all.First(x => !x.IsRestore); var r = all.First(x => x.IsRestore);
                Action<string, Action> shotOf = (n, a) => { FormDialog.ShotPath = Path.Combine(dshots, n + ".png"); a(); };
                string pw;
                shotOf("d-connection", () => Dialogs.Connection(null, b));
                shotOf("d-databases", () => Dialogs.Databases(null, b));
                shotOf("d-kind", () => Dialogs.Kind(null, b));
                shotOf("d-folder", () => Dialogs.ServerFolder(null, b));
                shotOf("d-archive", () => Dialogs.Archive(null, b));
                shotOf("d-destinations", () => Dialogs.Destinations(null, b));
                shotOf("d-ftp", () => Dialogs.Destination(null, b.Destinations.First(x => x.Type == "ftp")));
                foreach (var st in new[] { "run", "ok", "warn", "fail" })
                {
                    var rr = Store.Runs(b.Id, 50).FirstOrDefault(x => x.State == st);
                    if (rr != null) shotOf("log-" + st, () => Windows2.Log(null, rr.Id));
                }
                shotOf("d-closing", () => { var st = Store.Settings(); st.LastFileDate = DateTime.Today.AddDays(-4).AddHours(16.5).ToString("s"); st.LastFileLabel = "AFTER-CLOSING"; st.LastFileDateSetAt = DateTime.Now.ToString("s"); Store.SaveSettings(st); DateTime? ao; string lb; Dialogs.ConfirmBackup(null, b, "Full", "FULL", out ao, out lb); });
                shotOf("d-update", () => UpdateUi.Show(null, new UpdateInfo { Version = "2.2", Published = DateTime.Now, PageUrl = "https://github.com/", Notes = "- Folder per tahun/bulan otomatis di tujuan folder/NAS\n- Restore file .bak dari SQLBackupAndFTP\n- Update otomatis dari GitHub" }));
                shotOf("d-dest-folder", () => { var f = b.Destinations.FirstOrDefault(x => x.Type == "folder") ?? new Destination { Path = @"C:\BACKUP DB" }; f.SubFolder = @"{yyyy}\{MM}. {MMMM}"; Dialogs.Destination(null, f); });
                shotOf("d-schedule", () => Dialogs.Schedule(null, b, out pw));
                shotOf("d-notify", () => Dialogs.Notifications(null, b));
                shotOf("d-source", () => Dialogs.Source(null, r));
                shotOf("d-target", () => Dialogs.Target(null, r));
                shotOf("d-ropts", () => Dialogs.RestoreOptions(null, r));
                shotOf("d-confirm", () => Dialogs.ConfirmRestore(null, r));
                shotOf("d-export", () => Windows2.ExportLogs(null, b));
                shotOf("d-help", () => Windows2.Help(null));
                shotOf("d-settings", () => Windows2.Settings(null, null, new UpdateInfo { Version = "9.9" }));
                return 0;
            }
            var rshot = Arg(args, "--shot-remote");
            if (rshot != null)
            {
                // tests: live remote service + bot simulation, wait (SQLBACKUPRESTORE_SHOT_WAIT ms) so a test can log in, then shoot Pengaturan + Akses dari HP
                var svc = new RemoteService(); svc.Start(Store.Settings());
                svc.Simulate(new[] { "/status" });
                Console.WriteLine(svc.Status);
                int wait; if (!int.TryParse(Environment.GetEnvironmentVariable("SQLBACKUPRESTORE_SHOT_WAIT"), out wait)) wait = 0;
                Thread.Sleep(wait);
                foreach (var x in svc.Devices()) Console.WriteLine("DEVICE|" + x.Via + "|" + x.Name + "|" + x.Address + "|" + x.Online + "|" + x.Denied + "|" + x.Detail);
                Environment.SetEnvironmentVariable("SQLBACKUPRESTORE_SHOT_WAIT", "");
                FormDialog.ShotPath = rshot; Windows2.Remote(null, svc);
                FormDialog.ShotPath = Path.ChangeExtension(rshot, null) + "-settings.png"; Windows2.Settings(null, svc, null);
                svc.Stop();
                return 0;
            }
            var wshot = Arg(args, "--shot-web");
            if (wshot != null)
            {
                // tests: render the modern UI with the data folder in SQLBACKUPRESTORE_DATA, save a PNG, print a self-check
                MainForm.Headless = true; MainForm.ShotWeb = wshot;
                FormDialog.ShotPath = Environment.GetEnvironmentVariable("SQLBACKUPRESTORE_SHOT_DIALOG");   // dialogs opened from the page save a PNG and close
                var f = new MainForm(false) { StartPosition = FormStartPosition.Manual, Location = new Point(20, 20), Size = new Size(1400, 860), ShowInTaskbar = false };
                int w, h; if (int.TryParse(Arg(args, "--w"), out w) && int.TryParse(Arg(args, "--h"), out h)) f.Size = new Size(w, h);
                Application.Run(f);
                return 0;
            }
            var shot = Arg(args, "--screenshot");
            if (shot != null)
            {
                MainForm.Headless = true;
                var f = new MainForm(false) { ScreenshotPath = shot, StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000) };
                int w, h; if (int.TryParse(Arg(args, "--w"), out w) && int.TryParse(Arg(args, "--h"), out h)) f.Size = new Size(w, h);
                Application.Run(f);
                return 0;
            }

            bool created;
            using (var mx = new Mutex(true, "Local\\" + AppInfo.Name + "-ui", out created))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\" + AppInfo.Name + "-show"))
            {
                if (!created) { show.Set(); return 0; }
                Application.ThreadException += (s, e) => MessageBox.Show("Terjadi kesalahan: " + e.Exception.Message, AppInfo.Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                var form = new MainForm(Has(args, "--tray"));
                var t = new Thread(() =>
                {
                    while (true)
                    {
                        show.WaitOne();
                        try { form.BeginInvoke(new Action(form.ShowMain)); } catch { return; }
                    }
                }) { IsBackground = true };
                t.Start();
                Application.Run(form);
            }
            return 0;
        }

        public static void LogError(string msg)
        {
            try { File.AppendAllText(Store.P("ui-errors.log"), DateTime.Now.ToString("s") + "  " + msg + Environment.NewLine); } catch { }
        }

        // Writes a multi-size .ico (PNG entries) from the vector logo.
        static void MakeIcon(string path)
        {
            int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
            var pngs = new byte[sizes.Length][];
            for (int i = 0; i < sizes.Length; i++)
                using (var b = Theme.Logo(sizes[i])) using (var ms = new MemoryStream()) { b.Save(ms, ImageFormat.Png); pngs[i] = ms.ToArray(); }
            using (var fs = File.Create(path))
            using (var w = new BinaryWriter(fs))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
                    w.Write(pngs[i].Length); w.Write(offset); offset += pngs[i].Length;
                }
                foreach (var p in pngs) w.Write(p);
            }
        }
    }
}
