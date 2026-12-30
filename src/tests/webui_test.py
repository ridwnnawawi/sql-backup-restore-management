"""Modern UI (WebView2) smoke test on sample data: renders the real exe, checks the page through the bridge,
saves screenshots (light, dark, settings, phone access). No SQL needed. Usage: python webui_test.py [outdir]"""
import json, os, subprocess, sys
from pathlib import Path
sys.path.insert(0, str(Path(__file__).parent))
import screenshots

EXE = screenshots.EXE
OUT = Path(sys.argv[1] if len(sys.argv) > 1 else screenshots.DATA / "web-shots")
OUT.mkdir(parents=True, exist_ok=True)

def shot(env, name, js="", theme=None):
    if theme:
        f = screenshots.DATA / "settings.json"
        s = json.loads(f.read_text(encoding="utf-8")) if f.exists() else {}
        s["UiTheme"] = theme; f.write_text(json.dumps(s), encoding="utf-8")
    e = dict(env, SQLBACKUPRESTORE_SHOT_WEB_JS=js); e.pop("SQLBACKUPRESTORE_CLASSIC", None)
    out = subprocess.run([EXE, "--shot-web", str(OUT / name)], env=e, capture_output=True, text=True, encoding="cp1252", errors="replace", timeout=90).stdout
    line = [l for l in out.splitlines() if l.startswith("SHOT-WEB")]
    assert line, out
    raw = line[-1][9:]
    assert raw not in ("TIMEOUT", "NO-WEBVIEW"), raw
    st = json.loads(json.loads(raw))
    print(name, st)
    assert not st["errors"], st["errors"]
    assert st["font"], "Geist font must load from the embedded resources"
    assert (OUT / name).stat().st_size > 20000
    return st

