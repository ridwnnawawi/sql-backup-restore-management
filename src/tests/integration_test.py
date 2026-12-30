"""Integration test: ODBC provider, retention, Full-only (Diff/Log requests are no-ops), Task Scheduler
registration and the phone web panel (login, state, run). Uses local .\\SQLTEST only."""
import re, base64, hashlib, json, os, shutil, subprocess, sys, time, uuid, urllib.request, urllib.error, http.cookiejar
from pathlib import Path

EXE = __import__("os").path.join(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.abspath(__file__)))), r"SQLBackupRestore.exe")
SERVER = os.environ.get("SBD_TEST_SERVER", r"lpc:.\SQLTEST")
TMP = Path(os.environ.get("TMPDIR", r"C:\Temp"))
DATA, DEST = TMP / "hsb-it-data", TMP / "hsb-it-dest"
SRVDIR = os.path.join(os.environ.get("SBD_TEST_BACKUP_DIR", r"C:\SQLTEST\Backup"), "HSB_SelfTest2")
DB = "HSB_SelfTest2"; PORT = 18585; PIN = "246810"
ENV = dict(os.environ, SQLBACKUPRESTORE_DATA=str(DATA), SQLBACKUPRESTORE_BIND="127.0.0.1")

def sql(q, db="master"):
    r = subprocess.run(["sqlcmd", "-S", SERVER, "-E", "-C", "-d", db, "-b", "-h", "-1", "-W", "-Q", "SET NOCOUNT ON;" + q], capture_output=True, text=True)
    if r.returncode: raise RuntimeError(r.stdout + r.stderr)
    return r.stdout.strip()

def last_run():
    rec = json.loads(sorted((DATA / "runs").glob("*.json"))[-1].read_text(encoding="utf-8-sig"))
    return rec, (DATA / "logs" / (rec["Id"] + ".log")).read_text(encoding="utf-8")

