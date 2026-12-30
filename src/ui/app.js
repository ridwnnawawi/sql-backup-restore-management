// SQLBackupRestore modern UI. Talks to the C# host through chrome.webview (typed commands only).
// Without the host (opened in a normal browser) it runs on built-in sample data for design review.
'use strict';
(function () {
  const $ = s => document.querySelector(s);
  const $$ = s => Array.from(document.querySelectorAll(s));
  const esc = v => String(v == null ? '' : v).replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const ic = (id, cls) => `<svg class="i ${cls || ''}"><use href="#i-${id}"/></svg>`;
  window.__errs = [];
  window.addEventListener('error', e => window.__errs.push(String(e.message)));

  /* ---------------- bridge ---------------- */
  const host = window.chrome && window.chrome.webview;
  let seq = 0; const pending = {};
  let onState = () => {};
  function call(cmd, args) {
    return new Promise((resolve, reject) => {
      const id = 'm' + (++seq);
      pending[id] = { resolve, reject };
      (host || demo).postMessage({ id, cmd, args: args || {} });
    });
  }
  function receive(m) {
    if (!m) return;
    if (m.type === 'reply') { const p = pending[m.id]; if (!p) return; delete pending[m.id]; m.ok ? p.resolve(m.data) : p.reject(new Error(m.error || 'Gagal')); }
    else if (m.type === 'state') onState(m.data);
    else if (m.type === 'dialogs') renderDialogs(m.list || []);
  }
  if (host) host.addEventListener('message', e => receive(e.data));

  /* ---------------- render ---------------- */
  let S = null, filter = 'all', lastLive = false;
  const memo = {};
  const changed = (k, v) => { const j = JSON.stringify(v); if (memo[k] === j) return false; memo[k] = j; return true; };

  function applyTheme(t) {
    const dark = t === 'dark' || (t === 'system' && matchMedia('(prefers-color-scheme: dark)').matches);
    document.documentElement.classList.toggle('dark', dark);
    $$('#themeSeg button').forEach(b => b.setAttribute('aria-pressed', String(b.dataset.theme === t)));
  }
  matchMedia('(prefers-color-scheme: dark)').addEventListener('change', () => S && applyTheme(S.app.theme));
  // Warna tema dari Pengaturan: token --brand* untuk mode terang dan gelap (urutan: brand, hover, soft, soft-on, on).
  // hanya untuk mode contoh di browser (tanpa aplikasi); aplikasi mengirim palet dari Palette (Core.cs)
  const DEMO_PALETTE = {
    hijau: { light: ['#006853', '#005543', '#E3F1EC', '#00513F', '#FFFFFF'], dark: ['#3FBF9A', '#5ED1AE', '#0F3A2F', '#A9EBD5', '#032B21'], side: ['#1B4D3E'] },
    biru: { light: ['#1D5B9E', '#174C84', '#E5EEF8', '#16477C', '#FFFFFF'], dark: ['#6FA8E8', '#93BFF0', '#132F4F', '#C4DBF6', '#0A2340'], side: ['#1B3A5C'] },
    merah: { light: ['#B42318', '#912018', '#FDECEA', '#8A1C13', '#FFFFFF'], dark: ['#F97066', '#FDA29B', '#3D1411', '#FECDCA', '#3A0A06'], side: ['#5C1D18'] },
    oranye: { light: ['#B54708', '#93370D', '#FEF0E6', '#8A3A0B', '#FFFFFF'], dark: ['#F5A05A', '#F8B57A', '#3B2410', '#FED7AA', '#3A1A04'], side: ['#5C3216'] },
    ungu: { light: ['#6941C6', '#53389E', '#F1ECFB', '#4A2F8F', '#FFFFFF'], dark: ['#A78BFA', '#C4B5FD', '#2A1E4A', '#DDD6FE', '#1E1240'], side: ['#3B2A6B'] },
    grafit: { light: ['#344054', '#1D2939', '#EEF1F5', '#263042', '#FFFFFF'], dark: ['#98A2B3', '#B8C0CC', '#222B38', '#D0D5DD', '#101828'], side: ['#263042'] },
  };
  const TOKENS = ['--brand', '--brand-hover', '--brand-soft', '--brand-soft-on', '--brand-on'];
  let accentSheet = null;
  function applyAccent(id, pal) {
    if (!pal || !pal.light) return;
    $$('#accentSeg button').forEach(b => b.setAttribute('aria-checked', String(b.dataset.accent === id)));
    if (!accentSheet) { accentSheet = new CSSStyleSheet(); document.adoptedStyleSheets = [...document.adoptedStyleSheets, accentSheet]; }
    const block = (sel, v) => `${sel}{${TOKENS.map((t, i) => `${t}:${v[i]}`).join(';')};--ring:${v[0]};--sidebar-active:${v[2]};--sidebar-active-fg:${v[3]}}`;
    accentSheet.replaceSync(block(':root', pal.light) + block('.dark', pal.dark) + `.side-brand{--sidebar:${pal.side[0]}}.dark.side-brand{--sidebar:${pal.side[0]}}`);
  }

  function renderJobs(jobs, curId) {
    if (!changed('jobs', [jobs, curId])) return;
    const b = jobs.filter(j => j.kind === 'backup'), r = jobs.filter(j => j.kind === 'restore');
    const item = j => `<button class="job" data-job="${esc(j.id)}" ${j.id === curId ? 'aria-current="true"' : ''} title="${esc(j.name)}"><span class="dot ${esc(j.state)}"></span><span class="tx"><div class="jn">${esc(j.name)}</div><div class="jd">${esc(j.detail)}</div></span></button>`;
    $('#joblist').innerHTML = `<div class="side-label"><span>Backup job</span><span>${b.length}</span></div>${b.map(item).join('')}` +
      `<div class="side-label"><span>Restore job</span><span>${r.length}</span></div>${r.map(item).join('')}`;
  }
  const toneTag = { ok: 'ok', warn: 'warn', bad: 'warn', off: 'off' };
  function renderSteps(c) {
    if (!changed('steps', c.steps)) return;
    $('#steps').innerHTML = c.steps.map(s => `<button class="row" data-step="${s.i}"><span class="ic">${ic(s.icon, 's18')}</span><span class="k">${esc(s.title)}</span><span class="v" title="${esc(s.summary)}">${esc(s.summary)}</span>` +
      `${s.badge ? `<span class="tag ${toneTag[s.tone] || 'ok'}${s.tone === 'bad' ? ' bad' : ''}">${esc(s.badge)}</span>` : '<span></span>'}${ic('chev', 'chev')}</button>`).join('');
  }
  function renderRuns(c) {
    if (!changed('runs', [c.runs, filter])) return;
    const out = []; let day = null;
    for (const r of c.runs) {
      if (filter === 'bad' && !r.bad) continue;
      if (filter === 'phone' && !r.phone) continue;
      if (r.day !== day) { day = r.day; out.push(`<div class="day">${esc(day)}</div>`); }
      const g = r.state === 'ok' ? ic('check') : r.state === 'warn' ? ic('alert') : r.state === 'run' ? '<span class="spinner"></span>' : ic('x');
      out.push(`<button class="run" data-run="${esc(r.id)}" title="Buka log"><span class="st ${r.state === 'run' ? 'running' : esc(r.state)}">${g}</span><span class="stack"><span class="a">${esc(r.title)}</span><span class="b ${r.state === 'fail' ? 'bad' : ''}">${esc(r.line)}</span></span><span class="s num">${esc(r.time)}<br>${esc(r.size)}</span></button>`);
    }
    $('#runs').innerHTML = out.join('') || `<div class="day">${c.runs.length ? 'Tidak ada run yang cocok' : 'Belum ada riwayat'}</div>`;
  }
  function renderLive(l) {
    const box = $('#live');
    if (!l) { box.classList.remove('on'); return; }
    box.classList.add('on');
    $('#liveTitle').textContent = l.title;
    $('#pct').textContent = l.pct >= 0 ? l.pct + '%' : (l.since || '');
    $('#step').textContent = l.step;
    $('#bar').classList.toggle('ind', l.pct < 0);
    $('#barfill').style.width = l.pct >= 0 ? Math.max(2, l.pct) + '%' : '';
    const w = $('#liveWarn');
    w.hidden = !(l.errors || l.warnings);
    w.textContent = (l.errors ? l.errors + ' kesalahan' : '') + (l.errors && l.warnings ? ' · ' : '') + (l.warnings ? l.warnings + ' peringatan' : '') + ' sejauh ini · klik run di riwayat untuk melihat log';
  }
  function render(st) {
    const first = !S; S = st;
    const a = st.app, c = st.current;
    applyTheme(a.theme);
    applyAccent(a.accent, a.palette);
    $('#org').textContent = a.org || '';
    $('#org').hidden = !a.org;
    const on = $('#orgName'); if (on && document.activeElement !== on) on.value = a.org || '';
    $('#ver').textContent = 'v' + a.version;
    $('#updBadge').hidden = !a.update;
    renderJobs(st.jobs, c && c.id);
    $('#head').hidden = $('#scroll').hidden = $('#hist').hidden = !c;
    $('#empty').hidden = !!c;
    if (c) {
      $('#chip').textContent = c.kind === 'restore' ? 'RESTORE JOB' : 'BACKUP JOB';
      $('#mode').textContent = c.mode;
      $('#jobTitle').textContent = c.name;
      $('#server').textContent = c.server;
      $('#last').textContent = c.last;
      $('#lastIc').innerHTML = `<use href="#i-${c.lastState === 'ok' ? 'check' : c.lastState === 'idle' ? 'clock' : c.lastState === 'run' ? 'refresh' : 'alert'}"/>`;
      $('#lastIc').setAttribute('class', 'i ' + (c.lastState === 'ok' ? 'tone-ok' : c.lastState === 'warn' ? 'tone-warn' : c.lastState === 'fail' ? 'tone-bad' : ''));
      $('#nextWrap').hidden = !c.next; $('#next').textContent = c.next;
      $('#runLabel').textContent = c.runLabel;
      $('#runBtn').disabled = c.busy;
      $('#restoreLabel').textContent = c.restoreLabel;
      $('#stepsTitle').textContent = c.kind === 'restore' ? 'Langkah restore job' : 'Konfigurasi backup job';
      renderSteps(c); renderRuns(c);
    }
    renderLive(st.live);
    if (lastLive && !st.live && !first) toast(a.status);
    lastLive = !!st.live;
    $('#statusText').textContent = a.status;
    $('#statusDot').className = 'live-dot' + (st.live ? ' busy' : '');
    $('#sbWeb span').textContent = a.web ? 'Panel web :' + a.port : 'Panel web mati';
    $('#sbBot span').textContent = a.bot ? 'Bot Telegram aktif' : 'Bot Telegram mati';
    $('#sbDev span').textContent = a.devices + ' perangkat terhubung';
    $('#optUpdV').textContent = 'Terpasang v' + a.version + (a.update ? ' · versi baru v' + a.update + ' siap dipasang' : ' · klik untuk cek versi terbaru') + (a.autoUpdate ? '' : ' · cek otomatis mati');
    $('#optUpdT').className = a.update ? 'tag warn' : ''; $('#optUpdT').textContent = a.update ? 'v' + a.update + ' tersedia' : '';
    $('#optRemV').textContent = (a.web ? 'Panel web aktif (port ' + a.port + ')' : 'Panel web mati') + ' · ' + (a.bot ? 'Bot Telegram aktif' : 'Bot Telegram mati');
    $('#optRemT').className = a.devices ? 'tag ok' : ''; $('#optRemT').textContent = a.devices ? a.devices + ' perangkat' : '';
  }
  onState = render;

  /* ---------------- toast ---------------- */
  let toastTimer;
  function toast(t, bad) {
    if (!t) return;
    $('#toastText').textContent = t;
    $('#toast').classList.toggle('bad', !!bad);
    $('#toast').classList.add('show');
    clearTimeout(toastTimer); toastTimer = setTimeout(() => $('#toast').classList.remove('show'), 3600);
  }
  const fail = e => toast(e && e.message ? e.message : String(e), true);

  /* ---------------- dialogs ---------------- */
  let lastFocus = null, devTimer = null;
  function openDlg(id) {
    lastFocus = document.activeElement;
    const o = $(id); o.classList.add('open');
    setTimeout(() => { const f = o.querySelector('.db button, .db input'); if (f) f.focus(); }, 40);
  }
  function closeDlg(o) {
    o.classList.remove('open');
    if (o.id === 'dlgRemote') clearInterval(devTimer);
    if (lastFocus) lastFocus.focus();
  }
  $$('.overlay').forEach(o => o.addEventListener('mousedown', e => { if (e.target === o) closeDlg(o); }));
  $$('[data-close]').forEach(b => b.addEventListener('click', () => closeDlg(b.closest('.overlay'))));
  // keep Tab inside an open dialog
  document.addEventListener('keydown', e => {
    const hd = topDlg();
    if (hd) {
      if (e.key === 'Escape') { e.preventDefault(); clearTimeout(syncTimer); dlgSend(hd, 'cancel'); return; }
      if (e.key === 'Enter' && e.target.tagName === 'INPUT' && e.target.type !== 'checkbox' && !e.target.list && hd.el.contains(e.target)) { e.preventDefault(); clearTimeout(syncTimer); dlgSend(hd, 'ok'); return; }
      if (e.key === 'Tab') {
        const f = Array.from(hd.el.querySelectorAll('button,input,select,textarea')).filter(x => !x.disabled && x.offsetParent);
        if (f.length && e.shiftKey && document.activeElement === f[0]) { f[f.length - 1].focus(); e.preventDefault(); }
        else if (f.length && !e.shiftKey && document.activeElement === f[f.length - 1]) { f[0].focus(); e.preventDefault(); }
        else if (!hd.el.contains(document.activeElement) && f.length) { f[0].focus(); e.preventDefault(); }
      }
      if (e.key === 'F5' || e.key === 'F1') e.preventDefault();
      return;
    }
    const o = document.querySelector('.overlay.open');
    if (e.key === 'Escape' && o) { closeDlg(o); e.preventDefault(); return; }
    if (e.key === 'Tab' && o) {
      const f = Array.from(o.querySelectorAll('button,input')).filter(x => !x.disabled && x.offsetParent);
      if (!f.length) return;
      if (e.shiftKey && document.activeElement === f[0]) { f[f.length - 1].focus(); e.preventDefault(); }
      else if (!e.shiftKey && document.activeElement === f[f.length - 1]) { f[0].focus(); e.preventDefault(); }
    }
    if (o) return;
    if (e.key === 'F5') { e.preventDefault(); call('refresh').catch(fail); }
    if (e.key === 'F1') { e.preventDefault(); call('help').catch(fail); }
  });

  const DEV_ACTS = { kick: 'Putuskan', block: 'Blokir', unblock: 'Buka blokir', revoke: 'Putuskan', allow: 'Izinkan' };
  function devActs(d) {
    const acts = d.kind === 'web' ? ['kick', 'block'] : d.kind === 'web-blocked' ? ['unblock'] : d.kind === 'telegram' ? (d.denied ? ['allow'] : ['revoke']) : [];
    return acts.map(a => `<button class="btn btn-${a === 'block' || a === 'revoke' || a === 'kick' ? 'danger-ghost' : 'secondary'} btn-sm" data-dev-act="${a}" data-dev-kind="${esc(d.kind)}" data-dev-key="${esc(d.key)}" title="${esc(DEV_ACTS[a] + ' ' + d.address)}">${DEV_ACTS[a]}</button>`).join(' ');
  }
  async function deviceAct(b) {
    const act = b.dataset.devAct, key = b.dataset.devKey, kind = b.dataset.devKind;
    const ask = act === 'block' ? `Blokir ${key} dari panel web? Perangkat ini tidak bisa membuka panel sampai blokir dibuka.`
      : act === 'revoke' ? `Putuskan Chat ID ${key}? Chat ini dihapus dari daftar yang diizinkan dan tidak bisa memakai bot lagi.` : null;
    if (ask && !window.confirm(ask)) return;
    try { const r = await call('remote.device', { kind, key, act }); renderDevices(r.remote); $('#fChats').value = r.remote.chats; toast(r.message); }
    catch (e) { $('#rmErr').textContent = e.message; }
  }
  document.addEventListener('click', e => { const b = e.target.closest('[data-dev-act]'); if (b && !b.disabled) { e.stopPropagation(); deviceAct(b); } }, true);
  function renderDevices(r) {
    $('#devN').textContent = r.devices.filter(d => d.seen && !d.denied).length;
    $('#devRows').innerHTML = r.devices.length ? r.devices.map(d =>
      `<tr class="${d.denied ? 'denied' : ''}"><td><div class="dn">${esc(d.name)}</div><div class="dd">${esc(d.detail.split(' · ').slice(1).join(' · ') || d.detail)}</div></td><td>${esc(d.via)}</td>` +
      `<td><span class="mono selectable">${esc(d.address)}</span><div class="dd ${d.denied ? 'bad' : ''}">${esc(d.detail.split(' · ')[0])}</div></td>` +
      `<td class="tr">${d.online ? '<span class="on-pill">online</span>' : `<span class="num">${esc(d.ago)}</span>`}</td><td class="tr nowrap">${devActs(d)}</td></tr>`).join('')
      : '<tr><td colspan="5"><span class="dd">Belum ada perangkat terhubung sejak aplikasi dibuka.</span></td></tr>';
    const den = r.devices.filter(d => d.denied);
    $('#deniedNote').hidden = !den.length;
    $('#deniedNote span').textContent = den.map(d => d.address).join(', ') + ' mencoba memakai bot tetapi belum diizinkan. Abaikan bila bukan orang Anda.';
  }
  async function openRemote() {
    try {
      const r = await call('remote.get');
      $('#fWeb').checked = r.web; $('#fPort').value = r.port; $('#fPin').value = ''; $('#fPub').checked = r.pub;
      $('#fPinHint').textContent = r.pinSet ? 'PIN tersimpan. Kosongkan jika tidak berubah.' : 'Minimal 6 digit angka. Wajib saat pertama kali.';
      $('#fBot').checked = r.bot; $('#fTok').value = ''; $('#fChats').value = r.chats;
      $('#fTokHint').textContent = r.tokenSet ? 'Token tersimpan (terenkripsi). Kosongkan jika tidak berubah.' : 'Buat bot khusus lewat @BotFather.';
      $('#fTray').checked = r.tray; $('#fBoot').checked = r.boot;
      $('#fUrls').textContent = r.urls.join('   atau   ');
      $('#rmErr').textContent = '';
      renderDevices(r);
      openDlg('#dlgRemote');
      clearInterval(devTimer);
      devTimer = setInterval(() => call('remote.get').then(renderDevices).catch(() => {}), 2000);
    } catch (e) { fail(e); }
  }
  $('#fPort').addEventListener('input', () => {
    const p = parseInt($('#fPort').value, 10);
    if (p) $('#fUrls').textContent = $('#fUrls').textContent.replace(/:\d+/g, ':' + p);
  });
  async function saveRemote() {
    $('#rmErr').textContent = '';
    try {
      const r = await call('remote.save', {
        web: $('#fWeb').checked, port: parseInt($('#fPort').value, 10) || 0, pin: $('#fPin').value, pub: $('#fPub').checked,
        bot: $('#fBot').checked, tok: $('#fTok').value, chats: $('#fChats').value, tray: $('#fTray').checked, boot: $('#fBoot').checked
      });
      $('#fPin').value = ''; $('#fTok').value = '';
      if (r && r.cancelled) return;
      closeDlg($('#dlgRemote'));
      toast(r && r.status ? r.status : 'Pengaturan akses HP disimpan.');
    } catch (e) { $('#rmErr').textContent = e.message; }
  }

  /* ---------------- actions ---------------- */
  const actions = {
    newBackup: () => call('newJob', { kind: 'backup' }),
    newRestore: () => call('newJob', { kind: 'restore' }),
    run: () => call('run'),
    manage: () => call('manage'),
    restoreFrom: () => call('restoreFrom'),
    exportLogs: () => call('exportLogs'),
    refresh: () => call('refresh'),
    settings: () => { openDlg('#dlgSettings'); return Promise.resolve(); },
    update: () => { closeDlg($('#dlgSettings')); return call('update'); },
    help: () => { closeDlg($('#dlgSettings')); return call('help'); },
    remote: () => { closeDlg($('#dlgSettings')); return new Promise(r => setTimeout(() => { openRemote(); r(); }, 160)); },
    classic: () => { closeDlg($('#dlgSettings')); return call('classic'); },
    saveRemote: () => saveRemote(),
    firewall: () => call('remote.firewall', { port: parseInt($('#fPort').value, 10) || 0 }).then(r => r.ok ? toast(r.message) : ($('#rmErr').textContent = r.message)),
    openPanel: () => call('remote.openPanel', { port: parseInt($('#fPort').value, 10) || 0 })
  };
  document.addEventListener('click', e => {
    if (e.target.closest('.overlay.hd')) return;
    const b = e.target.closest('button'); if (!b || b.disabled) return;
    if (b.dataset.act && actions[b.dataset.act]) { actions[b.dataset.act]().catch(fail); return; }
    if (b.dataset.job) { call('select', { id: b.dataset.job }).catch(fail); return; }
    if (b.dataset.step != null) { call('step', { i: +b.dataset.step }).catch(fail); return; }
    if (b.dataset.run) { call('openRun', { id: b.dataset.run }).catch(fail); return; }
    if (b.dataset.f) { $$('#histSeg button').forEach(x => x.setAttribute('aria-pressed', String(x === b))); filter = b.dataset.f; if (S && S.current) renderRuns(S.current); return; }
    if (b.dataset.theme) { applyTheme(b.dataset.theme); call('theme', { value: b.dataset.theme }).catch(fail); }
    if (b.dataset.accent) { call('look', { accent: b.dataset.accent, org: $('#orgName').value }).catch(fail); }
  });
  // nama kantor disimpan saat kolom ditinggalkan atau Enter ditekan
  const saveOrg = () => { const v = $('#orgName').value.trim(); if (S && v !== (S.app.org || '')) call('look', { org: v, accent: S.app.accent }).catch(fail); };
  $('#orgName').addEventListener('change', saveOrg);
  $('#orgName').addEventListener('keydown', e => { if (e.key === 'Enter') { e.preventDefault(); saveOrg(); } });
  document.addEventListener('contextmenu', e => { if (!e.target.closest('input,.selectable')) e.preventDefault(); });

  /* ---------------- host dialogs (WinForms FormDialog mirrored by MainForm.Dialogs.cs) ---------------- */
  const hostDlgs = {};
  const shapeOf = it => JSON.stringify(it, (k, v) => (k === 'v' || k === 'en' || k === 'sel' || k === 'error') ? undefined : v);
  const nl2br = t => esc(t);
  function ctlHtml(c, key) {
    const dis = c.en === false ? ' disabled' : '';
    const a = `data-id="${c.id}"${dis}`;
    switch (c.k) {
      case 'text': return `<input class="inp${c.mono ? ' mono' : ''}" ${a} type="${c.pw ? 'password' : 'text'}" autocomplete="off" spellcheck="false"${c.max > 0 ? ` maxlength="${c.max}"` : ''}${c.ro ? ' readonly' : ''}>`;
      case 'area': return `<textarea class="inp area${c.mono ? ' mono' : ''}" ${a} rows="${c.rows || 4}" spellcheck="false"${c.ro ? ' readonly' : ''}></textarea>`;
      case 'combo':
        if (c.edit) return `<input class="inp" ${a} list="dl${key}_${c.id}" autocomplete="off"><datalist id="dl${key}_${c.id}">${c.items.map(x => `<option value="${esc(x)}">`).join('')}</datalist>`;
        return `<select class="inp" ${a}>${c.items.map((x, i) => `<option value="${i}">${esc(x)}</option>`).join('')}</select>`;
      case 'num': return `<input class="inp num w110" ${a} type="number" min="${c.min}" max="${c.max}" step="1">`;
      case 'date': return `<input class="inp wdate" ${a} type="${c.time ? 'datetime-local' : 'date'}"><span class="suffix" data-dtext="${c.id}">${esc(c.text)}</span>`;
      case 'suffix': return `<span class="suffix">${esc(c.text)}</span>`;
      case 'browse': return `<button class="btn btn-secondary btn-icon" data-dlg-click="${c.id}" title="Pilih folder" aria-label="Pilih folder"${dis}>${ic('folder')}</button>`;
      case 'checks': return `<span class="checks">${c.items.map(x => `<label class="chk"><input type="checkbox" data-id="${x.id}"${x.en === false ? ' disabled' : ''}>${esc(x.text)}</label>`).join('')}</span>`;
      case 'check': return `<label class="switch"><input type="checkbox" ${a}> ${esc(c.text)}</label>`;
      default: return '';
    }
  }
  function itemHtml(it, key) {
    switch (it.t) {
      case 'field': return `<div class="frow"><label class="flabel">${esc(it.label)}</label><div class="fctl">${it.ctl.map(c => ctlHtml(c, key)).join('')}</div></div>`;
      case 'hint': return `<div class="frow"><span></span><div class="hint">${nl2br(it.text)}</div></div>`;
      case 'section': return `<div class="subhead">${esc(it.text)}</div>`;
      case 'status': return `<div class="dstatus t-${it.tone}" role="status">${nl2br(it.text)}</div>`;
      case 'note': return `<div class="dnote t-${it.tone}${it.box ? ' box' : ''}">${nl2br(it.text)}</div>`;
      case 'check': return `<label class="switch drow${it.indent ? ' indent' : ''}"><input type="checkbox" data-id="${it.id}"${it.en === false ? ' disabled' : ''}> ${esc(it.text)}</label>`;
      case 'checklist': return `<div class="clist" data-h="${it.h}">${it.items.map((x, i) => `<label class="chk"><input type="checkbox" data-cl="${it.id}" data-i="${i}"${it.en === false ? ' disabled' : ''}>${esc(x.text)}</label>`).join('') || '<div class="dd">Daftar kosong.</div>'}</div>`;
      case 'cards': return `<div class="cards" data-h="${it.h}">${it.items.map((x, i) => `<button class="card${i === it.sel ? ' sel' : ''}${x.on ? '' : ' off'}" data-card="${it.id}" data-i="${i}"><span class="ic">${ic(x.icon || 'folder')}</span><span class="stack"><span class="k">${esc(x.title)}</span><span class="v">${esc(x.sub)}</span></span></button>`).join('') || '<div class="dd pad">Belum ada.</div>'}</div>`;
      case 'table': return `<div class="tbl tscroll" data-h="${it.h}"><table><thead><tr>${it.cols.map(c => `<th>${esc(c)}</th>`).join('')}</tr></thead><tbody>${it.rows.map((r, i) => `<tr data-row="${it.id}" data-i="${i}" class="${i === it.sel ? 'sel' : ''}">${r.map(c => `<td>${esc(c)}</td>`).join('')}</tr>`).join('') || `<tr><td colspan="${it.cols.length}"><span class="dd">Belum ada file.</span></td></tr>`}</tbody></table></div>`;
      case 'log': return `<pre class="logbox selectable" data-h="${it.h}">${logHtml(it.text)}</pre>`;
      case 'area': return `<textarea class="inp area full" data-id="${it.id}" data-h="${it.h}"${it.ro ? ' readonly' : ''}></textarea>`;
      case 'progress': return `<div class="live on dprog"><div class="top">${it.state === 'run' ? '<span class="spinner"></span>' : `<span class="st ${it.state === 'ok' ? 'ok' : it.state === 'warn' ? 'warn' : 'fail'}">${ic(it.state === 'ok' ? 'check' : it.state === 'warn' ? 'alert' : 'x')}</span>`}<b>${esc(it.title)}</b><span class="pct num">${esc(it.corner)}</span></div><div class="step">${esc(it.detail)}</div>${it.state === 'run' ? `<div class="bar${it.pct < 0 ? ' ind' : ''}"><i data-pct="${it.pct}"></i></div>` : ''}</div>`;
      case 'bar': return `<div class="bar dbar"><i data-pct="${it.pct}"></i></div>`;
      default: return '<div></div>';
    }
  }
  function logHtml(t) {
    return String(t || '').replace(/\r/g, '').split('\n').filter(Boolean).map(l => {
      const rest = l.length > 10 ? l.slice(10).trimStart() : '';
      const c = rest.startsWith('OK') ? 'ok' : rest.startsWith('WARN') ? 'warn' : rest.startsWith('GAGAL') ? 'bad' : /^INFO\s+SQL:/.test(rest) ? 'muted' : '';
      return `<span class="ln${c ? ' t-' + c : ''}">${esc(l)}</span>`;
    }).join('\n');
  }
  // model values -> DOM (skips what the user is typing in)
  function patchItem(el, it, h) {
    const ctls = it.t === 'field' ? it.ctl.flatMap(c => c.k === 'checks' ? c.items.map(x => Object.assign({ k: 'cb' }, x)) : [c]) : [Object.assign({ k: it.t === 'check' ? 'cb' : it.t }, it)];
    for (const c of ctls) {
      if (c.id == null) continue;
      const busy = id => (Date.now() - (h.touched[id] || 0)) < 900;
      if (c.k === 'checklist') { el.querySelectorAll(`[data-cl="${c.id}"]`).forEach(x => { x.disabled = c.en === false; if (!busy(c.id)) x.checked = !!c.items[+x.dataset.i].v; }); continue; }
      if (c.k === 'cards' || c.k === 'table') continue;
      const e = el.querySelector(`[data-id="${c.id}"]`); if (!e) continue;
      if (e.tagName !== 'BUTTON') e.disabled = c.en === false; else e.disabled = c.en === false;
      if (document.activeElement === e && e.type !== 'checkbox' || busy(c.id)) continue;
      if (c.k === 'cb' || c.k === 'check') e.checked = !!c.v;
      else if (c.k === 'combo' && !c.edit) e.selectedIndex = c.sel;
      else if (c.v !== undefined && e.value !== String(c.v)) e.value = c.v;
      if (c.k === 'date') { const s = el.querySelector(`[data-dtext="${c.id}"]`); if (s) s.textContent = c.text; }
    }
  }
  function sizeItem(el) {
    el.querySelectorAll('[data-h]').forEach(x => { x.style.height = Math.max(80, Math.min(+x.dataset.h, 420)) + 'px'; });
    el.querySelectorAll('[data-pct]').forEach(x => { const p = +x.dataset.pct; x.style.width = p >= 0 ? Math.max(2, p) + '%' : ''; });
    el.querySelectorAll('.logbox').forEach(x => { x.scrollTop = x.scrollHeight; });
  }
  function renderDialogs(list) {
    const keys = new Set(list.map(d => String(d.key)));
    for (const k of Object.keys(hostDlgs)) if (!keys.has(k)) {
      const h = hostDlgs[k]; delete hostDlgs[k];
      h.el.classList.remove('open'); setTimeout(() => h.el.remove(), 220);
      if (h.prevFocus && document.contains(h.prevFocus)) h.prevFocus.focus();
    }
    list.forEach((d, idx) => {
      let h = hostDlgs[d.key];
      if (!h) {
        const el = document.createElement('div');
        el.className = 'overlay hd'; el.dataset.key = d.key; el.setAttribute('role', 'dialog'); el.setAttribute('aria-modal', 'true');
        el.innerHTML = `<div class="dialog"><div class="dh"><div><h3></h3><p></p></div><button class="btn btn-ghost btn-icon x" data-dlg-act="cancel" aria-label="Tutup">${ic('x')}</button></div>` +
          `<div class="db"></div><div class="err dlg-err" role="alert"></div><div class="df"><div class="left"></div><span class="spinner dbusy"></span><button class="btn btn-secondary" data-dlg-act="cancel"></button><button class="btn btn-primary" data-dlg-act="ok"></button></div></div>`;
        document.body.appendChild(el);
        h = hostDlgs[d.key] = { el, items: [], key: d.key, touched: {}, dirty: {}, sel: {}, prevFocus: document.activeElement, first: true };
        requestAnimationFrame(() => el.classList.add('open'));
      }
      const el = h.el; h.d = d;
      el.style.zIndex = String(30 + idx);
      el.querySelector('.dialog').style.width = `min(${Math.max(440, d.w)}px, calc(100vw - 32px))`;
      el.querySelector('h3').textContent = d.title;
      const sub = el.querySelector('.dh p'); sub.textContent = d.sub; sub.hidden = !d.sub;
      const body = el.querySelector('.db');
      d.items.forEach((it, i) => {
        const j = JSON.stringify(it), old = h.items[i];
        let node = body.children[i];
        if (old && old.j === j && node) return;
        if (node && old && old.s === shapeOf(it)) patchItem(node, it, h);
        else {
          const tmp = document.createElement('div'); tmp.innerHTML = itemHtml(it, d.key);
          const fresh = tmp.firstElementChild;
          if (node) body.replaceChild(fresh, node); else body.appendChild(fresh);
          node = fresh; patchItem(node, it, h); sizeItem(node);
        }
        h.items[i] = { j, s: shapeOf(it) };
      });
      while (body.children.length > d.items.length) body.lastElementChild.remove();
      h.items.length = d.items.length;
      const fj = JSON.stringify(d.foot);
      if (h.footJ !== fj) {
        h.footJ = fj;
        el.querySelector('.df .left').innerHTML = d.foot.map(b => `<button class="btn btn-secondary" data-dlg-click="${b.id}"${b.en ? '' : ' disabled'}>${b.icon ? ic(b.icon) : ''}${esc(b.text)}</button>`).join('');
      }
      const ok = el.querySelector('[data-dlg-act="ok"]');
      ok.hidden = !d.ok;
      if (d.ok) { ok.textContent = d.ok.text; ok.disabled = !d.ok.en || d.busy; ok.className = 'btn ' + (d.ok.danger ? 'btn-danger' : 'btn-primary'); }
      const cn = el.querySelector('.df [data-dlg-act="cancel"]'); cn.textContent = d.cancel.text; cn.disabled = !d.cancel.en;
      el.querySelector('.dbusy').hidden = !d.busy;
      el.classList.toggle('busy', !!d.busy);
      const er = el.querySelector('.dlg-err');
      if (er.textContent !== d.error) { er.textContent = d.error; if (d.error) { el.querySelector('.dialog').classList.remove('shake'); void er.offsetWidth; el.querySelector('.dialog').classList.add('shake'); } }
      if (h.first) {
        h.first = false;
        setTimeout(() => { const f = el.querySelector('.db input:not([disabled]):not([type=checkbox]), .db select:not([disabled]), .db textarea:not([readonly])') || ok; if (f) f.focus(); }, 60);
      }
    });
  }
  const topDlg = () => { const ks = Object.keys(hostDlgs); return ks.length ? hostDlgs[ks.sort((a, b) => a - b)[ks.length - 1]] : null; };
  function dlgOf(node) { const o = node.closest && node.closest('.overlay.hd'); return o ? hostDlgs[o.dataset.key] : null; }
  function valueOf(h, id) {
    const el = h.el;
    const cl = el.querySelectorAll(`[data-cl="${id}"]`);
    if (cl.length) return Array.from(cl).map(x => x.checked);
    if (h.sel[id] !== undefined) return h.sel[id];
    const e = el.querySelector(`[data-id="${id}"]`); if (!e) return null;
    if (e.type === 'checkbox') return e.checked;
    if (e.tagName === 'SELECT') return e.selectedIndex;
    return e.value;
  }
  function dlgSend(h, act, id) {
    const values = {};
    for (const k of Object.keys(h.dirty)) values[k] = valueOf(h, k);
    h.dirty = {};
    return call('dlg', { key: h.key, act, id: id || 0, values }).catch(fail);
  }
  function touch(h, id) { h.dirty[id] = 1; h.touched[id] = Date.now(); }
  let syncTimer = null;
  document.addEventListener('input', e => {
    const h = dlgOf(e.target); if (!h) return;
    const id = e.target.dataset.id || e.target.dataset.cl; if (!id) return;
    touch(h, id);
    if (e.target.type === 'checkbox' || e.target.tagName === 'SELECT') return;
    clearTimeout(syncTimer); syncTimer = setTimeout(() => dlgSend(h, 'sync'), 350);
  });
  document.addEventListener('change', e => {
    const h = dlgOf(e.target); if (!h) return;
    const id = e.target.dataset.id || e.target.dataset.cl; if (!id) return;
    touch(h, id); clearTimeout(syncTimer); dlgSend(h, 'sync');
  });
  document.addEventListener('click', e => {
    const h = dlgOf(e.target); if (!h) return;
    const b = e.target.closest('[data-dlg-act],[data-dlg-click],[data-card],tr[data-row]');
    if (!b || b.disabled) return;
    if (b.dataset.dlgAct) { clearTimeout(syncTimer); dlgSend(h, b.dataset.dlgAct); return; }
    if (b.dataset.dlgClick) { clearTimeout(syncTimer); dlgSend(h, 'click', +b.dataset.dlgClick); return; }
    const id = b.dataset.card || b.dataset.row;
    h.sel[id] = +b.dataset.i; touch(h, id);
    b.parentNode.querySelectorAll('.sel').forEach(x => x.classList.remove('sel')); b.classList.add('sel');
    dlgSend(h, 'sync');
  }, true);
  document.addEventListener('dblclick', e => {
    const h = dlgOf(e.target); if (!h) return;
    const b = e.target.closest('[data-card],tr[data-row]'); if (!b) return;
    const id = b.dataset.card || b.dataset.row; h.sel[id] = +b.dataset.i; touch(h, id);
    dlgSend(h, 'open', +id);
  });

  /* ---------------- test hook ---------------- */
  window.HSB = {
    selfTest: () => ({
      jobs: $$('.job').length, steps: $$('.row').length, runs: $$('.run').length, title: $('#jobTitle').textContent,
      dark: document.documentElement.classList.contains('dark'), font: document.fonts.check('14px Geist'),
      live: $('#live').classList.contains('on'), dialog: (document.querySelector('.overlay.open') || {}).id || null,
      devices: $$('#devRows tr').length, errors: window.__errs,
      brand: getComputedStyle(document.documentElement).getPropertyValue('--brand').trim().toUpperCase(), org: $('#org').textContent,
      accent: ($('#accentSeg [aria-checked="true"]') || {}).dataset?.accent || null,
      hostDialogs: Object.values(hostDlgs).map(h => ({ title: h.d.title, items: h.d.items.length, fields: h.el.querySelectorAll('.db [data-id]').length, error: h.d.error }))
    }),
    open: name => name === 'remote' ? openRemote() : openDlg('#dlg' + name[0].toUpperCase() + name.slice(1)),
    filter: f => { const b = document.querySelector(`#histSeg [data-f="${f}"]`); if (b) b.click(); },
    call: (cmd, args) => call(cmd, args),
    dlg: (act, id) => { const h = topDlg(); return h ? dlgSend(h, act, id) : null; },
    dlgSet: (id, v) => { const h = topDlg(); if (!h) return; const e = h.el.querySelector(`[data-id="${id}"]`); if (e.type === 'checkbox') e.checked = v; else e.value = v; e.dispatchEvent(new Event('change', { bubbles: true })); }
  };

  /* ---------------- sample data (browser preview only) ---------------- */
  var demo = null;
  if (!host) {
    const now = new Date(); const iso = h => new Date(now - h * 3600e3);
    const run = (h, title, line, state, size, extra) => Object.assign({ id: 'r' + h, day: h < 10 ? 'Hari ini' : h < 34 ? 'Kemarin' : 'Senin, 28 Des', time: iso(h).toTimeString().slice(0, 5).replace(':', '.'), title, line, state, size, phone: false, bad: state !== 'ok' }, extra || {});
    const st = {
      app: { version: '2.6', org: localStorage.getItem('demo-org') ?? 'Kantor Contoh', accent: localStorage.getItem('demo-accent') || 'biru', palette: DEMO_PALETTE[localStorage.getItem('demo-accent') || 'biru'], theme: localStorage.getItem('demo-theme') || 'light', update: null, status: 'Siap.', web: true, port: 8585, bot: true, devices: 2, autoUpdate: true },
      jobs: [{ id: 'a', name: 'Backup Harian', kind: 'backup', detail: '10.0.0.5 · 3 DB · 23:00', state: 'ok' }, { id: 'b', name: 'Laporan Mingguan', kind: 'backup', detail: 'localhost\\SQLEXPRESS · 1 DB · mingguan 21:00', state: 'warn' }, { id: 'c', name: 'Uji restore EOM', kind: 'restore', detail: '→ corebankeom_Uji', state: 'ok' }],
      current: {
        id: 'a', name: 'Backup Harian', kind: 'backup', server: '10.0.0.5,1433', mode: 'Full · terjadwal harian', last: 'Terakhir berhasil · hari ini 06:00 · 3,1 GB', lastState: 'ok', next: 'Berikutnya 23:00', busy: false, runLabel: 'Jalankan backup', restoreLabel: 'Restore dari file backup…',
        steps: [['server', 'Koneksi SQL Server', '10.0.0.5,1433  ·  SQL Auth (sa)  ·  ODBC Driver 17'], ['db', 'Pilih database', 'corebank, corebankeom, Januari26', '3 DB'], ['check', 'Jenis backup & verifikasi', 'Full  ·  kompresi native  ·  VERIFYONLY + CHECKSUM'], ['folder', 'Folder backup di server', 'D:\\Backup  ·  simpan 7 hari'], ['lock', 'Kompresi & enkripsi', 'ZIP + AES-256 berkata sandi', 'Aktif'], ['drive', 'Tujuan penyimpanan', '\\\\NAS-KANTOR\\SQL   ·   FTPS ftp.contoh.co.id/backup/sql', '2 tujuan'], ['clock', 'Jadwal otomatis', 'Full harian 23:00', 'Aktif'], ['bell', 'Notifikasi', 'Telegram', 'Aktif'], ['code', 'Lanjutan', 'Skrip T-SQL sebelum/sesudah backup (opsional)']].map((s, i) => ({ i, icon: s[0], title: s[1], summary: s[2], badge: s[3] || null, tone: 'ok' })),
        runs: [run(2, 'Backup Full', 'Full · Berhasil · Terjadwal', 'ok', '3,1 GB'), run(6, 'Backup Full', 'Full · Berhasil · Panel web', 'ok', '3,1 GB', { phone: true }), run(15, 'Backup Full', 'FTP ftp.contoh.co.id: Unable to connect to the remote server', 'fail', '3,0 GB'), run(20, 'Backup Full · AFTER-CLOSING', 'Full · Berhasil · file tgl 28/12 After Closing', 'ok', '3,0 GB'), run(40, 'Backup Full', 'Retensi: 1 file sedang dipakai', 'warn', '2,9 GB')]
      },
      live: null
    };
    const devices = [{ kind: 'web', key: '10.0.0.41', via: 'Panel web', name: 'HP Android Android · Chrome', address: '10.0.0.41', detail: 'Wi-Fi/LAN kantor · login 29/12 08:12', online: true, denied: false, seen: true, ago: 'online' },
      { kind: 'telegram', key: '123456789', via: 'Telegram', name: 'Ridwan Nawawi @contoh', address: 'Chat ID 123456789', detail: 'diizinkan · perintah terakhir /status', online: false, denied: false, seen: true, ago: '12 menit lalu' },
      { kind: 'telegram', key: '6029184412', via: 'Telegram', name: 'Chat 6029184412', address: 'Chat ID 6029184412', detail: 'DITOLAK (belum diizinkan) · perintah terakhir /start', online: false, denied: true, seen: true, ago: 'kemarin 21:40' }];
    const push = () => setTimeout(() => receive({ type: 'state', data: JSON.parse(JSON.stringify(st)) }), 0);
    demo = {
      postMessage(m) {
        let data = null;
        if (m.cmd === 'theme') { st.app.theme = m.args.value; localStorage.setItem('demo-theme', m.args.value); }
        if (m.cmd === 'look') { st.app.accent = m.args.accent || st.app.accent; st.app.org = m.args.org ?? st.app.org; localStorage.setItem('demo-accent', st.app.accent); localStorage.setItem('demo-org', st.app.org); }
        st.app.palette = DEMO_PALETTE[st.app.accent];
        if (m.cmd === 'select') { const j = st.jobs.find(x => x.id === m.args.id); st.current.name = j.name; st.current.id = j.id; st.current.kind = j.kind; }
        if (m.cmd === 'remote.get') data = { web: true, port: 8585, pinSet: true, pub: false, bot: true, tokenSet: true, chats: '123456789', tray: true, boot: true, urls: ['http://10.0.0.83:8585'], status: '', devices };
        if (m.cmd === 'remote.save') data = { status: 'Panel web aktif di port 8585. Bot Telegram aktif.' };
        if (m.cmd === 'run' && !st.live) {
          let p = 0; st.current.busy = true; st.current.runLabel = 'Sedang berjalan…'; st.jobs[0].state = 'busy';
          const t = setInterval(() => {
            p = Math.min(100, p + 7);
            st.live = p < 100 ? { title: 'Backup sedang berjalan', pct: p, step: p < 40 ? 'corebank: Full → D:\\Backup\\corebank_FULL.bak' : p < 70 ? 'corebankeom: Full → D:\\Backup' : 'Menyalin ke \\\\NAS-KANTOR\\SQL · SHA-256', since: 'mulai ' + iso(0).toTimeString().slice(0, 5), errors: 0, warnings: 0 } : null;
            if (!st.live) { clearInterval(t); st.current.busy = false; st.current.runLabel = 'Jalankan backup'; st.jobs[0].state = 'ok'; st.app.status = 'Backup Harian · Full berhasil · hari ini ' + iso(0).toTimeString().slice(0, 5); st.current.runs.unshift(run(0.01, 'Backup Full', 'Full · Berhasil', 'ok', '3,1 GB')); }
            push();
          }, 400);
        }
        setTimeout(() => receive({ type: 'reply', id: m.id, ok: true, data }), 30);
        push();
      }
    };
    push();
  } else {
    call('state').then(render).catch(fail);
  }
})();