def main():
    OUT.mkdir(parents=True, exist_ok=True)
    env = screenshots.build_data()
    st = shot(env, "web-main.png", theme="light")
    assert st["jobs"] == 3 and st["title"] == "Backup Harian" and st["steps"] == 9 and st["runs"] >= 10 and st["live"], st
    st = shot(env, "web-dark.png", theme="dark")
    assert st["dark"], st
    st = shot(env, "web-filter-bad.png", js="HSB.filter('bad')", theme="light")
    assert 0 < st["runs"] < 12, st
    st = shot(env, "web-settings.png", js="HSB.open('settings')")
    assert st["dialog"] == "dlgSettings", st
    # nama kantor + warna tema (Pengaturan): token --brand mengikuti palet, terang dan gelap
    def look(org, accent):
        f = screenshots.DATA / "settings.json"
        s = json.loads(f.read_text(encoding="utf-8-sig")) if f.exists() else {}
        s["OrgName"], s["Accent"] = org, accent; f.write_text(json.dumps(s), encoding="utf-8")
    look("Kantor Uji Warna", "hijau")
    st = shot(env, "web-hijau.png", theme="light")
    assert st["brand"] == "#006853" and st["org"] == "Kantor Uji Warna" and st["accent"] == "hijau", st
    look("Kantor Uji Warna", "merah")
    st = shot(env, "web-merah-dark.png", theme="dark")
    assert st["brand"] == "#F97066" and st["dark"], st
    look("", "oranye")
    st = shot(env, "web-oranye-settings.png", js="HSB.open('settings')", theme="light")
    assert st["brand"] == "#B54708" and st["org"] == "" and st["accent"] == "oranye", st
    # perintah 'look' dari halaman menyimpan ke settings.json
    st = shot(env, "web-look-cmd.png", js="HSB.call('look', { org: 'Kantor Baru', accent: 'ungu' })", theme="light")
    s = json.loads((screenshots.DATA / "settings.json").read_text(encoding="utf-8-sig"))
    assert s["OrgName"] == "Kantor Baru" and s["Accent"] == "ungu", s
    look("", "biru")
    st = shot(env, "web-remote.png", js="HSB.open('remote')")
    assert st["dialog"] == "dlgRemote" and st["devices"] >= 1, st
    # bridge: select another job, theme is persisted by the host
    st = shot(env, "web-select.png", js="HSB.call('select',{id:'20261201000000000a2'}); HSB.call('theme',{value:'dark'})", theme="light")
    assert st["title"] == "Laporan Mingguan" and st["dark"], st
    assert json.loads((screenshots.DATA / "settings.json").read_text(encoding="utf-8-sig"))["UiTheme"] == "dark"
    # unknown commands are rejected by the host
    st = shot(env, "web-reject.png", js="HSB.call('format_c',{})")
    log = (screenshots.DATA / "ui-errors.log").read_text(encoding="utf-8", errors="replace")
    assert "web format_c" in log and "Perintah tidak dikenal" in log, log
    # bridge -> existing WinForms dialog (Koneksi SQL Server); the dialog saves a PNG and closes itself
    dlg = OUT / "web-step-dialog.png"
    if dlg.exists(): dlg.unlink()
    st = shot(dict(env, SQLBACKUPRESTORE_SHOT_DIALOG=str(dlg)), "web-step.png", js="HSB.call('step',{i:0})")
    assert dlg.exists() and dlg.stat().st_size > 5000, "step 0 must open the connection dialog"
    # step dialogs inside the modern UI (MainForm.Dialogs.cs): render, validation error, nested dialog, save
    W = "setTimeout(()=>{%s},%d);"
    st = shot(env, "web-dlg-conn.png", js="HSB.call('step',{i:0})", theme="light")
    d = st["hostDialogs"]; assert len(d) == 1 and d[0]["title"] == "Koneksi SQL Server" and d[0]["fields"] >= 7, st
    st = shot(env, "web-dlg-error.png", js="HSB.call('step',{i:0});" + W % ("HSB.dlgSet(1,'');HSB.dlg('ok')", 500))
    assert st["hostDialogs"] and st["hostDialogs"][0]["error"] == "Isi alamat server.", st
    st = shot(env, "web-dlg-nested.png", js="HSB.call('step',{i:5});" + W % ("HSB.dlg('click',2)", 500))
    assert [x["title"] for x in st["hostDialogs"]] == ["Tujuan penyimpanan", "Tujuan folder / NAS"], st
    st = shot(env, "web-dlg-sched-dark.png", js="HSB.call('step',{i:6})", theme="dark")
    assert st["hostDialogs"][0]["title"] == "Jadwal otomatis" and st["dark"], st
    st = shot(env, "web-dlg-save.png", js="HSB.call('step',{i:0});" + W % ("HSB.dlgSet(1,'SRV-UJI\\\\SQL2008');HSB.dlg('ok')", 500), theme="light")
    assert not st["hostDialogs"], st
    jobs = [json.loads(f.read_text(encoding="utf-8-sig")) for f in (screenshots.DATA / "jobs").glob("*.json")]
    assert any(j["Name"] == "Backup Harian" and j["Server"] == "SRV-UJI\\SQL2008" for j in jobs), [(j["Name"], j["Server"]) for j in jobs]
    # restore point table: clicking a row must reach the hidden ListView (it had no handle -> "Pilih satu file backup.")
    # and a file of ANY database may be picked while the target DB stays as chosen
    src = screenshots.DATA / "point-src"; src.mkdir(exist_ok=True)
    for n in ("corebank_20261229_1641_BC.bak", "corebank_20261228_163220_FULL.bak", "corebankeom_20261227_2300.bak"):
        (src / n).write_bytes(b"x" * 1000)
    jf = screenshots.DATA / "jobs" / "20261201000000000a3.json"
    j = json.loads(jf.read_text(encoding="utf-8-sig")); j["Source"]["Path"] = str(src); j["PointFile"] = ""; j["SourceDb"] = "corebankeom"
    jf.write_text(json.dumps(j), encoding="utf-8")
    pick = ("HSB.call('select',{id:'20261201000000000a3'});setTimeout(()=>HSB.call('step',{i:2}),200);"
            "setTimeout(()=>{const s=document.querySelector('.overlay.hd select');s.selectedIndex=0;s.dispatchEvent(new Event('change',{bubbles:true}));},1300);"
            "setTimeout(()=>{const r=[...document.querySelectorAll('tr[data-row]')].find(x=>x.textContent.includes('20261228_163220'));r.click();},2200);"
            "setTimeout(()=>HSB.dlg('ok'),3000)")
    st = shot(dict(env, SQLBACKUPRESTORE_SHOT_WEB_WAIT="4500"), "web-dlg-point.png", js=pick, theme="light")
    assert not st["hostDialogs"], st
    j = json.loads(jf.read_text(encoding="utf-8-sig"))
    assert (j["PointFile"], j["SourceDb"], j["TargetDb"]) == ("corebank_20261228_163220_FULL.bak", "corebank", "corebankeom_Uji"), j
    print("OK webui_test", OUT)

if __name__ == "__main__":
    main()
