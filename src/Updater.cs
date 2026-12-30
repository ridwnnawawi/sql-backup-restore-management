// Update check via GitHub Releases. Every release must contain SQLBackupRestore-Setup.exe and
// SQLBackupRestore-Setup.exe.sig (RSA-3072/SHA-256, made with tools\HsbSign.exe). The installer is only
// started after the signature matches the public key below, so a tampered download is never run.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;

namespace SQLBackupRestore
{
    public class UpdateInfo
    {
        public string Version, Notes, SetupUrl, SigUrl, PageUrl;
        public DateTime Published;
    }

    public static class Updater
    {
        const string PublicKey = "<RSAKeyValue><Modulus>qyXvj6+p+SFoTuw+P/K5KjgFvGabrn7Ub7CzmMQ2fbjB1klI75h4sCdh/96P1XnC7yDZj7za+Ya1zj7kWla7YYwXLZB2El82luPuXUECIeNpCj3H1PvE0njJi448+c5MzciN7DabjMbqFzec1Z8y4QpkG/SwjMa360YzV7lEq4Kyqp+pyvA11VQUltMDxRmdo2d6l9LRUgdehhv/5J9MjNssj70B9AQcNJ7E7e/VvgR5uK8m4m2T2SS5Irn2saod2hsN/lVDw1slAKA3TouWKpJ0tni8gOpu95zpWyobLBfSu8w7DJ6+cKpyKZQMCZZfhIdgXeFtr2DGTWtzzOHqiSowD3LhstT/hLo5D95zkdTW83kzV0wkiIJvr4gKkhtQYgK6RqsjIT9rncfCX7oTV+Zm6vZp3AoXAq72AZzZ5UQ+cywwXnHEd+LQwbOXFpL/T3PBIz4C9rOhokz3Hc0O79NvgUmfG9l093lvLoACSMaP4UoubOm3UwqVCKRDFLxx</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";
        const string SetupAsset = "SQLBackupRestore-Setup.exe";

        public static bool Configured { get { return !string.IsNullOrEmpty(FeedUrl); } }
        static string FeedUrl
        {
            get
            {
                var env = Environment.GetEnvironmentVariable("SQLBACKUPRESTORE_UPDATE_URL");
                if (!string.IsNullOrEmpty(env)) return env;
                return string.IsNullOrEmpty(AppInfo.UpdateRepo) ? null : "https://api.github.com/repos/" + AppInfo.UpdateRepo + "/releases/latest";
            }
        }

        static WebClient Client()
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
            var w = new WebClient();
            w.Headers[HttpRequestHeader.UserAgent] = AppInfo.Name + "/" + AppInfo.Version;
            w.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
            w.Encoding = System.Text.Encoding.UTF8;
            return w;
        }

        public static Version Parse(string v)
        {
            v = (v ?? "").Trim().TrimStart('v', 'V');
            int cut = v.IndexOfAny(new[] { '-', '+', ' ' }); if (cut > 0) v = v.Substring(0, cut);
            Version r; if (!System.Version.TryParse(v.Contains(".") ? v : v + ".0", out r)) return new Version(0, 0);
            return r;
        }
        public static bool IsNewer(string remote) { return Parse(remote) > Parse(AppInfo.Version); }

        // Returns null when already up to date. Throws on network/feed errors.
        public static UpdateInfo Check()
        {
            if (!Configured) throw new Exception("Alamat update (GitHub) belum diatur di aplikasi.");
            string body;
            using (var w = Client())
            {
                try { body = w.DownloadString(FeedUrl); }
                catch (WebException ex)
                {
                    var r = ex.Response as HttpWebResponse;
                    if (r != null && r.StatusCode == HttpStatusCode.NotFound) return null; // repo without releases yet
                    throw new Exception("Tidak bisa menghubungi GitHub: " + ex.Message);
                }
            }
            var o = Json.Parse(body) as IDictionary<string, object>;
            if (o == null) throw new Exception("Jawaban server update tidak dikenali.");
            if (o.ContainsKey("draft") && true.Equals(o["draft"])) return null;
            if (o.ContainsKey("prerelease") && true.Equals(o["prerelease"])) return null;
            var info = new UpdateInfo
            {
                Version = (o.ContainsKey("tag_name") ? Convert.ToString(o["tag_name"]) : "").Trim().TrimStart('v', 'V'),
                Notes = o.ContainsKey("body") ? Convert.ToString(o["body"]) : "",
                PageUrl = o.ContainsKey("html_url") ? Convert.ToString(o["html_url"]) : "",
            };
            DateTime pub; if (o.ContainsKey("published_at") && DateTime.TryParse(Convert.ToString(o["published_at"]), out pub)) info.Published = pub;
            var assets = o.ContainsKey("assets") ? o["assets"] as IEnumerable : null;
            if (assets != null)
                foreach (var a in assets.OfType<IDictionary<string, object>>())
                {
                    var name = Convert.ToString(a["name"]); var url = Convert.ToString(a["browser_download_url"]);
                    if (string.Equals(name, SetupAsset, StringComparison.OrdinalIgnoreCase)) info.SetupUrl = url;
                    else if (string.Equals(name, SetupAsset + ".sig", StringComparison.OrdinalIgnoreCase)) info.SigUrl = url;
                }
            if (!IsNewer(info.Version)) return null;
            if (info.SetupUrl == null || info.SigUrl == null) throw new Exception("Rilis v" + info.Version + " belum lengkap (butuh " + SetupAsset + " dan .sig).");
            return info;
        }

