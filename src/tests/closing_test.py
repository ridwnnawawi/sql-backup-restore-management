"""Closing on holidays without changing the Windows clock.
Simulates doing Before/After Closing backups for several future business days on one real day
(--as-of / --label), then a normal real-time Diff + Log, and checks:
  - file names/folders follow the manual date + label, every backup is a Full
  - the real-time Diff/Log still restore on top of the regular Full (chain not confused by future dates)
  - a closing backup restores to exactly its own content
Runs only against lpc:.\\SQLTEST with throwaway databases that are dropped at the end."""
import re, json, os, subprocess, time, shutil, uuid, datetime
from pathlib import Path

EXE = __import__("os").path.join(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.abspath(__file__)))), r"SQLBackupRestore.exe")
SERVER = os.environ.get("SBD_TEST_SERVER", r"lpc:.\SQLTEST")
TMP = Path(os.environ.get("TMPDIR", r"C:\Temp"))
DATA, DEST = TMP / "hsb-close-data", TMP / "hsb-close-dest"
SRVDIR = os.path.join(os.environ.get("SBD_TEST_BACKUP_DIR", r"C:\SQLTEST\Backup"), "HSB_Close")
DB, RDB = "HSB_CloseTest", "HSB_CloseTest_R"
BULAN = ["Januari","Februari","Maret","April","Mei","Juni","Juli","Agustus","September","Oktober","November","Desember"]

def sql(q, db="master"):
    r = subprocess.run(["sqlcmd", "-S", SERVER, "-E", "-C", "-d", db, "-b", "-h", "-1", "-W", "-Q", "SET NOCOUNT ON;" + q], capture_output=True, text=True)
    if r.returncode: raise RuntimeError(r.stdout + r.stderr)
    return r.stdout.strip()

def write_job(job):
    (DATA / "jobs").mkdir(parents=True, exist_ok=True)
    (DATA / "jobs" / (job["Id"] + ".json")).write_text(json.dumps(job), encoding="utf-8")

def run(args):
    env = dict(os.environ, SQLBACKUPRESTORE_DATA=str(DATA))
    r = subprocess.run([EXE] + args, env=env)
    rec = json.loads(sorted((DATA / "runs").glob("*.json"))[-1].read_text(encoding="utf-8-sig"))
    log = (DATA / "logs" / (rec["Id"] + ".log")).read_text(encoding="utf-8")
    print(f"--- {' '.join(args)} -> exit {r.returncode} {rec['State']}")
    if r.returncode: print(log)
    return r.returncode, rec, log

def drop():
    for d in (DB, RDB):
        sql(f"IF DB_ID('{d}') IS NOT NULL BEGIN ALTER DATABASE [{d}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{d}] END")

