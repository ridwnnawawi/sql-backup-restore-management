"""Installer test in a sandbox (/test-root): silent install, files/shortcuts/registry, app runs from the
installed location, schedule path repair after moving, then silent uninstall. No admin needed."""
import json, os, shutil, subprocess, time, uuid, winreg
from pathlib import Path

SETUP = __import__("os").path.join(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.abspath(__file__)))), r"SQLBackupRestore-Setup.exe")
PORTABLE = __import__("os").path.join(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.abspath(__file__)))), r"SQLBackupRestore.exe")
ROOT = Path(os.environ.get("TMPDIR", r"C:\Temp")) / "hsb-setup-test"
DATA = Path(os.environ.get("TMPDIR", r"C:\Temp")) / "hsb-setup-data"
ENV = dict(os.environ, SQLBACKUPRESTORE_DATA=str(DATA))
KEY = r"Software\SQLBackupRestoreSetupTest\SQLBackupRestore"

def reg():
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, KEY) as k:
            return {n: winreg.QueryValueEx(k, n)[0] for n in ("DisplayName", "DisplayVersion", "InstallLocation", "UninstallString")}
    except FileNotFoundError:
        return None

def tasks(jid):
    out = subprocess.run(["schtasks", "/Query", "/FO", "LIST", "/V", "/TN", f"SQLBackupRestore-{jid}-full"], capture_output=True, text=True, errors="replace").stdout
    return [l.split(":", 1)[1].strip() for l in out.splitlines() if l.strip().startswith("Task To Run")]

def main():
    shutil.rmtree(ROOT, ignore_errors=True); shutil.rmtree(DATA, ignore_errors=True)
    (DATA / "jobs").mkdir(parents=True)
    r = subprocess.run([SETUP, "/S", "/test-root", str(ROOT)], env=ENV, timeout=120); print("install exit", r.returncode); assert r.returncode == 0
    inst = ROOT / "Program Files" / "SQLBackupRestore"
    files = sorted(os.listdir(inst)); print("installed:", files)
    assert files == ["MULAI-DI-SINI.txt", "SQLBackupRestore.exe", "SQLBackupRestore.exe.config", "Uninstall.exe"]
    assert Path(inst / "SQLBackupRestore.exe").read_bytes() == Path(PORTABLE).read_bytes(), "embedded exe must match build"
    lnks = sorted(p.name for p in ROOT.rglob("*.lnk")); print("shortcuts:", lnks); assert len(lnks) == 4
    info = reg(); print("registry:", info); assert info and info["InstallLocation"] == str(inst) and info["DisplayVersion"] == "3.0"

    # a job scheduled by the portable copy, then repaired by the installed copy
    jid = "st" + uuid.uuid4().hex[:8]
    (DATA / "jobs" / (jid + ".json")).write_text(json.dumps({"Id": jid, "Name": "Setup test", "Kind": "backup", "Server": "localhost", "Databases": ["x"],
        "ServerFolder": "C:\\Backup", "Scheduled": True, "FullFreq": "daily", "FullTime": "23:00", "FullDays": [], "Destinations": [], "Source": {"Type": "folder"}}), encoding="utf-8")
    try:
        subprocess.run([PORTABLE, "--apply-schedule", jid], env=ENV, check=True)
        print("before:", tasks(jid)); assert PORTABLE in tasks(jid)[0]
        out = subprocess.run([str(inst / "SQLBackupRestore.exe"), "--repair-schedules"], env=ENV, capture_output=True, text=True).stdout.strip()
        print("repair:", out, "| after:", tasks(jid)); assert str(inst) in tasks(jid)[0]
    finally:
        subprocess.run([PORTABLE, "--remove-schedule", jid], env=ENV)

    # update over existing install keeps location
    r = subprocess.run([SETUP, "/S", "/test-root", str(ROOT)], env=ENV, timeout=120); assert r.returncode == 0 and reg()["InstallLocation"] == str(inst)

    r = subprocess.run([str(inst / "Uninstall.exe"), "/uninstall", "/S", "/test-root", str(ROOT)], env=ENV, timeout=120)
    print("uninstall exit", r.returncode); time.sleep(7)
    assert r.returncode == 0 and not inst.exists() and reg() is None and not list(ROOT.rglob("*.lnk")), (list(ROOT.rglob("*")), reg())
    assert (DATA / "jobs").exists(), "data kept unless /remove-data"
    print("SETUP OK")

if __name__ == "__main__":
    try: main()
    finally: shutil.rmtree(ROOT, ignore_errors=True); shutil.rmtree(DATA, ignore_errors=True)
