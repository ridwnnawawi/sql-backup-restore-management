"""Auto-update test with a local fake GitHub "releases/latest" feed (no internet, no admin):
- newer signed release is found, downloaded and verified
- tampered installer and wrong signature are rejected
- same/older version reports up to date
- full update in a /test-root sandbox: installed app closes, installer waits, updates files, relaunches the app."""
import http.server, json, os, shutil, subprocess, threading, time, winreg
from functools import partial
from pathlib import Path

APPDIR = Path(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.abspath(__file__)))))
EXE, SETUP = APPDIR / "SQLBackupRestore.exe", APPDIR / "SQLBackupRestore-Setup.exe"
SIGNER = APPDIR / "src" / "_build" / "HsbSign.exe"
KEY = APPDIR / "KUNCI-UPDATE" / "update-private.xml"
TMP = Path(os.environ.get("TMPDIR", r"C:\Temp"))
WWW, ROOT, DATA = TMP / "hsb-upd-www", TMP / "hsb-upd-root", TMP / "hsb-upd-data"
PORT = 18766

def feed(tag, setup_name="SQLBackupRestore-Setup.exe"):
    base = f"http://127.0.0.1:{PORT}/"
    (WWW / "latest.json").write_text(json.dumps({"tag_name": tag, "name": tag, "body": "- Uji update\n- Baris kedua",
        "html_url": base, "draft": False, "prerelease": False, "published_at": "2026-12-28T05:00:00Z",
        "assets": [{"name": "SQLBackupRestore-Setup.exe", "browser_download_url": base + setup_name},
                   {"name": "SQLBackupRestore-Setup.exe.sig", "browser_download_url": base + setup_name + ".sig"}]}), encoding="utf-8")

def app(*args, env=None, exe=EXE):
    e = dict(os.environ, SQLBACKUPRESTORE_UPDATE_URL=f"http://127.0.0.1:{PORT}/latest.json", SQLBACKUPRESTORE_DATA=str(DATA), **(env or {}))
    r = subprocess.run([str(exe), *args], capture_output=True, text=True, env=e, timeout=180)
    return (r.stdout + r.stderr).strip()

def build_version(ver):
    """Installer with a higher version inside (the updater rejects setups whose embedded version is not newer)."""
    work = TMP / "hsb-upd-build"; shutil.rmtree(work, ignore_errors=True)
    shutil.copytree(APPDIR / "src", work / "src", ignore=shutil.ignore_patterns("tests", "__pycache__", "CATATAN-RILIS"))
    shutil.copy(APPDIR / "MULAI-DI-SINI.txt", work / "MULAI-DI-SINI.txt")
    core = work / "src" / "Core.cs"; t = core.read_text(encoding="utf-8")
    import re; t = re.sub(r'Version = "[^"]+"', f'Version = "{ver}"', t, count=1); core.write_text(t, encoding="utf-8")
    r = subprocess.run(["cmd", "/c", str(work / "src" / "build.cmd")], capture_output=True, text=True); assert r.returncode == 0, r.stdout + r.stderr
    return work / "SQLBackupRestore-Setup.exe"

def main():
    for p in (WWW, ROOT, DATA): shutil.rmtree(p, ignore_errors=True)
    WWW.mkdir(parents=True); DATA.mkdir(parents=True)
    shutil.copy(build_version("9.9"), WWW / "SQLBackupRestore-Setup.exe")
    # genuine, signed, but OLD installer (current version) published under a newer tag = downgrade attempt
    shutil.copy(SETUP, WWW / "old.exe"); subprocess.run([str(SIGNER), "sign", str(WWW / "old.exe"), str(KEY)], check=True, capture_output=True)
    subprocess.run([str(SIGNER), "sign", str(WWW / "SQLBackupRestore-Setup.exe"), str(KEY)], check=True, capture_output=True)
    # tampered copy with the genuine signature
    bad = bytearray((WWW / "SQLBackupRestore-Setup.exe").read_bytes()); bad[5000] ^= 0xFF
    (WWW / "bad.exe").write_bytes(bad); shutil.copy(WWW / "SQLBackupRestore-Setup.exe.sig", WWW / "bad.exe.sig")
    srv = http.server.ThreadingHTTPServer(("127.0.0.1", PORT), partial(http.server.SimpleHTTPRequestHandler, directory=str(WWW)))
    threading.Thread(target=srv.serve_forever, daemon=True).start()
    try:
        feed("v9.9"); out = app("--check-update"); print(out); assert out.startswith("AVAILABLE 9.9")
        out = app("--download-update"); print(out); assert "VERIFIED" in out
        feed("v9.9", "bad.exe"); out = app("--download-update"); print(out); assert "TIDAK cocok" in out
        feed("v9.9", "old.exe"); out = app("--download-update"); print(out); assert "tidak sesuai rilis" in out, "downgrade must be rejected"
        feed("v3.0"); out = app("--check-update"); print(out); assert out.startswith("UP-TO-DATE")
        feed("v2.0.5"); assert app("--check-update").startswith("UP-TO-DATE")

        # full update in a sandbox install
        r = subprocess.run([str(SETUP), "/S", "/nodesktop", "/test-root", str(ROOT)], timeout=120); assert r.returncode == 0
        inst = ROOT / "Program Files" / "SQLBackupRestore"
        (inst / "MULAI-DI-SINI.txt").write_text("OLD")
        feed("v9.9")
        # poll every 100 ms: if the user's own SQLBackupRestore is open, the relaunched copy only lives a moment
        # (single-instance: it hands over to the open window and exits)
        loop = ("$end=(Get-Date).AddSeconds(120); while((Get-Date) -lt $end){ $p=Get-Process SQLBackupRestore -ErrorAction SilentlyContinue | ? { $_.Path -like '"
                + str(inst) + "*' }; if($p){ 'HIT'; break }; Start-Sleep -Milliseconds 100 }")
        poller = subprocess.Popen(["powershell", "-NoProfile", "-Command", loop], stdout=subprocess.PIPE, text=True)
        out = app("--check-update", "--apply-update", exe=inst / "SQLBackupRestore.exe", env={"SQLBACKUPRESTORE_SETUP_TESTROOT": str(ROOT)}); print(out)
        for _ in range(60):
            if (inst / "MULAI-DI-SINI.txt").read_text(errors="replace") != "OLD": break
            time.sleep(1)
        assert (inst / "MULAI-DI-SINI.txt").read_text(encoding="utf-8").startswith("SQL Backup And Restore Management"), "files not updated"
        assert not (ROOT / "Desktop" / "SQLBackupRestore.lnk").exists(), "update must keep 'no desktop shortcut' choice"
        relaunched = "HIT" in poller.communicate(timeout=150)[0]
        print("relaunched:", relaunched); assert relaunched
        print("UPDATE OK")
    finally:
        srv.shutdown()
        subprocess.run(["powershell", "-NoProfile", "-Command", f"Get-Process SQLBackupRestore -ErrorAction SilentlyContinue | ? {{ $_.Path -like '{ROOT}*' }} | Stop-Process -Force"], capture_output=True)
        time.sleep(1)
        try: winreg.DeleteKey(winreg.HKEY_CURRENT_USER, r"Software\SQLBackupRestoreSetupTest\SQLBackupRestore")
        except OSError: pass
        for p in (WWW, ROOT, DATA, TMP / "hsb-upd-build"): shutil.rmtree(p, ignore_errors=True)

if __name__ == "__main__":
    main()
