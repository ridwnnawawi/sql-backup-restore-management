"""End-to-end test of SQLBackupRestore against the local isolated .\\SQLTEST instance.
Creates a throwaway database HSB_SelfTest, runs Full/Diff/Log backups (ZIP + AES + folder
destination), restores the whole chain to HSB_SelfTest_R, verifies row counts, then an
overwrite restore, and finally removes all test databases and files."""
import re, json, os, subprocess, sys, time, shutil, uuid
from pathlib import Path

EXE = __import__("os").path.join(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.abspath(__file__)))), r"SQLBackupRestore.exe")
SERVER = os.environ.get("SBD_TEST_SERVER", r"lpc:.\SQLTEST")
DATA = Path(os.environ.get("TMPDIR", r"C:\Temp")) / "hsb-e2e-data"
SRVDIR = os.path.join(os.environ.get("SBD_TEST_BACKUP_DIR", r"C:\SQLTEST\Backup"), "HSB_SelfTest")
DEST = Path(os.environ.get("TMPDIR", r"C:\Temp")) / "hsb-e2e-dest"
DB, RDB = "HSB_SelfTest", "HSB_SelfTest_R"

def sql(q, db="master"):
    r = subprocess.run(["sqlcmd", "-S", SERVER, "-E", "-C", "-d", db, "-b", "-h", "-1", "-W", "-Q", "SET NOCOUNT ON;" + q],
                       capture_output=True, text=True)
    if r.returncode: raise RuntimeError(r.stdout + r.stderr)
    return r.stdout.strip()

def write_job(job):
    (DATA / "jobs").mkdir(parents=True, exist_ok=True)
    (DATA / "jobs" / (job["Id"] + ".json")).write_text(json.dumps(job), encoding="utf-8")

def run(args):
    env = dict(os.environ, SQLBACKUPRESTORE_DATA=str(DATA))
    t = time.time(); r = subprocess.run([EXE] + args, env=env); dt = time.time() - t
    runs = sorted((DATA / "runs").glob("*.json"))
    rec = json.loads(runs[-1].read_text(encoding="utf-8-sig"))
    log = (DATA / "logs" / (rec["Id"] + ".log")).read_text(encoding="utf-8")
    print(f"--- {' '.join(args[:4])} -> exit {r.returncode} state {rec['State']} ({dt:.1f}s)")
    print(log)
    return r.returncode, rec

