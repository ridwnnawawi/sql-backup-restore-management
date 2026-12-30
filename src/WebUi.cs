// SQLBackupRestore - modern UI: WebView2 hosts the embedded HTML app (src/ui), the C# engine stays the same.
// The WinForms UI remains as fallback (no WebView2 runtime, SQLBACKUPRESTORE_CLASSIC=1, or "Tampilan klasik").
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace SQLBackupRestore
{
    // Managed WebView2 DLLs are embedded in the exe (single-file app); the native loader is extracted to the data folder.
    public static class WebAssets
    {
        public const string SdkVersion = "1.0.4443.33";
        static readonly Dictionary<string, Assembly> loaded = new Dictionary<string, Assembly>();
        public static void Install()
        {
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
            {
                var n = new AssemblyName(e.Name).Name;
                if (n != "Microsoft.Web.WebView2.Core" && n != "Microsoft.Web.WebView2.WinForms") return null;
                lock (loaded)
                {
                    Assembly a; if (loaded.TryGetValue(n, out a)) return a;
                    var b = Res("lib." + n + ".dll"); if (b == null) return null;
                    a = Assembly.Load(b); loaded[n] = a; return a;
                }
            };
        }
        public static byte[] Res(string name)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if (s == null) return null;
                var ms = new MemoryStream(); s.CopyTo(ms); return ms.ToArray();
            }
        }
        // extract WebView2Loader.dll for this process architecture; returns its folder
        public static string LoaderFolder()
        {
            var arch = Environment.Is64BitProcess ? "x64" : "x86";
            var dir = Store.P("bin", "webview2-" + SdkVersion, arch);
            var file = Path.Combine(dir, "WebView2Loader.dll");
            var b = Res("lib." + arch + ".WebView2Loader.dll");
            if (b == null) throw new InvalidOperationException("WebView2Loader tidak ada di paket aplikasi.");
            if (!File.Exists(file) || new FileInfo(file).Length != b.Length)
            {
                Directory.CreateDirectory(dir);
                var tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllBytes(tmp, b);
                try { if (File.Exists(file)) File.Delete(file); File.Move(tmp, file); } catch { try { File.Delete(tmp); } catch { } }
            }
            return dir;
        }
    }

    public class WebUi
    {
        public const string Host = "app.sqlbackuprestore";
        static readonly string Origin = "https://" + Host + "/";
        readonly MainForm form;
        WebView2 view;
        bool ready;
        public bool Ready { get { return ready; } }
        public event Action Failed;
        public WebView2 View { get { return view; } }

        public WebUi(MainForm f) { form = f; }

        // true when the WebView2 runtime is installed (Windows 10/11 have it by default)
        public static bool CanUse(out string version)
        {
            version = null;
            try
            {
                CoreWebView2Environment.SetLoaderDllFolderPath(WebAssets.LoaderFolder());
                version = CoreWebView2Environment.GetAvailableBrowserVersionString();
                return !string.IsNullOrEmpty(version);
            }
            catch { return false; }
        }

        public async void Start(System.Drawing.Color background)
        {
            try
            {
                view = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = background };
                form.Controls.Add(view); view.BringToFront();
                var opts = new CoreWebView2EnvironmentOptions { Language = "id-ID" };   // date pickers in Indonesian (dd/mm/yyyy)
                var dbg = Environment.GetEnvironmentVariable("SQLBACKUPRESTORE_WEB_DEBUG_PORT");
                if (!string.IsNullOrEmpty(dbg)) opts.AdditionalBrowserArguments = "--remote-debugging-port=" + int.Parse(dbg);
                var env = await CoreWebView2Environment.CreateAsync(null, Store.P("webview2"), opts);
                await view.EnsureCoreWebView2Async(env);
                var c = view.CoreWebView2;
                bool dev = !string.IsNullOrEmpty(dbg);
                c.Settings.AreDevToolsEnabled = dev;
                c.Settings.AreDefaultContextMenusEnabled = dev;
                c.Settings.IsStatusBarEnabled = false;
                c.Settings.IsZoomControlEnabled = false;
                c.Settings.IsGeneralAutofillEnabled = false;
                c.Settings.IsPasswordAutosaveEnabled = false;
                c.Settings.AreBrowserAcceleratorKeysEnabled = dev;
                c.AddWebResourceRequestedFilter(Origin + "*", CoreWebView2WebResourceContext.All);
                c.WebResourceRequested += Serve;
                // only our embedded pages may load in this privileged view
                c.NavigationStarting += (s, e) => { if (!e.Uri.StartsWith(Origin, StringComparison.OrdinalIgnoreCase)) e.Cancel = true; };
                c.FrameNavigationStarting += (s, e) => { if (!e.Uri.StartsWith(Origin, StringComparison.OrdinalIgnoreCase)) e.Cancel = true; };
                c.NewWindowRequested += (s, e) => { e.Handled = true; };
                c.WebMessageReceived += OnMessage;
                c.ProcessFailed += (s, e) => { if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited) Fail(); else try { c.Reload(); } catch { } };
                c.NavigationCompleted += (s, e) => { if (e.IsSuccess) { ready = true; form.PushState(); } };
                c.Navigate(Origin + "index.html");
            }
            catch (Exception ex)
            {
                Program.LogError("WebView2 gagal dimulai: " + ex.Message);
                Fail();
            }
        }
        void Fail()
        {
            ready = false;
            try { if (view != null) { form.Controls.Remove(view); view.Dispose(); } } catch { }
            view = null;
            var h = Failed; if (h != null) h();
        }

        static readonly Dictionary<string, string> Types = new Dictionary<string, string>
        {
            { ".html", "text/html; charset=utf-8" }, { ".css", "text/css; charset=utf-8" }, { ".js", "text/javascript; charset=utf-8" },
            { ".woff2", "font/woff2" }, { ".svg", "image/svg+xml" }, { ".png", "image/png" }
        };
        const string Csp = "default-src 'none'; script-src 'self'; style-src 'self'; font-src 'self'; img-src 'self' data:; connect-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";
        void Serve(object sender, CoreWebView2WebResourceRequestedEventArgs e)
        {
            var c = view.CoreWebView2;
            try
            {
                var path = new Uri(e.Request.Uri).AbsolutePath.TrimStart('/');
                if (path.Length == 0) path = "index.html";
                string type; var ext = Path.GetExtension(path).ToLowerInvariant();
                byte[] body = null;
                // allowlist: plain file names under ui/ (and ui/fonts/), no traversal
                if (Types.TryGetValue(ext, out type) && System.Text.RegularExpressions.Regex.IsMatch(path, @"^(fonts/)?[A-Za-z0-9_.-]+$"))
                    body = WebAssets.Res("ui." + path.Replace('/', '.'));
                if (body == null) { e.Response = c.Environment.CreateWebResourceResponse(null, 404, "Not Found", ""); return; }
                var headers = "Content-Type: " + type + "\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nContent-Security-Policy: " + Csp;
                e.Response = c.Environment.CreateWebResourceResponse(new MemoryStream(body), 200, "OK", headers);
            }
            catch { e.Response = c.Environment.CreateWebResourceResponse(null, 500, "Error", ""); }
        }

        void OnMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            if (!e.Source.StartsWith(Origin, StringComparison.OrdinalIgnoreCase)) return;
            Dictionary<string, object> msg;
            try { msg = Json.Parse(e.WebMessageAsJson) as Dictionary<string, object>; } catch { return; }
            if (msg == null || !msg.ContainsKey("cmd")) return;
            var id = msg.ContainsKey("id") ? Convert.ToString(msg["id"]) : null;
            var cmd = Convert.ToString(msg["cmd"]);
            var args = (msg.ContainsKey("args") ? msg["args"] as Dictionary<string, object> : null) ?? new Dictionary<string, object>();
            // run after the event returns: commands may open modal WinForms dialogs (no nested loop inside a WebView2 event)
            form.BeginInvoke(new Action(() =>
            {
                object data = null; string err = null;
                try { data = form.WebCommand(cmd, args); }
                catch (Exception ex) { err = ex.Message; Program.LogError("web " + cmd + ": " + ex); }
                if (id != null) Post(new Dictionary<string, object> { { "type", "reply" }, { "id", id }, { "ok", err == null }, { "data", data }, { "error", err } });
            }));
        }
        public void Post(object message)
        {
            if (!ready || view == null || view.CoreWebView2 == null) return;
            try { view.CoreWebView2.PostWebMessageAsJson(Json.Write(message)); } catch { }
        }

        // tests: save a picture of the rendered page
        public async void Capture(string png, Action done)
        {
            try
            {
                using (var fs = File.Create(png)) await view.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs);
            }
            catch (Exception ex) { Program.LogError("capture: " + ex.Message); }
            done();
        }
        public async void Eval(string script, Action<string> done)
        {
            string r = null;
            try { r = await view.CoreWebView2.ExecuteScriptAsync(script); } catch (Exception ex) { r = "ERR " + ex.Message; }
            done(r);
        }
    }
}
