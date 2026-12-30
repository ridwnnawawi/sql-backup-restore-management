"""WebView2 check in the installer (sandbox /test-root, never installs on this PC):
1) runtime present -> install OK, no note; 2) forced 'missing' + real Microsoft bootstrapper (download + Authenticode
check, not executed); 3) forced 'missing' + unsigned file -> rejected; 4) unreachable server -> note. Install always succeeds (classic UI fallback)."""
import os, shutil, subprocess
from pathlib import Path

SETUP = __import__("os").path.join(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.abspath(__file__)))), r"SQLBackupRestore-Setup.exe")
UNSIGNED = __import__("os").path.join(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.abspath(__file__)))), r"SQLBackupRestore.exe")
TMP = Path(os.environ.get("TMPDIR", r"C:\Temp"))
ROOT = TMP / "hsb-wv2-test"

def run(extra):
    shutil.rmtree(ROOT, ignore_errors=True)
    env = dict(os.environ, SQLBACKUPRESTORE_DATA=str(TMP / "hsb-wv2-data"), **extra)
    r = subprocess.run([SETUP, "/S", "/test-root", str(ROOT)], env=env, capture_output=True, timeout=300)
    err = r.stderr.decode("utf-8", "replace").strip()
    print(extra or "(default)", "-> exit", r.returncode, "|", err)
    assert r.returncode == 0 and (ROOT / "Program Files" / "SQLBackupRestore" / "SQLBackupRestore.exe").exists()
    subprocess.run([SETUP, "/S", "/uninstall", "/test-root", str(ROOT)], env=env, timeout=120)
    return err

def main():
    assert run({}) == ""
    assert "unduhan WebView2 sah" in run({"SQLBACKUPRESTORE_TEST_WV2": "missing", "SQLBACKUPRESTORE_TEST_WV2_NORUN": "1"})
    assert "tidak bertanda tangan Microsoft" in run({"SQLBACKUPRESTORE_TEST_WV2": "missing", "SQLBACKUPRESTORE_TEST_WV2_NORUN": "1",
                                                      "SQLBACKUPRESTORE_TEST_WV2_URL": Path(UNSIGNED).as_uri()})
    # no internet / server unreachable -> install still succeeds with a clear note
    assert "WebView2 belum terpasang" in run({"SQLBACKUPRESTORE_TEST_WV2": "missing", "SQLBACKUPRESTORE_TEST_WV2_URL": "http://127.0.0.1:9/MicrosoftEdgeWebview2Setup.exe"})
    shutil.rmtree(ROOT, ignore_errors=True)
    print("WEBVIEW2 SETUP TEST OK")

if __name__ == "__main__":
    main()
