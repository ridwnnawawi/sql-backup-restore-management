"""Akses dari HP -> Perangkat terhubung: web logins (phone + laptop) and Telegram chats show up,
logout removes the device, and the dialogs render. No SQL needed. Usage: python devices_test.py [outdir]"""
import base64, hashlib, http.cookiejar, json, os, shutil, subprocess, sys, time, urllib.request
from pathlib import Path

EXE = __import__("os").path.join(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.abspath(__file__)))), r"SQLBackupRestore.exe")
DATA = Path(os.environ.get("TMPDIR", r"C:\Temp")) / "hsb-devices-data"
OUT = Path(sys.argv[1] if len(sys.argv) > 1 else DATA / "shots")
PORT, PIN = 18597, "246810"
PHONE = "Mozilla/5.0 (Linux; Android 14; SM-A546E Build/UP1A) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Mobile Safari/537.36"
LAPTOP = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36 Edg/131.0"


def session(ua):
    jar = http.cookiejar.CookieJar(); op = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(jar))
    def call(path, body=None):
        req = urllib.request.Request(f"http://127.0.0.1:{PORT}" + path, data=None if body is None else json.dumps(body).encode(), method="POST" if body is not None else "GET")
        req.add_header("X-HSB", "1"); req.add_header("Content-Type", "application/json"); req.add_header("User-Agent", ua)
        with op.open(req, timeout=10) as r: return r.status
    return call


def main():
    shutil.rmtree(DATA, ignore_errors=True)
    for d in ("jobs", "runs", "logs"): (DATA / d).mkdir(parents=True)
    OUT.mkdir(parents=True, exist_ok=True)
    salt = os.urandom(16)
    (DATA / "settings.json").write_text(json.dumps({"WebEnabled": True, "WebPort": PORT, "PinSalt": base64.b64encode(salt).decode(),
        "PinHash": base64.b64encode(hashlib.pbkdf2_hmac("sha256", PIN.encode(), salt, 100000, 32)).decode(),
        "BotEnabled": False, "BotChats": "123456789", "CloseToTray": True}), encoding="utf-8")
    env = dict(os.environ, SQLBACKUPRESTORE_DATA=str(DATA), SQLBACKUPRESTORE_SHOT_WAIT="4000")
    p = subprocess.Popen([EXE, "--shot-remote", str(OUT / "d-remote.png")], env=env, stdout=subprocess.PIPE, text=True, encoding="cp1252", errors="replace")
    time.sleep(1.2)
    phone, laptop = session(PHONE), session(LAPTOP)
    assert phone("/api/login", {"pin": PIN}) == 200 and phone("/api/state") == 200
    assert laptop("/api/login", {"pin": PIN}) == 200
    assert laptop("/api/logout", {}) == 200, "logout"
    out, _ = p.communicate(timeout=60)
    print(out)
    dev = [l.split("|") for l in out.splitlines() if l.startswith("DEVICE|")]
    web = [d for d in dev if d[1] == "Panel web"]
    assert len(web) == 1, f"phone only (laptop logged out): {web}"
    assert web[0][2] == "HP Android SM-A546E · Chrome" and web[0][3].startswith("127.0.0.1") and web[0][4] == "True", web[0]
    assert any(d[1] == "Telegram" and d[2].startswith("Simulasi") for d in dev), "bot chat listed"
    assert (OUT / "d-remote.png").exists() and (OUT / "d-remote-settings.png").exists()
    print("OK devices_test", OUT)


if __name__ == "__main__":
    try: main()
    finally: shutil.rmtree(DATA / "jobs", ignore_errors=True)
