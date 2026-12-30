"""Builds sample jobs/runs in a throwaway data folder and renders UI screenshots (no SQL needed)."""
import json, os, subprocess, shutil, sys
from pathlib import Path
from datetime import datetime, timedelta

EXE = __import__("os").path.join(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.abspath(__file__)))), r"SQLBackupRestore.exe")
DATA = Path(os.environ.get("TMPDIR", r"C:\Temp")) / "hsb-shot-data"
OUT = Path(sys.argv[1] if len(sys.argv) > 1 else DATA / "shots")

def build_data():
    shutil.rmtree(DATA, ignore_errors=True)
    for d in ("jobs", "runs", "logs"): (DATA / d).mkdir(parents=True)
    OUT.mkdir(parents=True, exist_ok=True)
    jobs = [
        {"Id": "20261201000000000a1", "Name": "Backup Harian", "Kind": "backup", "Server": "10.0.0.9,1433", "Auth": "sql", "User": "sa", "Pass": "x", "Provider": "odbc17",
         "Databases": ["corebank", "corebankeom", "Januari26"], "FullType": "full", "NativeCompression": True, "Verify": True,
         "ServerFolder": "D:\\Backup", "LocalView": "\\\\SERVER\\Backup", "ServerKeepDays": 7, "Zip": True, "EncryptFile": True, "FilePass": "x",
         "Destinations": [{"Type": "folder", "Enabled": True, "Path": "\\\\NAS-KANTOR\\SQL", "KeepDays": 30}, {"Type": "ftp", "Enabled": True, "Host": "ftp.contoh.co.id", "Port": 21, "Path": "/backup/sql", "Ftps": True, "KeepDays": 14}],
         "Scheduled": True, "FullFreq": "daily", "FullTime": "23:00", "FullDays": [], "DiffEnabled": True, "DiffHours": 4, "LogEnabled": True, "LogMinutes": 30,
         "TgEnabled": True, "TgChat": "123456789", "TgToken": "x", "Source": {"Type": "folder"}},
        {"Id": "20261201000000000a2", "Name": "Laporan Mingguan", "Kind": "backup", "Server": "localhost\\SQLEXPRESS", "Auth": "win", "Databases": ["laporan"], "FullType": "copy",
         "ServerFolder": "C:\\Backup", "Destinations": [], "Scheduled": True, "FullFreq": "weekly", "FullTime": "21:00", "FullDays": ["FRI"], "Source": {"Type": "folder"}},
        {"Id": "20261201000000000a3", "Name": "Uji restore EOM", "Kind": "restore", "Server": ".\\SQLTEST", "Auth": "win",
         "Source": {"Type": "folder", "Path": "\\\\NAS-KANTOR\\SQL"}, "PointFile": "corebankeom_20261227_230000_FULL.bak.zip.hkenc", "SourceDb": "corebankeom",
         "TargetDb": "corebankeom_Uji", "UseChain": True, "CheckDb": True, "SafetyBackup": True, "WorkServer": "D:\\Restore", "Databases": [], "Destinations": [], "FullDays": []},
    ]
    for j in jobs: (DATA / "jobs" / (j["Id"] + ".json")).write_text(json.dumps(j), encoding="utf-8")
    now = datetime.now().replace(second=0, microsecond=0)
    runs = []
    states = ["run", "ok", "ok", "warn", "ok", "fail", "ok", "ok", "ok", "ok", "partial", "ok"]
    types = ["log", "log", "diff", "log", "full", "log", "diff", "log", "full", "log", "diff", "full"]
    for i, (s, t) in enumerate(zip(states, types)):
        st = now - timedelta(minutes=35 * i + 3)
        rid = st.strftime("%Y%m%d%H%M%S") + "000" + f"{i:02d}ab"
        runs.append({"Id": rid, "JobId": "20261201000000000a1", "JobName": "Backup Harian", "Kind": "backup", "Type": t, "Trigger": ["schedule", "web", "manual", "telegram"][i % 4],
                     "Start": st.isoformat(), "End": (st + timedelta(minutes=2)).isoformat() if s != "run" else "", "State": s, "Server": "10.0.0.9,1433",
                     "Bytes": [512000000, 3100000000, 210000000, 48000000][i % 4], "Pid": os.getpid() if s == "run" else 0, "Error": "", "Items": []})
    for r in runs:
        (DATA / "runs" / (r["Id"] + ".json")).write_text(json.dumps(r), encoding="utf-8")
        log = ["10:00:00  INFO   SQLBackupRestore 2.1 · memulai backup Log · job Backup Harian · Terjadwal",
               "10:00:01  OK     Terhubung ke 10.0.0.9,1433 · Standard Edition (64-bit) 10.50.6000.34",
               "10:00:01  INFO   corebank: Full → D:\\Backup\\corebank_20261228_100001_FULL.bak"]
        log += [f"10:00:{2+k:02d}  INFO   SQL: {10*(k+1)} percent processed." for k in range(4 if r["State"] == "run" else 10)]
        if r["State"] != "run":
            log += ["10:00:15  OK     corebank: RESTORE VERIFYONLY + CHECKSUM lolos.", "10:00:16  INFO   ZIP + enkripsi AES-256…"]
            if r["State"] == "fail":
                log += ["10:00:20  GAGAL  FTP ftp.contoh.co.id: Unable to connect to the remote server", "10:00:20  GAGAL  Selesai · Gagal"]
                r["Error"] = "FTP ftp.contoh.co.id: Unable to connect to the remote server"
                (DATA / "runs" / (r["Id"] + ".json")).write_text(json.dumps(r), encoding="utf-8")
            elif r["State"] == "warn":
                log += ["10:00:18  WARN   Retensi: gagal menghapus corebank_20261101_230000_FULL.bak · file sedang dipakai", "10:00:20  WARN   Selesai · Peringatan"]
            else:
                log += ["10:00:18  OK     Tersalin ke \\\\NAS-KANTOR\\SQL\\2026\\12. Desember · SHA-256 cocok", "10:00:20  OK     Selesai · Berhasil"]
        (DATA / "logs" / (r["Id"] + ".log")).write_text("\n".join(log) + "\n", encoding="utf-8")
    env = dict(os.environ, SQLBACKUPRESTORE_DATA=str(DATA), SQLBACKUPRESTORE_SHOT_UPDATE="2.2", SQLBACKUPRESTORE_CLASSIC="1")
    return env

def main():
    env = build_data()
    for w, h, name in [(1400, 860, "main.png"), (1100, 700, "main-small.png")]:
        subprocess.run([EXE, "--screenshot", str(OUT / name), "--w", str(w), "--h", str(h)], env=env, check=True, timeout=60)
    subprocess.run([EXE, "--shot-dialogs", str(OUT)], env=dict(env, SQLBACKUPRESTORE_SHOT_WAIT=os.environ.get("SHOT_WAIT", "")), check=True, timeout=400)
    # empty state
    shutil.rmtree(DATA / "jobs"); (DATA / "jobs").mkdir()
    subprocess.run([EXE, "--screenshot", str(OUT / "empty.png"), "--w", "1300", "--h", "800"], env=env, check=True, timeout=60)
    print("shots in", OUT)

if __name__ == "__main__":
    main()
