// SQLBackupRestore - shows FormDialog windows (step dialogs, confirmations, log, update) inside the modern UI.
// The WinForms controls stay the model: the page mirrors them and writes edits back into the controls, so every
// existing event handler, validation, async test button and nested dialog keeps working unchanged.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SQLBackupRestore
{
    public partial class MainForm
    {
        [DllImport("user32.dll")] static extern bool WaitMessage();

        class WebDlg
        {
            public int Key; public FormDialog D; public bool Closed;
            public readonly Dictionary<int, Control> Ids = new Dictionary<int, Control>();
            public readonly Dictionary<Control, int> Rev = new Dictionary<Control, int>();
        }
        readonly List<WebDlg> dlgs = new List<WebDlg>();
        int dlgSeq; string dlgSent;

        DialogResult? HostDialog(FormDialog d, IWin32Window owner)
        {
            if (web == null || !web.Ready || !webOn || IsDisposed || exiting) return null;
            if (owner != this && !dlgs.Any(x => x.D == owner)) return null;
            var w = new WebDlg { Key = ++dlgSeq, D = d };
            d.ShowInTaskbar = false;
            d.Owner = owner as Form;
            d.WebHosted = true;
            var h = d.Handle;   // hidden window: owner of message boxes / file pickers and target of BeginInvoke
            d.FormClosed += (s, e) => w.Closed = true;
            d.Disposed += (s, e) => w.Closed = true;
            d.Changed = PushDialogs;
            dlgs.Add(w);
            PushDialogs();
            try { d.FireShown(); } catch (Exception ex) { Program.LogError("dialog shown: " + ex); }
            using (var t = new Timer { Interval = 150 })
            {
                t.Tick += (s, e) => PushDialogs();
                t.Start();
                // modal loop that keeps the WebView2 (and the rest of the app) responsive
                while (!w.Closed && web != null && !IsDisposed && !exiting)
                {
                    Application.DoEvents();
                    if (!w.Closed && web != null && !exiting) WaitMessage();
                }
            }
            dlgs.Remove(w);
            d.Changed = null;
            PushDialogs();
            var r = w.Closed ? d.DialogResult : DialogResult.Cancel;
            if (r == DialogResult.None) r = DialogResult.Cancel;
            if (!IsDisposed) BeginInvoke(new Action(() => { try { d.Dispose(); } catch { } }));
            return r;
        }

        void PushDialogs()
        {
            if (web == null) return;
            List<object> list;
            try { list = dlgs.Where(x => !x.Closed).Select(DialogJson).ToList(); }
            catch (Exception ex) { Program.LogError("dialog json: " + ex); return; }
            var sig = Json.Write(list);
            if (sig == dlgSent) return;
            dlgSent = sig;
            web.Post(new Dictionary<string, object> { { "type", "dialogs" }, { "list", list } });
        }

        // ---------------- controls -> JSON ----------------
        static int Cid(WebDlg w, Control c)
        {
            int i;
            if (!w.Rev.TryGetValue(c, out i)) { i = w.Ids.Count + 1; w.Ids[i] = c; w.Rev[c] = i; }
            return i;
        }
        static readonly MethodInfo GetState = typeof(Control).GetMethod("GetState", BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(int) }, null);
        // Visible ignoring that the hosting form itself is never shown
        static bool Vis(Control c, Control stop)
        {
            for (; c != null && c != stop; c = c.Parent) if (!(bool)GetState.Invoke(c, new object[] { 2 })) return false;
            return true;
        }
        static string ToneOf(Color c)
        {
            return c == Theme.Ok ? "ok" : c == Theme.Bad ? "bad" : c == Theme.Warn ? "warn" : c == Theme.Ink ? "ink" : "muted";
        }
        static readonly Dictionary<string, string> FootIcon = new Dictionary<string, string>
        {
            { Theme.IcAdd, "plus" }, { Theme.IcEdit, "edit" }, { Theme.IcDelete, "trash" }, { Theme.IcSync, "refresh" }, { Theme.IcRefresh, "refresh" },
            { Theme.IcFolder, "folder" }, { Theme.IcServer, "server" }, { Theme.IcMail, "send" }, { Theme.IcRestore, "restore" }, { Theme.IcSave, "download" },
            { Theme.IcCloud, "drive" }, { Theme.IcChevron, "chev" }
        };
        static Dictionary<string, object> O(params object[] kv)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i + 1 < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
            return d;
        }

        object DialogJson(WebDlg w)
        {
            var d = w.D;
            var items = new List<object>();
            Dictionary<string, object> field = null; int fieldTop = 0;
            foreach (var c in d.Body.Controls.Cast<Control>().OrderBy(x => x.Top).ThenBy(x => x.Left))
            {
                string role; d.Roles.TryGetValue(c, out role);
                if (role == "line") continue;
                bool vis = Vis(c, d);
                // controls on the line of a field label belong to that field
                if (field != null && role != "label" && Math.Abs(c.Top - fieldTop) <= Theme.S(6) && c.Left > d.Pad + Theme.S(20))
                {
                    if (vis) { var ctl = (Dictionary<string, object>)Ctl(w, c, role); ctl["x"] = c.Left; ((List<object>)field["ctl"]).Add(ctl); }
                    continue;
                }
                field = null;
                if (!vis) continue;
                if (role == "label" || (role == null && c is Label && c.Left <= d.Pad + 2))
                {
                    field = O("t", "field", "label", c.Text, "ctl", new List<object>()); fieldTop = c.Top;
                    items.Add(field); continue;
                }
                object it = null;
                switch (role)
                {
                    case "hint": it = O("t", "hint", "text", c.Text); break;
                    case "section": it = O("t", "section", "text", c.Text); break;
                    case "status": it = O("t", "status", "text", c.Text, "tone", ToneOf(c.ForeColor)); break;
                    case "note": it = O("t", "note", "text", c.Text, "tone", ToneOf(c.ForeColor), "box", false); break;
                    case "box":
                        {
                            var l = c.Controls.OfType<Label>().FirstOrDefault();
                            if (l != null) it = O("t", "note", "text", l.Text, "tone", ToneOf(l.ForeColor), "box", true);
                            break;
                        }
                    default: it = Full(w, c); break;
                }
                if (it != null) items.Add(it);
            }
            // keep the visual left-to-right order inside a field (e.g. number box before its unit)
            foreach (var f in items.OfType<Dictionary<string, object>>().Where(x => (string)x["t"] == "field"))
                ((List<object>)f["ctl"]).Sort((x, y) => ((int)((Dictionary<string, object>)x)["x"]).CompareTo((int)((Dictionary<string, object>)y)["x"]));
            var foot = d.Foot.Controls.OfType<HButton>().Where(b => b.Tag as string == "left" && Vis(b, d)).OrderBy(b => b.Left)
                .Select(b => (object)O("id", Cid(w, b), "text", b.Text, "icon", b.Glyph != null && FootIcon.ContainsKey(b.Glyph) ? FootIcon[b.Glyph] : "", "en", b.Enabled)).ToList();
            return O("key", w.Key, "title", d.Title, "sub", d.Subtitle ?? "", "w", (int)Math.Round(d.ClientSize.Width / Theme.K),
                "items", items, "foot", foot,
                "ok", d.OkButton == null ? null : O("text", d.OkButton.Text, "en", d.OkButton.Enabled, "danger", d.OkButton.Kind == HButton.Kinds.Danger),
                "cancel", O("text", d.CancelBtn != null ? d.CancelBtn.Text : "Tutup", "en", d.CancelBtn == null || d.CancelBtn.Enabled),
                "busy", d.UseWaitCursor, "error", d.WebError ?? "");
        }

        object Ctl(WebDlg w, Control c, string role)
        {
            var o = O("id", Cid(w, c), "en", c.Enabled);
            if (role == "browse") { o["k"] = "browse"; return o; }
            if (c is Label) { o["k"] = "suffix"; o["text"] = c.Text; return o; }
            var tb = c as TextBox;
            if (tb != null)
            {
                o["k"] = tb.Multiline ? "area" : "text";
                if (tb.UseSystemPasswordChar || tb.PasswordChar != '\0') o["pw"] = true; else o["v"] = tb.Text;
                o["max"] = tb.MaxLength; o["mono"] = tb.Font.Name.IndexOf("Mono", StringComparison.OrdinalIgnoreCase) >= 0 || tb.Font.Name == "Consolas"; o["ro"] = tb.ReadOnly;
                if (tb.Multiline) o["rows"] = Math.Max(3, (int)Math.Round(tb.Height / Theme.K / 22.0));
                return o;
            }
            var cb = c as ComboBox;
            if (cb != null)
            {
                o["k"] = "combo"; o["items"] = cb.Items.Cast<object>().Select(x => cb.GetItemText(x)).ToList();
                o["sel"] = cb.SelectedIndex; o["edit"] = cb.DropDownStyle == ComboBoxStyle.DropDown; o["v"] = cb.Text;
                return o;
            }
            var nu = c as NumericUpDown;
            if (nu != null) { o["k"] = "num"; o["v"] = (int)nu.Value; o["min"] = (int)nu.Minimum; o["max"] = (int)nu.Maximum; return o; }
            var dt = c as DateTimePicker;
            if (dt != null)
            {
                bool time = (dt.CustomFormat ?? "").Contains("HH");
                o["k"] = "date"; o["time"] = time;
                o["v"] = dt.Value.ToString(time ? "yyyy-MM-dd'T'HH:mm" : "yyyy-MM-dd", CultureInfo.InvariantCulture);
                o["text"] = dt.Value.ToString(string.IsNullOrEmpty(dt.CustomFormat) ? "D" : dt.CustomFormat, Util.Id);
                return o;
            }
            var fl = c as FlowLayoutPanel;
            if (fl != null)
            {
                o["k"] = "checks";
                o["items"] = fl.Controls.OfType<CheckBox>().Select(x => (object)O("id", Cid(w, x), "text", x.Text, "v", x.Checked, "en", x.Enabled)).ToList();
                return o;
            }
            var ch = c as CheckBox;
            if (ch != null) { o["k"] = "check"; o["text"] = ch.Text; o["v"] = ch.Checked; return o; }
            o["k"] = "none"; return o;
        }

        object Full(WebDlg w, Control c)
        {
            var d = w.D;
            var ch = c as CheckBox;
            if (ch != null) return O("t", "check", "id", Cid(w, c), "text", ch.Text, "v", ch.Checked, "en", ch.Enabled, "indent", c.Left > d.Pad + Theme.S(20));
            int h = (int)Math.Round(c.Height / Theme.K);
            var cl = c as CheckedListBox;
            if (cl != null)
                return O("t", "checklist", "id", Cid(w, c), "en", cl.Enabled, "h", h,
                    "items", Enumerable.Range(0, cl.Items.Count).Select(i => (object)O("text", cl.GetItemText(cl.Items[i]), "v", cl.GetItemChecked(i))).ToList());
            var lv = c as ListView;
            if (lv != null && EnsureHandle(lv))
                return O("t", "table", "id", Cid(w, c), "en", lv.Enabled, "h", h,
                    "cols", lv.Columns.Cast<ColumnHeader>().Select(x => (object)x.Text).ToList(),
                    "rows", lv.Items.Cast<ListViewItem>().Select(x => (object)x.SubItems.Cast<ListViewItem.ListViewSubItem>().Select(s => (object)s.Text).ToList()).ToList(),
                    "sel", lv.SelectedIndices.Count > 0 ? lv.SelectedIndices[0] : -1);
            var lb = c as ListBox;
            if (lb != null)
                return O("t", "cards", "id", Cid(w, c), "en", lb.Enabled, "h", h, "sel", lb.SelectedIndex,
                    "items", lb.Items.Cast<object>().Select(x =>
                    {
                        var ds = x as SQLBackupRestore.Destination;
                        if (ds == null) return (object)O("title", lb.GetItemText(x), "sub", "", "icon", "", "on", true);
                        bool ftp = ds.Type == "ftp";
                        return (object)O("title", (ftp ? "FTP" + (ds.Ftps ? "S" : "") + " · " : "Folder / NAS · ") + (ds.Enabled ? "aktif" : "nonaktif"),
                            "sub", ds.Label() + (ds.KeepDays > 0 ? "   ·   simpan " + ds.KeepDays + " hari" : "   ·   simpan semua"),
                            "icon", ftp ? "drive" : "folder", "on", ds.Enabled);
                    }).ToList());
            var rt = c as RichTextBox;
            if (rt != null) return O("t", "log", "id", Cid(w, c), "h", h, "text", rt.Text);
            var tb = c as TextBox;
            if (tb != null) return O("t", "area", "id", Cid(w, c), "h", h, "v", tb.Text, "ro", tb.ReadOnly, "en", tb.Enabled);
            var pc = c as ProgressCard;
            if (pc != null) return O("t", "progress", "state", pc.State, "title", pc.Title, "detail", pc.Detail, "corner", pc.Corner, "pct", pc.Percent);
            var pb = c as ProgressBar;
            if (pb != null) return O("t", "bar", "pct", pb.Maximum > 0 ? pb.Value * 100 / pb.Maximum : 0);
            var lbl = c as Label;
            if (lbl != null) return O("t", "note", "text", lbl.Text, "tone", ToneOf(lbl.ForeColor), "box", false);
            return null;
        }

        // ---------------- page -> controls ----------------
        static int Int(object v) { try { return Convert.ToInt32(v, CultureInfo.InvariantCulture); } catch { return -1; } }
        static void SetValue(Control c, object v)
        {
            if (!c.Enabled) return;
            var tb = c as TextBox;
            if (tb != null) { var s = Convert.ToString(v, CultureInfo.InvariantCulture) ?? ""; if (tb.MaxLength > 0 && s.Length > tb.MaxLength) s = s.Substring(0, tb.MaxLength); if (tb.Text != s) tb.Text = s; return; }
            var cb = c as ComboBox;
            if (cb != null)
            {
                if (cb.DropDownStyle == ComboBoxStyle.DropDown) { var s = Convert.ToString(v, CultureInfo.InvariantCulture) ?? ""; if (cb.Text != s) cb.Text = s; }
                else { int i = Int(v); if (i >= 0 && i < cb.Items.Count && i != cb.SelectedIndex) cb.SelectedIndex = i; }
                return;
            }
            var nu = c as NumericUpDown;
            if (nu != null)
            {
                decimal x; if (!decimal.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Number, CultureInfo.InvariantCulture, out x)) return;
                x = Math.Max(nu.Minimum, Math.Min(nu.Maximum, Math.Round(x))); if (nu.Value != x) nu.Value = x; return;
            }
            var dt = c as DateTimePicker;
            if (dt != null)
            {
                DateTime x; var s = Convert.ToString(v, CultureInfo.InvariantCulture);
                if (!DateTime.TryParseExact(s, new[] { "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out x)) return;
                if (s.Length == 10) x = x.Date + dt.Value.TimeOfDay;
                if (x < dt.MinDate || x > dt.MaxDate) return;
                if (dt.Value != x) dt.Value = x; return;
            }
            var ch = c as CheckBox;
            if (ch != null) { bool b = v is bool && (bool)v; if (ch.Checked != b) ch.Checked = b; return; }
            var cl = c as CheckedListBox;
            if (cl != null)
            {
                var arr = (v as IEnumerable ?? new object[0]).Cast<object>().ToList();
                for (int i = 0; i < cl.Items.Count && i < arr.Count; i++) { bool b = arr[i] is bool && (bool)arr[i]; if (cl.GetItemChecked(i) != b) cl.SetItemChecked(i, b); }
                return;
            }
            var lv = c as ListView;
            if (lv != null)
            {
                EnsureHandle(lv);
                int i = Int(v); if (i < 0 || i >= lv.Items.Count || (lv.SelectedIndices.Count == 1 && lv.SelectedIndices[0] == i)) return;
                foreach (ListViewItem it in lv.Items) it.Selected = it.Index == i;
                return;
            }
            var lb = c as ListBox;
            if (lb != null) { int i = Int(v); if (i >= -1 && i < lb.Items.Count && lb.SelectedIndex != i) lb.SelectedIndex = i; }
        }
        // A ListView keeps no selection (SelectedIndices stays 0, SelectedIndexChanged never fires) until its
        // window exists, and the hosted dialog form is never shown: create the handle before mirroring it.
        static bool EnsureHandle(Control c) { if (!c.IsHandleCreated) { var h = c.Handle; } return true; }
        static readonly MethodInfo OnDouble = typeof(Control).GetMethod("OnDoubleClick", BindingFlags.Instance | BindingFlags.NonPublic);

        object DialogCommand(Dictionary<string, object> a)
        {
            var w = dlgs.FirstOrDefault(x => x.Key == N(a, "key"));
            if (w == null || w.Closed) return null;
            var d = w.D;
            object vo; var vals = a.TryGetValue("values", out vo) ? vo as Dictionary<string, object> : null;
            if (vals != null)
                foreach (var kv in vals)
                {
                    int id; Control c;
                    if (int.TryParse(kv.Key, out id) && w.Ids.TryGetValue(id, out c))
                        try { SetValue(c, kv.Value); } catch (Exception ex) { Program.LogError("dialog value: " + ex.Message); }
                }
            var act = S(a, "act");
            Control target; w.Ids.TryGetValue(N(a, "id"), out target);
            if (act != "sync") d.WebError = null;
            switch (act)
            {
                case "click": if (target != null && target.Enabled) d.ClickControl(target); break;
                case "open": if (target != null && target.Enabled && OnDouble != null) OnDouble.Invoke(target, new object[] { EventArgs.Empty }); break;
                case "ok": if (d.OkButton != null && d.OkButton.Enabled && (d.OnOk == null || d.OnOk())) d.TryClose(DialogResult.OK); break;
                case "cancel": if (d.CancelBtn == null || d.CancelBtn.Enabled) d.TryClose(DialogResult.Cancel); break;
            }
            PushDialogs();
            return null;
        }
    }
}