        public static bool Verify(string file, string sigBase64)
        {
            byte[] sig;
            try { sig = Convert.FromBase64String((sigBase64 ?? "").Trim()); } catch { return false; }
            using (var rsa = new RSACryptoServiceProvider())
            using (var f = File.OpenRead(file))
            using (var sha = SHA256.Create())
            {
                rsa.PersistKeyInCsp = false; rsa.FromXmlString(PublicKey);
                return rsa.VerifyHash(sha.ComputeHash(f), CryptoConfig.MapNameToOID("SHA256"), sig);
            }
        }

        // Downloads into a fresh temp folder and verifies the signature. Returns the verified installer path.
        public static string Download(UpdateInfo u, Action<int> progress)
        {
            var dir = Path.Combine(Path.GetTempPath(), "SQLBackupRestore-update-" + Util.RandomHex(4));
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, SetupAsset);
            string sig;
            using (var w = Client()) sig = w.DownloadString(u.SigUrl);
            using (var w = Client())
            {
                w.Headers[HttpRequestHeader.Accept] = "application/octet-stream";
                var done = new System.Threading.ManualResetEvent(false); Exception err = null;
                w.DownloadProgressChanged += (s, e) => { if (progress != null) progress(e.ProgressPercentage); };
                w.DownloadFileCompleted += (s, e) => { err = e.Error; done.Set(); };
                w.DownloadFileAsync(new Uri(u.SetupUrl), file);
                done.WaitOne();
                if (err != null) throw new Exception("Unduhan gagal: " + err.Message);
            }
            if (!Verify(file, sig))
            {
                try { File.Delete(file); } catch { }
                throw new Exception("Tanda tangan installer TIDAK cocok. Update dibatalkan demi keamanan (file mungkin rusak atau dipalsukan).");
            }
            // Versi di dalam installer ikut ditandatangani (bagian dari file). Tolak installer lama yang diberi tag baru (downgrade).
            var inner = Parse(System.Diagnostics.FileVersionInfo.GetVersionInfo(file).FileVersion);
            var want = Parse(u.Version);
            if (inner.Major != want.Major || inner.Minor != want.Minor || !(inner > Parse(AppInfo.Version)))
            {
                try { File.Delete(file); } catch { }
                throw new Exception("Versi di dalam installer (" + inner.Major + "." + inner.Minor + ") tidak sesuai rilis v" + u.Version + " atau tidak lebih baru. Update dibatalkan demi keamanan.");
            }
            using (var f = File.OpenRead(file)) using (var sha = SHA256.Create()) verified[file] = Convert.ToBase64String(sha.ComputeHash(f));
            return file;
        }

        // Other SQLBackupRestore processes (scheduled/manual backup or restore) still running?
        public static bool BusyElsewhere()
        {
            int me = Process.GetCurrentProcess().Id;
            return Process.GetProcessesByName(AppInfo.Name).Any(p => p.Id != me);
        }

        static readonly Dictionary<string, string> verified = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Starts the verified installer (asks for admin via UAC). The caller exits right after.
        // File dikunci (tidak bisa ditulis/dihapus proses lain) dan dicek ulang hash-nya sampai installer berjalan.
        public static void Launch(string setup)
        {
            string hash;
            if (!verified.TryGetValue(setup, out hash)) throw new Exception("Installer belum diverifikasi.");
            using (var guard = new FileStream(setup, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                using (var sha = SHA256.Create()) if (Convert.ToBase64String(sha.ComputeHash(guard)) != hash) throw new Exception("Installer berubah setelah diverifikasi. Update dibatalkan.");
                Start(setup);
            }
        }
        static void Start(string setup)
        {
            var args = "/S /update /relaunch";
            var tr = Environment.GetEnvironmentVariable("SQLBACKUPRESTORE_SETUP_TESTROOT");
            if (!string.IsNullOrEmpty(tr)) { Process.Start(new ProcessStartInfo(setup, args + " /test-root \"" + tr + "\"") { UseShellExecute = false }); return; }
            Process.Start(new ProcessStartInfo(setup, args) { UseShellExecute = true, Verb = "runas" });
        }
    }
}
