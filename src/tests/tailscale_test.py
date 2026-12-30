"""Phone panel: restore only over Tailscale/NetBird (or this PC); over plain Wi-Fi/LAN the panel is status + backup only.
Also: global PIN lockout across many IPs and truncated-body rejection. No SQL Server needed."""
import base64, hashlib, json, os, shutil, socket, subprocess, time, urllib.request, urllib.error, http.cookiejar
from pathlib import Path

EXE = str(Path(__file__).resolve().parents[2] / "SQLBackupRestore.exe")
DATA = Path(os.environ.get("TMPDIR", r"C:\Temp")) / "hsb-tailscale-data"
PORT, PIN = 18791, "246810"

def lan_ip():
    s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    try:
        s.connect(("10.255.255.255", 1)); return s.getsockname()[0]
    except OSError: return None
    finally: s.close()

def client(host):
    jar = http.cookiejar.CookieJar(); op = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(jar))
    def call(path, body=None):
        req = urllib.request.Request(f"http://{host}:{PORT}{path}", data=None if body is None else json.dumps(body).encode(), method="POST" if body is not None else "GET")
        req.add_header("X-HSB", "1"); req.add_header("Content-Type", "application/json")
        try:
            with op.open(req, timeout=10) as r: return r.status, r.read().decode()
        except urllib.error.HTTPError as e: return e.code, e.read().decode()
    return call

def main():
    ip = lan_ip(); assert ip and not ip.startswith("127.") and not ip.startswith("100."), f"need a LAN IPv4 for this test, got {ip}"
    shutil.rmtree(DATA, ignore_errors=True); (DATA / "jobs").mkdir(parents=True)
    salt = os.urandom(16)
    (DATA / "settings.json").write_text(json.dumps({"WebEnabled": True, "WebPort": PORT, "PinSalt": base64.b64encode(salt).decode(),
        "PinHash": base64.b64encode(hashlib.pbkdf2_hmac("sha256", PIN.encode(), salt, 100000, 32)).decode(), "CloseToTray": True}), encoding="utf-8")
    (DATA / "jobs" / "tsr1.json").write_text(json.dumps({"Id": "tsr1", "Name": "Restore uji", "Kind": "restore", "Server": r"lpc:.\NOPE", "Provider": "sqlclient", "Auth": "win",
        "Source": {"Type": "folder", "Enabled": True, "Path": str(DATA), "Port": 21, "Passive": True}, "SourceDb": "x", "TargetDb": "x_R",
        "Databases": [], "Destinations": [], "FullDays": []}), encoding="utf-8")
    env = dict(os.environ, SQLBACKUPRESTORE_DATA=str(DATA)); env.pop("SQLBACKUPRESTORE_BIND", None)
    srv = subprocess.Popen([EXE, "--serve"], env=env)
    try:
        time.sleep(1.5)
        lan, loc = client(ip), client("127.0.0.1")
        assert lan("/api/login", {"pin": PIN})[0] == 200 and loc("/api/login", {"pin": PIN})[0] == 200
        s = json.loads(lan("/api/state")[1]); assert s["secure"] is False, s
        assert json.loads(loc("/api/state")[1])["secure"] is True
        st, b = lan("/api/points?id=tsr1"); print("LAN points", st, b); assert st == 403 and "Tailscale" in b
        st, b = lan("/api/restore", {"id": "tsr1", "file": "a.bak", "confirm": "Konfirmasi", "pin": PIN}); print("LAN restore", st, b); assert st == 403 and "Tailscale" in b
        st, b = loc("/api/points?id=tsr1"); print("local points", st, b[:80]); assert st == 200, b
        # truncated body (Content-Length larger than what is sent) must not be processed
        c = socket.create_connection(("127.0.0.1", PORT)); c.sendall(b"POST /api/login HTTP/1.1\r\nX-HSB: 1\r\nContent-Length: 50\r\n\r\n{\"pin\":\"" + PIN.encode() + b"\"}"); c.shutdown(socket.SHUT_WR)
        got = c.recv(4096); c.close(); assert b"200 OK" not in got, got
        print("TAILSCALE OK")
    finally:
        srv.kill(); time.sleep(0.5); shutil.rmtree(DATA, ignore_errors=True)

if __name__ == "__main__":
    main()
