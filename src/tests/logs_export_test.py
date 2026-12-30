"""Log export per day / week / month / year (synthetic run records in a throwaway data folder)."""
import json, os, subprocess, shutil, csv
from pathlib import Path

EXE = __import__("os").path.join(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.abspath(__file__)))), r"SQLBackupRestore.exe")
TMP = Path(os.environ.get("TMPDIR", r"C:\Temp"))
DATA, OUT = TMP / "hsb-logx-data", TMP / "hsb-logx-out"

# (start, job, state): week of Mon 21 - Sun 27 Dec 2026
RUNS = [("2026-12-21T23:00:00", "A", "ok"), ("2026-12-23T16:00:00", "A", "ok"), ("2026-12-23T16:30:00", "B", "fail"),
        ("2026-12-27T23:00:00", "A", "warn"), ("2026-12-28T08:00:00", "A", "ok"), ("2026-11-30T23:00:00", "A", "ok"),
        ("2026-01-02T23:00:00", "B", "ok"), ("2025-12-31T23:00:00", "A", "ok")]

def export(per, date, name, job=None):
    args = [EXE, "--export-logs", per, date, str(OUT / name)] + (["--job", job] if job else [])
    out = subprocess.run(args, env=dict(os.environ, SQLBACKUPRESTORE_DATA=str(DATA)), capture_output=True, text=True, errors="replace")
    print(per, date, job or "", "->", out.stdout.strip()); assert out.returncode == 0
    return int(out.stdout.split()[0]), (OUT / name).read_text(encoding="utf-8-sig")

def main():
    for p in (DATA, OUT): shutil.rmtree(p, ignore_errors=True)
    (DATA / "runs").mkdir(parents=True); (DATA / "logs").mkdir(); OUT.mkdir()
    for k, (start, job, state) in enumerate(RUNS):
        rid = f"2026{k:010d}abcd"
        rec = {"Id": rid, "JobId": "job" + job, "JobName": "Backup " + job, "Kind": "backup", "Type": "full", "Trigger": "schedule", "Start": start,
               "End": start[:-2] + "40", "State": state, "Server": ".\\SQLTEST", "Bytes": 52428800, "Error": "FTP gagal" if state == "fail" else "", "Pid": 0,
               "Items": [{"Db": "corebank", "Type": "full", "File": f"corebank_{start[:10].replace('-', '')}_230000_FULL.bak", "Size": 52428800}]}
        (DATA / "runs" / (rid + ".json")).write_text(json.dumps(rec), encoding="utf-8")
        (DATA / "logs" / (rid + ".log")).write_text(f"{start[11:]}  INFO   mulai {job}\n{start[11:]}  OK     Selesai · {state}\n", encoding="utf-8")
    n, txt = export("day", "2026-12-23", "day.txt"); assert n == 2 and "Backup B" in txt and "FTP gagal" in txt and "mulai A" in txt
    n, txt = export("week", "2026-12-24", "week.txt"); assert n == 4 and "21/12/2026" in txt and "27/12/2026" in txt          # Mon..Sun
    n, txt = export("month", "2026-12-05", "month.csv"); assert n == 5
    rows = list(csv.reader(txt.splitlines()[1:], delimiter=";")); assert rows[0][0] == "Mulai" and len(rows) == 6 and rows[3][5] == "Gagal", rows
    n, txt = export("year", "2026-06-01", "year.txt"); assert n == 7
    n, txt = export("year", "2026-06-01", "yearA.txt", job="jobA"); assert n == 5
    n, txt = export("day", "2026-12-25", "empty.txt"); assert n == 0
    print("LOG EXPORT OK")
    for p in (DATA, OUT): shutil.rmtree(p, ignore_errors=True)

if __name__ == "__main__":
    main()
