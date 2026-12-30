// SQLBackupRestore - mobile web panel (served on the LAN by RemoteService)
namespace SQLBackupRestore
{
    public static class WebPage
    {
        // Halaman dengan warna tema dan nama kantor dari Pengaturan (dibaca tiap kali halaman diminta).
        public static string Render()
        {
            var st = Store.Settings(); var side = Palette.Side(st.Accent); var light = Palette.Light(st.Accent);
            var org = System.Net.WebUtility.HtmlEncode((st.OrgName ?? "").Trim());
            return Html.Replace("--g:#1B4D3E;--g2:#24614F;--gold:#3BAA78;", "--g:" + side[0] + ";--g2:" + side[1] + ";--gold:" + light[0] + ";")
                .Replace("content=\"#1B4D3E\"", "content=\"" + side[0] + "\"")
                .Replace("Panel backup dari HP</div>", (org.Length > 0 ? org + " · " : "") + "Panel backup dari HP</div>");
        }
        public static string Manifest()
        {
            var c = Palette.Side(Store.Settings().Accent)[0];
            return "{\"name\":\"SQL Backup And Restore Management\",\"short_name\":\"SQL Backup\",\"display\":\"standalone\",\"background_color\":\"" + c + "\",\"theme_color\":\"" + c + "\",\"start_url\":\"/\"}";
        }
        public const string Html = @"<!doctype html>
<html lang=""id""><head><meta charset=""utf-8"">
<meta name=""viewport"" content=""width=device-width,initial-scale=1,viewport-fit=cover"">
<meta name=""theme-color"" content=""#1B4D3E""><link rel=""manifest"" href=""/manifest.json"">
<title>SQL Backup And Restore Management</title>
<style>
:root{--g:#1B4D3E;--g2:#24614F;--gold:#3BAA78;--bg:#F4F7F5;--ink:#1E2B27;--mut:#6A7A75;--line:#DFE8E3;--ok:#2E8B57;--bad:#C0392B;--warn:#C7820C}
*{box-sizing:border-box;-webkit-tap-highlight-color:transparent}
body{margin:0;font:15px/1.45 -apple-system,Segoe UI,Roboto,sans-serif;background:var(--bg);color:var(--ink)}
header{background:var(--g);color:#fff;padding:18px 18px 22px;padding-top:max(18px,env(safe-area-inset-top))}
header .row{display:flex;align-items:center;gap:12px}
.logo{width:40px;height:40px;border-radius:12px;background:#fff;display:grid;place-items:center;font-weight:800;color:var(--g)}
h1{font-size:19px;margin:0}.sub{opacity:.75;font-size:13px}
main{padding:14px;max-width:640px;margin:-12px auto 0}
.card{background:#fff;border:1px solid var(--line);border-radius:16px;padding:16px;margin-bottom:12px;box-shadow:0 1px 2px rgba(0,0,0,.04)}
.job h2{font-size:16px;margin:0 0 2px}.meta{color:var(--mut);font-size:13px}
.last{display:flex;align-items:center;gap:8px;margin:10px 0 12px;font-size:13px}
.pill{padding:2px 10px;border-radius:99px;font-size:12px;font-weight:600;color:#fff;background:var(--mut)}
.ok{background:var(--ok)}.fail,.partial,.lost{background:var(--bad)}.warn{background:var(--warn)}.run{background:var(--g2)}
.btns{display:flex;gap:8px;flex-wrap:wrap}
button{font:inherit;border:0;border-radius:12px;padding:11px 16px;font-weight:600;cursor:pointer}
.pri{background:var(--g);color:#fff;flex:1}.sec{background:#EAF1EE;color:var(--g)}
button:disabled{opacity:.5}
.sect{font-size:12px;font-weight:700;letter-spacing:.06em;color:var(--mut);margin:18px 4px 8px}
.run-row{display:flex;justify-content:space-between;gap:10px;padding:11px 2px;border-bottom:1px solid var(--line);cursor:pointer}
.run-row:last-child{border:0}.run-row b{font-size:14px}
.login{max-width:360px;margin:40px auto;text-align:center}
input{font:inherit;width:100%;padding:13px 14px;border:1px solid var(--line);border-radius:12px;margin:14px 0;text-align:center;font-size:22px;letter-spacing:.3em}
.err{color:var(--bad);min-height:20px;font-size:14px}
#modal,#rmodal{position:fixed;inset:0;background:rgba(0,0,0,.45);display:none;align-items:flex-end}
#modal .sheet,#rmodal .sheet{background:#fff;width:100%;max-height:82vh;border-radius:18px 18px 0 0;padding:16px;display:flex;flex-direction:column}
.danger{background:var(--bad);color:#fff;width:100%}
.pt{display:flex;justify-content:space-between;gap:10px;padding:11px 10px;border:1px solid var(--line);border-radius:12px;margin:6px 0;cursor:pointer}
.pt.sel{border-color:var(--g);background:#EAF1EE}.pt b{font-size:14px}
.warnbox{background:#FBEDEB;color:var(--bad);border-radius:12px;padding:10px 12px;font-size:13px;margin:10px 0}
.okbox{background:#EAF1EE;color:var(--g);border-radius:12px;padding:10px 12px;font-size:13px;margin:10px 0}
#rlist{overflow:auto;flex:1;margin:8px 0}
.sheet input.txt{letter-spacing:normal;font-size:16px;margin:6px 0;text-align:left}
pre{white-space:pre-wrap;font:12px/1.5 Consolas,monospace;overflow:auto;flex:1;background:#F7F9F8;border-radius:10px;padding:10px;margin:10px 0}
.toast{position:fixed;left:50%;bottom:24px;transform:translateX(-50%);background:var(--ink);color:#fff;padding:10px 16px;border-radius:12px;display:none;max-width:90%}
</style></head><body>
<header><div class=""row""><div class=""logo"">S</div><div><h1>SQL Backup &amp; Restore</h1><div class=""sub"" id=""host"">Panel backup dari HP</div></div></div></header>
<main id=""app""></main>
<div id=""modal"" onclick=""if(event.target==this)closeLog()""><div class=""sheet""><b id=""mt""></b><pre id=""ml""></pre><button class=""sec"" onclick=""closeLog()"">Tutup</button></div></div>
<div id=""rmodal"" onclick=""if(event.target==this)closeR()""><div class=""sheet""><b id=""rt""></b><div class=""meta"" id=""rsub""></div><div id=""rlist""></div><div id=""rconf""></div><button class=""sec"" onclick=""closeR()"">Batal</button></div></div>
<div class=""toast"" id=""toast""></div>
<script>
const $=s=>document.querySelector(s);let timer=null,openRun=null;const R={};let rj=null,rf=null;
function esc(s){return String(s==null?'':s).replace(/[&<>""']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','""':'&quot;',""'"":'&#39;'}[c]))}
function toast(t){const e=$('#toast');e.textContent=t;e.style.display='block';clearTimeout(e._t);e._t=setTimeout(()=>e.style.display='none',3500)}
async function api(p,body){const r=await fetch(p,{method:body?'POST':'GET',headers:{'X-HSB':'1','Content-Type':'application/json'},body:body?JSON.stringify(body):undefined,credentials:'same-origin'});
 if(r.status==401){showLogin();throw new Error('login')}return r.json()}
function when(s){if(!s)return'';const d=new Date(s);return d.toLocaleDateString('id-ID',{day:'2-digit',month:'short'})+' '+d.toLocaleTimeString('id-ID',{hour:'2-digit',minute:'2-digit'})}
function showLogin(msg){clearInterval(timer);$('#app').innerHTML='<div class=""card login""><h2>Masukkan PIN</h2><div class=""meta"">PIN diatur di aplikasi desktop · Pengaturan → Akses dari HP</div><input id=""pin"" type=""password"" inputmode=""numeric"" autocomplete=""current-password"" maxlength=""12""><div class=""err"" id=""err"">'+esc(msg||'')+'</div><button class=""pri"" style=""width:100%"" onclick=""login()"">Masuk</button></div>';
 $('#pin').focus();$('#pin').onkeydown=e=>{if(e.key=='Enter')login()}}
async function login(){try{const r=await fetch('/api/login',{method:'POST',headers:{'X-HSB':'1','Content-Type':'application/json'},body:JSON.stringify({pin:$('#pin').value})});const j=await r.json();
 if(!r.ok){$('#err').textContent=j.error||'Gagal';return}clearInterval(timer);if(await load())timer=setInterval(load,5000)}catch(e){$('#err').textContent='Tidak terhubung ke PC backup.'}}
async function load(){let s;try{s=await api('/api/state')}catch(e){return false}
 $('#host').textContent='PC '+s.host+' · '+s.jobs.length+' job backup';
 let h='';if(!s.jobs.length)h+='<div class=""card meta"">Belum ada job backup. Buat job di aplikasi desktop.</div>';
 for(const j of s.jobs){const l=j.last;const busy=l&&l.state=='run';
  h+='<div class=""card job""><h2>'+esc(j.name)+'</h2><div class=""meta"">'+esc(j.server)+' · '+esc(j.dbs)+'</div><div class=""meta"">Jadwal: '+esc(j.sched)+'</div>';
  h+='<div class=""last"">'+(l?'<span class=""pill '+esc(l.state)+'"">'+esc(l.stateName)+'</span><span class=""meta"">'+esc(l.type)+' · '+when(l.start)+' · '+esc(l.size)+'</span>':'<span class=""meta"">Belum pernah dijalankan</span>')+'</div>';
  h+='<div class=""btns""><button class=""pri"" '+(busy?'disabled':'')+' onclick=""run(\''+j.id+'\',\'full\',this)"">'+(busy?'Sedang berjalan…':'Backup sekarang')+'</button>';
  h+='</div></div>'}
 if(s.restores&&s.restores.length){h+='<div class=""sect"">RESTORE</div>';
  for(const j of s.restores){const l=j.last;const busy=l&&l.state=='run';
   h+='<div class=""card job""><h2>'+esc(j.name)+'</h2><div class=""meta"">Tujuan: <b>'+esc(j.target)+'</b> @ '+esc(j.server)+(j.overwrite?' · <span style=""color:var(--bad)"">TIMPA</span>':' · database baru')+'</div><div class=""meta"">Sumber: '+esc(j.source)+'</div>';
   h+='<div class=""last"">'+(l?'<span class=""pill '+esc(l.state)+'"">'+esc(l.stateName)+'</span><span class=""meta"">'+when(l.start)+' · '+esc(l.trigger)+'</span>':'<span class=""meta"">Belum pernah dijalankan</span>')+'</div>';
   h+=s.secure?'<div class=""btns""><button class=""pri"" '+(busy?'disabled':'')+' onclick=""openR(\''+j.id+'\')"">'+(busy?'Sedang berjalan…':'Pilih file &amp; restore')+'</button></div></div>':'<div class=""meta"">🔒 Restore dari HP hanya lewat Tailscale/NetBird (VPN terenkripsi).</div></div>';
   R[j.id]=j}}
 h+='<div class=""sect"">RIWAYAT TERBARU</div><div class=""card"">';
 if(!s.runs.length)h+='<div class=""meta"">Belum ada riwayat.</div>';
 for(const r of s.runs)h+='<div class=""run-row"" onclick=""showLog(\''+r.id+'\',\''+esc(r.job).replace(/'/g,'')+'\')""><div><b>'+esc(r.job)+'</b><div class=""meta"">'+esc(r.type)+' · '+when(r.start)+' · '+esc(r.trigger)+'</div></div><div style=""text-align:right""><span class=""pill '+esc(r.state)+'"">'+esc(r.stateName)+'</span><div class=""meta"">'+esc(r.size)+'</div></div></div>';
 h+='</div><div style=""text-align:center;margin:18px 0""><button class=""sec"" onclick=""logout()"">Keluar</button></div>';
 $('#app').innerHTML=h;if(openRun)refreshLog();return true}
async function run(id,type,b){if(!confirm('Jalankan backup '+type.toUpperCase()+' sekarang?'))return;b.disabled=true;const r=await api('/api/run',{id,type});
 toast(r.ok?'Backup dimulai. Status diperbarui otomatis.':(r.error||'Gagal'));setTimeout(load,1200)}
async function showLog(id,name){openRun=id;$('#mt').textContent=name;$('#ml').textContent='Memuat…';$('#modal').style.display='flex';refreshLog()}
async function refreshLog(){const r=await api('/api/log?id='+encodeURIComponent(openRun));$('#ml').textContent=r.log||r.error||'(kosong)';const p=$('#ml');p.scrollTop=p.scrollHeight}
function closeLog(){openRun=null;$('#modal').style.display='none'}
async function openR(id){rj=R[id];rf=null;$('#rt').textContent='Restore · '+rj.name;$('#rsub').textContent='Pilih file backup'+(rj.sourceDb?' database '+rj.sourceDb:'')+' · '+rj.source;
 $('#rconf').innerHTML='';$('#rlist').innerHTML='<div class=""meta"">Membaca file backup…</div>';$('#rmodal').style.display='flex';
 const r=await api('/api/points?id='+encodeURIComponent(id));if(r.error){$('#rlist').innerHTML='<div class=""warnbox"">'+esc(r.error)+'</div>';return}
 if(!r.points.length){$('#rlist').innerHTML='<div class=""meta"">Tidak ada file backup di sumber.</div>';return}
 let h='';r.points.forEach((p,i)=>{h+='<div class=""pt"" data-i=""'+i+'"" onclick=""pickR('+i+')""><div><b>'+when(p.time)+'</b><div class=""meta"">'+esc(p.db)+' · '+esc(p.kind)+(p.enc?' · terenkripsi':'')+(p.foreign?' · aplikasi lain':'')+'</div></div><div class=""meta"" style=""text-align:right"">'+esc(p.size)+'</div></div>'});
 $('#rlist').innerHTML=h;$('#rlist')._p=r.points}
function pickR(i){rf=$('#rlist')._p[i];document.querySelectorAll('.pt').forEach(e=>e.classList.toggle('sel',e.dataset.i==i));
 const d=new Date(rf.time).toLocaleString('id-ID',{dateStyle:'full',timeStyle:'short'});
 $('#rconf').innerHTML=(rj.overwrite?'<div class=""warnbox"">Database <b>'+esc(rj.target)+'</b> di '+esc(rj.server)+' akan DITIMPA dengan backup '+esc(d)+'.'+(rj.safety?' Backup pengaman dibuat lebih dahulu.':' TIDAK ada backup pengaman!')+'</div>':'<div class=""okbox"">Dipulihkan ke database baru <b>'+esc(rj.target)+'</b> di '+esc(rj.server)+' · backup '+esc(d)+'</div>')
  +'<input class=""txt"" id=""rc"" placeholder=""Ketik: Konfirmasi"" autocomplete=""off""><input class=""txt"" id=""rp"" type=""password"" inputmode=""numeric"" placeholder=""PIN"" autocomplete=""current-password""><div class=""err"" id=""rerr""></div><button class=""danger"" id=""rgo"" onclick=""goR()"">Restore sekarang</button>';
 $('#rc').focus()}
async function goR(){if(!rf)return;$('#rgo').disabled=true;$('#rerr').textContent='';
 const r=await api('/api/restore',{id:rj.id,file:rf.file,confirm:$('#rc').value,pin:$('#rp').value});
 if(!r.ok){$('#rerr').textContent=r.error||'Gagal';$('#rgo').disabled=false;return}
 closeR();toast('Restore dimulai. Buka riwayat untuk melihat log.');setTimeout(load,1200)}
function closeR(){$('#rmodal').style.display='none';rj=rf=null}
async function logout(){await api('/api/logout',{});showLogin()}
load().then(ok=>{if(ok)timer=setInterval(load,5000)});
</script></body></html>";
    }
}
