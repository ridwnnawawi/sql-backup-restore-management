using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SQLBackupRestore
{
    public static class UpdateUi
    {
        public const string IcUpdate = "\uE896"; // Download

        // Returns true when the installer was started and the app must exit.
        public static bool Show(IWin32Window owner, UpdateInfo u)
        {
            var st = Store.Settings();
            var d = new FormDialog("Update tersedia", AppInfo.Title + " v" + u.Version + " sudah rilis · versi Anda v" + AppInfo.Version, 660);
            var notes = new TextBox
            {
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.Field,
                Font = Theme.F(13), Text = string.IsNullOrWhiteSpace(u.Notes) ? "(Tidak ada catatan rilis.)" : u.Notes.Replace("\r\n", "\n").Replace("\n", "\r\n")
            };
            d.AddSection("Yang baru" + (u.Published > DateTime.MinValue ? " · rilis " + u.Published.ToLocalTime().ToString("d MMMM yyyy", new System.Globalization.CultureInfo("id-ID")) : ""));
            d.AddFull(notes, Theme.S(170));
            d.AddNote("• Job, jadwal, kata sandi, riwayat dan file backup tetap aman.\n• Windows akan meminta izin administrator (UAC).\n• Aplikasi menutup sebentar lalu terbuka lagi otomatis (± 10 detik).\n• Installer diperiksa tanda tangan digitalnya sebelum dijalankan.", Theme.Ink, true);
            var auto = d.AddCheck("Cek update otomatis setiap hari", st.AutoUpdateCheck, false);
            var bar = d.AddFull(new ProgressBar { Style = ProgressBarStyle.Continuous, Visible = false }, Theme.S(8));
            var status = d.AddStatus();
            bool launched = false, busy = false;
            if (!string.IsNullOrEmpty(u.PageUrl))
                d.AddFootButton("Lihat di GitHub", Theme.IcCloud, () => { try { System.Diagnostics.Process.Start(u.PageUrl); } catch { } });
            d.AddFootButton("Lewati versi ini", Theme.IcChevron, () =>
            {
                var s = Store.Settings(); s.SkipVersion = u.Version; s.AutoUpdateCheck = auto.Checked; Store.SaveSettings(s);
                d.DialogResult = DialogResult.Cancel; d.Close();
            });
            d.Finish("Update sekarang");
            d.FormClosing += (s, e) =>
            {
                if (busy) { e.Cancel = true; return; }
                var x = Store.Settings(); if (x.AutoUpdateCheck != auto.Checked) { x.AutoUpdateCheck = auto.Checked; Store.SaveSettings(x); }
            };
            d.OnOk = () =>
            {
                if (busy) return false;
                if (Updater.BusyElsewhere())
                {
                    status.ForeColor = Theme.Warn;
                    status.Text = "Ada backup/restore yang sedang berjalan. Tunggu sampai selesai, lalu klik Update sekarang lagi.";
                    return false;
                }
                busy = true; d.OkButton.Enabled = false; d.CancelBtn.Enabled = false; bar.Visible = true; bar.Value = 0;
                status.ForeColor = Theme.Muted; status.Text = "Mengunduh installer v" + u.Version + "…";
                Task.Run(() => Updater.Download(u, p => { try { d.BeginInvoke(new Action(() => { bar.Value = Math.Max(0, Math.Min(100, p)); })); } catch { } }))
                    .ContinueWith(t => d.BeginInvoke(new Action(() =>
                    {
                        if (t.Exception != null)
                        {
                            busy = false; d.OkButton.Enabled = d.CancelBtn.Enabled = true; bar.Visible = false;
                            status.ForeColor = Theme.Bad; status.Text = t.Exception.InnerException.Message; return;
                        }
                        status.ForeColor = Theme.Ok; status.Text = "✓ Tanda tangan cocok. Menjalankan installer…"; status.Refresh();
                        try { Updater.Launch(t.Result); launched = true; busy = false; d.DialogResult = DialogResult.OK; d.Close(); }
                        catch (Exception ex)
                        {
                            busy = false; d.OkButton.Enabled = d.CancelBtn.Enabled = true;
                            status.ForeColor = Theme.Bad;
                            status.Text = (ex is System.ComponentModel.Win32Exception && ((System.ComponentModel.Win32Exception)ex).NativeErrorCode == 1223)
                                ? "Izin administrator dibatalkan. Update belum dipasang." : "Installer gagal dijalankan: " + ex.Message;
                        }
                    })));
                return false;
            };
            d.Shown += (s, e) => { notes.SelectionStart = 0; notes.SelectionLength = 0; d.OkButton.Focus(); };
            d.ShowDialog(owner);
            return launched;
        }
    }
}
