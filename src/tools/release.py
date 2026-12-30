"""Prepare (and optionally publish) a SQLBackupRestore release for the in-app updater.

    python tools/release.py            -> build, sign, verify, put files in ..\\RILIS\\v<versi>\\
    python tools/release.py --publish  -> also create the GitHub release and upload the files
                                          (token: env GITHUB_TOKEN or KUNCI-UPDATE/github-token.txt, fine-grained, Contents: read/write on the repo)

Before releasing: raise AppInfo.Version in Core.cs and write CATATAN-RILIS\\v<versi>.txt (shown to users).
"""
import hashlib, json, os, re, shutil, subprocess, sys, urllib.request
from pathlib import Path

SRC = Path(__file__).resolve().parents[1]
APP = SRC.parent
SIGNER = SRC / "_build" / "HsbSign.exe"
KEYDIR = APP / "KUNCI-UPDATE"
CSC = Path(os.environ["WINDIR"]) / r"Microsoft.NET\Framework64\v4.0.30319\csc.exe"
ASSETS = ["SQLBackupRestore-Setup.exe", "SQLBackupRestore-Setup.exe.sig"]

def die(msg): print("GAGAL:", msg); sys.exit(1)

def main():
    core = (SRC / "Core.cs").read_text(encoding="utf-8")
    ver = re.search(r'Version = "([^"]+)"', core).group(1)
    repo = os.environ.get("SBR_UPDATE_REPO") or re.search(r'UpdateRepo = "([^"]*)"', core).group(1)
    notes_file = SRC / "CATATAN-RILIS" / f"v{ver}.txt"
    if not notes_file.exists(): die(f"tulis dulu catatan rilis {notes_file}")
    if not (KEYDIR / "update-private.xml").exists(): die(f"kunci tanda tangan tidak ada di {KEYDIR}")
    if not SIGNER.exists():
        subprocess.run([str(CSC), "/nologo", rf"/out:{SIGNER}", str(SRC / "tools" / "HsbSign.cs")], check=True)
    r = subprocess.run(["cmd", "/c", str(SRC / "build.cmd")], capture_output=True, text=True)
    if r.returncode: die("build gagal\n" + r.stdout + r.stderr)
    out = APP / "RILIS" / f"v{ver}"; shutil.rmtree(out, ignore_errors=True); out.mkdir(parents=True)
    shutil.copy(APP / "SQLBackupRestore-Setup.exe", out)
    subprocess.run([str(SIGNER), "sign", str(out / ASSETS[0]), str(KEYDIR / "update-private.xml")], check=True, capture_output=True)
    v = subprocess.run([str(SIGNER), "verify", str(out / ASSETS[0]), str(KEYDIR / "update-public.xml")], capture_output=True, text=True)
    if v.returncode: die("verifikasi tanda tangan gagal")
    shutil.copy(notes_file, out / "CATATAN-RILIS.txt")
    sha = hashlib.sha256((out / ASSETS[0]).read_bytes()).hexdigest()
    print(f"Rilis v{ver} siap di {out}\n  {ASSETS[0]}  sha256 {sha}\n  {ASSETS[1]}  (tanda tangan VALID)")
    if "--publish" not in sys.argv:
        print(f"\nUnggah manual: github.com/{repo or '<akun>/<repo>'}/releases/new -> tag v{ver} -> lampirkan 2 file di atas -> isi catatan -> Publish release")
        return
    tf = KEYDIR / "github-token.txt"
    token = os.environ.get("GITHUB_TOKEN") or (tf.read_text(encoding="utf-8-sig").strip() if tf.exists() else "")
    if not repo: die("UpdateRepo di Core.cs masih kosong")
    if not token: die(f"token GitHub belum ada: isi {tf} (atau env GITHUB_TOKEN)")
    hdr = {"Authorization": f"Bearer {token}", "Accept": "application/vnd.github+json", "User-Agent": "SQLBackupRestore-release"}
    # follow repo renames/transfers (POSTs are not redirected by GitHub)
    repo = json.load(urllib.request.urlopen(urllib.request.Request(f"https://api.github.com/repos/{repo}", headers=hdr)))["full_name"]
    body = json.dumps({"tag_name": f"v{ver}", "name": f"SQLBackupRestore v{ver}", "body": notes_file.read_text(encoding="utf-8-sig").replace(chr(13), ""),
                       "draft": False, "prerelease": False}).encode()
    req = urllib.request.Request(f"https://api.github.com/repos/{repo}/releases", data=body, headers=hdr, method="POST")
    rel = json.load(urllib.request.urlopen(req))
    up = rel["upload_url"].split("{")[0]
    for name in ASSETS:
        data = (out / name).read_bytes()
        req = urllib.request.Request(f"{up}?name={name}", data=data, method="POST",
                                     headers=dict(hdr, **{"Content-Type": "application/octet-stream"}))
        a = json.load(urllib.request.urlopen(req)); print("  terunggah:", a["browser_download_url"])
    print("Terbit:", rel["html_url"])

if __name__ == "__main__":
    main()