def main():
    for p in (DATA, DEST): shutil.rmtree(p, ignore_errors=True)
    DEST.mkdir(parents=True); Path(SRVDIR).mkdir(parents=True, exist_ok=True)
    # test folder: SQL service writes .bak files there, this Windows user must be able to read/delete them
    subprocess.run(["icacls", SRVDIR, "/grant", os.environ["USERNAME"] + ":(OI)(CI)F"], check=True, capture_output=True)
    for d in (DB, RDB):
        sql(f"IF DB_ID('{d}') IS NOT NULL BEGIN ALTER DATABASE [{d}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{d}] END")
    sql(f"CREATE DATABASE [{DB}]; ALTER DATABASE [{DB}] SET RECOVERY FULL")
    sql("CREATE TABLE t(id int identity primary key, v nvarchar(100), at datetime2 default sysdatetime()); INSERT t(v) SELECT TOP 500 'full' FROM sys.all_objects", DB)

    # protect the encryption password the same way the app does (DPAPI via a tiny helper run of PowerShell)
    ps = ("Add-Type -AssemblyName System.Security; $b=[Text.Encoding]::UTF8.GetBytes('Rahasia-Uji-123');"
          "$e=[Text.Encoding]::UTF8.GetBytes('SQLBackupRestore/2');"
          "'dpapi:'+[Convert]::ToBase64String([Security.Cryptography.ProtectedData]::Protect($b,$e,'CurrentUser'))")
    enc = subprocess.run(["powershell", "-NoProfile", "-Command", ps], capture_output=True, text=True).stdout.strip()
    assert enc.startswith("dpapi:"), enc

    bid = "e2e" + uuid.uuid4().hex[:10]
    write_job({"Id": bid, "Name": "E2E backup", "Kind": "backup", "Server": SERVER, "Provider": "sqlclient", "Auth": "win",
               "Timeout": 15, "AllDatabases": False, "Databases": [DB], "FullType": "full", "NativeCompression": True, "Verify": True,
               "ServerFolder": SRVDIR, "LocalView": "", "ServerKeepDays": 0, "Zip": True, "EncryptFile": True, "FilePass": enc,
               "Destinations": [{"Type": "folder", "Enabled": True, "Path": str(DEST), "KeepDays": 30, "Port": 21, "Passive": True, "SubFolder": "{yyyy}\{MM}. {MMMM}"}],
               "FullDays": [], "Source": {"Type": "folder"}})
    code, rec = run(["--run", bid, "--type", "full"]); assert code == 0, "full A"
    full_a = rec["Items"][0]["File"] + ".zip.hkenc"
    sql("INSERT t(v) SELECT TOP 200 'b' FROM sys.all_objects", DB); time.sleep(1.1)
    code, rec = run(["--run", bid, "--type", "full"]); assert code == 0, "full B"
    # Diff/Log are no longer offered: such a request is a no-op (old scheduled tasks remove themselves)
    n_runs = len(list((DATA / "runs").glob("*.json")))
    env = dict(os.environ, SQLBACKUPRESTORE_DATA=str(DATA))
    for t in ("diff", "log"):
        r = subprocess.run([EXE, "--run", bid, "--type", t], env=env); assert r.returncode == 0, t
    assert len(list((DATA / "runs").glob("*.json"))) == n_runs, "diff/log must not run"
    paths = sorted(Path(DEST).rglob("*.hkenc")); files = [p.name for p in paths]; print("Destination files:", [str(p.relative_to(DEST)) for p in paths])
    import datetime; sub = Path(DEST) / datetime.date.today().strftime("%Y") / (datetime.date.today().strftime("%m") + ". " + ["Januari","Februari","Maret","April","Mei","Juni","Juli","Agustus","September","Oktober","November","Desember"][datetime.date.today().month-1])
    assert all(p.parent == sub for p in paths), sub
    assert len(files) == 2 and all(re.fullmatch(re.escape(DB) + r"_\d{8}_\d{4}(_\d+)?\.bak\.zip\.hkenc", f) for f in files), files   # 2 runs in the same minute -> distinct names
    # older Diff/Log files (made before v2.3 / by SSMS) must still restore on top of the Full
    sql("INSERT t(v) SELECT TOP 100 'diff' FROM sys.all_objects", DB); time.sleep(1.1)
    stamp = lambda: datetime.datetime.now().strftime("%Y%m%d_%H%M%S")
    dname = f"{DB}_{stamp()}_DIFF.bak"; sql(f"BACKUP DATABASE [{DB}] TO DISK=N'{SRVDIR}\\{dname}' WITH DIFFERENTIAL, INIT, CHECKSUM")
    sql("INSERT t(v) SELECT TOP 50 'log' FROM sys.all_objects", DB); time.sleep(1.1)
    lname = f"{DB}_{stamp()}_LOG.trn"; sql(f"BACKUP LOG [{DB}] TO DISK=N'{SRVDIR}\\{lname}' WITH INIT, CHECKSUM")
    for n in (dname, lname): shutil.move(os.path.join(SRVDIR, n), sub / n)
    last = lname
    expected = sql("SELECT COUNT(*) FROM t", DB)
    rid = "e2r" + uuid.uuid4().hex[:10]
    rjob = {"Id": rid, "Name": "E2E restore", "Kind": "restore", "Server": SERVER, "Provider": "sqlclient", "Auth": "win", "Timeout": 15,
            "Source": {"Type": "folder", "Enabled": True, "Path": str(DEST), "Port": 21, "Passive": True}, "FilePass": enc,
            "SourceDb": DB, "PointFile": last, "TargetDb": RDB, "Overwrite": False, "SafetyBackup": True, "CloseConnections": True,
            "UseChain": True, "CheckDb": True, "WorkServer": SRVDIR, "WorkLocal": "", "Databases": [], "Destinations": [], "FullDays": []}
    write_job(rjob)
    code, rec = run(["--restore", rid, "--trigger", "manual"]); assert code == 0, "restore chain"
    got = sql("SELECT COUNT(*) FROM t", RDB)
    print("rows expected", expected, "restored", got); assert got == expected == "850"

    # restore the first Full over the existing target -> 500 rows
    rjob.update({"PointFile": full_a, "Overwrite": True}); write_job(rjob)
    sql("INSERT t(v) VALUES('noise')", RDB)
    code, rec = run(["--restore", rid]); assert code == 0, "restore overwrite"
    got = sql("SELECT COUNT(*) FROM t", RDB); print("rows after Full A restore", got); assert got == "500"
    left = [f for f in os.listdir(SRVDIR) if "_hsb_" in f]; assert not left, left
    safety = [f for f in os.listdir(SRVDIR) if "SAFETY" in f]; print("safety backups:", safety); assert safety

    # wrong password must fail cleanly
    rjob.update({"FilePass": "x"}); write_job(rjob)
    code, rec = run(["--restore", rid]); assert code != 0 and "HMAC" in rec["Error"], rec["Error"]
    print("E2E OK")

def cleanup():
    for d in (DB, RDB):
        try: sql(f"IF DB_ID('{d}') IS NOT NULL BEGIN ALTER DATABASE [{d}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{d}] END")
        except Exception as e: print("cleanup", e)
    shutil.rmtree(SRVDIR, ignore_errors=True); shutil.rmtree(DEST, ignore_errors=True)

if __name__ == "__main__":
    try: main()
    finally:
        if "--keep" not in sys.argv: cleanup()
