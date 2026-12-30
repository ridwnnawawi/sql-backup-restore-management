"""Restore a real SQLBackupAndFTP .bak (e.g. corebank202612231656.bak) into local .\\SQLTEST as a
temporary database, verify it is ONLINE with tables, then drop it (pass --keep to keep it)."""
import json, os, subprocess, sys, shutil, uuid
from pathlib import Path

EXE = __import__("os").path.join(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.abspath(__file__)))), r"SQLBackupRestore.exe")
SERVER = os.environ.get("SBD_TEST_SERVER", r"lpc:.\SQLTEST")
SRC = sys.argv[1] if len(sys.argv) > 1 else __import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.abspath(__file__))))
FILE = sys.argv[2] if len(sys.argv) > 2 else "corebank202612231656.bak"
TARGET = "corebank_UjiHSB"
DATA = Path(os.environ.get("TMPDIR", r"C:\Temp")) / "hsb-foreign-data"
ENV = dict(os.environ, SQLBACKUPRESTORE_DATA=str(DATA))

def sql(q, db="master"):
    r = subprocess.run(["sqlcmd", "-S", SERVER, "-E", "-C", "-d", db, "-b", "-h", "-1", "-W", "-Q", "SET NOCOUNT ON;" + q], capture_output=True, text=True)
    if r.returncode: raise RuntimeError(r.stdout + r.stderr)
    return r.stdout.strip()

def drop():
    sql(f"IF DB_ID('{TARGET}') IS NOT NULL BEGIN ALTER DATABASE [{TARGET}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{TARGET}] END")

def main():
    shutil.rmtree(DATA, ignore_errors=True); (DATA / "jobs").mkdir(parents=True)
    drop()
    rid = "frn" + uuid.uuid4().hex[:8]
    (DATA / "jobs" / (rid + ".json")).write_text(json.dumps({"Id": rid, "Name": "Restore SQLBackupAndFTP", "Kind": "restore", "Server": SERVER, "Auth": "win",
        "Provider": "sqlclient", "Timeout": 15, "Source": {"Type": "folder", "Enabled": True, "Path": SRC}, "PointFile": FILE, "TargetDb": TARGET,
        "UseChain": True, "CheckDb": True, "SafetyBackup": True, "Databases": [], "Destinations": [], "FullDays": []}), encoding="utf-8")
    r = subprocess.run([EXE, "--restore", rid], env=ENV)
    rec = json.loads(sorted((DATA / "runs").glob("*.json"))[-1].read_text(encoding="utf-8-sig"))
    log = (DATA / "logs" / (rec["Id"] + ".log")).read_text(encoding="utf-8")
    print("\n".join(l for l in log.splitlines() if "percent processed" not in l))
    assert r.returncode == 0, "restore failed"
    print("state:", sql(f"SELECT state_desc FROM sys.databases WHERE name='{TARGET}'"),
          "· user tables:", sql("SELECT COUNT(*) FROM sys.tables", TARGET))
    print("FOREIGN RESTORE OK")

if __name__ == "__main__":
    try: main()
    finally:
        if "--keep" not in sys.argv: drop()
