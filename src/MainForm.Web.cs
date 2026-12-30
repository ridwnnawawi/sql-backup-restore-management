// SQLBackupRestore - main window: bridge between the modern UI (WebView2, src/ui) and the existing job logic
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace SQLBackupRestore
{
    public partial class MainForm
    {
        WebUi web;
        bool webOn;
        public static string ShotWeb;                    // tests: --shot-web <png>
        readonly List<StepDef> steps = new List<StepDef>();
        class StepDef { public string Icon, Title, Summary, Badge, Tone; public Func<bool> Edit; }
        static readonly CultureInfo Id = new CultureInfo("id-ID");

        public bool ModernAvailable { get { string v; return WebUi.CanUse(out v); } }

        // start the modern UI when possible; the WinForms UI stays underneath as fallback
        void StartWeb()
        {
            if (web != null) return;
            string ver;
            if (!WebUi.CanUse(out ver)) { SetStatus("WebView2 tidak tersedia · memakai tampilan klasik."); return; }
            FormDialog.Host = HostDialog;
            web = new WebUi(this);
            web.Failed += () => { web = null; webOn = false; DoLayout(); SetStatus("Tampilan modern gagal dibuka · memakai tampilan klasik."); };
            webOn = true; DoLayout();
            web.Start(ThemeBg());
        }
        void StopWeb()
        {
            if (web == null) return;
            try { if (web.View != null) { Controls.Remove(web.View); web.View.Dispose(); } } catch { }
            web = null; webOn = false; DoLayout();
        }
        Color ThemeBg()
        {
            var t = Store.Settings().UiTheme;
            return t == "dark" ? Color.FromArgb(12, 22, 19) : Color.FromArgb(245, 247, 246);
        }
        bool LayoutWeb()
        {
            if (!webOn) return false;
            foreach (var c in new Control[] { side, header, content, history, statusBar, empty }) c.Visible = false;
            return true;
        }

        bool pushQueued;
        public void PushState()
        {
            if (web == null || !web.Ready || pushQueued || !IsHandleCreated) return;
            pushQueued = true;
            BeginInvoke(new Action(() =>
            {
                pushQueued = false;
                if (web == null) return;
                try { web.Post(new Dictionary<string, object> { { "type", "state" }, { "data", WebState() } }); }
                catch (Exception ex) { Program.LogError("state: " + ex); }
            }));
        }

        // ---------------- state for the UI ----------------
        string jobStateSig; Dictionary<string, string> jobStates = new Dictionary<string, string>();
        Dictionary<string, string> JobStates()
        {
            string sig;
            try { sig = new DirectoryInfo(Store.P("runs")).LastWriteTimeUtc.Ticks.ToString(); } catch { sig = ""; }
            if (sig == jobStateSig && !runs.Any(r => r.State == "run")) return jobStates;
            jobStateSig = sig;
            var d = new Dictionary<string, string>();
            foreach (var r in Store.Runs(null, 400)) if (r.JobId != null && !d.ContainsKey(r.JobId)) d[r.JobId] = r.State;
            jobStates = d; return d;
        }
        static string Tone(Color c) { return c == Theme.Bad ? "bad" : c == Theme.Warn ? "warn" : c == Theme.Muted ? "off" : "ok"; }
        static readonly Dictionary<string, string> IconOf = new Dictionary<string, string>
        {
            { Theme.IcServer, "server" }, { Theme.IcDb, "db" }, { Theme.IcKind, "check" }, { Theme.IcFolder, "folder" }, { Theme.IcLock, "lock" },
            { Theme.IcCloud, "drive" }, { Theme.IcClock, "clock" }, { Theme.IcMail, "bell" }, { Theme.IcCode, "code" }, { Theme.IcTarget, "target" }, { Theme.IcOptions, "sliders" }
        };
        static string DayLabel(DateTime t)
        {
            if (t.Date == DateTime.Today) return "Hari ini";
            if (t.Date == DateTime.Today.AddDays(-1)) return "Kemarin";
            return t.ToString(t.Year == DateTime.Today.Year ? "dddd, d MMM" : "d MMM yyyy", Id);
        }
        static string JobDetail(Job j)
        {
            if (j.IsRestore) return "→ " + (string.IsNullOrEmpty(j.TargetDb) ? "database tujuan belum diisi" : j.TargetDb);
            var db = j.AllDatabases ? "semua DB" : j.Databases.Count + " DB";
            var when = !j.Scheduled ? "manual" : j.FullFreq == "hourly" ? "tiap " + j.FullHours + " jam" : j.FullFreq == "weekly" ? "mingguan " + j.FullTime : j.FullTime;
            return (j.Server ?? "") + " · " + db + " · " + when;
        }
        object RunItem(RunRecord r)
        {
            DateTime st; DateTime.TryParse(r.Start, out st);
            string line = Util.ModeName(r.Type) + " · " + Util.StateName(r.State) + (r.Trigger != "manual" ? " · " + Util.TriggerName(r.Trigger) : "");
            DateTime fd;
            if (!string.IsNullOrEmpty(r.FileLabel) || DateTime.TryParse(r.FileDate, out fd))
                line += " · " + (DateTime.TryParse(r.FileDate, out fd) ? "file tgl " + fd.ToString("dd/MM") + " " : "") + BackupFile.LabelText(r.FileLabel);
            if ((r.State == "fail" || r.State == "partial" || r.State == "warn") && !string.IsNullOrEmpty(r.Error)) line = r.Error;
            LogProgress rp;
            if (r.State == "run" && runProg.TryGetValue(r.Id, out rp)) line = (rp.Percent >= 0 ? rp.Percent + "% · " : "") + (string.IsNullOrEmpty(rp.Step) ? "Menyiapkan…" : rp.Step);
            var title = (r.Kind == "restore" ? "Restore" : "Backup " + Util.ModeName(r.Type)) + (string.IsNullOrEmpty(r.FileLabel) ? "" : " · " + r.FileLabel);
            return new Dictionary<string, object>
            {
                { "id", r.Id }, { "day", st == DateTime.MinValue ? "" : DayLabel(st) }, { "time", st == DateTime.MinValue ? "" : st.ToString("HH.mm") },
                { "title", title }, { "line", line }, { "state", r.State == "partial" || r.State == "lost" ? "fail" : r.State },
                { "size", r.State == "run" ? "berjalan" : r.Bytes > 0 ? Util.Size(r.Bytes) : "" },
                { "phone", r.Trigger == "web" || r.Trigger == "telegram" }, { "bad", r.State != "ok" && r.State != "run" }
            };
        }
        int ConnectedCount()
        {
            try { return remote.Devices().Count(x => x.Last != DateTime.MinValue && !x.Denied); } catch { return 0; }
        }
        object WebState()
        {
            var st = Store.Settings();
            var states = JobStates();
            var jl = jobs.Select(j => new Dictionary<string, object>
            {
                { "id", j.Id }, { "name", j.Name }, { "kind", j.IsRestore ? "restore" : "backup" }, { "detail", JobDetail(j) },
                { "state", runs.Any(r => r.State == "run") && current != null && current.Id == j.Id ? "busy" : states.ContainsKey(j.Id) ? (states[j.Id] == "partial" || states[j.Id] == "lost" ? "fail" : states[j.Id] == "run" ? "busy" : states[j.Id]) : "idle" }
            }).ToList();
            object cur = null, live = null;
            if (current != null)
            {
                var j = current;
                var last = runs.FirstOrDefault(r => r.State != "run");
                string next = !j.IsRestore && j.Scheduled ? Scheduler.NextRun(j) : "";
                var active = runs.FirstOrDefault(r => r.State == "run");
                cur = new Dictionary<string, object>
                {
                    { "id", j.Id }, { "name", j.Name }, { "kind", j.IsRestore ? "restore" : "backup" }, { "server", j.Server ?? "" },
                    { "mode", j.IsRestore ? (j.Overwrite ? "Restore · timpa database tujuan" : "Restore · database baru") : "Full · " + (j.Scheduled ? (j.FullFreq == "weekly" ? "terjadwal mingguan" : j.FullFreq == "hourly" ? "terjadwal per jam" : "terjadwal harian") : "tanpa jadwal") },
                    { "last", last == null ? "Belum pernah dijalankan" : "Terakhir " + Util.StateName(last.State).ToLowerInvariant() + " · " + Nice(last.Start) + (last.Bytes > 0 ? " · " + Util.Size(last.Bytes) : "") },
                    { "lastState", last == null ? "idle" : last.State == "partial" || last.State == "lost" ? "fail" : last.State },
                    { "next", string.IsNullOrEmpty(next) ? "" : "Berikutnya " + next },
                    { "busy", active != null },
                    { "runLabel", active != null ? "Sedang berjalan…" : j.IsRestore ? "Jalankan restore" : "Jalankan backup" },
                    { "restoreLabel", j.IsRestore ? "Pilih titik restore…" : "Restore dari file backup…" },
                    { "steps", steps.Select((x, i) => new Dictionary<string, object> { { "i", i }, { "icon", x.Icon }, { "title", x.Title }, { "summary", x.Summary }, { "badge", x.Badge }, { "tone", x.Tone } }).ToList() },
                    { "runs", runs.Take(120).Select(RunItem).ToList() }
                };
                if (active != null)
                {
                    LogProgress lp; runProg.TryGetValue(active.Id, out lp);
                    DateTime s0; DateTime.TryParse(active.Start, out s0);
                    live = new Dictionary<string, object>
                    {
                        { "title", (active.Kind == "restore" ? "Restore" : "Backup") + " sedang berjalan" },
                        { "pct", lp == null ? -1 : lp.Percent },
                        { "step", lp == null || string.IsNullOrEmpty(lp.Step) ? "Menyiapkan…" : lp.Step },
                        { "since", s0 == DateTime.MinValue ? "" : "mulai " + s0.ToString("HH.mm") },
                        { "errors", lp == null ? 0 : lp.Errors }, { "warnings", lp == null ? 0 : lp.Warnings }
                    };
                }
            }
            return new Dictionary<string, object>
            {
                { "app", new Dictionary<string, object> {
                    { "version", AppInfo.Version }, { "org", AppInfo.Org }, { "accent", Palette.Norm(st.Accent) },
                    { "palette", new Dictionary<string, object> { { "light", Palette.Light(st.Accent) }, { "dark", Palette.Dark(st.Accent) }, { "side", Palette.Side(st.Accent) } } }, { "theme", string.IsNullOrEmpty(st.UiTheme) ? "light" : st.UiTheme },
                    { "update", pendingUpdate == null ? null : pendingUpdate.Version }, { "status", status },
                    { "web", st.WebEnabled && !string.IsNullOrEmpty(st.PinHash) }, { "port", st.WebPort }, { "bot", st.BotEnabled && !string.IsNullOrEmpty(st.BotToken) },
                    { "devices", ConnectedCount() }, { "autoUpdate", st.AutoUpdateCheck } } },
                { "jobs", jl }, { "current", cur }, { "live", live }
            };
        }

        object RemoteData()
        {
            var s = Store.Settings();
            return new Dictionary<string, object>
            {
                { "web", s.WebEnabled }, { "port", s.WebPort }, { "pinSet", !string.IsNullOrEmpty(s.PinHash) }, { "pub", s.WebAllowPublic },
                { "bot", s.BotEnabled }, { "tokenSet", !string.IsNullOrEmpty(s.BotToken) }, { "chats", s.BotChats ?? "" },
                { "tray", s.CloseToTray }, { "boot", s.StartWithWindows }, { "urls", RemoteService.LocalUrls(s.WebPort) }, { "status", remote.Status ?? "" },
                { "devices", remote.Devices().Select(x => new Dictionary<string, object> {
                    { "kind", x.Kind ?? "" }, { "key", x.Key ?? "" },
                    { "via", x.Via }, { "name", x.Name }, { "address", x.Address }, { "detail", x.Detail }, { "online", x.Online }, { "denied", x.Denied },
                    { "seen", x.Last != DateTime.MinValue }, { "ago", x.Online ? "online" : Windows2.Ago(x.Last) } }).ToList() }
            };
        }

        static string S(Dictionary<string, object> a, string k) { object v; return a.TryGetValue(k, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : ""; }
        static bool B(Dictionary<string, object> a, string k) { object v; return a.TryGetValue(k, out v) && v is bool && (bool)v; }
        static int N(Dictionary<string, object> a, string k) { int n; return int.TryParse(S(a, k), out n) ? n : 0; }

        // every action the modern UI can request; anything else is rejected
        public object WebCommand(string cmd, Dictionary<string, object> a)
        {
            switch (cmd)
            {
                case "state": return WebState();
                case "select": { var j = jobs.FirstOrDefault(x => x.Id == S(a, "id")); if (j != null) Select(j); return null; }
                case "newJob": NewJob(S(a, "kind") == "restore" ? "restore" : "backup"); return null;
                case "run": Run(null); return null;
                case "manage": ManageMenu(); return null;
                case "step":
                    {
                        int i = N(a, "i"); if (current == null || i < 0 || i >= steps.Count) return null;
                        var title = steps[i].Title;
                        if (steps[i].Edit()) Persist(title + " diperbarui dan tersimpan.");
                        return null;
                    }
                case "openRun": { var id = S(a, "id"); if (runs.Any(r => r.Id == id)) Windows2.Log(this, id); return null; }
                case "restoreFrom": RestoreFromCurrent(); return null;
                case "exportLogs": Windows2.ExportLogs(this, current); return null;
                case "refresh": runsSig = ""; RefreshRuns(true); SetStatus("Riwayat dimuat ulang."); return null;
                case "update": if (pendingUpdate != null) OpenUpdate(pendingUpdate); else CheckUpdate(true); return null;
                case "help": Windows2.Help(this); return null;
                case "theme":
                    {
                        var t = S(a, "value"); if (t != "light" && t != "dark" && t != "system") return null;
                        var s = Store.Settings(); s.UiTheme = t; Store.SaveSettings(s); PushState(); return null;
                    }
                case "look":
                    {
                        // nama kantor + warna tema; tampilan klasik ikut setelah aplikasi dibuka ulang
                        var s = Store.Settings();
                        var org = (S(a, "org") ?? "").Trim(); if (org.Length > 100) org = org.Substring(0, 100);
                        s.OrgName = org; s.Accent = Palette.Norm(S(a, "accent"));
                        Store.SaveSettings(s); Theme.ApplyAccent(s.Accent);
                        Text = AppInfo.Title + (string.IsNullOrEmpty(AppInfo.Org) ? "" : " · " + AppInfo.Org);
                        PushState(); return null;
                    }
                case "classic":
                    {
                        var s = Store.Settings(); s.ClassicUi = true; Store.SaveSettings(s);
                        StopWeb(); SetStatus("Tampilan klasik aktif. Kembali ke tampilan modern: Pengaturan → Tampilan modern.");
                        return null;
                    }
                case "dlg": return DialogCommand(a);
                case "remote.get": return RemoteData();
                case "remote.save":
                    {
                        var s = Store.Settings();
                        var err = Windows2.ApplyRemote(s, remote, B(a, "web"), N(a, "port"), S(a, "pin"), B(a, "pub"), B(a, "bot"), S(a, "tok"), S(a, "chats"), B(a, "tray"), B(a, "boot"),
                            () => MessageBox.Show(this, Windows2.PublicWarning, AppInfo.Title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes);
                        if (err == "") return new Dictionary<string, object> { { "cancelled", true } };
                        if (err != null) throw new InvalidOperationException(err);
                        SetStatus(string.IsNullOrEmpty(remote.Status) ? "Pengaturan akses HP disimpan." : remote.Status);
                        return new Dictionary<string, object> { { "status", remote.Status ?? "" } };
                    }
                case "remote.device":
                    {
                        var msg = remote.DeviceAction(S(a, "kind"), S(a, "key"), S(a, "act"));
                        SetStatus(msg);
                        return new Dictionary<string, object> { { "message", msg }, { "remote", RemoteData() } };
                    }
                case "remote.firewall":
                    {
                        bool ok; var msg = Windows2.AddFirewallRule(N(a, "port") > 0 ? N(a, "port") : Store.Settings().WebPort, out ok);
                        return new Dictionary<string, object> { { "ok", ok }, { "message", msg } };
                    }
                case "remote.openPanel": { int p = N(a, "port"); if (p >= 1024 && p <= 65535) try { Process.Start("http://localhost:" + p); } catch { } return null; }
                default: throw new InvalidOperationException("Perintah tidak dikenal.");
            }
        }

        // tests: wait for the page, optionally run a script, save a picture and print a self-check
        void ShotWebTick()
        {
            var t = new Timer { Interval = 300 }; int n = 0; bool busy = false;
            t.Tick += (s, e) =>
            {
                if (busy) return;
                n++;
                if (n > 100) { t.Stop(); Console.WriteLine("SHOT-WEB TIMEOUT"); exiting = true; Close(); return; }
                if (web == null) { if (n > 5) { t.Stop(); Console.WriteLine("SHOT-WEB NO-WEBVIEW"); exiting = true; Close(); } return; }
                if (!web.Ready || n < 6) return;
                busy = true; t.Stop();
                var script = Environment.GetEnvironmentVariable("SQLBACKUPRESTORE_SHOT_WEB_JS") ?? "";
                web.Eval(script.Length > 0 ? script : "0", r1 =>
                {
                    int wait; if (!int.TryParse(Environment.GetEnvironmentVariable("SQLBACKUPRESTORE_SHOT_WEB_WAIT") ?? "", out wait) || wait < 100) wait = 900;
                    var w = new Timer { Interval = wait };
                    w.Tick += (s2, e2) =>
                    {
                        w.Stop();
                        web.Capture(ShotWeb, () => web.Eval("JSON.stringify(window.HSB ? HSB.selfTest() : null)", r =>
                        {
                            Console.WriteLine("SHOT-WEB " + r);
                            exiting = true; Close();
                        }));
                    };
                    w.Start();
                });
            };
            t.Start();
        }
    }
}
