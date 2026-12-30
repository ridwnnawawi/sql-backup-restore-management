"""Akses dari HP controls: block / unblock a phone IP for the web panel and remove / allow a Telegram chat.
Runs the real exe (--device-action, --serve) on a temporary data folder; no admin, no Telegram network."""
import base64, hashlib, json, os, shutil, subprocess, time, urllib.request, urllib.error
from pathlib import Path

EXE = __import__("os").path.join(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.abspath(__file__)))), r"SQLBackupRestore.exe")
DATA = Path(os.environ.get("TMPDIR", r"C:\Temp")) / "hsb-disconnect-data"
PORT = 18599; PIN = "135790"
ENV = dict(os.environ, SQLBACKUPRESTORE_DATA=str(DATA), SQLBACKUPRESTORE_BIND="127.0.0.1")

def settings(): return json.loads((DATA / "settings.json").read_text(encoding="utf-8-sig"))
def act(*a):
    out = subprocess.run([EXE, "--device-action", *a], env=ENV, capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=60)
    print("  ", " ".join(a), "->", out.stdout.strip()); return out.returncode, out.stdout.strip()
def login():
    req = urllib.request.Request(f"http://127.0.0.1:{PORT}/api/login", data=json.dumps({"pin": PIN}).encode(), headers={"X-HSB": "1", "Content-Type": "application/json"}, method="POST")
    try: return urllib.request.urlopen(req, timeout=5).status
    except urllib.error.HTTPError as e: return e.code
def serve_and_login():
    srv = subprocess.Popen([EXE, "--serve"], env=ENV, stdout=subprocess.DEVNULL)
    try:
        for _ in range(40):
            time.sleep(0.25)
            try: return login()
            except urllib.error.URLError: continue
        return None
    finally: srv.kill(); srv.wait()

def main():
    shutil.rmtree(DATA, ignore_errors=True); DATA.mkdir(parents=True)
    salt = os.urandom(16)
    (DATA / "settings.json").write_text(json.dumps({"WebEnabled": True, "WebPort": PORT, "PinSalt": base64.b64encode(salt).decode(),
        "PinHash": base64.b64encode(hashlib.pbkdf2_hmac("sha256", PIN.encode(), salt, 100000, 32)).decode(), "BotChats": "111,222", "CloseToTray": True}), encoding="utf-8")
    assert serve_and_login() == 200, "login must work before blocking"
    code, msg = act("web", "127.0.0.1", "block"); assert code == 0 and "diblokir" in msg
    assert settings()["WebBlockedIps"] == "127.0.0.1"
    assert serve_and_login() == 403, "blocked IP must be refused"
    code, msg = act("web", "127.0.0.1", "unblock"); assert code == 0 and "dibuka" in msg
    assert serve_and_login() == 200, "unblocked IP must log in again"
    code, msg = act("telegram", "222", "revoke"); assert code == 0 and settings()["BotChats"] == "111", settings()
    code, msg = act("telegram", "333", "allow"); assert code == 0 and settings()["BotChats"] == "111,333", settings()
    assert act("web", "bukan-ip", "block")[0] == 1 and act("telegram", "abc", "revoke")[0] == 1 and act("web", "127.0.0.1", "hapus")[0] == 1, "invalid input must be rejected"
    shutil.rmtree(DATA, ignore_errors=True)
    print("DISCONNECT OK")

if __name__ == "__main__":
    main()