def main():
    for p in (DATA, DEST): shutil.rmtree(p, ignore_errors=True)
    DEST.mkdir(parents=True); (DATA / "jobs").mkdir(parents=True)
    Path(SRVDIR).mkdir(parents=True, exist_ok=True)
    subprocess.run(["icacls", SRVDIR, "/grant", os.environ["USERNAME"] + ":(OI)(CI)F"], check=True, capture_output=True)
    sql(f"IF DB_ID('{DB}') IS NOT NULL BEGIN ALTER DATABASE [{DB}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{DB}] END")
    sql(f"CREATE DATABASE [{DB}]; ALTER DATABASE [{DB}] SET RECOVERY SIMPLE")
    old = DEST / f"{DB}_20200101_000000_FULL.bak"; old.write_bytes(b"old"); os.utime(old, (0, 0))
    keep = DEST / "bukan-milik-aplikasi.bak"; keep.write_bytes(b"x")

    jid = "it" + uuid.uuid4().hex[:10]
    job = {"Id": jid, "Name": "IT ODBC", "Kind": "backup", "Server": SERVER, "Provider": "odbc18", "Auth": "win", "TrustCert": True, "Encrypt": True,
           "Timeout": 15, "Databases": [DB], "FullType": "copy", "NativeCompression": True, "Verify": True, "ServerFolder": SRVDIR,
           "Destinations": [{"Type": "folder", "Enabled": True, "Path": str(DEST), "KeepDays": 1, "Port": 21, "Passive": True}],
           "FullDays": ["MON", "WED"], "Source": {"Type": "folder"}, "Scheduled": True, "FullFreq": "weekly", "FullTime": "22:30",
           "DiffEnabled": False, "LogEnabled": True, "LogMinutes": 30}
    (DATA / "jobs" / (jid + ".json")).write_text(json.dumps(job), encoding="utf-8")

    r = subprocess.run([EXE, "--run", jid, "--type", "full"], env=ENV); rec, log = last_run()
    print("ODBC full:", r.returncode, rec["State"]); print(log)
    assert r.returncode == 0 and rec["Type"] == "full"
    assert not old.exists(), "retention should delete old app file"; assert keep.exists(), "foreign file must survive"
    assert any(re.fullmatch(r".+_\d{8}_\d{4}(_\d+)?\.bak", f.name) for f in DEST.iterdir())

    r = subprocess.run([EXE, "--run", jid, "--type", "log"], env=ENV); rec2, _ = last_run()
    print("log request (Full only):", r.returncode); assert r.returncode == 0 and rec2["Id"] == rec["Id"], "log must be a no-op"

    # Task Scheduler via COM
    out = subprocess.run([EXE, "--apply-schedule", jid], env=ENV, capture_output=True, text=True)
    print("schedule apply:", out.returncode, out.stdout.strip())
    q = subprocess.run(["schtasks", "/Query", "/FO", "LIST", "/V", "/TN", f"SQLBackupRestore-{jid}-full"], capture_output=True, text=True, errors="replace").stdout
    ql = subprocess.run(["schtasks", "/Query", "/FO", "LIST", "/V", "/TN", f"SQLBackupRestore-{jid}-log"], capture_output=True, text=True, errors="replace").stdout
    for line in (q + ql).splitlines():
        if any(k in line for k in ("TaskName", "Next Run", "Task To Run", "Schedule Type", "Days", "Start Time", "Repeat: Every")): print("  ", line.strip())
    assert "--run " + jid + " --type full" in q and "--type log" not in ql, "only the Full task is registered"
    subprocess.run([EXE, "--remove-schedule", jid], env=ENV, check=True)
    gone = subprocess.run(["schtasks", "/Query", "/TN", f"SQLBackupRestore-{jid}-full"], capture_output=True, text=True, errors="replace")
    assert gone.returncode != 0, "task should be removed"

    # Web panel
    salt = os.urandom(16)
    s = {"WebEnabled": True, "WebPort": PORT, "PinSalt": base64.b64encode(salt).decode(),
         "PinHash": base64.b64encode(hashlib.pbkdf2_hmac("sha256", PIN.encode(), salt, 100000, 32)).decode(), "CloseToTray": True}
    (DATA / "settings.json").write_text(json.dumps(s), encoding="utf-8")
    rid = "itr" + uuid.uuid4().hex[:8]
    (DATA / "jobs" / (rid + ".json")).write_text(json.dumps({"Id": rid, "Name": "IT restore HP", "Kind": "restore", "Server": SERVER, "Provider": "sqlclient", "Auth": "win", "Timeout": 15,
        "Source": {"Type": "folder", "Enabled": True, "Path": str(DEST), "Port": 21, "Passive": True}, "SourceDb": DB, "PointFile": "", "TargetDb": DB + "_R",
        "Overwrite": True, "SafetyBackup": True, "CloseConnections": True, "UseChain": True, "CheckDb": True, "WorkServer": SRVDIR, "WorkLocal": "",
        "Databases": [], "Destinations": [], "FullDays": []}), encoding="utf-8")
    srv = subprocess.Popen([EXE, "--serve"], env=ENV)
    try:
        time.sleep(1.5)
        base = f"http://127.0.0.1:{PORT}"
        jar = http.cookiejar.CookieJar(); op = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(jar))
        def call(path, body=None, hdr=True):
            req = urllib.request.Request(base + path, data=None if body is None else json.dumps(body).encode(), method="POST" if body is not None else "GET")
            if hdr: req.add_header("X-HSB", "1")
            req.add_header("Content-Type", "application/json")
            try:
                with op.open(req, timeout=10) as resp: return resp.status, resp.read().decode()
            except urllib.error.HTTPError as e: return e.code, e.read().decode()
        st, html = call("/", hdr=False); print("GET /", st, len(html)); assert st == 200 and "SQL Backup And Restore Management" in html
        assert call("/api/state")[0] == 401
        assert call("/api/login", {"pin": "000000"})[0] == 401
        assert call("/api/login", {"pin": PIN}, hdr=False)[0] == 403, "missing CSRF header must be rejected"
        st, b = call("/api/login", {"pin": PIN}); print("login", st, b); assert st == 200
        st, b = call("/api/state"); state = json.loads(b); print("state jobs:", [j["name"] for j in state["jobs"]], "runs:", len(state["runs"])); assert st == 200 and state["jobs"]
        st, b = call("/api/run", {"id": jid, "type": "full"}); print("run", st, b); assert json.loads(b).get("ok")
        for _ in range(60):
            time.sleep(1); rec, log = last_run()
            if rec["State"] != "run" and rec["Trigger"] == "web": break
        print("web-triggered run:", rec["Trigger"], rec["State"]); assert rec["Trigger"] == "web" and rec["State"] == "ok"
        st, b = call("/api/log?id=" + rec["Id"]); assert st == 200 and "Selesai" in json.loads(b)["log"]
        newest = rec["Items"][0]["File"]

        # restore from the phone
        state = json.loads(call("/api/state")[1]); assert [x["id"] for x in state["restores"]] == [rid], state["restores"]
        pts = json.loads(call("/api/points?id=" + rid)[1]); print("points:", [x["file"] for x in pts["points"]][:3])
        assert pts["points"][0]["file"] == newest
        bad = json.loads(call("/api/restore", {"id": rid, "file": newest, "confirm": "ya", "pin": PIN})[1]); assert "Konfirmasi" in bad["error"], bad
        bad = json.loads(call("/api/restore", {"id": rid, "file": newest, "confirm": "konfirmasi", "pin": "999999"})[1]); assert bad["error"] == "PIN salah.", bad
        bad = json.loads(call("/api/restore", {"id": rid, "file": "tidak-ada.bak", "confirm": "Konfirmasi", "pin": PIN})[1]); assert "tidak ada" in bad["error"], bad
        st, b = call("/api/restore", {"id": rid, "file": newest, "confirm": "Konfirmasi", "pin": PIN}); print("restore", st, b); assert json.loads(b).get("ok")
        for _ in range(90):
            time.sleep(1); rec, log = last_run()
            if rec["Kind"] == "restore" and rec["State"] != "run": break
        print("web restore:", rec["Kind"], rec["Trigger"], rec["State"]); assert rec["Kind"] == "restore" and rec["Trigger"] == "web" and rec["State"] == "ok", log
        assert newest in log and sql(f"SELECT state_desc FROM sys.databases WHERE name='{DB}_R'") == "ONLINE"
        web_restore_id = rec["Id"]

        # restore from Telegram (bot commands simulated in-process, no Telegram network)
        out = subprocess.run([EXE, "--bot-sim", "/restorejobs", "/restore 1", "/restore 1 1", "/konfirmasi 000000", "/konfirmasi 123456", "/restore 1 1", "/konfirmasi {code} 999999", "/restore 1 1", "/konfirmasi {code}", "/restore 1 1", "/konfirmasi {code} " + PIN],
                             env=ENV, capture_output=True, text=True, encoding="utf-8", errors="replace").stdout
        replies = [x[2:-2] for x in out.split("\n") if x.startswith("<<")]; [print("  bot:", x[:150]) for x in replies]
        assert "IT restore HP" in replies[0] and "TIMPA" in replies[0]
        assert newest[:20] in replies[1] or "1. " in replies[1]
        assert "KONFIRMASI RESTORE" in replies[2] and "DITIMPA" in replies[2]
        assert "Kode salah" in replies[3] and "Tidak ada restore" in replies[4], "wrong code must cancel"
        assert "PIN salah" in replies[6] and "PIN salah" in replies[8], "right code without/with wrong PIN must cancel"
        assert "dimulai" in replies[10], replies[10]
        for _ in range(90):
            time.sleep(1); rec, log = last_run()
            if rec["Id"] != web_restore_id and rec["Kind"] == "restore" and rec["State"] != "run": break
        print("telegram restore:", rec["Trigger"], rec["State"]); assert rec["Trigger"] == "telegram" and rec["State"] == "ok", log
        print("INTEGRATION OK")
    finally:
        srv.kill()

def cleanup():
    for d in (DB, DB + "_R"):
        try: sql(f"IF DB_ID('{d}') IS NOT NULL BEGIN ALTER DATABASE [{d}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{d}] END")
        except Exception as e: print("cleanup", e)
    shutil.rmtree(SRVDIR, ignore_errors=True); shutil.rmtree(DEST, ignore_errors=True)

if __name__ == "__main__":
    try: main()
    finally: cleanup()
