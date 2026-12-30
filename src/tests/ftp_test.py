"""FTP test: backup to an FTP destination (ZIP), list via FTP, restore by downloading from FTP.
Needs a local test FTP server on 127.0.0.1:2121 (see ftp_server.js, user hsb)."""
import json, os, shutil, subprocess, sys, time, uuid
from pathlib import Path

EXE = __import__("os").path.join(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.abspath(__file__)))), r"SQLBackupRestore.exe")
SERVER = os.environ.get("SBD_TEST_SERVER", r"lpc:.\SQLTEST")
TMP = Path(os.environ.get("TMPDIR", r"C:\Temp"))
DATA, FTPROOT = TMP / "hsb-ftp-data", Path(sys.argv[1])
SRVDIR = os.path.join(os.environ.get("SBD_TEST_BACKUP_DIR", r"C:\SQLTEST\Backup"), "HSB_SelfTest3")
DB, RDB = "HSB_SelfTest3", "HSB_SelfTest3_R"
ENV = dict(os.environ, SQLBACKUPRESTORE_DATA=str(DATA))

def sql(q, db="master"):
    r = subprocess.run(["sqlcmd", "-S", SERVER, "-E", "-C", "-d", db, "-b", "-h", "-1", "-W", "-Q", "SET NOCOUNT ON;" + q], capture_output=True, text=True)
    if r.returncode: raise RuntimeError(r.stdout + r.stderr)
    return r.stdout.strip()

def protect(s):
    ps = ("Add-Type -AssemblyName System.Security; $b=[Text.Encoding]::UTF8.GetBytes('" + s + "');$e=[Text.Encoding]::UTF8.GetBytes('SQLBackupRestore/2');"
          "'dpapi:'+[Convert]::ToBase64String([Security.Cryptography.ProtectedData]::Protect($b,$e,'CurrentUser'))")
    return subprocess.run(["powershell", "-NoProfile", "-Command", ps], capture_output=True, text=True).stdout.strip()

def last():
    rec = json.loads(sorted((DATA / "runs").glob("*.json"))[-1].read_text(encoding="utf-8-sig"))
    return rec, (DATA / "logs" / (rec["Id"] + ".log")).read_text(encoding="utf-8")

def main():
    shutil.rmtree(DATA, ignore_errors=True); (DATA / "jobs").mkdir(parents=True)
    Path(SRVDIR).mkdir(parents=True, exist_ok=True)
    subprocess.run(["icacls", SRVDIR, "/grant", os.environ["USERNAME"] + ":(OI)(CI)F"], check=True, capture_output=True)
    for d in (DB, RDB): sql(f"IF DB_ID('{d}') IS NOT NULL BEGIN ALTER DATABASE [{d}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{d}] END")
    sql(f"CREATE DATABASE [{DB}]"); sql("CREATE TABLE t(id int); INSERT t SELECT TOP 321 object_id FROM sys.all_objects", DB)
    ftp = {"Type": "ftp", "Enabled": True, "Host": "127.0.0.1", "Port": 2121, "User": "hsb", "Pass": protect("uji-ftp-123"), "Path": "/kantor/sql", "Passive": True, "KeepDays": 0}
    bid = "ftb" + uuid.uuid4().hex[:8]
    (DATA / "jobs" / (bid + ".json")).write_text(json.dumps({"Id": bid, "Name": "FTP", "Kind": "backup", "Server": SERVER, "Auth": "win", "Provider": "sqlclient", "Timeout": 15,
        "Databases": [DB], "FullType": "full", "NativeCompression": True, "Verify": True, "ServerFolder": SRVDIR, "Zip": True, "DeleteServerBak": True,
        "Destinations": [ftp], "FullDays": [], "Source": {"Type": "folder"}}), encoding="utf-8")
    r = subprocess.run([EXE, "--run", bid], env=ENV); rec, log = last(); print(log)
    assert r.returncode == 0, "ftp backup"
    up = list((FTPROOT / "kantor" / "sql").iterdir()); print("FTP files:", [f.name for f in up]); assert len(up) == 1 and up[0].name.endswith(".bak.zip")
    assert not [f for f in os.listdir(SRVDIR) if f.endswith(".bak")], ".bak on server should be deleted after upload"
    rid = "ftr" + uuid.uuid4().hex[:8]
    (DATA / "jobs" / (rid + ".json")).write_text(json.dumps({"Id": rid, "Name": "FTP restore", "Kind": "restore", "Server": SERVER, "Auth": "win", "Provider": "sqlclient", "Timeout": 15,
        "Source": ftp, "PointFile": up[0].name, "TargetDb": RDB, "UseChain": True, "CheckDb": True, "WorkServer": SRVDIR, "Databases": [], "Destinations": [], "FullDays": []}), encoding="utf-8")
    r = subprocess.run([EXE, "--restore", rid], env=ENV); rec, log = last(); print(log)
    assert r.returncode == 0, "ftp restore"
    n = sql("SELECT COUNT(*) FROM t", RDB); print("restored rows", n); assert n == "321"
    print("FTP OK")

def cleanup():
    for d in (DB, RDB):
        try: sql(f"IF DB_ID('{d}') IS NOT NULL BEGIN ALTER DATABASE [{d}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{d}] END")
        except Exception as e: print(e)
    shutil.rmtree(SRVDIR, ignore_errors=True)

if __name__ == "__main__":
    try: main()
    finally: cleanup()
