"""Pindah dari instalasi lama: import.json di folder data -> job, riwayat, log dan pengaturan disalin,
rahasia DPAPI dikunci ulang, nama kantor/warna/awalan jadwal lama tersimpan. Tanpa SQL Server, tanpa admin."""
import base64, json, os, shutil, subprocess, sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
EXE = str(ROOT / "SQLBackupRestore.exe")
TMP = Path(os.environ.get("TMPDIR", r"C:\Temp"))
OLD, NEW = TMP / "sbr-import-old", TMP / "sbr-import-new"

def ps(script):
    r = subprocess.run(["powershell", "-NoProfile", "-Command", "Add-Type -AssemblyName System.Security; " + script], capture_output=True, text=True)
    assert r.returncode == 0, r.stderr
    return r.stdout.strip()

def protect(plain, entropy):
    return "dpapi:" + ps(f"[Convert]::ToBase64String([Security.Cryptography.ProtectedData]::Protect([Text.Encoding]::UTF8.GetBytes('{plain}'), [Text.Encoding]::UTF8.GetBytes('{entropy}'), 'CurrentUser'))")

def unprotect(stored, entropy):
    b64 = stored[6:]
    return ps(f"[Text.Encoding]::UTF8.GetString([Security.Cryptography.ProtectedData]::Unprotect([Convert]::FromBase64String('{b64}'), [Text.Encoding]::UTF8.GetBytes('{entropy}'), 'CurrentUser'))")

def main():
    for p in (OLD, NEW): shutil.rmtree(p, ignore_errors=True)
    for d in ("jobs", "runs", "logs", "bin", "webview2"): (OLD / d).mkdir(parents=True)
    (OLD / "settings.json").write_text(json.dumps({"WebPort": 8585, "BotEnabled": True, "BotToken": protect("token-uji-123", "OldApp/2"), "BotChats": "123456789", "UiTheme": "dark"}), encoding="utf-8")
    (OLD / "jobs" / "j1.json").write_text(json.dumps({"Id": "j1", "Name": "Backup Harian", "Kind": "backup", "Server": r"lpc:.\SQLTEST", "Auth": "sql", "User": "sa", "Pass": protect("Rahasia-SQL-1", "OldApp/2"), "Databases": ["corebank"], "Destinations": [], "FullDays": []}), encoding="utf-8")
    (OLD / "runs" / "r1.json").write_text('{"Id":"r1","JobId":"j1","State":"ok"}', encoding="utf-8")
    (OLD / "logs" / "r1.log").write_text("log lama", encoding="utf-8")
    (OLD / "bin" / "skip.dll").write_text("x", encoding="utf-8")
    NEW.mkdir(parents=True)
    (NEW / "import.json").write_text(json.dumps({"From": str(OLD), "Entropy": "OldApp/2", "Org": "Kantor Uji", "Accent": "hijau", "TaskPrefix": "OldApp", "Autostart": False}), encoding="utf-8")
    env = dict(os.environ, SQLBACKUPRESTORE_DATA=str(NEW))
    r = subprocess.run([EXE, "--repair-schedules"], env=env, capture_output=True, text=True, timeout=120)
    print("repair:", r.stdout.strip(), r.returncode)
    done = json.loads((NEW / "import.done.json").read_text(encoding="utf-8-sig")); print("done:", done["Result"])
    assert not (NEW / "import.json").exists(), "import.json must be consumed"
    st = json.loads((NEW / "settings.json").read_text(encoding="utf-8-sig"))
    assert st["OrgName"] == "Kantor Uji" and st["Accent"] == "hijau" and st["LegacyTaskPrefix"] == "OldApp", st
    assert st["UiTheme"] == "dark" and st["BotChats"] == "123456789", "old settings kept"
    assert unprotect(st["BotToken"], "SQLBackupRestore/2") == "token-uji-123", "bot token re-protected"
    job = json.loads((NEW / "jobs" / "j1.json").read_text(encoding="utf-8-sig"))
    assert unprotect(job["Pass"], "SQLBackupRestore/2") == "Rahasia-SQL-1", "job password re-protected"
    assert (NEW / "runs" / "r1.json").exists() and (NEW / "logs" / "r1.log").read_text(encoding="utf-8") == "log lama"
    assert not (NEW / "bin").exists() or not (NEW / "bin" / "skip.dll").exists(), "bin/ must not be copied"
    # second import must not overwrite existing data
    (NEW / "import.json").write_text(json.dumps({"From": str(OLD), "Entropy": "OldApp/2", "Org": "Kantor Lain"}), encoding="utf-8")
    (NEW / "jobs" / "j1.json").write_text(json.dumps(dict(job, Name="Diubah di aplikasi baru")), encoding="utf-8")
    subprocess.run([EXE, "--repair-schedules"], env=env, capture_output=True, text=True, timeout=120)
    assert json.loads((NEW / "jobs" / "j1.json").read_text(encoding="utf-8-sig"))["Name"] == "Diubah di aplikasi baru", "existing data must stay"
    print("IMPORT OK")
    for p in (OLD, NEW): shutil.rmtree(p, ignore_errors=True)

if __name__ == "__main__":
    main()
