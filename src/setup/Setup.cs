// SQLBackupRestore - installer / uninstaller (Setup.exe). Built with csc.exe from .NET Framework 4.8.
// Usage:  SQLBackupRestore-Setup.exe            interactive install / update
//         SQLBackupRestore-Setup.exe /S [/D=dir] [/firewall]   silent install
//         Uninstall.exe /uninstall [/S]       (registered in Settings -> Apps)
//         /test-root <dir>                    sandbox for automated tests (no admin, no HKLM, no firewall)
// Every install/update checks the Microsoft Edge WebView2 Runtime (modern UI) and installs it silently when missing
// (Microsoft Evergreen bootstrapper, Authenticode-verified). Without it the app falls back to the classic UI.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Reflection;
using System.Security.Principal;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SQLBackupRestore.Setup
{
    public class Paths
    {
        public string TestRoot, InstallDir, StartMenu, Desktop;
        public bool Test { get { return TestRoot != null; } }
        public Paths(string testRoot)
        {
            TestRoot = testRoot;
            if (Test)
            {
                InstallDir = Path.Combine(testRoot, "Program Files", AppInfo.Name);
                StartMenu = Path.Combine(testRoot, "StartMenu", AppInfo.Title);
                Desktop = Path.Combine(testRoot, "Desktop");
            }
            else
            {
                InstallDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), AppInfo.Name);
                StartMenu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), AppInfo.Title);
                Desktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
            }
        }
        public RegistryKey UninstallKey(bool write)
        {
            const string sub = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + AppInfo.Name;
            if (Test) return write ? Registry.CurrentUser.CreateSubKey(@"Software\SQLBackupRestoreSetupTest\" + AppInfo.Name) : Registry.CurrentUser.OpenSubKey(@"Software\SQLBackupRestoreSetupTest\" + AppInfo.Name);
            var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            return write ? hklm.CreateSubKey(sub) : hklm.OpenSubKey(sub);
        }
        public string Installed()
        {
            using (var k = UninstallKey(false)) return k == null ? null : k.GetValue("InstallLocation") as string;
        }
    }

    public static class Ops
    {
        public const string FirewallRule = AppInfo.Name + " Panel HP";
        public static bool IsAdmin() { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
        public static bool DotNet48()
        {
            using (var k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full"))
            {
                var v = k == null ? null : k.GetValue("Release");
                return v is int && (int)v >= 528040;
            }
        }
        public static Process[] Running(string dir)
        {
            return Process.GetProcessesByName(AppInfo.Name).Where(p =>
            {
                try { return dir == null || p.MainModule.FileName.StartsWith(dir, StringComparison.OrdinalIgnoreCase); } catch { return true; }
            }).ToArray();
        }
        static void Extract(string res, string dest)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(res))
            {
                if (s == null) throw new Exception("Paket installer rusak (resource " + res + " tidak ada).");
                var tmp = dest + ".new";
                using (var f = File.Create(tmp)) s.CopyTo(f);
                if (File.Exists(dest)) File.Delete(dest);
                File.Move(tmp, dest);
            }
        }
        static void Shortcut(string lnk, string target, string args, string icon, string desc)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(lnk));
            dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic l = sh.CreateShortcut(lnk);
            l.TargetPath = target; l.Arguments = args ?? ""; l.WorkingDirectory = Path.GetDirectoryName(target);
            l.IconLocation = icon + ",0"; l.Description = desc; l.Save();
        }
        static int Run(string exe, string args)
        {
            var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true });
            p.WaitForExit(); return p.ExitCode;
        }

        // ---------- Microsoft Edge WebView2 Runtime ----------
        public const string WebView2Url = "https://go.microsoft.com/fwlink/p/?LinkId=2124703"; // Evergreen bootstrapper
        public static Action Pump;   // UI message pump while waiting (interactive setup), null in silent mode
        public static string Note;   // warning shown after install (e.g. WebView2 could not be installed)

        public static string WebView2Version()
        {
            const string id = @"Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
            var keys = new[] { Tuple.Create(RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\" + id), Tuple.Create(RegistryHive.LocalMachine, @"SOFTWARE\" + id), Tuple.Create(RegistryHive.CurrentUser, @"Software\" + id) };
            foreach (var t in keys)
            {
                try
                {
                    using (var b = RegistryKey.OpenBaseKey(t.Item1, RegistryView.Registry64))
                    using (var k = b.OpenSubKey(t.Item2))
                    {
                        var v = k == null ? null : k.GetValue("pv") as string;
                        if (!string.IsNullOrEmpty(v) && v != "0.0.0.0") return v;
                    }
                }
                catch { }
            }
            return null;
        }

        static string TestEnv(Paths p, string name) { return p.Test ? Environment.GetEnvironmentVariable("SQLBACKUPRESTORE_TEST_WV2" + name) : null; }

        static void Pumped(Action work)
        {
            Exception err = null;
            var t = new Thread(() => { try { work(); } catch (Exception ex) { err = ex; } }) { IsBackground = true };
            t.Start();
            while (!t.Join(100)) { if (Pump != null) Pump(); }
            if (err != null) throw err;
        }

        // Returns null when the runtime is present/installed, otherwise a message for the user. Never throws.
        public static string EnsureWebView2(Paths p, Action<string> step)
        {
            bool forceMissing = TestEnv(p, "") == "missing";
            var ver = forceMissing ? null : WebView2Version();
            if (ver != null) { step("WebView2 Runtime " + ver + " sudah terpasang"); return null; }
            if (p.Test && !forceMissing) return null; // tests never install software on the real machine
            const string fallback = " Aplikasi tetap bisa dipakai dengan tampilan klasik. Jalankan Setup ini lagi saat ada internet untuk memasang tampilan modern.";
            var file = Path.Combine(Path.GetTempPath(), "SQLBackupRestore-WebView2Setup-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".exe");
            try
            {
                step("Mengunduh Microsoft Edge WebView2 Runtime");
                var url = TestEnv(p, "_URL") ?? WebView2Url;
                Pumped(() =>
                {
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    using (var wc = new WebClient()) wc.DownloadFile(url, file);
                });
                if (!Trust.SignedByMicrosoft(file)) return "WebView2 tidak dipasang: file unduhan tidak bertanda tangan Microsoft yang sah." + fallback;
                if (TestEnv(p, "_NORUN") == "1") return "TEST: unduhan WebView2 sah (tidak dijalankan)";
                step("Memasang Microsoft Edge WebView2 Runtime (bisa beberapa menit)");
                int code = -1; bool finished = false;
                Pumped(() =>
                {
                    using (var pr = Process.Start(new ProcessStartInfo(file, "/silent /install") { UseShellExecute = false, CreateNoWindow = true }))
                    {
                        finished = pr.WaitForExit(15 * 60 * 1000);
                        if (finished) code = pr.ExitCode;
                    }
                });
                ver = WebView2Version();
                if (ver != null) { step("WebView2 Runtime " + ver + " terpasang"); return null; }
                return (finished ? "WebView2 gagal dipasang (kode " + code + ")." : "Pemasangan WebView2 belum selesai setelah 15 menit.") + fallback;
            }
            catch (Exception ex) { return "WebView2 belum terpasang (" + ex.Message + ")." + fallback; }
            finally { try { if (File.Exists(file)) File.Delete(file); } catch { } }
        }

        public static void Install(Paths p, string dir, bool desktop, bool firewall, Action<string> step)
        {
            Note = null;
            step("Menyiapkan folder " + dir);
            Directory.CreateDirectory(dir);
            step("Menyalin file aplikasi");
            Extract("app.exe", Path.Combine(dir, AppInfo.Name + ".exe"));
            Extract("app.config", Path.Combine(dir, AppInfo.Name + ".exe.config"));
            Extract("readme.txt", Path.Combine(dir, "MULAI-DI-SINI.txt"));
            var self = Assembly.GetExecutingAssembly().Location;
            var un = Path.Combine(dir, "Uninstall.exe");
            if (!string.Equals(Path.GetFullPath(self), Path.GetFullPath(un), StringComparison.OrdinalIgnoreCase)) File.Copy(self, un, true);
            var exe = Path.Combine(dir, AppInfo.Name + ".exe");
            step("Membuat shortcut");
            Shortcut(Path.Combine(p.StartMenu, AppInfo.Title + ".lnk"), exe, null, exe, "Backup & Restore SQL Server");
            Shortcut(Path.Combine(p.StartMenu, "Panduan " + AppInfo.Title + ".lnk"), Path.Combine(dir, "MULAI-DI-SINI.txt"), null, exe, "Panduan " + AppInfo.Title);
            Shortcut(Path.Combine(p.StartMenu, "Uninstall " + AppInfo.Title + ".lnk"), un, "/uninstall", un, "Hapus " + AppInfo.Title);
            var desk = Path.Combine(p.Desktop, AppInfo.Title + ".lnk");
            if (desktop) Shortcut(desk, exe, null, exe, "Backup & Restore SQL Server");
            else if (File.Exists(desk)) File.Delete(desk);
            step("Mendaftarkan ke Apps & features");
            long kb = new DirectoryInfo(dir).GetFiles().Sum(f => f.Length) / 1024;
            using (var k = p.UninstallKey(true))
            {
                k.SetValue("DisplayName", AppInfo.Title);
                k.SetValue("DisplayVersion", AppInfo.Version);
                k.SetValue("Publisher", AppInfo.Publisher);
                k.SetValue("InstallLocation", dir);
                k.SetValue("DisplayIcon", exe + ",0");
                k.SetValue("UninstallString", "\"" + un + "\" /uninstall");
                k.SetValue("QuietUninstallString", "\"" + un + "\" /uninstall /S");
                k.SetValue("EstimatedSize", (int)kb, RegistryValueKind.DWord);
                k.SetValue("NoModify", 1, RegistryValueKind.DWord); k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            }
            if (firewall && !p.Test)
            {
                step("Menambahkan aturan firewall untuk akses HP");
                Run("netsh", "advfirewall firewall delete rule name=\"" + FirewallRule + "\"");
                Run("netsh", "advfirewall firewall add rule name=\"" + FirewallRule + "\" dir=in action=allow program=\"" + exe + "\" protocol=TCP profile=private,domain");
            }
            step("Memeriksa Microsoft Edge WebView2 Runtime (tampilan modern)");
            Note = EnsureWebView2(p, step);
            step("Selesai");
        }

        public static void Uninstall(Paths p, string dir, bool removeTasks, bool removeData, Action<string> step)
        {
            if (removeTasks && !p.Test)
            {
                step("Menghapus jadwal Windows Task Scheduler");
                try
                {
                    dynamic svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")); svc.Connect();
                    dynamic folder = svc.GetFolder("\\");
                    var names = new System.Collections.Generic.List<string>();
                    foreach (dynamic t in folder.GetTasks(1)) { string n = t.Name; if (n.StartsWith(AppInfo.Name + "-")) names.Add(n); }
                    foreach (var n in names) { try { folder.DeleteTask(n, 0); } catch { } }
                }
                catch { }
            }
            step("Menghapus shortcut");
            try { if (Directory.Exists(p.StartMenu)) Directory.Delete(p.StartMenu, true); } catch { }
            try { var d = Path.Combine(p.Desktop, AppInfo.Title + ".lnk"); if (File.Exists(d)) File.Delete(d); } catch { }
            if (!p.Test)
            {
                Run("netsh", "advfirewall firewall delete rule name=\"" + FirewallRule + "\"");
                try { using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true)) if (k != null && k.GetValue(AppInfo.Name) != null) k.DeleteValue(AppInfo.Name); } catch { }
            }
            step("Menghapus file aplikasi");
            foreach (var f in new[] { AppInfo.Name + ".exe", AppInfo.Name + ".exe.config", "MULAI-DI-SINI.txt" })
            {
                var path = Path.Combine(dir, f);
                for (int i = 0; i < 10 && File.Exists(path); i++) { try { File.Delete(path); } catch { System.Threading.Thread.Sleep(300); } }
            }
            // Uninstall.exe may still be held by the launcher that waits for us: remove it shortly after exit.
            var unPath = Path.Combine(dir, "Uninstall.exe");
            try { File.Delete(unPath); } catch { }
            if (File.Exists(unPath) || Directory.Exists(dir))
                try { Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 4 127.0.0.1 >nul & del /f /q \"" + unPath + "\" & rmdir \"" + dir + "\"") { CreateNoWindow = true, UseShellExecute = false }); } catch { }
            try { if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch { }
            if (p.Test) { try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\SQLBackupRestoreSetupTest\" + AppInfo.Name, false); } catch { } }
            else using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                try { hklm.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + AppInfo.Name, false); } catch { }
            if (removeData)
            {
                step("Menghapus data job dan riwayat");
                var data = Environment.GetEnvironmentVariable("SQLBACKUPRESTORE_DATA");
                if (string.IsNullOrEmpty(data)) data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.Name);
                try { if (Directory.Exists(data)) Directory.Delete(data, true); } catch { }
            }
            step("Selesai");
        }
    }

    // Authenticode check (WinVerifyTrust) + signer must be Microsoft Corporation.
    static class Trust
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct FileInfo { public uint cbStruct; [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath; public IntPtr hFile; public IntPtr pgKnownSubject; }
        [StructLayout(LayoutKind.Sequential)]
        struct Data
        {
            public uint cbStruct; public IntPtr pPolicyCallbackData, pSIPClientData; public uint dwUIChoice, fdwRevocationChecks, dwUnionChoice;
            public IntPtr pFile; public uint dwStateAction; public IntPtr hWVTStateData, pwszURLReference; public uint dwProvFlags, dwUIContext; public IntPtr pSignatureSettings;
        }
        [DllImport("wintrust.dll", CharSet = CharSet.Unicode)] static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref Data data);
        static readonly Guid GenericVerifyV2 = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

        public static bool SignedByMicrosoft(string path)
        {
            var fi = new FileInfo { cbStruct = (uint)Marshal.SizeOf(typeof(FileInfo)), pcwszFilePath = path };
            var pFile = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(FileInfo)));
            try
            {
                Marshal.StructureToPtr(fi, pFile, false);
                var d = new Data { cbStruct = (uint)Marshal.SizeOf(typeof(Data)), dwUIChoice = 2 /*none*/, fdwRevocationChecks = 0, dwUnionChoice = 1 /*file*/, pFile = pFile };
                var g = GenericVerifyV2;
                if (WinVerifyTrust(IntPtr.Zero, ref g, ref d) != 0) return false;
                var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
                return cert.Subject.Contains("O=Microsoft Corporation");
            }
            catch { return false; }
            finally { Marshal.DestroyStructure(pFile, typeof(FileInfo)); Marshal.FreeHGlobal(pFile); }
        }
    }

    public class SetupForm : Form
    {
        readonly Paths paths; readonly bool uninstall;
        readonly TextBox dirBox; readonly CheckBox c1, c2, c3; readonly Label status; readonly ProgressBar bar;
        readonly HButton ok, cancel, browse;
        bool done;
        public string UninstallDir;

        public SetupForm(Paths p, bool uninstall, string uninstallDir)
        {
            paths = p; this.uninstall = uninstall; UninstallDir = uninstallDir;
            AutoScaleMode = AutoScaleMode.None; Font = Theme.F(14); BackColor = Color.White;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
            Text = (uninstall ? "Uninstall " : "Pasang ") + AppInfo.Title + " " + AppInfo.Version;
            using (var b = Theme.Logo(64)) Icon = Icon.FromHandle(b.GetHicon());
            ClientSize = new Size(Theme.S(600), Theme.S(uninstall ? 380 : 460));
            var head = new Panel { Dock = DockStyle.Top, Height = Theme.S(96), BackColor = Theme.Side };
            head.Paint += (s, e) =>
            {
                var g = e.Graphics; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var l = Theme.Logo(Theme.S(52))) g.DrawImage(l, Theme.S(24), Theme.S(22));
                Theme.Text(g, (uninstall ? "Hapus " : "Pasang ") + AppInfo.Title, Theme.Semi(21), Color.White, new Rectangle(Theme.S(90), Theme.S(20), Theme.S(480), Theme.S(32)), Theme.Left);
                Theme.Text(g, "Versi " + AppInfo.Version + " · Backup & Restore SQL Server · " + AppInfo.Org, Theme.F(13), Theme.SideText, new Rectangle(Theme.S(90), Theme.S(52), Theme.S(490), Theme.S(24)), Theme.Left);
            };
            Controls.Add(head);
            int x = Theme.S(28), y = Theme.S(118), w = ClientSize.Width - x * 2;
            if (!uninstall)
            {
                var existing = p.Installed();
                Controls.Add(new Label { Text = existing != null ? "Versi sebelumnya terpasang. Job, jadwal dan riwayat tetap dipertahankan." : "Folder instalasi", Location = new Point(x, y), Size = new Size(w, Theme.S(24)), ForeColor = Theme.Muted, Font = Theme.F(13.5f) });
                y += Theme.S(28);
                dirBox = new TextBox { Text = existing ?? p.InstallDir, Location = new Point(x, y), Width = w - Theme.S(48), Font = Theme.F(14), BorderStyle = BorderStyle.FixedSingle };
                browse = new HButton("", HButton.Kinds.Secondary, Theme.IcFolder) { Location = new Point(x + w - Theme.S(40), y - 1), Size = new Size(Theme.S(40), Theme.S(31)) };
                browse.Click += (s, e) => { using (var fb = new FolderBrowserDialog()) if (fb.ShowDialog(this) == DialogResult.OK) dirBox.Text = Path.Combine(fb.SelectedPath, AppInfo.Name); };
                Controls.Add(dirBox); Controls.Add(browse);
                y += Theme.S(46);
                c1 = Check("Buat shortcut di Desktop", true, x, ref y, w);
                c2 = Check("Izinkan akses panel HP di Windows Firewall (jaringan Private/Domain)", false, x, ref y, w);
                c3 = Check("Jalankan " + AppInfo.Title + " setelah selesai", true, x, ref y, w);
            }
            else
            {
                Controls.Add(new Label { Text = "Aplikasi akan dihapus dari " + (UninstallDir ?? p.Installed() ?? p.InstallDir) + ". File backup (.bak) tidak pernah dihapus.", Location = new Point(x, y), Size = new Size(w, Theme.S(48)), ForeColor = Theme.Ink, Font = Theme.F(14) });
                y += Theme.S(56);
                c1 = Check("Hapus juga jadwal backup di Windows Task Scheduler", true, x, ref y, w);
                c2 = Check("Hapus juga data job, pengaturan dan riwayat (tidak bisa dikembalikan)", false, x, ref y, w);
                c2.ForeColor = Theme.Bad;
            }
            y += Theme.S(8);
            bar = new ProgressBar { Location = new Point(x, y), Size = new Size(w, Theme.S(8)), Style = ProgressBarStyle.Continuous, Maximum = 10, Visible = false };
            Controls.Add(bar); y += Theme.S(16);
            status = new Label { Location = new Point(x, y), Size = new Size(w, Theme.S(64)), ForeColor = Theme.Muted, Font = Theme.F(13) };
            if (!uninstall && !Ops.DotNet48()) { status.ForeColor = Theme.Warn; status.Text = "Perhatian: .NET Framework 4.8 belum terdeteksi. Pasang dari situs Microsoft agar aplikasi bisa berjalan."; }
            Controls.Add(status);
            ok = new HButton(uninstall ? "Hapus" : "Pasang", uninstall ? HButton.Kinds.Danger : HButton.Kinds.Primary); ok.Width = Theme.S(130);
            cancel = new HButton("Batal", HButton.Kinds.Secondary); cancel.Width = Theme.S(100);
            ok.Location = new Point(ClientSize.Width - x - ok.Width, ClientSize.Height - Theme.S(60)); ok.Height = Theme.S(40);
            cancel.Location = new Point(ok.Left - Theme.S(10) - cancel.Width, ok.Top); cancel.Height = Theme.S(40);
            Controls.Add(ok); Controls.Add(cancel);
            cancel.Click += (s, e) => Close();
            ok.Click += (s, e) => Go();
            Shown += (s, e) => { ok.Focus(); if (dirBox != null) dirBox.SelectionLength = 0; };
        }
        CheckBox Check(string t, bool v, int x, ref int y, int w)
        {
            var c = new CheckBox { Text = t, Checked = v, Location = new Point(x, y), Size = new Size(w, Theme.S(28)), Font = Theme.F(14), ForeColor = Theme.Ink };
            Controls.Add(c); y += Theme.S(34); return c;
        }
        void Step(string s) { status.ForeColor = Theme.Muted; status.Text = s + "…"; bar.Value = Math.Min(bar.Maximum, bar.Value + 1); status.Refresh(); bar.Refresh(); }
        void Go()
        {
            if (done)
            {
                if (!uninstall && c3.Checked) Program2.LaunchUnelevated(Path.Combine(dirBox.Text.Trim(), AppInfo.Name + ".exe"), paths);
                Close(); return;
            }
            string dir = uninstall ? (UninstallDir ?? paths.Installed() ?? paths.InstallDir) : dirBox.Text.Trim();
            if (!uninstall && (!Path.IsPathRooted(dir) || dir.IndexOfAny(Path.GetInvalidPathChars()) >= 0)) { MessageBox.Show(this, "Folder instalasi tidak valid."); return; }
            while (Ops.Running(paths.Test ? dir : null).Length > 0)
            {
                if (MessageBox.Show(this, AppInfo.Title + " masih berjalan (mungkin di system tray atau backup terjadwal).\n\nTutup aplikasi lewat ikon tray → Keluar, tunggu backup selesai, lalu klik Retry.", Text, MessageBoxButtons.RetryCancel, MessageBoxIcon.Warning) != DialogResult.Retry) return;
            }
            ok.Enabled = cancel.Enabled = false; bar.Visible = true; bar.Value = 0; UseWaitCursor = true;
            Ops.Pump = Application.DoEvents;
            try
            {
                if (uninstall) Ops.Uninstall(paths, dir, c1.Checked, c2.Checked, Step);
                else Ops.Install(paths, dir, c1.Checked, c2.Checked, Step);
                bar.Value = bar.Maximum; status.ForeColor = Theme.Ok;
                status.Text = uninstall ? "✓ " + AppInfo.Title + " sudah dihapus." : "✓ " + AppInfo.Title + " " + AppInfo.Version + " terpasang di " + dir;
                if (!uninstall && Ops.Note != null) { status.ForeColor = Theme.Warn; status.Text = "✓ Terpasang di " + dir + ". " + Ops.Note; }
                done = true; ok.Text = "Selesai"; ok.Kind = HButton.Kinds.Primary; ok.Enabled = true; cancel.Visible = false;
            }
            catch (Exception ex) { status.ForeColor = Theme.Bad; status.Text = "Gagal: " + ex.Message; ok.Enabled = cancel.Enabled = true; }
            finally { UseWaitCursor = false; Ops.Pump = null; }
        }
    }

    public static class Program2
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        static string Arg(string[] a, string n) { for (int i = 0; i < a.Length - 1; i++) if (a[i].Equals(n, StringComparison.OrdinalIgnoreCase)) return a[i + 1]; return null; }
        static bool Has(string[] a, string n) { return a.Any(x => x.Equals(n, StringComparison.OrdinalIgnoreCase)); }

        // Start the app with the normal user token (not elevated) through Explorer.
        public static void LaunchUnelevated(string exe, Paths p)
        {
            try { if (p.Test) Process.Start(exe); else Process.Start("explorer.exe", "\"" + exe + "\""); } catch { }
        }

        [STAThread]
        public static int Main(string[] args)
        {
            var testRoot = Arg(args, "/test-root");
            var paths = new Paths(testRoot);
            bool silent = Has(args, "/S"), uninstall = Has(args, "/uninstall");
            var runDir = Arg(args, "/uninstall-run");
            if (!paths.Test && !Ops.IsAdmin())
            {
                try
                {
                    var p = Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, string.Join(" ", args.Select(a => a.Contains(" ") ? "\"" + a + "\"" : a))) { Verb = "runas", UseShellExecute = true });
                    if (silent) { p.WaitForExit(); return p.ExitCode; }
                    return 0;
                }
                catch { if (!silent) MessageBox.Show("Instalasi membutuhkan hak administrator.", AppInfo.Title); return 5; }
            }
            // Uninstaller must not run from the folder it deletes: copy to TEMP and relaunch.
            if (uninstall && runDir == null)
            {
                var me = Assembly.GetExecutingAssembly().Location;
                var dir = Path.GetDirectoryName(me);
                if (!string.Equals(Path.GetFileName(me), "Uninstall.exe", StringComparison.OrdinalIgnoreCase)) dir = paths.Installed() ?? paths.InstallDir;
                var tmp = Path.Combine(Path.GetTempPath(), "SQLBackupRestore-uninstall-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".exe");
                File.Copy(me, tmp, true);
                var a2 = "/uninstall /uninstall-run \"" + dir + "\"" + (silent ? " /S" : "") + (Has(args, "/remove-data") ? " /remove-data" : "") + (testRoot != null ? " /test-root \"" + testRoot + "\"" : "");
                var p = Process.Start(new ProcessStartInfo(tmp, a2) { UseShellExecute = false });
                if (silent) { p.WaitForExit(); return p.ExitCode; }
                return 0;
            }
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) Theme.K = g.DpiX / 96f;
            int code = 0;
            var shot = Arg(args, "/shot");
            if (shot != null)
            {
                var sf = new SetupForm(paths, uninstall, runDir) { StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000) };
                sf.Shown += (s, e) => { Application.DoEvents(); using (var b = new Bitmap(sf.Width, sf.Height)) { sf.DrawToBitmap(b, new Rectangle(0, 0, sf.Width, sf.Height)); b.Save(shot); } sf.Close(); };
                Application.Run(sf); return 0;
            }
            if (silent)
            {
                try
                {
                    if (uninstall) Ops.Uninstall(paths, runDir, true, Has(args, "/remove-data"), s => { });
                    else
                    {
                        var d = args.FirstOrDefault(x => x.StartsWith("/D=", StringComparison.OrdinalIgnoreCase));
                        var target = d != null ? d.Substring(3).Trim('"') : (paths.Installed() ?? paths.InstallDir);
                        bool update = Has(args, "/update");
                        if (update)
                        {
                            // the app closes itself right after starting us: wait for it (and for running backups) to finish
                            var until = DateTime.Now.AddSeconds(90);
                            while (Ops.Running(target).Length > 0 && DateTime.Now < until) System.Threading.Thread.Sleep(500);
                            if (Ops.Running(target).Length > 0) throw new Exception(AppInfo.Title + " masih berjalan; update dibatalkan.");
                        }
                        // an update keeps the user's earlier choice for the desktop shortcut
                        bool desk = !Has(args, "/nodesktop") && (!update || paths.Installed() == null || File.Exists(Path.Combine(paths.Desktop, AppInfo.Title + ".lnk")));
                        Ops.Install(paths, target, desk, Has(args, "/firewall"), s => { });
                        if (Ops.Note != null) Console.Error.WriteLine(Ops.Note);
                        if (Has(args, "/relaunch")) LaunchUnelevated(Path.Combine(target, AppInfo.Name + ".exe"), paths);
                    }
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine(ex.Message); code = 1;
                    if (Has(args, "/update") && !uninstall)
                    {
                        if (!paths.Test) MessageBox.Show("Update " + AppInfo.Title + " gagal: " + ex.Message + "\n\nVersi lama tetap dipakai.", AppInfo.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        var old = Path.Combine(paths.Installed() ?? paths.InstallDir, AppInfo.Name + ".exe");
                        if (Has(args, "/relaunch") && File.Exists(old)) LaunchUnelevated(old, paths);
                    }
                }
            }
            else
            {
                var f = new SetupForm(paths, uninstall, runDir);
                Application.Run(f);
            }
            if (runDir != null) // remove the temporary uninstaller copy
            {
                var me = Assembly.GetExecutingAssembly().Location;
                try { Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 3 127.0.0.1 >nul & del /f /q \"" + me + "\"") { CreateNoWindow = true, UseShellExecute = false }); } catch { }
            }
            return code;
        }
    }
}
