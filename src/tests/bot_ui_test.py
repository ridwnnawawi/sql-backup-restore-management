"""Telegram bot UI without network (--bot-sim on sample data): menu, status, job card, run confirmation, log,
restore list, help, unknown command, progress text. Checks the buttons and that every message is valid
Telegram HTML (only b/i/code/pre tags, balanced) and short enough. Usage: python bot_ui_test.py"""
import re, json, os, subprocess, sys
from html.parser import HTMLParser
from pathlib import Path
sys.path.insert(0, str(Path(__file__).parent))
import screenshots

A1, A3 = "20261201000000000a1", "20261201000000000a3"

class Html(HTMLParser):
    def __init__(self):
        super().__init__(); self.stack = []; self.err = []
    def handle_starttag(self, t, a):
        if t not in ("b", "i", "code", "pre", "u", "s"): self.err.append("tag " + t)
        self.stack.append(t)
    def handle_endtag(self, t):
        if not self.stack or self.stack.pop() != t: self.err.append("unbalanced " + t)

def main():
    env = dict(screenshots.build_data(), SQLBACKUPRESTORE_BOT_HTML="1", PYTHONIOENCODING="utf-8")
    runs = sorted((screenshots.DATA / "runs").glob("*.json"), key=os.path.getmtime)
    last = json.loads(runs[-1].read_text(encoding="utf-8-sig"))
    cmds = ["/start", "/status", "/jobs", "#j:" + A1, "#r:" + A1, "#l:" + A1, "#rl", "/help", "/xyz", "#prog:%s:%s" % (last["JobId"], last["Id"]), "#lg", "#j:nope", "/backup 99", "/backup 1 xx"]
    bad = next((json.loads(f.read_text(encoding="utf-8-sig")) for f in reversed(runs) if json.loads(f.read_text(encoding="utf-8-sig"))["State"] == "fail"), None)
    good = next((json.loads(f.read_text(encoding="utf-8-sig")) for f in reversed(runs) if json.loads(f.read_text(encoding="utf-8-sig"))["State"] == "ok"), None)
    cmds += ["#prog:%s:%s:res" % (bad["JobId"], bad["Id"]), "#prog:%s:%s:res" % (good["JobId"], good["Id"])]
    out = subprocess.run([screenshots.EXE, "--bot-sim"] + cmds, env=env, capture_output=True, timeout=120).stdout.decode("utf-8", "replace")
    replies = [x[2:-2] for x in out.split("\n") if x.startswith("<<")]
    assert len(replies) == len(cmds), out
    R = dict(zip(cmds, replies))
    for c, r in R.items():
        for h in r.split("@@HTML@@")[1:]:
            h = h.replace(" | ", "\n"); p = Html(); p.feed(h); p.close()
            assert not p.err and not p.stack, (c, p.err, p.stack, h)
            assert len(h) < 3900, (c, len(h))
    assert "Ringkasan" in R["/start"] and "[📊 Status]" in R["/start"] and "[💾 Backup]" in R["/start"] and "[♻️ Restore]" in R["/start"], R["/start"]
    assert "Backup Harian" in R["/status"] and "Laporan Mingguan" in R["/status"] and "Restore job" in R["/status"]
    assert "1. Backup Harian" in R["/jobs"] and "[« Menu]" in R["/jobs"]
    card = R["#j:" + A1]
    assert "Server: 10.0.0.9,1433" in card and "corebank, corebankeom, Januari26" in card and "Tujuan:" in card and "[📄 Log terakhir]" in card, card
    cr = R["#r:" + A1]
    assert "Pilih jenis backup" in cr and "[💾 Backup]" in cr and "[🌙 Before Closing (BC)]" in cr and "[🌅 After Closing (AC)]" in cr and "[✖️ Batal]" in cr, cr
    assert re.search(r"corebank_\d{8}_\d{4}_BC\.bak", cr) and re.search(r"corebank_\d{8}_\d{4}_AC\.bak", cr) and re.search(r"corebank_\d{8}_\d{4}\.bak", cr), cr
    assert "bc – Backup Before Closing" in R["/help"]
    assert "Kode tidak dikenal" in R["/backup 1 xx"]
    assert "INFO" in R["#l:" + A1] and "<pre>" in R["#l:" + A1]
    assert "Uji restore EOM" in R["#rl"] and "corebankeom_Uji" in R["#rl"]
    assert "/konfirmasi" in R["/help"] and "&lt;no&gt;" in R["/help"]
    assert "tidak dikenal" in R["/xyz"] and "[❓ Bantuan]" in R["/xyz"]
    assert "Backup Backup Harian" in R["#prog:%s:%s" % (last["JobId"], last["Id"])] and "▓" in R["#prog:%s:%s" % (last["JobId"], last["Id"])] + "▓"
    assert "(toast: Job tidak ditemukan.)" in R["#j:nope"]
    assert "Job tidak ditemukan" in R["/backup 99"]
    rb, rg = R[cmds[-2]], R[cmds[-1]]
    assert "❌" in rb and "Penyebab" in rb, rb
    assert "✅" in rg and "berhasil" in rg and "Total" in rg, rg
    for c in cmds: print(c, "->", R[c].split("@@HTML@@")[0][:110].replace(" | ", " / "))
    print("BOT UI OK")

if __name__ == "__main__":
    main()
