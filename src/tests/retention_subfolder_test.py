"""Retention with dated subfolders: old files in 2026\\10. Oktober are deleted (and the empty folders removed),
other databases' files and foreign files are kept."""
import json, os, shutil, subprocess, uuid
from pathlib import Path

EXE = __import__("os").path.join(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.abspath(__file__)))), r"SQLBackupRestore.exe")
SERVER = os.environ.get("SBD_TEST_SERVER", r"lpc:.\SQLTEST")
SRVDIR = os.path.join(os.environ.get("SBD_TEST_BACKUP_DIR", r"C:\SQLTEST\Backup"), "HSB_RetTest")
TMP = Path(os.environ.get("TMPDIR", r"C:\Temp"))
DATA, DEST, DB = TMP / "hsb-ret-data", TMP / "hsb-ret-dest", "HSB_RetTest"
ENV = dict(os.environ, SQLBACKUPRESTORE_DATA=str(DATA))

def sql(q):
    r = subprocess.run(["sqlcmd", "-S", SERVER, "-E", "-C", "-b", "-Q", q], capture_output=True, text=True)
    assert r.returncode == 0, r.stdout + r.stderr

def main():
    for p in (DATA, DEST): shutil.rmtree(p, ignore_errors=True)
    (DATA / "jobs").mkdir(parents=True); Path(SRVDIR).mkdir(parents=True, exist_ok=True)
    subprocess.run(["icacls", SRVDIR, "/grant", os.environ["USERNAME"] + ":(OI)(CI)F"], check=True, capture_output=True)
    old = DEST / "2026" / "10. Oktober"; old.mkdir(parents=True)
    for n in (f"{DB}_20261001_230000_FULL.bak", f"{DB}_20261002_230000_FULL.bak", f"OtherDb_20261001_230000_FULL.bak", "corebank202610012300.bak"):
        (old / n).write_bytes(b"x")
    sql(f"IF DB_ID('{DB}') IS NULL CREATE DATABASE [{DB}]")
    jid = "ret" + uuid.uuid4().hex[:8]
    (DATA / "jobs" / (jid + ".json")).write_text(json.dumps({"Id": jid, "Name": "ret", "Kind": "backup", "Server": SERVER, "Provider": "sqlclient", "Auth": "win",
        "Timeout": 15, "Databases": [DB], "FullType": "full", "ServerFolder": SRVDIR, "LocalView": "", "Zip": True,
        "Destinations": [{"Type": "folder", "Enabled": True, "Path": str(DEST), "KeepDays": 30, "SubFolder": "{yyyy}\\{MM}. {MMMM}"}],
        "FullDays": [], "Source": {"Type": "folder"}}), encoding="utf-8")
    r = subprocess.run([EXE, "--run", jid, "--type", "full"], env=ENV); assert r.returncode == 0
    left = sorted(str(p.relative_to(DEST)) for p in DEST.rglob("*") if p.is_file()); print(left)
    assert not (old / f"{DB}_20261001_230000_FULL.bak").exists() and not (old / f"{DB}_20261002_230000_FULL.bak").exists()
    assert (old / "OtherDb_20261001_230000_FULL.bak").exists() and (old / "corebank202610012300.bak").exists()
    assert any("12. Desember" in x and DB in x for x in left)
    # now remove the foreign files and check the empty month folder is cleaned at the next retention
    for p in old.iterdir(): p.unlink()
    (old / f"{DB}_20261003_230000_FULL.bak").write_bytes(b"x")
    r = subprocess.run([EXE, "--run", jid, "--type", "full"], env=ENV); assert r.returncode == 0
    assert not old.exists(), "empty month folder should be removed"
    print("RETENTION SUBFOLDER OK")

if __name__ == "__main__":
    try: main()
    finally:
        sql(f"IF DB_ID('{DB}') IS NOT NULL DROP DATABASE [{DB}]")
        shutil.rmtree(SRVDIR, ignore_errors=True)
        if "--keep" not in os.sys.argv:
            for p in (DATA, DEST): shutil.rmtree(p, ignore_errors=True)