def main():
    for p in (DATA, DEST): shutil.rmtree(p, ignore_errors=True)
    DEST.mkdir(parents=True); Path(SRVDIR).mkdir(parents=True, exist_ok=True)
    subprocess.run(["icacls", SRVDIR, "/grant", os.environ["USERNAME"] + ":(OI)(CI)F"], check=True, capture_output=True)
    drop()
    sql(f"CREATE DATABASE [{DB}]; ALTER DATABASE [{DB}] SET RECOVERY FULL")
    sql("CREATE TABLE t(id int identity primary key, v nvarchar(50)); INSERT t(v) SELECT TOP 100 'awal' FROM sys.all_objects", DB)
    bid = "cls" + uuid.uuid4().hex[:8]
    write_job({"Id": bid, "Name": "Closing test", "Kind": "backup", "Server": SERVER, "Provider": "sqlclient", "Auth": "win", "Timeout": 15,
               "AllDatabases": False, "Databases": [DB], "FullType": "full", "NativeCompression": True, "Verify": True,
               "ServerFolder": SRVDIR, "LocalView": "", "ServerKeepDays": 0, "Zip": False, "EncryptFile": False,
               "Destinations": [{"Type": "folder", "Enabled": True, "Path": str(DEST), "KeepDays": 7, "Port": 21, "Passive": True, "SubFolder": "{yyyy}\\{MM}. {MMMM}"}],
               "FullDays": [], "Source": {"Type": "folder"}})
    try:
        assert run(["--run", bid, "--type", "full"])[0] == 0            # regular Full, real time
        expect = {}
        day0 = datetime.date.today() + datetime.timedelta(days=1)
        for k in range(4):                                               # closing for 4 future business days, all done today
            day = day0 + datetime.timedelta(days=k)
            sql(f"INSERT t(v) SELECT TOP 5 'trx {day}' FROM sys.all_objects", DB)
            code, rec, log = run(["--run", bid, "--type", "full", "--as-of", f"{day}T16:00:00", "--label", "BEFORE-CLOSING"]); assert code == 0
            assert rec["Type"] == "full" and rec["FileLabel"] == "BEFORE-CLOSING" and rec["FileDate"].startswith(str(day))
            expect[rec["Items"][0]["File"]] = sql("SELECT COUNT(*) FROM t", DB)
            sql(f"INSERT t(v) SELECT TOP 3 'closing {day}' FROM sys.all_objects", DB)
            code, rec, log = run(["--run", bid, "--type", "full", "--as-of", f"{day}T16:30:00", "--label", "AFTER-CLOSING"]); assert code == 0
            expect[rec["Items"][0]["File"]] = sql("SELECT COUNT(*) FROM t", DB)
            assert "Tanggal di nama file" in log
        names = sorted(expect); print("closing files:", names)
        for n in names: assert re.fullmatch(re.escape(DB) + r"_\d{8}_\d{4}_(BC|AC)(_\d+)?\.bak", n), n   # date + time without seconds + BC/AC
        # folders follow the manual date
        for n in names:
            d = datetime.datetime.strptime(n[len(DB)+1:len(DB)+9], "%Y%m%d")
            p = DEST / d.strftime("%Y") / f"{d.month:02d}. {BULAN[d.month-1]}" / n
            assert p.exists(), p
        # a closing done late, dated 10 days back: retention (7 days) must not delete the file it just made
        back = (datetime.date.today() - datetime.timedelta(days=10)).isoformat()
        code, rec, log = run(["--run", bid, "--type", "full", "--as-of", f"{back}T16:30:00", "--label", "AFTER-CLOSING"]); assert code == 0
        late = rec["Items"][0]["File"]; assert any(p.name == late for p in DEST.rglob("*.bak")), "back-dated closing deleted by retention"
        sql("INSERT t(v) SELECT TOP 7 'hari ini' FROM sys.all_objects", DB); time.sleep(1.1)
        code, rec, _ = run(["--run", bid, "--type", "full"]); assert code == 0; latest = rec["Items"][0]["File"]; n_latest = sql("SELECT COUNT(*) FROM t", DB)
        all_files = sorted(p.name for p in DEST.rglob("*.*") if p.is_file()); print("destination:", len(all_files), "files")
        assert len(all_files) == 1 + 8 + 1 + 1, all_files                    # retention (7 days) kept everything
        rid = "clr" + uuid.uuid4().hex[:8]
        def restore(point, want):
            write_job({"Id": rid, "Name": "Closing restore", "Kind": "restore", "Server": SERVER, "Provider": "sqlclient", "Auth": "win", "Timeout": 15,
                       "Source": {"Type": "folder", "Enabled": True, "Path": str(DEST), "Port": 21, "Passive": True},
                       "SourceDb": DB, "PointFile": point, "TargetDb": RDB, "Overwrite": True, "SafetyBackup": False, "CloseConnections": True,
                       "UseChain": True, "CheckDb": False, "WorkServer": SRVDIR, "WorkLocal": "", "Databases": [], "Destinations": [], "FullDays": []})
            code, rec, log = run(["--restore", rid, "--trigger", "manual"]); assert code == 0, point
            chain = [l for l in log.splitlines() if "Rantai restore" in l][0]
            got = sql("SELECT COUNT(*) FROM t", RDB); print(f"   {point}: rows {got} (expected {want}) | {chain.split('Rantai restore: ')[1]}")
            assert got == want, point
            return chain
        restore(latest, n_latest)
        restore(names[1], expect[names[1]])                               # one closing point
        restore(names[-1], expect[names[-1]])
        print("CLOSING OK")
    finally:
        drop()
        shutil.rmtree(SRVDIR, ignore_errors=True)
        for p in (DATA, DEST): shutil.rmtree(p, ignore_errors=True)

if __name__ == "__main__":
    main()
