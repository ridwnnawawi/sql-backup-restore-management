# SQL Backup Desk

Aplikasi Windows untuk **backup dan restore SQL Server** yang terjadwal, aman, dan bisa dikendalikan dari HP. Dibuat sebagai pengganti SQLBackupAndFTP untuk kantor kecil–menengah.

![Tampilan utama](docs/utama.png)

## Fitur
- **Backup Full terjadwal** (harian/mingguan/jam tertentu), `RESTORE VERIFYONLY` + CHECKSUM, kompresi native.
- **ZIP + enkripsi AES-256**, salin ke folder/NAS dan **FTP/FTPS** dengan verifikasi SHA-256.
- **Retensi** per tujuan dan subfolder otomatis (`2026\12. Desember`), tidak pernah menghapus file milik aplikasi lain.
- **Label Before/After Closing** dan "Tanggal lain" untuk kebutuhan audit tutup buku.
- **Restore** dengan pemeriksaan target, ketik "Konfirmasi", dan backup pengaman sebelum menimpa; membaca juga file `.bak` buatan SQLBackupAndFTP.
- **Akses dari HP**: panel web (PIN, LAN) dan **bot Telegram** dengan tombol, progres langsung, dan restore berkode 6 digit.
- **Riwayat & log** bisa diekspor harian/mingguan/bulanan/tahunan (.txt/.csv).
- Tampilan modern (WebView2, terang/gelap/ikuti Windows) dengan tampilan klasik WinForms sebagai cadangan.
- **Update otomatis** dari GitHub Releases dengan tanda tangan RSA.

## Unduh
Halaman [Releases](../../releases): `SqlBackupDesk-Setup.exe` (installer, minta izin administrator). Butuh Windows 10/11 atau Windows Server 2016+ dengan .NET Framework 4.8. Data aplikasi tersimpan per akun Windows di `%LOCALAPPDATA%\SqlBackupDesk` (sandi dilindungi DPAPI). Panduan lengkap: [MULAI-DI-SINI.txt](MULAI-DI-SINI.txt).

## Build dari source
Tanpa Visual Studio — cukup compiler C# bawaan .NET Framework 4.8:

```bat
src\build.cmd
```

Menghasilkan `SqlBackupDesk.exe` dan `SqlBackupDesk-Setup.exe` di folder repo.

**Rilis sendiri:** buat pasangan kunci update (`src\tools\HsbSign.cs keygen KUNCI-UPDATE`), tempel isi `update-public.xml` ke `PublicKey` di `src/Updater.cs`, ubah `UpdateRepo` di `src/Core.cs`, lalu `python src\tools\release.py`. Kunci privat jangan pernah masuk repo.

## Tes
Tes memakai instance SQL Server uji terpisah dan database sementara `HSB_*` yang dihapus setelah tes:

```bat
set SBD_TEST_SERVER=lpc:.\SQLTEST
set SBD_TEST_BACKUP_DIR=C:\SQLTEST\Backup
python src\tests\e2e_test.py
```


## Lisensi

Kode ini memakai **[PolyForm Noncommercial 1.0.0](LICENSE)**, © 2026 Ridwan Nawawi.

- **Boleh gratis:** belajar, riset, uji coba pribadi, serta pemakaian oleh lembaga pendidikan, amal, dan organisasi nirlaba.
- **Perlu lisensi komersial:** pemakaian oleh bank, BPR, BPRS, koperasi simpan pinjam, lembaga keuangan lain, atau perusahaan mana pun, termasuk pemakaian internal, modifikasi, maupun dijual ulang.

Untuk lisensi komersial, instalasi, dan dukungan, hubungi pemilik lewat [profil GitHub](https://github.com/ridwnnawawi).

## Pengembang

Dirancang, diuji, dan dirawat oleh **Ridwan Nawawi**. Sebagian kode ditulis dengan bantuan AI (Claude) dan ditinjau sebelum dirilis.
