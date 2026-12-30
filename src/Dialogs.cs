// SQLBackupRestore - step dialogs
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SQLBackupRestore
{
    public static class Dialogs
    {
        static void Busy(FormDialog d, bool on) { d.UseWaitCursor = on; foreach (Control c in d.Controls) c.Enabled = !on; }

        public static string Ask(IWin32Window owner, string title, string label, string value, bool password = false, string note = null)
        {
            var d = new FormDialog(title, null, 520);
            if (note != null) d.AddNote(note);
            var t = d.AddText(label, value, password);
            string result = null;
            d.OnOk = () => { if (t.Text.Trim().Length == 0) { d.Error("Isian tidak boleh kosong."); return false; } result = t.Text.Trim(); return true; };
            d.Finish("OK"); d.AcceptButton = null;
            t.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; d.OkButton.Focus(); SendKeys.Send(" "); } };
            return d.ShowDialog(owner) == DialogResult.OK ? result : null;
        }

        // ---------- connection ----------
        public static bool Connection(IWin32Window owner, Job j)
        {
            var d = new FormDialog("Koneksi SQL Server", j.IsRestore ? "Server tujuan tempat database akan dipulihkan." : "Server sumber yang databasenya akan dibackup.", 640);
            var server = d.AddText("Server / instance", j.Server, false, "Contoh: localhost, .\\SQLEXPRESS, SERVER\\INSTANCE, 10.0.0.5,1433");
            var prov = d.AddCombo("Penyedia koneksi", Sql.ProviderNames, Array.IndexOf(Sql.ProviderIds, j.Provider ?? "sqlclient"));
            var auth = d.AddCombo("Autentikasi", new[] { "Windows Authentication", "SQL Server Authentication" }, j.Auth == "sql" ? 1 : 0);
            var user = d.AddText("Pengguna SQL", j.User);
            var pass = d.AddText("Kata sandi", "", true, string.IsNullOrEmpty(j.Pass) ? null : "Kosongkan jika kata sandi tidak berubah.");
            var enc = d.AddCheck("Enkripsi koneksi (TLS)", j.Encrypt);
            var trust = d.AddCheck("Percayai sertifikat server tanpa validasi", j.TrustCert);
            var to = d.AddNumber("Batas waktu koneksi", j.Timeout, 5, 120, "detik");
            d.AddNote("Jika server lama (misalnya SQL Server 2008 R2) gagal terhubung karena TLS, coba penyedia ODBC Driver 17 atau driver lama Windows.", Theme.Muted);
            var status = d.AddStatus();
            Action sync = () => { bool s = auth.SelectedIndex == 1; user.Enabled = s; pass.Enabled = s; };
            auth.SelectedIndexChanged += (s, e) => sync(); sync();
            Func<Job> read = () =>
            {
                var t = j.Clone();
                t.Server = server.Text.Trim(); t.Provider = Sql.ProviderIds[prov.SelectedIndex]; t.Auth = auth.SelectedIndex == 1 ? "sql" : "win";
                t.User = t.Auth == "sql" ? user.Text.Trim() : ""; t.Encrypt = enc.Checked; t.TrustCert = trust.Checked; t.Timeout = (int)to.Value;
                if (t.Auth == "win") t.Pass = ""; else if (pass.Text.Length > 0) t.Pass = Store.Protect(pass.Text);
                return t;
            };
            d.AddFootButton("Uji koneksi", Theme.IcSync, async () =>
            {
                var t = read();
                status.ForeColor = Theme.Muted; status.Text = "Menghubungkan ke " + t.Server + "…"; Busy(d, true);
                try
                {
                    var ver = await Task.Run(() => { using (var s = new Sql(t, null)) return s.Version + " · " + s.Databases().Count + " database pengguna online"; });
                    status.ForeColor = Theme.Ok; status.Text = "✓ Terhubung · " + ver;
                }
                catch (Exception ex) { status.ForeColor = Theme.Bad; status.Text = ex.Message; }
                finally { Busy(d, false); }
            });
            d.OnOk = () =>
            {
                var t = read();
                if (string.IsNullOrWhiteSpace(t.Server)) { d.Error("Isi alamat server."); return false; }
                if (t.Auth == "sql" && (t.User.Length == 0 || string.IsNullOrEmpty(t.Pass))) { d.Error("Isi pengguna dan kata sandi SQL."); return false; }
                if (t.Server != j.Server && t.Auth == "sql" && pass.Text.Length == 0 && j.Auth == "sql") { }
                j.Server = t.Server; j.Provider = t.Provider; j.Auth = t.Auth; j.User = t.User; j.Pass = t.Pass; j.Encrypt = t.Encrypt; j.TrustCert = t.TrustCert; j.Timeout = t.Timeout;
                return true;
            };
            d.Finish("Terapkan");
            return d.ShowDialog(owner) == DialogResult.OK;
        }

        // ---------- databases ----------
        public static bool Databases(IWin32Window owner, Job j)
        {
            var d = new FormDialog("Pilih database", "Centang database yang ikut dalam job ini.", 600);
            var all = d.AddCheck("Semua database pengguna (database baru otomatis ikut)", j.AllDatabases, false);
            var list = d.AddFull(new CheckedListBox { CheckOnClick = true, Font = Theme.F(14), BorderStyle = BorderStyle.FixedSingle, IntegralHeight = false }, Theme.S(300));
            foreach (var db in j.Databases) list.Items.Add(db, true);
            var status = d.AddStatus(); status.Text = j.Databases.Count > 0 ? "Klik Muat dari server untuk melihat semua database." : "Klik Muat dari server.";
            all.CheckedChanged += (s, e) => list.Enabled = !all.Checked; list.Enabled = !all.Checked;
            d.AddFootButton("Muat dari server", Theme.IcRefresh, async () =>
            {
                status.ForeColor = Theme.Muted; status.Text = "Memuat daftar database…"; Busy(d, true);
                try
                {
                    var dbs = await Task.Run(() => { using (var s = new Sql(j, null)) return s.Databases(); });
                    var chosen = new HashSet<string>(list.CheckedItems.Cast<object>().Select(o => o.ToString().Split(new[] { "   ·" }, StringSplitOptions.None)[0]));
                    list.Items.Clear();
                    foreach (var x in dbs) list.Items.Add(x.Name, chosen.Contains(x.Name));
                    status.ForeColor = Theme.Ok; status.Text = dbs.Count + " database online · recovery: " + string.Join(", ", dbs.GroupBy(x => x.Recovery).Select(g => g.Key + " " + g.Count()));
                }
                catch (Exception ex) { status.ForeColor = Theme.Bad; status.Text = ex.Message; }
                finally { Busy(d, false); list.Enabled = !all.Checked; }
            });
            d.AddFootButton("Semua", null, () => { for (int i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, true); });
            d.AddFootButton("Kosongkan", null, () => { for (int i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, false); });
            d.OnOk = () =>
            {
                var sel = list.CheckedItems.Cast<object>().Select(o => o.ToString()).ToList();
                if (!all.Checked && sel.Count == 0) { d.Error("Pilih minimal satu database atau centang Semua database pengguna."); return false; }
                j.AllDatabases = all.Checked; if (sel.Count > 0 || all.Checked) j.Databases = sel;
                return true;
            };
            d.Finish("Terapkan");
            return d.ShowDialog(owner) == DialogResult.OK;
        }

        // ---------- backup type ----------
        public static bool Kind(IWin32Window owner, Job j)
        {
            var d = new FormDialog("Backup Full & verifikasi", "Setiap backup adalah backup Full: satu file berisi database utuh.", 620);
            var comp = d.AddCheck("Kompresi native SQL Server (COMPRESSION)", j.NativeCompression);
            var ver = d.AddCheck("Verifikasi setelah backup (RESTORE VERIFYONLY + CHECKSUM)", j.Verify);
            d.AddNote("• Setiap file backup bisa di-restore sendiri tanpa file lain.\n• Edisi Express tidak mendukung kompresi native; aplikasi otomatis mengulang tanpa kompresi.\n• Semua backup memakai CHECKSUM.", null, true);
            d.OnOk = () => { j.FullType = "full"; j.NativeCompression = comp.Checked; j.Verify = ver.Checked; return true; };
            d.Finish("Terapkan");
            return d.ShowDialog(owner) == DialogResult.OK;
        }

        // ---------- server folder ----------
        public static bool ServerFolder(IWin32Window owner, Job j)
        {
            var d = new FormDialog("Folder backup di server", "SQL Server menulis file .bak ke folder ini terlebih dahulu.", 660);
            var sf = d.AddText("Folder di SQL Server", j.ServerFolder, false, "Path dilihat dari komputer SQL Server, mis. D:\\Backup. Akun layanan SQL perlu izin tulis.");
            var lv = d.AddFolder("Folder sama dari PC ini", j.LocalView, "Kosongkan bila aplikasi berjalan di komputer SQL Server. Bila SQL di komputer lain, isi share-nya, mis. \\\\SQL-KANTOR\\Backup. Diperlukan untuk ZIP, enkripsi, tujuan penyimpanan dan retensi.");
            var keep = d.AddNumber("Simpan di server", j.ServerKeepDays, 0, 3650, "hari  (0 = simpan semua)");
            var del = d.AddCheck("Hapus .bak di server setelah tersimpan di semua tujuan", j.DeleteServerBak);
            d.AddNote("Retensi hanya menghapus file buatan SQLBackupRestore untuk database job ini (pola nama DB_YYYYMMDD_HHMM[_BC/_AC], juga pola lama DB_YYYYMMDD_HHMMSS_JENIS). Backup Full terbaru selalu dipertahankan.", null, true);
            d.OnOk = () =>
            {
                if (!Util.IsAbsPath(sf.Text.Trim())) { d.Error("Gunakan path absolut seperti D:\\Backup atau \\\\NAS\\Backup."); return false; }
                if (lv.Text.Trim().Length > 0 && !Util.IsAbsPath(lv.Text.Trim())) { d.Error("Folder dari PC ini tidak valid."); return false; }
                j.ServerFolder = sf.Text.Trim().TrimEnd('\\'); j.LocalView = lv.Text.Trim().TrimEnd('\\'); j.ServerKeepDays = (int)keep.Value; j.DeleteServerBak = del.Checked;
                return true;
            };
            d.Finish("Terapkan");
            return d.ShowDialog(owner) == DialogResult.OK;
        }

        // ---------- zip / encryption ----------
        public static bool Archive(IWin32Window owner, Job j)
        {
            var d = new FormDialog("Kompresi & enkripsi file", "Diproses di PC ini sebelum dikirim ke tujuan penyimpanan.", 620);
            var zip = d.AddCheck("Kompres ke ZIP", j.Zip, false);
            var enc = d.AddCheck("Enkripsi AES-256 dengan kata sandi (.hkenc)", j.EncryptFile, false);
            var p1 = d.AddText("Kata sandi", "", true, string.IsNullOrEmpty(j.FilePass) ? null : "Kosongkan jika tidak berubah.");
            var p2 = d.AddText("Ulangi kata sandi", "", true);
            d.AddNote("Enkripsi memakai AES-256-CBC + HMAC-SHA256, kunci diturunkan dengan PBKDF2 (200.000 iterasi). File .hkenc dibuka otomatis oleh Restore job SQLBackupRestore.\n\nSIMPAN KATA SANDI DI TEMPAT AMAN. Tanpa kata sandi, backup tidak dapat dipulihkan.", Theme.Warn, true);
            Action sync = () => { p1.Enabled = p2.Enabled = enc.Checked; };
            enc.CheckedChanged += (s, e) => sync(); sync();
            d.OnOk = () =>
            {
                if (enc.Checked)
                {
                    if (p1.Text != p2.Text) { d.Error("Kata sandi tidak sama."); return false; }
                    if (p1.Text.Length == 0 && string.IsNullOrEmpty(j.FilePass)) { d.Error("Isi kata sandi enkripsi."); return false; }
                    if (p1.Text.Length > 0 && p1.Text.Length < 8) { d.Error("Kata sandi minimal 8 karakter."); return false; }
                    if (p1.Text.Length > 0) j.FilePass = Store.Protect(p1.Text);
                }
                j.Zip = zip.Checked; j.EncryptFile = enc.Checked;
                return true;
            };
            d.Finish("Terapkan");
            return d.ShowDialog(owner) == DialogResult.OK;
        }

        // ---------- destinations ----------
        public static bool Destinations(IWin32Window owner, Job j)
        {
            var work = j.Destinations.Select(x => x.Clone()).ToList();
            var d = new FormDialog("Tujuan penyimpanan", "Salinan backup dikirim ke setiap tujuan aktif dan diverifikasi.", 680);
            var list = d.AddFull(new ListBox { DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = Theme.S(54), BorderStyle = BorderStyle.FixedSingle, IntegralHeight = false }, Theme.S(280));
            Action fill = () =>
            {
                int sel = list.SelectedIndex; list.Items.Clear();
                foreach (var x in work) list.Items.Add(x);
                if (list.Items.Count > 0) list.SelectedIndex = Math.Max(0, Math.Min(sel, list.Items.Count - 1));
            };
            list.DrawItem += (s, e) =>
            {
                if (e.Index < 0) return;
                var x = (Destination)list.Items[e.Index]; var g = e.Graphics; var r = e.Bounds;
                bool sel = (e.State & DrawItemState.Selected) != 0;
                using (var b = new SolidBrush(sel ? Theme.Mint : Color.White)) g.FillRectangle(b, r);
                var ic = new Rectangle(r.X + Theme.S(12), r.Y + Theme.S(9), Theme.S(36), Theme.S(36));
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                Theme.Fill(g, ic, Theme.S(9), x.Enabled ? Theme.GoldSoft : Theme.Bg);
                Theme.Glyph(g, x.Type == "ftp" ? Theme.IcCloud : Theme.IcFolder, 16, x.Enabled ? Theme.Side : Theme.Muted, ic);
                Theme.Text(g, (x.Type == "ftp" ? "FTP" + (x.Ftps ? "S" : "") + " · " : "Folder / NAS · ") + (x.Enabled ? "aktif" : "nonaktif"), Theme.Semi(14), x.Enabled ? Theme.Ink : Theme.Muted, new Rectangle(ic.Right + Theme.S(12), r.Y + Theme.S(6), r.Width - Theme.S(80), Theme.S(22)), Theme.Left);
                Theme.Text(g, x.Label() + (x.KeepDays > 0 ? "   ·   simpan " + x.KeepDays + " hari" : "   ·   simpan semua"), Theme.F(12.5f), Theme.Muted, new Rectangle(ic.Right + Theme.S(12), r.Y + Theme.S(27), r.Width - Theme.S(80), Theme.S(20)), Theme.Left);
                using (var p = new Pen(Theme.Line)) g.DrawLine(p, r.X, r.Bottom - 1, r.Right, r.Bottom - 1);
            };
            var status = d.AddStatus();
            if (work.Count == 0) status.Text = "Belum ada tujuan. File hanya tersimpan di folder server.";
            fill();
            Action<Destination> edit = x => { if (Destination(d, x)) fill(); };
            d.AddFootButton("Folder/NAS", Theme.IcAdd, () => { var x = new Destination { Type = "folder" }; if (Destination(d, x)) { work.Add(x); fill(); list.SelectedIndex = work.Count - 1; status.Text = ""; } });
            d.AddFootButton("FTP", Theme.IcAdd, () => { var x = new Destination { Type = "ftp", Path = "/backup" }; if (Destination(d, x)) { work.Add(x); fill(); list.SelectedIndex = work.Count - 1; status.Text = ""; } });
            d.AddFootButton("Ubah", Theme.IcEdit, () => { if (list.SelectedItem != null) edit((Destination)list.SelectedItem); });
            d.AddFootButton("Hapus", Theme.IcDelete, () => { if (list.SelectedItem != null && MessageBox.Show(d, "Hapus tujuan ini dari job? File yang sudah ada tidak dihapus.", AppInfo.Title, MessageBoxButtons.YesNo) == DialogResult.Yes) { work.Remove((Destination)list.SelectedItem); fill(); } });
            list.DoubleClick += (s, e) => { if (list.SelectedItem != null) edit((Destination)list.SelectedItem); };
            d.OnOk = () => { j.Destinations = work; return true; };
            d.Finish("Terapkan");
            return d.ShowDialog(owner) == DialogResult.OK;
        }

        public static bool Destination(IWin32Window owner, Destination x, bool forRestore = false)
        {
            bool ftp = x.Type == "ftp";
            var d = new FormDialog(ftp ? "Tujuan FTP / FTPS" : "Tujuan folder / NAS", ftp ? "Server FTP kantor atau hosting. Gunakan FTPS bila tersedia." : "Folder lokal, drive eksternal atau share jaringan (UNC).", 640);
            var en = forRestore ? null : d.AddCheck("Aktif", x.Enabled);
            TextBox path = null, host = null, user = null, pass = null; NumericUpDown port = null, keep = null; CheckBox ftps = null, pasv = null;
            if (ftp)
            {
                host = d.AddText("Host", x.Host, false, "Contoh: ftp.kantor.co.id atau 10.0.0.20");
                port = d.AddNumber("Port", x.Port, 1, 65535, null);
                user = d.AddText("Pengguna", x.User);
                pass = d.AddText("Kata sandi", "", true, string.IsNullOrEmpty(x.Pass) ? null : "Kosongkan jika tidak berubah.");
                path = d.AddText("Folder di server FTP", x.Path, false, "Mis. /backup/sql. Dibuat otomatis bila belum ada.");
                ftps = d.AddCheck("FTPS (TLS eksplisit)", x.Ftps);
                pasv = d.AddCheck("Mode pasif", x.Passive);
            }
            ComboBox subBox = null; List<string> subVals = null;
            if (!ftp)
            {
                path = d.AddFolder("Folder", x.Path, "Contoh: C:\\BACKUP DB, E:\\Cadangan SQL atau \\\\NAS\\Backup\\SQL. Akun Windows yang menjalankan jadwal perlu akses tulis.");
                if (!forRestore)
                {
                    subVals = SQLBackupRestore.Destination.SubFolderPresets.Select(p => p[0]).ToList();
                    var names = SQLBackupRestore.Destination.SubFolderPresets.Select(p => p[1]).ToList();
                    var cur = x.SubFolder ?? "";
                    if (!subVals.Contains(cur)) { subVals.Add(cur); names.Add("Pola sendiri  ·  " + cur); }
                    subBox = d.AddCombo("Subfolder otomatis", names.ToArray(), subVals.IndexOf(cur));
                    d.AddNote("Subfolder dibuat otomatis sesuai tanggal backup. Retensi dan restore ikut membaca subfolder; folder bulan yang kosong dihapus saat retensi.");
                }
                else d.AddNote("Subfolder (mis. 2026\\12. Desember) ikut dibaca, sampai 4 tingkat.");
            }
            if (!forRestore) keep = d.AddNumber("Simpan file", x.KeepDays, 0, 3650, "hari  (0 = simpan semua)");
            if (ftp) d.AddNote("SFTP (SSH) belum didukung. Untuk SFTP, gunakan share/NAS atau FTP lewat VPN NetBird/Tailscale.");
            var status = d.AddStatus();
            Func<Destination> read = () =>
            {
                var t = x.Clone();
                t.Path = path.Text.Trim();
                if (ftp) { t.Host = host.Text.Trim(); t.Port = (int)port.Value; t.User = user.Text.Trim(); if (pass.Text.Length > 0) t.Pass = Store.Protect(pass.Text); t.Ftps = ftps.Checked; t.Passive = pasv.Checked; }
                else { t.Path = t.Path.TrimEnd('\\'); if (subBox != null) t.SubFolder = subVals[Math.Max(0, subBox.SelectedIndex)]; }
                if (keep != null) t.KeepDays = (int)keep.Value;
                if (en != null) t.Enabled = en.Checked;
                return t;
            };
            d.AddFootButton(forRestore ? "Uji baca" : "Uji tulis", Theme.IcSync, async () =>
            {
                var t = read(); status.ForeColor = Theme.Muted; status.Text = "Menguji…"; Busy(d, true);
                try
                {
                    if (forRestore) { var n = await Task.Run(() => Transfer.List(t, true).Count); status.Text = "✓ Terbaca · " + n + " file backup ditemukan (SQLBackupRestore, SQLBackupAndFTP, .bak lain)"; }
                    else { await Task.Run(() => Transfer.Test(t)); status.Text = "✓ Berhasil menulis dan menghapus file uji."; }
                    status.ForeColor = Theme.Ok;
                }
                catch (Exception ex) { status.ForeColor = Theme.Bad; status.Text = ex.Message; }
                finally { Busy(d, false); }
            });
            d.OnOk = () =>
            {
                var t = read();
                if (!ftp && !Util.IsAbsPath(t.Path)) { d.Error("Gunakan path absolut, mis. E:\\Cadangan atau \\\\NAS\\Backup."); return false; }
                if (ftp && t.Host.Length == 0) { d.Error("Isi host FTP."); return false; }
                x.Path = t.Path; x.Host = t.Host; x.Port = t.Port; x.User = t.User; x.Pass = t.Pass; x.Ftps = t.Ftps; x.Passive = t.Passive; x.KeepDays = t.KeepDays; x.Enabled = t.Enabled;
                return true;
            };
            d.Finish(forRestore ? "Terapkan" : "Simpan tujuan");
            return d.ShowDialog(owner) == DialogResult.OK;
        }

        // ---------- schedule ----------
        public static bool Schedule(IWin32Window owner, Job j, out string winPass)
        {
            winPass = null;
            var d = new FormDialog("Jadwal otomatis", "Memakai Windows Task Scheduler. Aplikasi tidak perlu terbuka.", 660);
            var on = d.AddCheck("Aktifkan jadwal", j.Scheduled, false);
            d.AddSection("Backup Full");
            var freq = d.AddCombo("Frekuensi", new[] { "Setiap hari", "Hari tertentu (mingguan)", "Setiap beberapa jam" }, j.FullFreq == "weekly" ? 1 : j.FullFreq == "hourly" ? 2 : 0);
            var time = d.AddText("Pukul (HH:MM)", j.FullTime, false, null, 5);
            var dayPanel = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Color.White };
            string[] codes = { "MON", "TUE", "WED", "THU", "FRI", "SAT", "SUN" }, names = { "Sen", "Sel", "Rab", "Kam", "Jum", "Sab", "Min" };
            var dayChecks = new List<CheckBox>();
            for (int i = 0; i < 7; i++) { var c = new CheckBox { Text = names[i], Checked = j.FullDays.Contains(codes[i]), AutoSize = true, Font = Theme.F(13.5f), Margin = new Padding(0, 4, Theme.S(6), 0) }; dayChecks.Add(c); dayPanel.Controls.Add(c); }
            var dl = new Label { Text = "Hari", Location = new Point(d.Pad, d.Y), Size = new Size(d.LabelW - 10, Theme.S(32)), ForeColor = Theme.Muted, Font = Theme.F(13.5f), TextAlign = ContentAlignment.MiddleLeft };
            d.Body.Controls.Add(dl); dayPanel.Location = new Point(d.Pad + d.LabelW, d.Y); dayPanel.Size = new Size(d.FullW - d.LabelW, Theme.S(32)); d.Body.Controls.Add(dayPanel); d.Y += Theme.S(40);
            var hours = d.AddNumber("Setiap", j.FullHours, 1, 23, "jam");
            d.AddSection("Akun Windows");
            var off = d.AddCheck("Jalankan walaupun pengguna Windows belum login", j.RunLoggedOff, false);
            var wu = d.AddText("Pengguna Windows", string.IsNullOrEmpty(j.WinUser) ? Environment.UserDomainName + "\\" + Environment.UserName : j.WinUser);
            var wp = d.AddText("Kata sandi Windows", "", true, "Hanya dipakai sekali untuk mendaftarkan jadwal ke Task Scheduler, tidak disimpan oleh aplikasi.");
            Action sync = () =>
            {
                bool e = on.Checked; freq.Enabled = time.Enabled = dayPanel.Enabled = hours.Enabled = off.Enabled = e;
                time.Enabled = e && freq.SelectedIndex != 2; dayPanel.Enabled = e && freq.SelectedIndex == 1; hours.Enabled = e && freq.SelectedIndex == 2;
                wu.Enabled = wp.Enabled = e && off.Checked;
            };
            foreach (var c in new Control[] { on, off }) ((CheckBox)c).CheckedChanged += (s, e) => sync();
            freq.SelectedIndexChanged += (s, e) => sync(); sync();
            string pw = null;
            d.OnOk = () =>
            {
                if (on.Checked && freq.SelectedIndex != 2 && !System.Text.RegularExpressions.Regex.IsMatch(time.Text.Trim(), @"^([01]\d|2[0-3]):[0-5]\d$")) { d.Error("Masukkan jam format HH:MM, mis. 23:00."); return false; }
                if (on.Checked && freq.SelectedIndex == 1 && !dayChecks.Any(c => c.Checked)) { d.Error("Pilih minimal satu hari."); return false; }
                if (on.Checked && off.Checked && wp.Text.Length == 0) { d.Error("Isi kata sandi Windows untuk mode berjalan tanpa login."); return false; }
                j.Scheduled = on.Checked; j.FullFreq = freq.SelectedIndex == 1 ? "weekly" : freq.SelectedIndex == 2 ? "hourly" : "daily";
                if (freq.SelectedIndex != 2) j.FullTime = time.Text.Trim();
                j.FullDays = codes.Where((c, i) => dayChecks[i].Checked).ToList(); j.FullHours = (int)hours.Value;
                j.DiffEnabled = false; j.LogEnabled = false; j.FullType = "full";
                j.RunLoggedOff = off.Checked; j.WinUser = wu.Text.Trim(); pw = wp.Text;
                return true;
            };
            d.Finish("Terapkan");
            bool ok = d.ShowDialog(owner) == DialogResult.OK;
            winPass = pw;
            return ok;
        }

        // ---------- notifications ----------
        public static bool Notifications(IWin32Window owner, Job j)
        {
            var d = new FormDialog("Notifikasi", "Kirim konfirmasi hasil backup/restore lewat Telegram atau email.", 660);
            d.AddSection("Telegram");
            var tg = d.AddCheck("Kirim ke Telegram", j.TgEnabled, false);
            var tgFail = d.AddCheck("Hanya bila gagal / peringatan", j.TgOnlyFail);
            var tok = d.AddText("Token bot", "", true, string.IsNullOrEmpty(j.TgToken) ? "Buat bot lewat @BotFather." : "Kosongkan jika token tidak berubah.");
            var chat = d.AddText("Chat ID", j.TgChat, false, "Angka ID chat/grup penerima. Kirim /start ke bot panel HP untuk melihat Chat ID.");
            d.AddSection("Email (SMTP)");
            var ml = d.AddCheck("Kirim email", j.MailEnabled, false);
            var mlFail = d.AddCheck("Hanya bila gagal / peringatan", j.MailOnlyFail);
            var host = d.AddText("Server SMTP", j.SmtpHost, false, "Contoh Gmail: smtp.gmail.com port 587 STARTTLS dengan App Password.");
            var port = d.AddNumber("Port", j.SmtpPort, 1, 65535, null);
            var ssl = d.AddCheck("STARTTLS / SSL", j.SmtpSsl);
            var su = d.AddText("Pengguna SMTP", j.SmtpUser);
            var sp = d.AddText("Kata sandi SMTP", "", true, string.IsNullOrEmpty(j.SmtpPass) ? null : "Kosongkan jika tidak berubah.");
            var from = d.AddText("Pengirim", j.MailFrom, false, "Kosongkan untuk memakai pengguna SMTP.");
            var to = d.AddText("Penerima", j.MailTo, false, "Pisahkan beberapa alamat dengan koma.");
            var status = d.AddStatus();
            Action sync = () => { tgFail.Enabled = tok.Enabled = chat.Enabled = tg.Checked; foreach (Control c in new Control[] { mlFail, host, port, ssl, su, sp, from, to }) c.Enabled = ml.Checked; };
            tg.CheckedChanged += (s, e) => sync(); ml.CheckedChanged += (s, e) => sync(); sync();
            Func<Job> read = () =>
            {
                var t = j.Clone();
                t.TgEnabled = tg.Checked; t.TgOnlyFail = tgFail.Checked; if (tok.Text.Trim().Length > 0) t.TgToken = Store.Protect(tok.Text.Trim()); t.TgChat = chat.Text.Trim();
                t.MailEnabled = ml.Checked; t.MailOnlyFail = mlFail.Checked; t.SmtpHost = host.Text.Trim(); t.SmtpPort = (int)port.Value; t.SmtpSsl = ssl.Checked; t.SmtpUser = su.Text.Trim();
                if (sp.Text.Length > 0) t.SmtpPass = Store.Protect(sp.Text); t.MailFrom = from.Text.Trim(); t.MailTo = to.Text.Trim();
                return t;
            };
            d.AddFootButton("Kirim uji", Theme.IcMail, async () =>
            {
                var t = read(); status.ForeColor = Theme.Muted; status.Text = "Mengirim pesan uji…"; Busy(d, true);
                var res = new List<string>();
                try
                {
                    await Task.Run(() =>
                    {
                        if (t.TgEnabled) { try { Notify.Telegram(Store.Unprotect(t.TgToken), t.TgChat, "✅ Uji notifikasi " + AppInfo.Title + " · " + t.Name); res.Add("Telegram ✓"); } catch (Exception ex) { res.Add("Telegram gagal: " + ex.Message); } }
                        if (t.MailEnabled) { try { Notify.Mail(t, "[" + AppInfo.Title + "] Uji email", "Email uji dari " + AppInfo.Title + " · job " + t.Name); res.Add("Email ✓"); } catch (Exception ex) { res.Add("Email gagal: " + ex.Message); } }
                    });
                    status.ForeColor = res.Any(x => x.Contains("gagal")) ? Theme.Bad : Theme.Ok;
                    status.Text = res.Count == 0 ? "Aktifkan Telegram atau email terlebih dahulu." : string.Join("  ·  ", res);
                }
                finally { Busy(d, false); }
            });
            d.OnOk = () =>
            {
                var t = read();
                if (t.TgEnabled && (string.IsNullOrEmpty(t.TgToken) || t.TgChat.Length == 0)) { d.Error("Lengkapi token bot dan Chat ID."); return false; }
                if (t.MailEnabled && (t.SmtpHost.Length == 0 || t.MailTo.Length == 0)) { d.Error("Lengkapi server SMTP dan penerima."); return false; }
                j.TgEnabled = t.TgEnabled; j.TgOnlyFail = t.TgOnlyFail; j.TgToken = t.TgToken; j.TgChat = t.TgChat;
                j.MailEnabled = t.MailEnabled; j.MailOnlyFail = t.MailOnlyFail; j.SmtpHost = t.SmtpHost; j.SmtpPort = t.SmtpPort; j.SmtpSsl = t.SmtpSsl; j.SmtpUser = t.SmtpUser; j.SmtpPass = t.SmtpPass; j.MailFrom = t.MailFrom; j.MailTo = t.MailTo;
                return true;
            };
            d.Finish("Terapkan");
            return d.ShowDialog(owner) == DialogResult.OK;
        }

        // ---------- advanced ----------
        public static bool Advanced(IWin32Window owner, Job j)
        {
            var d = new FormDialog("Lanjutan", "Skrip T-SQL opsional yang dijalankan di database master.", 680);
            var pre = d.AddMulti("Sebelum backup", j.PreSql, 5);
            var post = d.AddMulti("Sesudah backup", j.PostSql, 5);
            d.AddNote("Contoh: EXEC dbo.usp_TandaiClosing. Jika skrip sebelum backup gagal, job dihentikan. Kegagalan skrip sesudah backup dicatat sebagai peringatan.", null, true);
            d.OnOk = () => { j.PreSql = pre.Text.Trim(); j.PostSql = post.Text.Trim(); return true; };
            d.Finish("Terapkan");
            return d.ShowDialog(owner) == DialogResult.OK;
        }

        // ---------- restore: source ----------
        public static bool Source(IWin32Window owner, Job j)
        {
            var d = new FormDialog("Sumber backup", "Lokasi file backup yang akan dipulihkan.", 620);
            var type = d.AddCombo("Jenis sumber", new[] { "Folder lokal / NAS / share", "Server FTP / FTPS" }, j.Source.Type == "ftp" ? 1 : 0);
            var info = d.AddNote(SourceLabel(j));
            var p1 = d.AddText("Sandi dekripsi", "", true, string.IsNullOrEmpty(j.FilePass) ? "Diperlukan bila file berakhiran .hkenc." : "Tersimpan. Kosongkan jika tidak berubah.");
            d.AddNote("Terbaca: file SQLBackupRestore (.bak/.trn, .zip, .hkenc), file SQLBackupAndFTP (mis. corebank202612231656.bak) dan file .bak/.trn lain. Jenis file dari aplikasi lain dibaca dari header backup oleh SQL Server.", null, true);
            var src = j.Source.Clone();
            d.AddFootButton("Atur lokasi…", Theme.IcFolder, () =>
            {
                var t = src.Clone(); t.Type = type.SelectedIndex == 1 ? "ftp" : "folder";
                if (t.Type == "ftp" && string.IsNullOrEmpty(t.Path)) t.Path = "/backup";
                if (Destination(d, t, true)) { src = t; info.Text = "Lokasi: " + src.Label(); }
            });
            d.OnOk = () =>
            {
                string want = type.SelectedIndex == 1 ? "ftp" : "folder";
                if (src.Type != want || (want == "folder" && !Util.IsAbsPath(src.Path)) || (want == "ftp" && string.IsNullOrEmpty(src.Host))) { d.Error("Klik 'Atur lokasi…' untuk mengisi lokasi sumber."); return false; }
                j.Source = src; if (p1.Text.Length > 0) j.FilePass = Store.Protect(p1.Text);
                return true;
            };
            d.Finish("Terapkan");
            return d.ShowDialog(owner) == DialogResult.OK;
        }
        static string SourceLabel(Job j) { return string.IsNullOrEmpty(j.Source.Path) && string.IsNullOrEmpty(j.Source.Host) ? "Lokasi belum diatur. Klik 'Atur lokasi…'." : "Lokasi: " + j.Source.Label(); }

        // ---------- restore: point ----------
        public static bool Point(IWin32Window owner, Job j)
        {
            var d = new FormDialog("Pilih titik restore", "Pilih database lalu file backup. Daftar terbaca otomatis dari sumber.", 820);
            var dbCombo = d.AddCombo("Database", new[] { "(semua)" }, 0);
            var lv = d.AddFull(new ListView { View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, Font = Theme.F(13.5f), BorderStyle = BorderStyle.FixedSingle, HeaderStyle = ColumnHeaderStyle.Nonclickable }, Theme.S(330));
            lv.Columns.Add("Waktu backup", Theme.S(150)); lv.Columns.Add("Jenis", Theme.S(110)); lv.Columns.Add("Database", Theme.S(150)); lv.Columns.Add("Ukuran", Theme.S(90)); lv.Columns.Add("File", Theme.S(260));
            var chainLbl = d.AddNote("Klik Muat daftar untuk membaca file di sumber.\n ", Theme.Ink, true);
            var status = d.AddStatus();
            List<BackupFile> files = new List<BackupFile>();
            Action fill = () =>
            {
                lv.BeginUpdate(); lv.Items.Clear();
                string db = dbCombo.SelectedIndex > 0 ? dbCombo.SelectedItem.ToString() : null;
                foreach (var f in files.Where(x => db == null || x.Db == db).OrderByDescending(x => x.Time))
                {
                    var it = new ListViewItem(new[] { f.Time.ToString("dd MMM yyyy  HH:mm:ss"), Util.ModeName(f.Kind) + (f.Enc ? " 🔒" : "") + (f.Foreign ? " ·  lain" : ""), f.Db, f.Size > 0 ? Util.Size(f.Size) : "—", f.Name }) { Tag = f };
                    if (f.Name == j.PointFile) it.Selected = true;
                    lv.Items.Add(it);
                }
                lv.EndUpdate();
                if (lv.SelectedItems.Count > 0) lv.SelectedItems[0].EnsureVisible();
            };
            Action showChain = () =>
            {
                if (lv.SelectedItems.Count == 0) { chainLbl.Text = "Belum ada file dipilih."; return; }
                var f = (BackupFile)lv.SelectedItems[0].Tag;
                try
                {
                    var c = Engine.Chain(files, f, j.UseChain);
                    chainLbl.Text = "Rantai restore (" + c.Count + " file): " + string.Join("  →  ", c.Take(6).Select(x => (x.Tag == "?" ? "FILE" : x.Tag) + " " + x.Time.ToString("dd/MM HH:mm"))) + (c.Count > 6 ? "  → … " + (c.Count - 6) + " log lagi" : "") + "\nTitik pemulihan: " + f.Time.ToString("dddd, dd MMMM yyyy HH:mm:ss");
                    chainLbl.ForeColor = Theme.Ink;
                }
                catch (Exception ex) { chainLbl.Text = ex.Message; chainLbl.ForeColor = Theme.Bad; }
            };
            lv.SelectedIndexChanged += (s, e) => showChain();
            dbCombo.SelectedIndexChanged += (s, e) => fill();
            Func<Task> load = async () =>
            {
                status.ForeColor = Theme.Muted; status.Text = "Membaca " + j.Source.Label() + "…"; Busy(d, true);
                try
                {
                    var warns = new List<string>();
                    files = await Task.Run(() =>
                    {
                        var list = Transfer.List(j.Source, true);
                        if (list.Any(x => x.Foreign && x.Plain))
                        {
                            try { using (var s = new Sql(j, null)) Engine.ResolveHeaders(s, j, list, m => warns.Add(m)); }
                            catch (Exception ex) { warns.Add("Jenis file dari aplikasi lain belum terbaca (" + ex.Message + "). Atur koneksi SQL tujuan dulu."); }
                        }
                        return list;
                    });
                    var dbs = files.Select(x => x.Db).Distinct().OrderBy(x => x).ToList();
                    dbCombo.Items.Clear(); dbCombo.Items.Add("(semua)"); foreach (var x in dbs) dbCombo.Items.Add(x);
                    int idx = dbs.IndexOf(Util.SafeName(j.SourceDb ?? "")); dbCombo.SelectedIndex = idx >= 0 ? idx + 1 : (dbs.Count == 1 ? 1 : 0);
                    fill(); showChain();
                    int foreign = files.Count(x => x.Foreign);
                    status.ForeColor = warns.Count > 0 ? Theme.Warn : Theme.Ok;
                    status.Text = files.Count + " file backup ditemukan · " + dbs.Count + " database" + (foreign > 0 ? " · " + foreign + " dari aplikasi lain (SQLBackupAndFTP/SSMS)" : "") + (warns.Count > 0 ? "\n" + warns[0] : "");
                }
                catch (Exception ex) { status.ForeColor = Theme.Bad; status.Text = ex.Message; }
                finally { Busy(d, false); }
            };
            d.AddFootButton("Muat daftar", Theme.IcRefresh, async () => await load());
            d.AddFootButton("Pilih file…", Theme.IcFolder, async () =>
            {
                using (var of = new OpenFileDialog { Title = "Pilih file backup SQL Server", Filter = "Backup SQL Server (*.bak;*.trn;*.zip;*.hkenc)|*.bak;*.trn;*.zip;*.hkenc|Semua file (*.*)|*.*" })
                {
                    if (of.ShowDialog(d) != DialogResult.OK) return;
                    j.Source = new Destination { Type = "folder", Path = System.IO.Path.GetDirectoryName(of.FileName) };
                    j.PointFile = System.IO.Path.GetFileName(of.FileName); j.SourceDb = "";
                    await load();
                }
            });
            d.Shown += async (s, e) => { if (!string.IsNullOrEmpty(j.Source.Path) || !string.IsNullOrEmpty(j.Source.Host)) await load(); };
            d.OnOk = () =>
            {
                if (lv.SelectedItems.Count == 0) { d.Error("Pilih satu file backup."); return false; }
                var f = (BackupFile)lv.SelectedItems[0].Tag;
                try { Engine.Chain(files, f, j.UseChain); } catch (Exception ex) { d.Error(ex.Message); return false; }
                j.PointFile = f.Name;
                if (string.IsNullOrEmpty(j.SourceDb) || Util.SafeName(j.SourceDb) != f.Db) j.SourceDb = f.Db;
                if (string.IsNullOrEmpty(j.TargetDb)) j.TargetDb = f.Db + "_Restore";
                return true;
            };
            d.Finish("Pilih titik ini");
            return d.ShowDialog(owner) == DialogResult.OK;
        }

        // ---------- restore: target ----------
        public static bool Target(IWin32Window owner, Job j)
        {
            var d = new FormDialog("Database tujuan", "Nama database hasil restore dan lokasi file MDF/LDF di server tujuan.", 660);
            var name = d.AddCombo("Nama database", new string[0], 0);
            name.DropDownStyle = ComboBoxStyle.DropDown; name.Text = j.TargetDb ?? "";
            d.AddHint("Pilih database yang ada di server untuk ditimpa, atau ketik nama baru (mis. " + (string.IsNullOrEmpty(j.SourceDb) ? "NamaDB" : j.SourceDb) + "_Uji) untuk uji restore.");
            var over = d.AddCheck("Timpa database bila sudah ada (WITH REPLACE)", j.Overwrite);
            var data = d.AddText("Folder data (MDF/NDF)", j.DataDir, false, "Kosongkan untuk memakai folder default instance.");
            var log = d.AddText("Folder log (LDF)", j.LogDir);
            var warn = d.AddNote("Mode timpa akan MENGGANTI isi database tujuan. Backup pengaman dibuat lebih dahulu bila opsi itu aktif. Gunakan hanya dengan persetujuan DBA.", Theme.Bad, true);
            var status = d.AddStatus();
            Action sync = () => warn.Parent.Visible = over.Checked;
            over.CheckedChanged += (s, e) => sync(); sync();
            var serverDbs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action check = () =>
            {
                var n = name.Text.Trim(); if (serverDbs.Count == 0 || n.Length == 0) return;
                if (serverDbs.Contains(n)) { over.Checked = true; status.ForeColor = Theme.Warn; status.Text = "Database '" + n + "' ada di server dan akan DITIMPA."; }
                else { status.ForeColor = Theme.Ok; status.Text = "✓ '" + n + "' belum ada di server: database baru akan dibuat."; }
            };
            name.SelectedIndexChanged += (s, e) => check(); name.TextChanged += (s, e) => check();
            d.Shown += async (s, e) =>
            {
                status.ForeColor = Theme.Muted; status.Text = "Membaca daftar database di " + j.Server + "…";
                try
                {
                    var dbs = await Task.Run(() => { using (var sq = new Sql(j, null)) return sq.Databases(); });
                    var keep = name.Text;
                    name.Items.Clear(); serverDbs.Clear();
                    foreach (var x in dbs) { name.Items.Add(x.Name); serverDbs.Add(x.Name); }
                    name.Text = keep;
                    status.ForeColor = Theme.Ok; status.Text = dbs.Count + " database terdeteksi di server. Pilih dari daftar atau ketik nama baru.";
                    check();
                }
                catch (Exception ex) { status.ForeColor = Theme.Warn; status.Text = "Daftar database belum terbaca (" + ex.Message + "). Atur koneksi SQL tujuan dulu, atau ketik nama database."; }
            };
            d.AddFootButton("Folder default server", Theme.IcServer, async () =>
            {
                status.ForeColor = Theme.Muted; status.Text = "Membaca folder default…"; Busy(d, true);
                try
                {
                    string dd = "", ld = ""; bool exists = false; string nm = name.Text.Trim();
                    await Task.Run(() => { using (var s = new Sql(j, null)) { s.DefaultDirs(out dd, out ld); if (nm.Length > 0) exists = s.DbExists(nm); } });
                    data.Text = dd; log.Text = ld; status.ForeColor = exists ? Theme.Warn : Theme.Ok;
                    status.Text = exists ? "Perhatian: database '" + nm + "' sudah ada di server tujuan." : "✓ Folder default terisi. Database tujuan belum ada (akan dibuat).";
                }
                catch (Exception ex) { status.ForeColor = Theme.Bad; status.Text = ex.Message; }
                finally { Busy(d, false); }
            });
            d.OnOk = () =>
            {
                var n = name.Text.Trim();
                if (n.Length == 0 || n.IndexOfAny(new[] { '[', ']', ';', '\'' }) >= 0) { d.Error("Nama database tidak valid."); return false; }
                if (data.Text.Trim().Length > 0 && !Util.IsAbsPath(data.Text.Trim())) { d.Error("Folder data tidak valid."); return false; }
                if (log.Text.Trim().Length > 0 && !Util.IsAbsPath(log.Text.Trim())) { d.Error("Folder log tidak valid."); return false; }
                if (new[] { "master", "model", "msdb", "tempdb" }.Contains(n.ToLowerInvariant())) { d.Error("Database sistem tidak boleh menjadi tujuan."); return false; }
                j.TargetDb = n; j.Overwrite = over.Checked; j.DataDir = data.Text.Trim().TrimEnd('\\'); j.LogDir = log.Text.Trim().TrimEnd('\\');
                return true;
            };
            d.Finish("Terapkan");
            return d.ShowDialog(owner) == DialogResult.OK;
        }

        // ---------- restore: options ----------
        public static bool RestoreOptions(IWin32Window owner, Job j)
        {
            var d = new FormDialog("Opsi restore", "Pengaman dan folder kerja untuk menyiapkan file backup.", 680);
            var chain = d.AddCheck("Pulihkan rantai lengkap (Full → Diferensial → Log)", j.UseChain, false);
            var safe = d.AddCheck("Buat backup pengaman sebelum menimpa database", j.SafetyBackup, false);
            var close = d.AddCheck("Putuskan koneksi lain ke database tujuan (ROLLBACK IMMEDIATE)", j.CloseConnections, false);
            var chk = d.AddCheck("Jalankan DBCC CHECKDB setelah restore", j.CheckDb, false);
            d.AddSection("Folder kerja");
            var ws = d.AddText("Folder kerja di SQL Server", j.WorkServer, false, "Wajib bila file dari FTP, ZIP atau terenkripsi. Path dilihat dari server SQL, mis. D:\\Restore.");
            var wl = d.AddFolder("Folder sama dari PC ini", j.WorkLocal, "Kosongkan bila aplikasi berjalan di komputer SQL Server; bila tidak, isi share-nya, mis. \\\\SQL-KANTOR\\Restore.");
            d.OnOk = () =>
            {
                if (ws.Text.Trim().Length > 0 && !Util.IsAbsPath(ws.Text.Trim())) { d.Error("Folder kerja server tidak valid."); return false; }
                if (wl.Text.Trim().Length > 0 && !Util.IsAbsPath(wl.Text.Trim())) { d.Error("Folder kerja dari PC tidak valid."); return false; }
                j.UseChain = chain.Checked; j.SafetyBackup = safe.Checked; j.CloseConnections = close.Checked; j.CheckDb = chk.Checked;
                j.WorkServer = ws.Text.Trim().TrimEnd('\\'); j.WorkLocal = wl.Text.Trim().TrimEnd('\\');
                return true;
            };
            d.Finish("Terapkan");
            return d.ShowDialog(owner) == DialogResult.OK;
        }

        public static readonly string[] FileLabels = { "Tanpa keterangan", "Before Closing", "After Closing", "Akhir Bulan", "Akhir Tahun" };
        // Manual backup: optional business date + label for the file name (closing on holidays) without changing the Windows clock.
        public static bool ConfirmBackup(IWin32Window owner, Job j, string modeLabel, string tag, out DateTime? asOf, out string label)
        {
            asOf = null; label = null;
            var st = Store.Settings();
            var dbs = j.AllDatabases ? "semua database pengguna" : string.Join(", ", j.Databases.Take(8)) + (j.Databases.Count > 8 ? " …" : "");
            var d = new FormDialog("Jalankan backup " + modeLabel, "Server: " + j.Server + "   ·   " + dbs, 640);
            // continue a closing session: after "After Closing" suggest the next day's "Before Closing"
            DateTime last, setAt; bool recent = DateTime.TryParse(st.LastFileDateSetAt, out setAt) && (DateTime.Now - setAt).TotalHours < 12 && DateTime.TryParse(st.LastFileDate, out last);
            DateTime sugg = DateTime.Now; int lblIdx = 0;
            if (recent)
            {
                DateTime.TryParse(st.LastFileDate, out last);
                var ll = BackupFile.CleanLabel(st.LastFileLabel);
                if (ll == "BEFORE-CLOSING") { sugg = last.Date + DateTime.Now.TimeOfDay; lblIdx = 2; }
                else if (ll == "AFTER-CLOSING") { sugg = last.Date.AddDays(1) + DateTime.Now.TimeOfDay; lblIdx = 1; }
                else { sugg = last.Date + DateTime.Now.TimeOfDay; lblIdx = Math.Max(0, Array.FindIndex(FileLabels, x => BackupFile.CleanLabel(x) == ll)); }
            }
            bool fullRun = tag == "FULL" || tag == "COPY";
            var mode = d.AddCombo("Tanggal nama file", new[] { "Sekarang (jam Windows)", "Tanggal lain (closing / hari libur)" }, recent && fullRun ? 1 : 0);
            mode.Enabled = fullRun;
            var dt = d.AddDate("Tanggal & jam", sugg, "dddd, dd MMMM yyyy   ·   HH:mm");
            var lbl = d.AddCombo("Keterangan", FileLabels, lblIdx);
            var prev = d.AddNote("Nama file:\nTanggal file\nx", Theme.Ink, true);
            d.AddNote("Nama file, folder tahun/bulan dan 'Date modified' mengikuti tanggal ini. Tanggal DI DALAM file backup (dibaca SQL Server/SSMS) tetap waktu asli; bila auditor memeriksa itu juga, ubah jam Windows seperti biasa lalu pilih 'Sekarang'.", Theme.Muted);
            var db0 = j.AllDatabases || j.Databases.Count == 0 ? "namadb" : j.Databases[0];
            Action upd = () =>
            {
                bool manual = mode.SelectedIndex == 1;
                dt.Enabled = manual;
                var when = manual ? dt.Value : DateTime.Now;
                var name = BackupFile.Make(db0, when, "FULL", lbl.SelectedIndex == 0 ? null : FileLabels[lbl.SelectedIndex]);
                var sub = j.Destinations.Where(x => x.Type == "folder" && !string.IsNullOrEmpty(x.SubFolder)).Select(x => SQLBackupRestore.Destination.ExpandSub(x.SubFolder, when, db0)).FirstOrDefault();
                prev.Text = (fullRun ? "" : "Tanggal lain hanya untuk backup Full.\n") + "Nama file:  " + (sub != null ? sub + "\\" : "") + name
                    + (manual ? "\nTanggal file: " + when.ToString("dddd, dd MMMM yyyy  HH:mm", Util.Id) + (when.Date != DateTime.Today ? "   (hari ini " + DateTime.Now.ToString("dd MMMM yyyy", Util.Id) + ")" : "") : "");
            };
            mode.SelectedIndexChanged += (s, e) => upd(); dt.ValueChanged += (s, e) => upd(); lbl.SelectedIndexChanged += (s, e) => upd();
            upd();
            d.Finish("Jalankan backup");
            if (d.ShowDialog(owner) != DialogResult.OK) return false;
            if (mode.SelectedIndex == 1) asOf = dt.Value;
            if (lbl.SelectedIndex > 0) label = FileLabels[lbl.SelectedIndex];
            if (asOf.HasValue) { st.LastFileDate = asOf.Value.ToString("s"); st.LastFileLabel = BackupFile.CleanLabel(label); st.LastFileDateSetAt = DateTime.Now.ToString("s"); }
            else { st.LastFileDate = ""; st.LastFileLabel = ""; st.LastFileDateSetAt = ""; }
            Store.SaveSettings(st);
            return true;
        }

        public static bool ConfirmRestore(IWin32Window owner, Job j)
        {
            var d = new FormDialog(j.Overwrite ? "Konfirmasi TIMPA database" : "Konfirmasi restore", null, 600);
            d.AddNote("File: " + j.PointFile + "\nSumber: " + j.Source.Label() + "\nServer tujuan: " + j.Server + "\nDatabase tujuan: " + j.TargetDb + (j.Overwrite ? "  (DITIMPA bila sudah ada)" : "  (baru)"), Theme.Ink, true);
            if (j.Overwrite) d.AddNote("Isi database " + j.TargetDb + " akan diganti. " + (j.SafetyBackup ? "Backup pengaman akan dibuat lebih dahulu." : "TIDAK ada backup pengaman!"), Theme.Bad);
            const string phrase = "Konfirmasi";
            var t = d.AddText("Ketik: " + phrase, "");
            d.OnOk = () => { if (!string.Equals(t.Text.Trim(), phrase, StringComparison.OrdinalIgnoreCase)) { d.Error("Ketik kata: " + phrase); return false; } return true; };
            d.Finish(j.Overwrite ? "Timpa & restore" : "Mulai restore");
            if (j.Overwrite) d.OkButton.Kind = HButton.Kinds.Danger;
            return d.ShowDialog(owner) == DialogResult.OK;
        }
    }
}
