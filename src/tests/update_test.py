"""Auto-update test with a local fake GitHub "releases/latest" feed (no internet, no admin):
- newer signed release is found, downloaded and verified
- tampered installer and wrong signature are rejected
- same/older version reports up to date
- full update in a /test-root sandbox: installed app closes, installer waits, updates files, relaunches the app."""
import http.server, json, os, shutil, subprocess, threading, time, winreg
from functools import partial
from pathlib import Path

APPDIR = Path(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.abspath(__file__)))))
EXE, SETUP = APPDIR / "SqlBackupDesk.exe", APPDIR / "SqlBackupDesk-Setup.exe"
SIGNER = APPDIR / "src" / "_build" / "HsbSign.exe"
KEY = APPDIR / "KUNCI-UPDATE" / "update-private.xml"
TMP = Path(os.environ.get("TMPDIR", r"C:\Temp"))
WWW, ROOT, DATA = TMP / "hsb-upd-www", TMP / "hsb-upd-root", TMP / "hsb-upd-data"
PORT = 18766

def feed(tag, setup_name="SqlBackupDesk-Setup.exe"):
    base = f"http://127.0.0.1:{PORT}/"
    (WWW / "latest.json").write_text(json.dumps({"tag_name": tag, "name": tag, "body": "- Uji update\n- Baris kedua",
        "html_url": base, "draft": False, "prerelease": False, "published_at": "2026-12-28T05:00:00Z",
        "assets": [{"name": "SqlBackupDesk-Setup.exe", "browser_download_url": base + setup_name},
                   {"name": "SqlBackupDesk-Setup.exe.sig", "browser_download_url": base + setup_name + ".sig"}]}), encoding="utf-8")

def app(*args, env=None, exe=EXE):
    e = dict(os.environ, SQLBACKUPDESK_UPDATE_URL=f"http://127.0.0.1:{PORT}/latest.json", SQLBACKUPDESK_DATA=str(DATA), **(env or {}))
    r = subprocess.run([str(exe), *args], capture_output=True, text=True, env=e, timeout=180)
    return (r.stdout + r.stderr).strip()

def main():
    for p in (WWW, ROOT, DATA): shutil.rmtree(p, ignore_errors=True)
    WWW.mkdir(parents=True); DATA.mkdir(parents=True)
    shutil.copy(SETUP, WWW / "SqlBackupDesk-Setup.exe")
    subprocess.run([str(SIGNER), "sign", str(WWW / "SqlBackupDesk-Setup.exe"), str(KEY)], check=True, capture_output=True)
    # tampered copy with the genuine signature
    bad = bytearray((WWW / "SqlBackupDesk-Setup.exe").read_bytes()); bad[5000] ^= 0xFF
    (WWW / "bad.exe").write_bytes(bad); shutil.copy(WWW / "SqlBackupDesk-Setup.exe.sig", WWW / "bad.exe.sig")
    srv = http.server.ThreadingHTTPServer(("127.0.0.1", PORT), partial(http.server.SimpleHTTPRequestHandler, directory=str(WWW)))
    threading.Thread(target=srv.serve_forever, daemon=True).start()
    try:
        feed("v9.9"); out = app("--check-update"); print(out); assert out.startswith("AVAILABLE 9.9")
        out = app("--download-update"); print(out); assert "VERIFIED" in out
        feed("v9.9", "bad.exe"); out = app("--download-update"); print(out); assert "TIDAK cocok" in out
        feed("v2.12"); out = app("--check-update"); print(out); assert out.startswith("UP-TO-DATE")
        feed("v2.0.5"); assert app("--check-update").startswith("UP-TO-DATE")

        # full update in a sandbox install
        r = subprocess.run([str(SETUP), "/S", "/nodesktop", "/test-root", str(ROOT)], timeout=120); assert r.returncode == 0
        inst = ROOT / "Program Files" / "SqlBackupDesk"
        (inst / "MULAI-DI-SINI.txt").write_text("OLD")
        feed("v9.9")
        # poll every 100 ms: if the user's own SqlBackupDesk is open, the relaunched copy only lives a moment
        # (single-instance: it hands over to the open window and exits)
        loop = ("$end=(Get-Date).AddSeconds(120); while((Get-Date) -lt $end){ $p=Get-Process SqlBackupDesk -ErrorAction SilentlyContinue | ? { $_.Path -like '"
                + str(inst) + "*' }; if($p){ 'HIT'; break }; Start-Sleep -Milliseconds 100 }")
        poller = subprocess.Popen(["powershell", "-NoProfile", "-Command", loop], stdout=subprocess.PIPE, text=True)
        out = app("--check-update", "--apply-update", exe=inst / "SqlBackupDesk.exe", env={"SQLBACKUPDESK_SETUP_TESTROOT": str(ROOT)}); print(out)
        for _ in range(60):
            if (inst / "MULAI-DI-SINI.txt").read_text(errors="replace") != "OLD": break
            time.sleep(1)
        assert (inst / "MULAI-DI-SINI.txt").read_text(encoding="utf-8").startswith("SqlBackupDesk"), "files not updated"
        assert not (ROOT / "Desktop" / "SqlBackupDesk.lnk").exists(), "update must keep 'no desktop shortcut' choice"
        relaunched = "HIT" in poller.communicate(timeout=150)[0]
        print("relaunched:", relaunched); assert relaunched
        print("UPDATE OK")
    finally:
        srv.shutdown()
        subprocess.run(["powershell", "-NoProfile", "-Command", f"Get-Process SqlBackupDesk -ErrorAction SilentlyContinue | ? {{ $_.Path -like '{ROOT}*' }} | Stop-Process -Force"], capture_output=True)
        time.sleep(1)
        try: winreg.DeleteKey(winreg.HKEY_CURRENT_USER, r"Software\SqlBackupDeskSetupTest\SqlBackupDesk")
        except OSError: pass
        for p in (WWW, ROOT, DATA): shutil.rmtree(p, ignore_errors=True)

if __name__ == "__main__":
    main()
