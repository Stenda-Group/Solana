import { LANGUAGES, setLanguage, systemLanguage, language, t, has } from './i18n.js';

const $ = s => document.querySelector(s);
const esc = s => String(s ?? '').replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
const svg = d => `<svg viewBox="0 0 24 24">${d}</svg>`;
const ICON = {
  home: svg('<path d="M7 4.5v15l12-7.500z"/>'),
  library: svg('<rect x="3.5" y="4" width="7" height="7" rx="1.500"/><rect x="13.500" y="4" width="7" height="7" rx="1.500"/><rect x="3.500" y="13" width="7" height="7" rx="1.500"/><path d="M17 13.500v6M14 16.500h6"/>'),
  settings: svg('<path d="M4 7h10M18 7h2M4 12h2M10 12h10M4 17h8M16 17h4"/><circle cx="16" cy="7" r="2"/><circle cx="8" cy="12" r="2"/><circle cx="14" cy="17" r="2"/>'),
  saves: svg('<path d="M5 4h11l3 3v13H5z"/><path d="M8 4v5h7V4M8 20v-6h8v6"/>'),
  play: '<svg viewBox="0 0 24 24"><path d="M7 4.500v15l12.500-7.500z"/></svg>',
  folder: svg('<path d="M3.500 7a2 2 0 0 1 2-2h4l2 2.500h7a2 2 0 0 1 2 2V17a2 2 0 0 1-2 2h-13a2 2 0 0 1-2-2z"/>'),
  down: svg('<path d="M12 4v11M7.500 11l4.500 4.500 4.500-4.500M5 19.500h14"/>'),
  refresh: svg('<path d="M19.500 12a7.500 7.500 0 1 1-2.200-5.300M19.500 4.500v4h-4"/>'),
  star: svg('<path d="M12 3.500l2.600 5.400 5.900.8-4.300 4.100 1 5.800L12 16.900l-5.200 2.700 1-5.800L3.500 9.700l5.900-.8z"/>'),
  check: svg('<path d="M5 12.500l4.500 4.500L19 7"/>'),
  chip: svg('<rect x="6.500" y="6.500" width="11" height="11" rx="2"/><path d="M9.500 3v3.500M14.500 3v3.500M9.500 17.500V21M14.500 17.500V21M3 9.500h3.500M3 14.500h3.500M17.500 9.500H21M17.500 14.500H21"/>'),
  plus: svg('<path d="M12 5v14M5 12h14"/>'),
  trash: svg('<path d="M4.500 7h15M9.500 7V4.500h5V7M6.500 7l1 12.500h9l1-12.500M10 10.500v6M14 10.500v6"/>'),
  box: svg('<path d="M3.500 8l8.500-4.500L20.500 8v8L12 20.500 3.500 16zM3.500 8l8.500 4.500L20.500 8M12 12.500v8"/>'),
  link: svg('<path d="M13.500 5h5.500v5.500M19 5l-8.500 8.500M10 6.500H6a1.500 1.500 0 0 0-1.500 1.500v10A1.500 1.500 0 0 0 6 19.500h10a1.500 1.500 0 0 0 1.500-1.500v-4"/>'),
  mods: svg('<path d="M9 4.500h3a2 2 0 1 1 4 0h3.500V9a2 2 0 1 0 0 4v6.500H15a2 2 0 1 0-4 0H4.500V14a2 2 0 1 0 0-4V4.500z"/>'),
};
ICON.sweep = svg('<path d="M10 3.500h4v7h-4zM7.500 10.500h9l2 10h-13z"/><path d="M10 15v5.500M14 15v5.500"/>');
ICON.friends = svg('<circle cx="9" cy="8.500" r="3.500"/><path d="M2.500 19.500c.6-3.400 3.200-5.500 6.500-5.500s5.900 2.100 6.500 5.500M16 5.500a3.500 3.500 0 0 1 0 6.500M18.500 14.500c1.800.8 2.800 2.500 3.100 5"/>');
ICON.user = svg('<circle cx="12" cy="8.500" r="4"/><path d="M4.500 20c.8-3.800 3.700-6 7.500-6s6.700 2.200 7.500 6"/>');
// Discord's mark (a filled shape, unlike the line icons).
ICON.discord = svg('<path d="M20.317 4.37a19.79 19.79 0 0 0-4.885-1.515.074.074 0 0 0-.079.037c-.21.375-.444.864-.608 1.25a18.27 18.27 0 0 0-5.487 0 12.64 12.64 0 0 0-.617-1.25.077.077 0 0 0-.079-.037A19.74 19.74 0 0 0 3.677 4.37a.07.07 0 0 0-.032.027C.533 9.046-.32 13.58.099 18.057a.082.082 0 0 0 .031.057 19.9 19.9 0 0 0 5.993 3.03.078.078 0 0 0 .084-.028 14.09 14.09 0 0 0 1.226-1.994.076.076 0 0 0-.041-.106 13.11 13.11 0 0 1-1.872-.892.077.077 0 0 1-.008-.128 10.2 10.2 0 0 0 .372-.292.074.074 0 0 1 .077-.01c3.928 1.793 8.18 1.793 12.062 0a.074.074 0 0 1 .078.01c.12.098.246.198.373.292a.077.077 0 0 1-.006.127 12.3 12.3 0 0 1-1.873.892.077.077 0 0 0-.041.107c.36.698.772 1.362 1.225 1.993a.076.076 0 0 0 .084.028 19.84 19.84 0 0 0 6.002-3.03.077.077 0 0 0 .032-.054c.5-5.177-.838-9.674-3.549-13.66a.061.061 0 0 0-.031-.03zM8.02 15.33c-1.183 0-2.157-1.085-2.157-2.419 0-1.333.956-2.419 2.157-2.419 1.21 0 2.176 1.096 2.157 2.42 0 1.333-.956 2.418-2.157 2.418zm7.975 0c-1.183 0-2.157-1.085-2.157-2.419 0-1.333.955-2.419 2.157-2.419 1.21 0 2.176 1.096 2.157 2.42 0 1.333-.946 2.418-2.157 2.418z"/>');
ICON.sound = svg('<path d="M4 9.500v5h3.500l5 4v-13l-5 4zM16 9a4.500 4.500 0 0 1 0 6M18.500 6.500a8 8 0 0 1 0 11"/>');
ICON.mute = svg('<path d="M4 9.500v5h3.500l5 4v-13l-5 4zM16.500 9.500l5 5M21.500 9.500l-5 5"/>');
const NAV = ['home', 'library', 'friends', 'saves', 'settings'];
// What Settings holds: the launcher and the start of the game, the port's own options, the mods, this PC, the log.
const SUB = ['settings', 'graphics', 'mods', 'health', 'log'];

// ---------- Bridge to the app (WebView2): { rid, action, ... } out, { rid, ok, data | code, detail } back ----------
const view = window.chrome?.webview;
const waiting = new Map();
let nextId = 1;
view?.addEventListener('message', e => {
  const m = e.data, w = waiting.get(m?.rid);
  if (m?.event === 'window') document.body.classList.toggle('maxed', m.maximized);
  if (m?.event === 'update') updating(m);
  if (!w) return;
  waiting.delete(m.rid);
  m.ok ? w.resolve(m.data) : w.reject(m);
});
const call = (action, params = {}) => new Promise((resolve, reject) => {
  if (!view) return reject({ code: 'unexpected', detail: 'WebView2' });
  const rid = nextId++;
  waiting.set(rid, { resolve, reject });
  view.postMessage({ ...params, rid, action });
});

// ---------- State ----------
let S = null;               // what the app says: ports, selected port, update, task, log, graphics card
let page = 'home';
let scanning = true;
let catalog = null;         // { families }, null while it loads
let authMode = 'login';     // the account form shown: login, register, forgot
let muted = true;           // the trailer's sound
let cfg = null;             // the selected port's settings
let pending = new Map();    // key -> new value, not saved yet
let filter = '';
let saves = null;
let mods = null;            // the selected port's mods folder
let health = null;          // what this PC's checks found, asked when the page opens
let signature = '';

function toast(text, kind = '') {
  const el = document.createElement('div');
  el.className = 'toast ' + kind;
  el.textContent = text;
  $('#toasts').append(el);
  setTimeout(() => { el.classList.add('out'); setTimeout(() => el.remove(), 400); }, kind === 'bad' ? 7000 : 3200);
}
const errorText = e => has('err.' + e?.code) ? t('err.' + e.code, e.detail ?? '') : (e?.detail || e?.code || e?.message || String(e));
window.addEventListener('error', e => toast(e.message, 'bad'));
window.addEventListener('unhandledrejection', e => toast(errorText(e.reason), 'bad'));

// Asks the app, takes the state it answers with, redraws. Says what went wrong, in the user's language.
async function act(action, params = {}, done = '') {
  try {
    const r = await call(action, params);
    if (r && 'ports' in r) S = r;
    if (done) toast(done, 'ok');
    render(false);
    return r;
  } catch (e) {
    toast(errorText(e), 'bad');
    try { S = await call('state'); } catch { }
    render(false);
    return null;
  }
}

// A question in the middle of the window; answers true or false.
function ask({ title, text, ok, input }) {
  return new Promise(resolve => {
    const el = document.createElement('div');
    el.className = 'modal';
    el.innerHTML = `<div class="box"><h3>${esc(title)}</h3><p>${text}</p>${input ? `<input class="field" type="${input}" style="width:100%;margin-bottom:14px">` : ''}<div class="row"><span class="grow"></span><button class="btn" data-x="">${t('set.cancel')}</button><button class="btn danger" data-x="1">${esc(ok)}</button></div></div>`;
    const done = yes => { const typed = el.querySelector('input')?.value; el.remove(); document.removeEventListener('keydown', key, true); resolve(yes && input ? typed || true : yes); };
    const key = e => { if (e.key === 'Escape') { e.preventDefault(); done(false); } };
    el.addEventListener('click', e => { const b = e.target.closest('[data-x]'); if (b) done(!!b.dataset.x); else if (e.target === el) done(false); });
    document.addEventListener('keydown', key, true);
    document.body.append(el);
    (el.querySelector('input') || el.querySelector('.danger')).focus();
  });
}
const fmtSize = b => b >= 1073741824 ? t('size.gb', (b / 1073741824).toLocaleString(language(), { maximumFractionDigits: 1 })) : b >= 1048576 ? t('lib.size', Math.round(b / 1048576)) : t('size.kb', Math.max(1, Math.round(b / 1024)));

// ---------- Small pieces ----------
const sw = (on, act, extra = '', disabled = false) => `<button class="switch ${on ? 'on' : ''}" data-act="${act}" ${extra} ${disabled ? 'disabled' : ''} aria-pressed="${on}"></button>`;
const fmtDate = d => { const x = new Date(d); return isNaN(x) ? '' : x.toLocaleDateString(language(), { day: '2-digit', month: '2-digit', year: 'numeric' }) + ' · ' + x.toLocaleTimeString(language(), { hour: '2-digit', minute: '2-digit' }); };
const vram = () => S.gpu.vramMb ? t('gpu.vram', Math.round(S.gpu.vramMb / 1024)) : '';
// A release's tag as people read it: "vodka-continued-1.1.1" is v1.1.1.
const ver = tag => String(tag ?? '').replace(/^vodka-continued-/, 'v');

function gpuCard(withPreset) {
  const g = S.gpu, a = S.advice, p = S.port, best = catalog?.families.find(f => f.recommended);
  const preset = withPreset && p && p.seriesS !== a.seriesS ? `<button class="btn small" data-act="preset">${t('adv.use')}</button>` : '';
  return `<div class="card">
    <h3>${t('gpu.title')}</h3>
    <div class="gpu"><div class="chip">${ICON.chip}</div><div class="grow"><b style="font-size:16px">${esc(g.name || t('gpu.unknown'))}</b><div class="muted small">${vram()}</div></div>${preset}</div>
    <ul class="advice">
      ${best ? `<li>${t('adv.port', esc(best.name))}</li>` : ''}
      <li>${t(a.seriesS ? 'adv.console.s' : 'adv.console.x')}</li>
      <li>${t('adv.fg.' + a.frameGeneration)}</li>
    </ul></div>`;
}

// ---------- Small pieces of Solana ----------
const fitBadge = x => `<span class="fit ${x.fit}">${t('fit.' + x.fit)}</span>`;
// The shaders' state, on the port that can prepare them: one click to the page that does it.
// Only "ready" is said on the card: preparing through Solana is a choice (Health), the game makes its shaders anyway.
const shBadge = x => x.shaders !== 'ready' ? '' : `<button class="fit ok" data-act="go" data-page="health">${t('sh.b.ready')}</button>`;
const avatar = (u, cls = '') => `<span class="avatar ${cls}">${u?.avatar ? `<img src="${esc(u.avatar)}" alt="">` : esc((u?.name || '?')[0].toUpperCase())}${u?.state ? `<i class="state-dot ${u.state}"></i>` : ''}</span>`;
const familyOf = id => catalog?.families?.find(f => f.id === id);
const stateText = f => f.state === 'playing' ? t('fr.playing') + (f.detail ? ' · ' + f.detail : '') : t('fr.' + f.state);

// A release's own text, in a window. Markdown marks are taken off, the text is shown as written.
function showNotes(title, text) {
  const el = document.createElement('div');
  el.className = 'modal';
  const plain = text.replace(/\r/g, '').replace(/^#{1,6}\s*/gm, '').replace(/\*\*(.+?)\*\*/g, '$1').replace(/`([^`\n]+)`/g, '$1').replace(/\[([^\]]+)\]\((https?:[^)]+)\)/g, '$1').replace(/\n{3,}/g, '\n\n').trim();
  el.innerHTML = `<div class="box wide"><h3>${esc(title)}</h3><pre class="notes">${esc(plain)}</pre><div class="row"><span class="grow"></span><button class="btn" data-x="">${t('lib.close')}</button></div></div>`;
  const done = () => { el.remove(); document.removeEventListener('keydown', key, true); };
  const key = e => { if (e.key === 'Escape') { e.preventDefault(); done(); } };
  el.addEventListener('click', e => { if (e.target.closest('[data-x]') || e.target === el) done(); });
  document.addEventListener('keydown', key, true);
  document.body.append(el);
}

// A port's recent releases, in a window; answers the tag chosen, or nothing.
function pickVersion(v) {
  return new Promise(resolve => {
    const el = document.createElement('div'), off = S.running || !!S.task;
    el.className = 'modal';
    const day = d => { const x = new Date(d); return isNaN(x) ? '' : x.toLocaleDateString(language(), { day: '2-digit', month: '2-digit', year: 'numeric' }); };
    const tag = (cls, text) => `<span class="tag ${cls}">${text}</span>`;
    const row = r => `<div class="extra"><div class="grow"><b>${esc(ver(r.tag))}</b> <span class="muted small">${[day(r.date), r.size ? fmtSize(r.size) : ''].filter(Boolean).join(' · ')}</span>
        <div class="row" style="margin-top:4px">${r.installed ? tag('ok', ICON.check + t('ver.installed')) : ''}${r.latest ? tag('gold', t('ver.latest')) : ''}${r.previous ? tag('cyan', t('ver.previous')) : ''}${r.prerelease ? tag('warn', t('ver.pre')) : ''}${r.ok ? '' : tag('', t('ver.none'))}</div></div>
      ${r.ok && !r.installed ? `<button class="btn small ${r.previous ? 'primary' : ''}" data-tag="${esc(r.tag)}" ${off ? 'disabled' : ''}>${r.previous ? t('ver.back') : t('upd.installNow')}</button>` : ''}</div>`;
    el.innerHTML = `<div class="box wide"><h3>${t('ver.of', esc(v.kind + ' ' + v.version))}</h3>
      <div style="display:grid;gap:12px;max-height:56vh;overflow-y:auto;padding-right:6px">${v.list.length ? v.list.map(row).join('') : `<p>${t('ver.empty')}</p>`}</div>
      <div class="row"><span class="grow"></span><button class="btn" data-x="">${t('lib.close')}</button></div></div>`;
    const done = picked => { el.remove(); document.removeEventListener('keydown', key, true); resolve(picked); };
    const key = e => { if (e.key === 'Escape') { e.preventDefault(); done(null); } };
    el.addEventListener('click', e => { const b = e.target.closest('[data-tag]'); if (b && !b.disabled) done(b.dataset.tag); else if (e.target.closest('[data-x]') || e.target === el) done(null); });
    document.addEventListener('keydown', key, true);
    document.body.append(el);
  });
}

// ---------- Pages ----------
function homePage() {
  if (scanning && !S.port) return `<div class="welcome rise"><div class="kicker">${t('welcome.kicker')}</div><h1><span class="grad">Solana</span></h1><p class="lead">${t('scan.title')}<br><span class="small">${t('scan.hint')}</span></p><div class="scanline"><i></i></div></div>`;
  if (!S.port) return welcomePage();
  const p = S.port, busy = !!S.task, a = S.account;
  const why = S.running ? '' : !p.gameDirOk ? t('why.nogame') : busy ? t('why.busy') : '';
  const canPlay = !S.running && !why;
  const up = S.update?.available && !busy ? `<div class="card" style="border-color:rgba(255,200,87,.5)"><div class="row"><span class="tag gold">${ICON.down}${esc(ver(S.update.available))}</span><span class="grow">${t('upd.s.available', esc(p.kind + ' ' + ver(S.update.available)))}</span></div><div class="row" style="justify-content:flex-end;margin-top:12px">${familyOf(p.id)?.notes ? `<button class="btn small ghost" data-act="notes" data-id="${p.id}">${t('lib.notes')}</button>` : ''}<button class="btn primary small" data-act="installUpdate">${t('upd.installNow')}</button></div></div>` : '';
  const online = (a.friends || []).filter(f => f.state !== 'offline');
  const friends = `<div class="card"><div class="row"><h3 class="grow" style="margin:0">${t('home.friends')}</h3><button class="btn small ghost" data-act="go" data-page="friends">${t('nav.friends')}</button></div>
    ${!a.user ? `<p class="muted small" style="margin:10px 0">${t('home.signin')}</p><button class="btn small primary" data-act="go" data-page="account">${t('acc.signin')}</button>`
      : online.length ? `<div class="people" style="margin-top:8px">${online.slice(0, 5).map(f => personRow(f)).join('')}</div>` : `<p class="muted small" style="margin:10px 0 0">${t('home.nofriends')}</p>`}</div>`;
  const items = (S.home?.news || []).filter(n => typeof n?.title === 'string').slice(0, 3);
  const news = items.length ? `<div class="card"><h3>${t('home.news')}</h3>${items.map(n => `<div class="news" style="margin-top:10px"><b>${esc(n.title)}</b><span>${esc(typeof n.text === 'string' ? n.text : '')}</span></div>`).join('')}</div>` : '';
  return `<div class="home">
    <div class="hero rise">
      <div class="kicker">${t('home.kicker')}</div>
      <h1><span class="grad">${esc(p.kind)}</span><span class="ver">${esc(p.version ? 'v' + p.version.replace(/^v/, '') : '')}</span></h1>
      <div class="badges" style="margin-top:16px">${fitBadge(p)}${shBadge(p)}</div>
      <div class="playrow">
        ${S.running ? `<button class="play running" disabled>${ICON.play}${t('play.running')}</button>`
          : `<button class="play" data-act="play" ${canPlay ? '' : 'disabled'}>${ICON.play}${t('play')}</button>`}
        <span class="why">${esc(why)}</span>
      </div>
      ${p.ownLauncher ? `<p class="lead small">${p.setup ? t('lmb.wait', esc(p.setup), esc(p.version)) : t('home.ownLauncher', esc(p.kind))}</p>` : ''}
      ${p.gameDirOk ? '' : `<div class="card row" style="margin-top:18px;max-width:560px"><b class="grow">${t('home.where')}</b><button class="btn primary small" data-act="gameDir">${ICON.folder}${t('home.choose')}</button></div>`}
    </div>
    <div class="side rise">${crashCard()}${up}${friends}${news}</div></div>
    <button class="soundbtn" data-act="sound" aria-label="Sound">${muted ? ICON.mute : ICON.sound}</button>`;
}

const personRow = (f, buttons = '') => `<div class="person">${avatar(f, 'has-dot')}<div class="who"><b>${esc(f.name)}</b><span>${esc(f.state ? stateText(f) : '')}</span></div>${buttons}</div>`;

// One family of ports that is not on this PC: what it is, whether it suits this PC, and the way to get it.
function familyRow(f, big) {
  const off = f.fit === 'no' || f.fit === 'linux';
  return `<div class="prow ${f.recommended ? 'best' : ''} ${off ? 'off' : ''}">
    <div class="pname"><b>${esc(f.name)}</b><small>${esc(ver(f.tag))}</small></div>
    <div class="badges">${fitBadge(f)}${f.recommended ? `<span class="tag gold">${ICON.star}${t('lib.recommended')}</span>` : ''}</div>
    <div class="pinfo muted small">${t('lib.d.' + f.id)}</div>
    <div class="pacts">${f.notes ? `<button class="btn small ghost" data-act="notes" data-id="${f.id}">${t('lib.notes')}</button>` : ''}
      <button class="btn small icon" data-act="openRepo" data-id="${f.id}" title="${t('lib.page')}" aria-label="${t('lib.page')}">${ICON.link}</button>
      ${f.unreachable ? `<span class="tag bad">${t('lib.unreachable')}</span>` : off ? '' : `<button class="btn small ${f.recommended || big ? 'primary' : ''}" data-act="install" data-id="${f.id}" ${S.task ? 'disabled' : ''}>${ICON.down}${t('lib.install')}${f.size ? ' · ' + fmtSize(f.size) : ''}</button>`}</div>
  </div>`;
}

function welcomePage() {
  return `<div class="welcome rise"><div class="kicker">${t('welcome.kicker')}</div><h1><span class="grad">${t('welcome.title')}</span></h1>
    <p class="lead">${t('welcome.text')}</p>
    <div class="plist" style="max-width:860px;margin-top:26px">${catalog == null ? `<div class="note">${t('lib.loading')}</div>` : catalog.families.filter(f => f.recommended).map(f => familyRow(f, true)).join('')}</div>
    <div class="row" style="margin-top:14px"><button class="btn" data-act="go" data-page="library">${ICON.library}${t('welcome.all')}</button><button class="btn ghost" data-act="addFolder">${ICON.folder}${t('welcome.have')}</button></div></div>`;
}

// A failed update says "code: detail": shown in the user's language when the code is a known one.
const failText = d => { const [code, ...rest] = d.split(': '); return has('err.' + code) ? t('err.' + code, rest.join(': ')) : t('upd.s.failed', d); };

// One installed port: what it is, where, its updates and what can be done with it.
function portRow(x) {
  const sel = x.folder === S.port?.folder, u = x.update, busy = !!S.task, f = `data-folder="${esc(x.folder)}"`;
  const tone = u.status === 'failed' ? 'bad' : u.available ? 'gold' : '';
  const icon = (act, ic, label, extra = '', off = false) => `<button class="btn small icon" data-act="${act}" ${f} ${extra} title="${label}" aria-label="${label}" ${off ? 'disabled' : ''}>${ic}</button>`;
  return `<div class="prow here ${sel ? 'sel' : ''}">
      <div class="pname"><b>${esc(x.kind)}</b><small>${esc(x.version)}</small></div>
      <div class="badges">${fitBadge(x)}</div>
      <div class="pinfo small"><div class="muted ellipsis" title="${esc(x.folder)}">${esc(x.folder)}</div><div class="upd ${x.setup ? 'gold' : tone}">${x.setup ? t('lmb.wait', esc(x.setup), esc(x.version)) : u.status === 'failed' ? esc(failText(u.detail)) : t('upd.s.' + u.status, esc(ver(u.detail)))}</div></div>
      <div class="pacts">
        ${u.available && familyOf(x.id)?.notes ? `<button class="btn small ghost" data-act="notes" data-id="${x.id}">${t('lib.notes')}</button>` : ''}
        ${u.available ? `<button class="btn small primary" data-act="installUpdate" ${f} ${busy || S.running ? 'disabled' : ''}>${ICON.down}${t('upd.installNow')}</button>` : ''}
        <button class="btn small" data-act="versions" ${f} ${busy ? 'disabled' : ''}>${t('ver.title')}</button>
        ${x.canRuntimes ? `<button class="btn small" data-act="runtimes" ${f} ${busy ? 'disabled' : ''}>${ICON.down}${t('upd.runtimes')}</button>` : ''}
        ${icon('checkUpdate', ICON.refresh, t('upd.check'), '', busy)}
        ${icon('open', ICON.folder, t('lib.folder'), 'data-what="folder"')}
        ${icon('open', ICON.box, t('upd.backups'), 'data-what="backups"')}
        ${x.caches ? icon('clearCache', ICON.sweep, t('cache.tip'), '', busy || S.running) : ''}
        ${icon('removePort', ICON.trash, t('lib.remove'), '', busy || S.running)}
        ${sel ? `<span class="tag ok">${ICON.check}${t('lib.selected')}</span>` : `<button class="btn small primary" data-act="select" ${f}>${t('lib.select')}</button>`}
      </div></div>`;
}

// One list: what is on this PC first, then the families still to install (a family already here is not repeated).
function libraryPage() {
  const missing = (catalog?.families || []).filter(f => !f.installed.length);
  return `<h2 style="margin-top:6px">${t('lib.available')} <small>${t('lib.availableD', esc(S.gpu.name || t('gpu.unknown')))}</small><span class="grow"></span><button class="btn small" data-act="scan" ${scanning ? 'disabled' : ''}>${ICON.refresh}${t('lib.rescan')}</button><button class="btn small" data-act="addFolder">${ICON.plus}${t('lib.add')}</button></h2>
    <div class="plist rise">${[...S.ports].sort((a, b) => (b.folder === S.port?.folder) - (a.folder === S.port?.folder)).map(portRow).join('')}${missing.map(f => familyRow(f, false)).join('')}</div>
    ${catalog == null ? `<div class="note" style="margin-top:12px">${t('lib.loading')}</div>` : ''}`;
}

// ---------- Account and friends ----------
function authHtml() {
  const a = S.account;
  if (a.discordPending) return `<div class="card auth form" style="text-align:center"><h2 style="justify-content:center">Discord</h2><p class="muted">${t('acc.discordWait')}</p><div class="scanline"><i></i></div><button class="btn" data-act="accDiscordCancel">${t('set.cancel')}</button></div>`;
  const field = (id, label, type = 'text', extra = '') => `<label>${label}<input class="field" id="${id}" type="${type}" ${extra}></label>`;
  const forms = {
    login: `${field('a-login', t('acc.login'), 'text', 'autocomplete="username"')}${field('a-password', t('acc.password'), 'password', 'autocomplete="current-password"')}
      <button class="btn primary wide">${t('acc.signin')}</button>
      <div class="row"><button type="button" class="btn small ghost" data-act="authMode" data-mode="forgot">${t('acc.forgot')}</button><span class="grow"></span><button type="button" class="btn small ghost" data-act="authMode" data-mode="register">${t('acc.register')}</button></div>`,
    register: `${field('a-name', t('acc.name'), 'text', `maxlength="20" autocomplete="username" placeholder="${t('acc.nameHint')}"`)}${field('a-email', t('acc.email'), 'email', 'autocomplete="email"')}${field('a-password', t('acc.password'), 'password', 'autocomplete="new-password"')}
      <button class="btn primary wide">${t('acc.register')}</button>
      <div class="row"><span class="grow"></span><button type="button" class="btn small ghost" data-act="authMode" data-mode="login">${t('acc.have')}</button></div>`,
    forgot: `${field('a-email', t('acc.email'), 'email', 'autocomplete="email"')}
      <button class="btn primary wide">${t('acc.forgotSend')}</button>
      <div class="row"><span class="grow"></span><button type="button" class="btn small ghost" data-act="authMode" data-mode="login">${t('acc.have')}</button></div>`,
  };
  return `<div class="card auth"><h2>${t(authMode === 'register' ? 'acc.register' : authMode === 'forgot' ? 'acc.forgot' : 'acc.signin')}</h2>
    ${a.reachable ? '' : `<p class="why" style="margin:0 0 12px">${t('acc.unreachable')}</p>`}
    <div class="form">${a.discord && authMode !== 'forgot' ? `<button class="btn discord wide" data-act="accDiscord">${ICON.discord}${t('acc.discord')}</button><div class="or">${t('acc.or')}</div>` : ''}
    <form class="form" data-form="${authMode}">${forms[authMode]}</form></div></div>`;
}

function friendsPage() {
  const a = S.account;
  if (!a.user) return authHtml();
  const friends = a.friends || [], incoming = a.incoming || [], outgoing = a.outgoing || [];
  const rm = (f, label) => `<button class="btn small ${label ? '' : 'icon'}" data-act="${label ? 'friendRemove' : 'friendAskRemove'}" data-id="${f.id}" data-name="${esc(f.name)}" ${label ? '' : `title="${t('fr.remove')}" aria-label="${t('fr.remove')}"`}>${label || ICON.trash}</button>`;
  return `<div class="two">
    <div class="card"><h3>${t('fr.friends')} · ${friends.length}</h3>
      ${friends.length ? `<div class="people" style="margin-top:8px">${friends.map(f => personRow(f, rm(f))).join('')}</div>` : `<div class="empty">${t('fr.none')}</div>`}</div>
    <div style="display:grid;gap:14px">
      <div class="card form"><h3>${t('fr.add')}</h3><form class="row" data-form="friendAdd" style="flex-wrap:nowrap"><input class="field grow" id="friend-name" maxlength="20" placeholder="${t('fr.addPh')}" spellcheck="false"><button class="btn primary">${ICON.plus}${t('fr.send')}</button></form></div>
      ${incoming.length ? `<div class="card"><h3>${t('fr.incoming')}</h3><div class="people" style="margin-top:8px">${incoming.map(f => personRow(f, `<button class="btn small primary" data-act="friendAccept" data-id="${f.id}">${t('fr.accept')}</button>` + rm(f, t('fr.refuse')))).join('')}</div></div>` : ''}
      ${outgoing.length ? `<div class="card"><h3>${t('fr.outgoing')}</h3><div class="people" style="margin-top:8px">${outgoing.map(f => personRow(f, rm(f, t('fr.cancel')))).join('')}</div></div>` : ''}
    </div></div>`;
}

function accountPage() {
  const u = S.account.user;
  if (!u) return authHtml();
  return `<div class="card auth form"><div class="row">${avatar(u, 'big')}<div class="grow"><b style="font-size:20px">${esc(u.name)}</b><div class="muted small">${esc(u.email || '')}</div></div>${u.discord ? `<span class="tag ok">${ICON.check}${t('acc.discordLinked')}</span>` : ''}</div>
    <form class="row" data-form="rename" style="flex-wrap:nowrap"><input class="field grow" id="a-rename" maxlength="20" value="${esc(u.name)}" aria-label="${t('acc.rename')}" spellcheck="false"><button class="btn">${t('acc.rename')}</button></form>
    <div class="row"><button class="btn" data-act="accLogout">${t('acc.logout')}</button><span class="grow"></span><button class="btn small ghost" data-act="accDelete" data-pw="${u.hasPassword ? 1 : ''}">${t('acc.delete')}</button></div></div>`;
}

// The choice between NGX and Streamline is only shown where the port's program reads it (canFg).
function fgCard() {
  const p = S.port, off = S.running || !!S.task;
  const one = (id, name) => `<button class="${p.fgBackend === id ? 'on' : ''}" data-act="fg" data-v="${id}" ${off ? 'disabled' : ''}>${name}</button>`;
  return `<div class="card"><h3>${t('fg.title')}</h3>
    ${p.canFg ? `<div class="fgpick"><div class="seg">${one('ngx', 'NGX')}${one('streamline', 'Streamline')}</div>
      <span class="tag ${p.streamline ? 'ok' : 'cyan'}">${p.streamline ? ICON.check + t('fg.ready') : ICON.down + t('fg.get')}</span></div>
    <div class="muted small">${t(p.fgBackend === 'streamline' ? 'fg.sl' : 'fg.ngx')}</div>` : ''}
    ${extrasHtml(p, off)}</div>`;
}

// Optional files no port ships, fetched from their publisher on request and removable: one short row each.
// Once installed a row keeps only what is used (its switch, or where it is turned on): the description moves to the name's tooltip.
function extrasHtml(p, off) {
  const row = ({ id, name, version = '', file, size, hint, keep = '', toggle, note }) => `<div class="addon">
    <div class="addon-head"><b title="${hint}">${name}</b>${version ? `<span class="muted small">${version}</span>` : ''}
      ${file ? `<span class="have" title="${t('ex.on')}" aria-label="${t('ex.on')}">${ICON.check}</span>` : ''}
      <span class="grow"></span>
      ${file ? `<button class="btn small icon ghost" data-act="extraRemove" data-id="${id}" data-name="${name}" title="${t('ex.rm', name)}" aria-label="${t('ex.rm', name)}" ${off ? 'disabled' : ''}>${ICON.trash}</button>`
        : `<button class="btn small" data-act="extra" data-id="${id}" ${off ? 'disabled' : ''}>${ICON.down}${t('ex.get')}${size ? ' · ' + fmtSize(size) : ''}</button>`}</div>
    ${!file ? `<div class="muted small">${hint}</div>` : keep ? `<div class="muted small">${keep}</div>` : ''}
    ${!file ? '' : toggle ? `<div class="addon-line"><span>${toggle.label}</span>${sw(toggle.on, toggle.act, `aria-label="${toggle.label}"`, off)}</div>` : note ? `<div class="muted small">${note}</div>` : ''}</div>`;
  return `<div class="extras"><div class="extras-title">${t('extras.title')}</div>
    ${row({ id: 'mfg', name: 'MFG Unlocker', version: '1.7.3', ...p.mfg, hint: t('mfg.hint'), toggle: { label: t('ex.launch'), on: p.mfg.on, act: 'mfg' } })}
    ${row({ id: 'xess', name: 'Intel XeSS', version: '3.0.2', ...p.xess, hint: t('xess.hint'), toggle: { label: t('xess.fg'), on: p.xess.fg, act: 'xessFg' } })}
    ${p.nr.reads ? row({ id: 'nr', name: 'DLSS 5 Neural Rendering', ...p.nr, hint: t('nr.hint') + (p.nr.compat ? ' ' + t('nr.compat') : ''), keep: p.nr.compat ? t('nr.compat') : '', note: t('ex.ingame') }) : ''}
    ${p.frameWarp.reads ? row({ id: 'framewarp', name: 'Reflex 2 Frame Warp', ...p.frameWarp, hint: t('fw.hint'), note: t('ex.ingame') }) : ''}
  </div>`;
}

const SECTIONS = ['picture', 'untested', 'layer'];
function settingRows() {
  const q = filter.trim().toLowerCase();
  const list = cfg.options.filter(o => !q || (o.key + ' ' + o.label + ' ' + o.description).toLowerCase().includes(q));
  const sections = [...new Set([...SECTIONS, ...list.map(o => o.section)])];
  return sections.map(sec => {
    const rows = list.filter(o => o.section === sec);
    if (!rows.length) return '';
    return `<h2>${has('sec.' + sec) ? t('sec.' + sec) : esc(sec)} <small>${rows.length}</small></h2><div class="card group">${rows.map(o => {
      const value = pending.get(o.key) ?? o.value;
      const control = o.free
        ? `<input class="field" data-opt="${esc(o.key)}" value="${esc(value)}" list="dl-${esc(o.key)}"><datalist id="dl-${esc(o.key)}">${o.values.map(v => `<option value="${esc(v)}">`).join('')}</datalist>`
        : `<select class="field" data-opt="${esc(o.key)}">${o.values.map(v => `<option ${v.toLowerCase() === String(value).toLowerCase() ? 'selected' : ''}>${esc(v)}</option>`).join('')}</select>`;
      return `<div class="set ${pending.has(o.key) ? 'changed' : ''}"><div><div class="t">${esc(o.label)}<span class="key mono">${esc(o.key)}</span></div>${o.description ? `<div class="d">${esc(o.description)}</div>` : ''}${o.note ? `<div class="n">${esc(o.note)}</div>` : ''}</div>${control}</div>`;
    }).join('')}</div>`;
  }).join('');
}

// The tabs follow the port in use: one opened through its own launcher keeps its options and mods there.
const subOf = p => SUB.filter(x => x === 'settings' || x === 'log' || (p && (x === 'health' || p.can[x === 'graphics' ? 'tune' : x])));
const subnav = () => `<div class="subnav">${subOf(S.port).map(x => `<button class="${page === x ? 'on' : ''}" data-act="go" data-page="${x}">${t(x === 'settings' ? 'set.general' : 'nav.' + x)}</button>`).join('')}<span class="grow"></span>
  ${S.ports.length > 1 ? `<select class="field" id="portpick" aria-label="${t('nav.library')}">${S.ports.map(x => `<option value="${esc(x.folder)}" ${x.folder === S.port?.folder ? 'selected' : ''}>${esc(x.kind + ' ' + x.version)}</option>`).join('')}</select>` : S.port ? `<span class="tag">${esc(S.port.kind + ' ' + S.port.version)}</span>` : ''}</div>`;

// General: what belongs to Solana itself, then how the selected port starts.
function settingsPage() {
  const p = S.port;
  const launcher = `<h2 style="margin-top:6px">Solana</h2><div class="card group">
    <div class="set"><div class="t">${t('set.language')}</div><select class="field" id="lang">${Object.entries(LANGUAGES).map(([k, v]) => `<option value="${k}" ${k === language() ? 'selected' : ''}>${v}</option>`).join('')}</select></div>
    <div class="set"><div><div class="t">${t('set.version', S.version)}</div></div><button class="btn small" data-act="selfCheck">${ICON.refresh}${t('set.checkUpdate')}</button></div>
    <div class="set"><div><div class="t">${t('set.auto')}</div><div class="d">${t('set.autoD')}</div></div>${sw(S.autoUpdate, 'autoUpdate')}</div>
    <div class="set"><div><div class="t">${t('set.discord')}</div><div class="d">${t('set.discordD')}</div></div>${sw(S.discordPresence, 'discordPresence')}</div>
    <div class="set"><div style="min-width:0"><div class="t">${t('set.installFolder')}</div><div class="d ellipsis" title="${esc(S.installFolder)}">${esc(S.installFolder || t('set.installAsk'))}</div></div><button class="btn small" data-act="installFolder">${ICON.folder}${t('home.choose')}</button></div>
  </div>`;
  if (!p) return subnav() + launcher;
  const line = (label, control) => `<div class="set"><div class="t">${label}</div>${control}</div>`;
  return `${subnav()}${launcher}<h2>${t('set.launch')} <small>${esc(p.kind + ' ' + p.version)}</small></h2><div class="card group">
    <div class="set"><div style="min-width:0"><div class="t">${t('home.gamedir')}</div><div class="d ellipsis ${p.gameDirOk ? '' : 'why'}" title="${esc(p.gameDir)}">${esc(p.gameDir || t('home.missing'))}</div></div><button class="btn small" data-act="gameDir">${ICON.folder}${t('home.choose')}</button></div>
    ${p.ownLauncher ? `<div class="set"><div class="d">${t('home.ownLauncher', esc(p.kind))}</div></div>
    ${p.can.wide ? `<div class="set"><div><div class="t">${t('opt.ultrawide')}</div><div class="d">${t('opt.wideD')}</div></div>${sw(p.ultrawide, 'ultrawide')}</div>` : ''}` : `
    ${line(t('opt.console'), `<div class="seg"><button class="${p.seriesS || p.ps5Pro ? '' : 'on'}" data-act="console" data-v="x">Series X</button><button class="${p.seriesS ? 'on' : ''}" data-act="console" data-v="s">Series S</button><button class="${p.ps5Pro ? 'on' : ''}" data-act="console" data-v="pro" title="${esc(t('opt.ps5pro'))}">PS5 Pro</button></div>`)}
    ${line(t('opt.intro'), sw(p.intro, 'intro'))}
    ${line(t('opt.ultrawide'), sw(p.ultrawide, 'ultrawide')) + line(t('opt.mods', p.modCount), sw(p.mods, 'modsOn'))}`}
  </div>`;
}

// The port's own options, the frame generation and what suits this PC's card.
function graphicsPage() {
  if (!S.port) return subnav() + `<div class="note">${t('err.no_port')}</div>`;
  if (!cfg) return subnav() + `<div class="note">…</div>`;
  const bar = pending.size ? `<div class="applybar"><b class="grow">${t('set.changes', pending.size)}</b>${S.running ? `<span class="why">${t('set.running')}</span>` : ''}<button class="btn" data-act="cancelSettings">${t('set.cancel')}</button><button class="btn primary" data-act="applySettings" ${S.running ? 'disabled' : ''}>${ICON.check}${t('set.apply')}</button></div>` : '';
  // The options themselves come first, on the left; the card and its optional files stay in view beside them.
  const main = `<div class="toolbar"><input class="field grow" id="search" placeholder="${t('set.search')}" value="${esc(filter)}"><button class="btn" data-act="reloadSettings">${ICON.refresh}${t('set.reload')}</button><button class="btn" data-act="open" data-what="data">${ICON.folder}${t('set.file')}</button></div>
    <div class="muted small">${t('set.english')}</div><h2>${t('sec.launch')}</h2><div class="card group"><div class="set"><div class="t">${t('o.resolution')}<span class="key mono">LARP_RESOLUTION</span></div><select class="field" data-pref="resolution">${['default', ...S.port.outputSizes].map(v => `<option ${v === S.port.outputSize ? 'selected' : ''}>${v}</option>`).join('')}</select></div><div class="set"><div><div class="t">${t('o.stream_budget')}<span class="key mono">--stream-budget</span></div><div class="n">default, 2000, 3000…</div></div><input class="field" data-pref="streamBudget" value="${esc(S.port.streamBudget)}"></div></div>
    <div id="setlist">${cfg.options.length ? settingRows() : `<div class="note" style="margin-top:14px">${t('set.none')}</div>`}</div>`;
  return subnav() + `<div class="gfx ${bar ? 'saving' : ''}"><div>${main}</div><aside>${fgCard()}${gpuCard(true)}</aside></div>` + bar;
}

// Why the game stopped, when what it printed names a known cause.
function crashCard() {
  const c = S.crash;
  return !c ? '' : `<div class="card" style="border-color:rgba(255,111,125,.5)"><div class="row"><span class="tag bad">${esc(c.kind)}</span><b class="grow">${t('crash.title', c.code)}</b></div>
    <p class="small" style="margin:10px 0 12px">${t('crash.' + c.why)}</p><div class="row" style="justify-content:flex-end">${page === 'health' ? '' : `<button class="btn small ghost" data-act="go" data-page="health">${t('nav.health')}</button>`}<button class="btn small" data-act="crashSeen">${t('crash.ok')}</button></div></div>`;
}

// The shaders prepared ahead, and what this PC has that a port depends on.
function healthPage() {
  const p = S.port;
  if (!p) return subnav() + `<div class="note">${t('err.no_port')}</div>`;
  const sh = p.shaders, mine = S.task?.kind === 'shaders', off = !!S.task || S.running || !p.gameDirOk;
  const shaders = `<div class="card"><div class="row"><h3 class="grow" style="margin:0">${t('sh.title')}</h3>${sh === 'none' ? '' : `<span class="tag ${sh === 'ready' ? 'ok' : 'warn'}">${t('sh.' + sh)}</span>`}</div>
    <p class="muted small" style="margin:8px 0 ${sh === 'none' ? 0 : 12}px">${t(sh === 'none' ? 'sh.none' : 'sh.d', esc(p.kind))}</p>
    ${sh === 'none' ? '' : mine ? `<div class="row"><span class="grow muted small">${t('sh.running')}</span><button class="btn small" data-act="shadersStop">${t('sh.stop')}</button></div>`
      : `<div class="row" style="justify-content:flex-end"><button class="btn primary small" data-act="shaders" ${off ? 'disabled' : ''}>${t(sh === 'ready' ? 'sh.again' : 'sh.prepare')}</button></div>`}</div>`;
  const shown = c => c.id === 'pagefile' ? t('pc.pagefile.' + c.text, fmtSize(c.bytes)) : c.id === 'ram' ? fmtSize(c.bytes) : c.id === 'disk' ? t('pc.free', esc(c.text), fmtSize(c.bytes))
    : c.id === 'driver' ? esc(c.text) : c.text ? esc(c.text) : t(c.level === 'ok' ? 'pc.fine' : 'pc.off');
  const row = c => `<div class="set"><div style="min-width:0"><div class="t">${t('pc.' + c.id)} <span class="muted small">${shown(c)}</span></div>${c.level === 'ok' ? '' : `<div class="d">${t('pc.' + c.id + '.why')}</div>`}</div>
    <div class="row">${c.level !== 'ok' && (c.id === 'hags' || c.id === 'pagefile') ? `<button class="btn small" data-act="pcOpen" data-id="${c.id}">${t('pc.open')}</button>` : ''}<span class="tag ${c.level}">${t('pc.l.' + c.level)}</span></div></div>`;
  const pc = `<h2>${t('pc.title')}</h2><div class="card group">${health ? health.checks.map(row).join('') : '<div class="set"><div class="d">…</div></div>'}</div>
    <div class="row" style="justify-content:flex-end;margin-top:12px"><button class="btn small" data-act="go" data-page="health">${ICON.refresh}${t('pc.again')}</button></div>`;
  return subnav() + (S.crash ? `<div style="margin-bottom:14px">${crashCard()}</div>` : '') + shaders + pc;
}

function logPage() {
  return `${subnav()}<div class="card"><div class="row"><h3 class="grow" style="margin:0">${t('log.title')}</h3>${S.account.user ? `<button class="btn small ghost" data-act="sendLogs">${t('on.sendLogs')}</button>` : ''}<button class="btn small ghost" data-act="open" data-what="gamelog">${t('log.game')}</button><button class="btn small ghost" data-act="open" data-what="log">${t('log.launcher')}</button></div>
    <div class="mono muted" style="margin-top:8px;user-select:text">${esc(S.port?.line || '')}</div>
    <div class="log mono" id="log" data-empty="${t('log.empty')}" style="max-height:none;height:52vh">${esc(S.log.join('\n'))}</div></div>`;
}

function savesPage() {
  if (!S.port) return `<div class="note">${t('err.no_port')}</div>`;
  if (!saves) return `<div class="note">…</div>`;
  const C = 2 * Math.PI * 31;
  const card = s => {
    const pct = s.story ?? 0;
    const played = s.playedMs != null ? t('sav.played', Math.floor(s.playedMs / 3600000), Math.floor(s.playedMs / 60000) % 60) : '';
    return `<div class="card save lift ${s.active ? '' : 'off'}">
      <div class="ring"><svg viewBox="0 0 76 76"><circle class="bg" cx="38" cy="38" r="31"/><circle class="fg" cx="38" cy="38" r="31" stroke-dasharray="${C}" stroke-dashoffset="${C * (1 - Math.min(pct, 100) / 100)}"/></svg><b>${s.story == null ? '–' : Math.round(pct) + '%'}</b></div>
      <div class="grow" style="min-width:0;display:grid;gap:5px">
        <div class="row"><span class="title grow ellipsis" title="${esc(s.title)}">${esc(s.title || t('sav.untitled'))}</span><button class="btn small icon ghost" data-act="saveDelete" data-id="${esc(s.id)}" title="${t('lib.remove')}" aria-label="${t('lib.remove')}" ${saves.running ? 'disabled' : ''}>${ICON.trash}</button>${sw(s.active, 'saveToggle', `data-id="${esc(s.id)}"`, saves.running)}</div>
        <div class="row"><span class="tag">${esc(s.slot)}</span>${s.auto ? `<span class="tag cyan">${t('sav.auto')}</span>` : ''}<span class="tag ${s.active ? 'ok' : ''}">${t(s.active ? 'sav.active' : 'sav.aside')}</span>${s.error ? `<span class="tag bad" title="${esc(s.error)}">${t('sav.unreadable')}</span>` : ''}</div>
        <div class="muted small">${esc(fmtDate(s.date))}${played ? ' · ' + played : ''}</div>
        ${s.total == null ? '' : `<div class="small muted">${t('sav.total')} · ${s.total.toLocaleString(language(), { maximumFractionDigits: 1 })} %<div class="bar"><i style="width:${Math.min(s.total, 100)}%"></i></div></div>`}
      </div></div>`;
  };
  return `<svg width="0" height="0" style="position:absolute"><defs><linearGradient id="ringgrad" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#ffb347"/><stop offset=".55" stop-color="#ff5f8f"/><stop offset="1" stop-color="#a24bff"/></linearGradient></defs></svg>
    <div class="set" style="margin-top:6px"><div><div class="t">${t('sav.sync')}</div><div class="d">${t('sav.syncD')}</div></div>${sw(S.syncSaves, 'syncSaves')}</div>
    ${saves.running ? `<div class="note" style="margin-top:6px"><b class="why">${t('err.game_running')}</b></div>` : ''}
    <h2>${esc(`${S.port.kind} ${S.port.version}`)} <small>${saves.saves.length}</small><span class="grow"></span>
      ${saves.folder ? `<button class="btn small" data-act="saveImport" ${saves.running ? 'disabled' : ''}>${ICON.plus}${t('sav.import')}</button>` + saves.sources.map(x => `<button class="btn small" data-act="saveCopy" data-from="${esc(x.folder)}" title="${esc(x.folder)}" ${saves.running ? 'disabled' : ''}>${ICON.down}${t('sav.copy', esc(`${x.kind} ${x.version}`), x.count)}</button>`).join('') : ''}</h2>
      ${!saves.folder ? `<div class="note">${t('sav.nodata')}</div>` : saves.saves.length ? `<div class="savegrid rise">${saves.saves.map(card).join('')}</div>` : `<div class="note">${t('sav.empty')}</div>`}`;
}

function modsPage() {
  if (!S.port) return `<div class="note">${t('err.no_port')}</div>`;
  if (!mods) return `<div class="note">…</div>`;
  const off = mods.running ? 'disabled' : '';
  return `<div class="toolbar"><div class="grow"><b>${t('mods.use')}</b><div class="muted small">${t('mods.hint')}${mods.running ? ` <b class="why">${t('err.game_running')}</b>` : ''}</div></div>${sw(S.port.mods, 'modsOn')}
      <button class="btn" data-act="modAdd" ${off}>${ICON.plus}${t('mods.add')}</button><button class="btn" data-act="open" data-what="mods">${ICON.folder}${t('lib.folder')}</button></div>
    ${mods.files.length ? `<div class="card group">${mods.files.map(f => `<div class="set ${f.on && S.port.mods ? '' : 'dimmed'}"><div><div class="t">${esc(f.name)}</div><div class="n">${fmtSize(f.size)} · ${esc(fmtDate(f.date))}</div></div>
      <div class="row">${sw(f.on, 'modToggle', `data-name="${esc(f.name)}"`, mods.running)}<button class="btn small icon" data-act="modRemove" data-name="${esc(f.name)}" title="${t('lib.remove')}" aria-label="${t('lib.remove')}" ${off}>${ICON.trash}</button></div></div>`).join('')}</div>`
      : `<div class="note">${t('mods.empty')}</div>`}
    <div class="muted small mono" style="margin-top:10px;user-select:text">${esc(mods.folder)}</div>`;
}

const RENDER = { home: homePage, library: libraryPage, friends: friendsPage, account: accountPage, saves: savesPage,
  settings: settingsPage, graphics: graphicsPage, mods: () => subnav() + modsPage(), health: healthPage, log: logPage };

// ---------- Drawing ----------
function chrome() {
  const badge = p => p === 'library' && S.ports.some(x => x.update?.available) ? '<i class="dot"></i>' : p === 'friends' && S.account.incoming?.length ? `<i class="count">${S.account.incoming.length}</i>` : '';
  $('#appver').textContent = S.version ? 'v' + S.version : '';
  $('#nav').innerHTML = NAV.map(p => `<button class="navbtn ${p === page || (p === 'settings' && SUB.includes(page)) ? 'on' : ''}" data-act="go" data-page="${p}">${ICON[p]}<span>${t('nav.' + p)}</span>${badge(p)}</button>`).join('');
  $('#gamepill').className = 'pill ' + (S.running ? 'live' : '');
  $('#gamepill').textContent = t(S.running ? 'pill.game' : 'pill.nogame');
  const u = S.account.user;
  $('#account').innerHTML = u ? `${avatar(u)}<span>${esc(u.name)}</span>` : `<span class="avatar guest">${ICON.user}</span><span>${t('acc.signin')}</span>`;
  $('#account').classList.toggle('on', page === 'account');
  document.body.classList.toggle('dim', page !== 'home');
  trailer();
  const task = S.task;
  $('#taskbar').hidden = !task;
  if (task) {
    $('#task-title').textContent = t('task.' + task.kind);
    $('#task-detail').textContent = task.detail + (task.percent >= 0 ? ' · ' + task.percent + ' %' : '');
    $('#task-fill').style.width = Math.max(task.percent, 0) + '%';
    $('#task-fill').parentElement.classList.toggle('unknown', task.percent < 0);
  }
}

// The trailer behind the home page: carried by the app, silent until asked, shown once it really plays (so that
// no black frame flashes first), and taken away while the game runs or the window is hidden.
function trailer() {
  const box = $('#trailer'), want = page === 'home' && !document.hidden;
  if (!want) { box.classList.remove('on'); box.innerHTML = ''; return; }
  if (!box.firstChild) {
    muted = true;
    // Its first three seconds are a rating card: it starts after them, and comes back there when it ends.
    box.innerHTML = '<video src="media/trailer.mp4#t=3" muted playsinline disablepictureinpicture></video>';
    const fresh = box.firstChild;
    fresh.addEventListener('playing', () => box.classList.add('on'), { once: true });
    fresh.addEventListener('ended', () => { fresh.currentTime = 3; fresh.play(); });
  }
  if (box.firstChild.paused) box.firstChild.play().catch(() => { });
}
document.addEventListener('visibilitychange', () => { if (S) trailer(); });

// What the current page shows of the state: redrawn by the timer only when this changes.
const sign = () => JSON.stringify({ ...S, log: 0, task: S.task && { ...S.task, percent: 0 }, scanning, page, catalog, authMode, muted });

function render(animate = true) {
  if (!S) return;
  chrome();
  const html = `<div class="page on ${animate ? '' : 'still'}">${RENDER[page]()}</div>`;
  const pages = $('#pages'), scroll = pages.firstElementChild?.scrollTop ?? 0;
  pages.innerHTML = html;
  if (!animate) pages.firstElementChild.scrollTop = scroll;
  signature = sign();
  const log = $('#log');
  if (log) log.scrollTop = log.scrollHeight;
}

async function go(to) {
  page = to;
  render();
  if (!S.port) return;
  if (to === 'mods') { try { mods = await call('mods'); } catch (e) { toast(errorText(e), 'bad'); } render(false); }
  if (to === 'graphics') { pending.clear(); try { cfg = await call('config'); } catch (e) { cfg = { options: [] }; toast(errorText(e), 'bad'); } render(false); }
  if (to === 'health') { try { health = await call('health'); } catch (e) { toast(errorText(e), 'bad'); } render(false); }
  if (to === 'saves') { try { saves = await call('saves'); } catch (e) { toast(errorText(e), 'bad'); } render(false); }
}

// The families and their latest release: asked at start and every half hour (the app keeps GitHub's answer 20 minutes).
async function loadCatalog() {
  try { catalog = await call('catalog'); } catch { catalog = catalog || { families: [] }; }
  render(false);
}

// An account form: what was typed stays in place when the server refuses, and the field at fault is shown.
async function submit(action, params, done) {
  document.querySelectorAll('.field.bad').forEach(x => x.classList.remove('bad'));
  try {
    S = await call(action, params);
    if (done) toast(done, 'ok');
    render(false);
    return true;
  } catch (e) {
    toast(errorText(e), 'bad');
    const field = { name: '#a-name, #a-rename, #friend-name', email: '#a-email', password: '#a-password', login: '#a-login' }[e?.detail];
    if (field) document.querySelector(field)?.classList.add('bad');
    else if (e?.code === 'api_credentials') document.querySelector('#a-password')?.classList.add('bad');
    return false;
  }
}
const FORMS = {
  login: () => submit('accLogin', { login: $('#a-login').value.trim(), password: $('#a-password').value }),
  register: () => submit('accRegister', { name: $('#a-name').value.trim(), email: $('#a-email').value.trim(), password: $('#a-password').value }),
  forgot: async () => { if (await submit('accForgot', { email: $('#a-email').value.trim() }, t('acc.forgotDone'))) { authMode = 'login'; render(false); } },
  rename: () => submit('accRename', { name: $('#a-rename').value.trim() }),
  friendAdd: async () => { if (await submit('friendAdd', { name: $('#friend-name').value.trim() }, t('fr.sent'))) $('#friend-name').value = ''; },
};

// The app is asked for its state every two seconds (faster during a job); typing is never interrupted.
async function tick() {
  try {
    S = await call('state');
    chrome();
    const typing = ['INPUT', 'TEXTAREA', 'SELECT'].includes(document.activeElement?.tagName) && document.activeElement.id !== 'lang';
    if (S.account.discordPending) S = await call('accDiscordPoll');
    if (sign() !== signature && !typing && !(page === 'graphics' && pending.size)) render(false);
    const log = $('#log'), text = S.log.join('\n');
    if (log && log.textContent !== text) { log.textContent = text; log.scrollTop = log.scrollHeight; }
  } catch { }
  setTimeout(tick, S?.task ? 500 : 2000);
}
// Friends, live: the app asks the server every 30 s; while the friends are on screen, every 10 s.
setInterval(() => { if (S?.account.user && page === 'friends' && !document.hidden) call('beat').then(r => { S = r; if (sign() !== signature) render(false); }).catch(() => { }); }, 10000);

const checkQuietly = () => { if (S?.ports.length && !S.task) call('checkUpdate').then(r => { S = r; render(false); }).catch(() => { }); };
async function modsDo(action, params = {}) {
  try { mods = await call(action, params); S = await call('state'); }
  catch (e) { toast(errorText(e), 'bad'); }
  render(false);
}

// LarpMoreBetter 0.9 makes its program itself, from the player's own game: a long setup, told before it comes over a 0.8.
const nativeSetup = (x, tag) => x.id === 'lmb' && /^0\.[0-8]\b/.test(x.version) && !/^v?0\.[0-8]\b/.test(tag);

// ---------- Actions ----------
const ACTIONS = {
  sound: () => { muted = !muted; const video = $('#trailer video'); if (video) video.muted = muted; render(false); },
  notes: d => { const f = familyOf(d.id); if (f?.notes) showNotes(`${f.name} ${ver(f.tag)}`, f.notes); },
  openRepo: d => call('openRepo', { id: d.id }).catch(e => toast(errorText(e), 'bad')),
  authMode: d => { authMode = d.mode; render(false); },
  accDiscord: () => act('accDiscord'),
  accDiscordCancel: () => act('accDiscordCancel'),
  accLogout: () => act('accLogout'),
  accDelete: async d => { const typed = await ask({ title: t('acc.deleteT'), text: t('acc.deleteD'), ok: t('acc.delete'), input: d.pw ? 'password' : '' }); if (typed) act('accDelete', { password: typed === true ? '' : typed }); },
  friendAccept: d => act('friendAccept', { id: +d.id }),
  friendRemove: d => act('friendRemove', { id: +d.id }),
  friendAskRemove: async d => { if (await ask({ title: t('fr.removeT', d.name), text: '', ok: t('fr.remove') })) act('friendRemove', { id: +d.id }); },
  // A newer Solana found from the settings comes down behind the splash, as at start; then this window closes.
  selfCheck: async () => {
    toast(t('set.checking'));
    const r = await call('selfUpdate', { manual: true }).catch(e => { toast(errorText(e), 'bad'); return null; });
    if (r === false) toast(t('set.upToDate'), 'ok');
  },
  sendLogs: async () => { if (await ask({ title: t('on.sendLogs'), text: t('on.sendLogsText'), ok: t('on.send') })) act('sendLogs', {}, t('on.logsSent')); },
  go: d => go(d.page),
  play: () => act('play'),
  console: d => act('prefs', { seriesS: d.v === 's', ps5Pro: d.v === 'pro' }),
  intro: () => act('prefs', { intro: !S.port.intro }),
  preset: () => act('prefs', { seriesS: S.advice.seriesS }),
  win: d => { call('window', { do: d.do }).catch(() => { }); },
  autoUpdate: async () => { await act('prefs', { autoUpdate: !S.autoUpdate }); if (S.autoUpdate) checkQuietly(); },
  syncSaves: () => act('prefs', { syncSaves: !S.syncSaves }),
  discordPresence: () => act('prefs', { discordPresence: !S.discordPresence }),
  installFolder: () => act('installFolder', { title: t('pick.install') }),
  gameDir: () => act('gameDir', { title: t('home.gamedir') }),
  fg: d => act('fg', { backend: d.v }),
  modsOn: () => act('prefs', { mods: !S.port.mods }),
  ultrawide: () => act('ultrawide', { on: !S.port.ultrawide }),
  modToggle: (d, el) => modsDo('modToggle', { name: d.name, on: !el.classList.contains('on') }),
  modAdd: () => modsDo('modAdd', { title: t('mods.add') }),
  modRemove: async d => { if (await ask({ title: t('rm.title', d.name), text: t('mods.rmText'), ok: t('rm.ok') })) modsDo('modRemove', { name: d.name }); },
  shaders: async () => { if (await act('shaders') && S.port?.shaders === 'ready') toast(t('sh.done'), 'ok'); },
  shadersStop: () => act('shadersStop'),
  pcOpen: d => call('pcOpen', { id: d.id }).catch(e => toast(errorText(e), 'bad')),
  crashSeen: () => act('crashSeen'),
  // The shaders and pipelines the port prepared: it makes them again, saves and settings are elsewhere.
  clearCache: async d => {
    let info;
    try { info = await call('cacheInfo', { folder: d.folder }); } catch (e) { return toast(errorText(e), 'bad'); }
    if (await ask({ title: t('cache.title', `${info.kind} ${info.version}`), text: t('cache.text', fmtSize(info.bytes)), ok: t('cache.ok') })) act('clearCache', { folder: d.folder }, t('cache.done'));
  },
  removePort: async d => {
    let info;
    try { info = await call('portInfo', { folder: d.folder }); } catch (e) { return toast(errorText(e), 'bad'); }
    const text = t('rm.text', esc(info.folder), fmtSize(info.bytes)) + (info.saves ? ` <b class="why">${t('rm.saves', info.saves)}</b>` : '');
    if (await ask({ title: t('rm.title', `${info.kind} ${info.version}`), text, ok: t('rm.ok') })) act('removePort', { folder: d.folder });
  },
  mfg: () => act('mfg', { on: !S.port.mfg.on }),
  xessFg: () => act('xessFg', { on: !S.port.xess.fg }),
  extra: d => act('extra', { id: d.id }),
  extraRemove: async d => { if (await ask({ title: t('ex.rmTitle', d.name), text: t('ex.rmText'), ok: t('lib.remove') })) act('extraRemove', { id: d.id }, t('ex.removed')); },
  scan: async () => { scanning = true; render(false); await act('scan'); scanning = false; render(false); },
  addFolder: () => act('addFolder', { title: t('lib.add') }).then(loadCatalog),
  select: d => act('select', { folder: d.folder }).then(checkQuietly),
  install: async d => { const before = S.port?.folder; const r = await act('install', { id: d.id, title: t('pick.install') }); if (r && r.port?.folder !== before) { toast(t('done.install'), 'ok'); page = 'home'; render(); loadCatalog(); } },
  checkUpdate: d => act('checkUpdate', d.folder ? { folder: d.folder } : {}),
  installUpdate: async d => {
    const x = S.ports.find(p => p.folder === (d.folder || S.port.folder));
    if (!nativeSetup(x, x.update.available) || await ask({ title: t('ver.askT', `${x.kind} ${ver(x.update.available)}`), text: t('lmb.setup'), ok: t('upd.installNow') })) act('installUpdate', { folder: x.folder });
  },
  // Earlier versions: the list is asked of GitHub when it is opened, the chosen one goes the way of an update.
  versions: async d => {
    let v;
    try { v = await call('versions', { folder: d.folder }); } catch (e) { return toast(errorText(e), 'bad'); }
    const tag = await pickVersion(v);
    if (tag && await ask({ title: t('ver.askT', `${v.kind} ${ver(tag)}`), text: t('ver.askD') + (nativeSetup(S.ports.find(p => p.folder === d.folder), tag) ? ' ' + t('lmb.setup') : ''), ok: t('upd.installNow') })) act('installVersion', { folder: d.folder, tag });
  },
  runtimes: d => act('runtimes', { folder: d.folder }),
  open: d => call('open', { what: d.what, folder: d.folder }).catch(e => toast(errorText(e), 'bad')),
  cancelSettings: () => { pending.clear(); render(false); },
  reloadSettings: () => go('graphics'),
  applySettings: async () => {
    const changes = [...pending].map(([key, value]) => ({ key, value, original: cfg.options.find(o => o.key === key).value }));
    try { cfg = await call('saveOptions', { changes }); pending.clear(); S = await call('state'); }
    catch (e) { toast(errorText(e), 'bad'); }
    render(false);
  },
  saveDelete: async d => {
    if (!await ask({ title: t('sav.deleteT'), text: t('sav.deleteD'), ok: t('lib.remove') })) return;
    try { saves = await call('saveDelete', { id: d.id }); }
    catch (e) { toast(errorText(e), 'bad'); }
    render(false);
  },
  saveToggle: async (d, el) => {
    try { saves = await call('saveToggle', { id: d.id, active: !el.classList.contains('on') }); }
    catch (e) { toast(errorText(e), 'bad'); }
    render(false);
  },
  saveImport: async () => {
    try { saves = await call('saveImport', { title: t('sav.import') }); toast(t('sav.done'), 'ok'); }
    catch (e) { toast(errorText(e), 'bad'); }
    render(false);
  },
  saveCopy: async d => {
    try { saves = await call('saveCopy', { from: d.from }); toast(t('sav.done'), 'ok'); }
    catch (e) { toast(errorText(e), 'bad'); }
    render(false);
  },
};

document.addEventListener('click', e => {
  const el = e.target.closest('[data-act]');
  if (el && !el.disabled) ACTIONS[el.dataset.act]?.(el.dataset, el);
});
document.addEventListener('submit', e => { e.preventDefault(); FORMS[e.target.dataset.form]?.(); });
document.addEventListener('change', async e => {
  const el = e.target;
  // Another port: its own settings, and a tab it does not have gives way to the general one.
  if (el.id === 'portpick') { await act('select', { folder: el.value }); cfg = saves = mods = null; go(subOf(S.port).includes(page) ? page : 'settings'); checkQuietly(); return; }
  if (el.id === 'lang') { setLanguage(el.value); await act('prefs', { language: el.value }); return; }
  if (el.dataset.pref) { await act('prefs', { [el.dataset.pref]: el.value.trim() || 'default' }); return; }
  if (el.dataset.opt) {
    const original = cfg.options.find(o => o.key === el.dataset.opt).value;
    el.value.trim().toLowerCase() === original.toLowerCase() || !el.value.trim() ? pending.delete(el.dataset.opt) : pending.set(el.dataset.opt, el.value.trim());
    render(false);
  }
});
document.addEventListener('input', e => {
  if (e.target.id !== 'search') return;
  filter = e.target.value;
  $('#setlist').innerHTML = settingRows();
});

// ---------- Start ----------
// Solana's own update, on the splash: its version, how far the download is.
function updating(m) {
  let splash = $('#splash');
  if (!splash) {  // asked from the settings: the splash is long gone, it comes back
    document.body.insertAdjacentHTML('beforeend', '<div id="splash"><img src="img/logo.png" alt=""><i></i><p hidden></p><div class="bar" hidden><b></b></div></div>');
    splash = $('#splash');
  }
  splash.querySelector('i').hidden = true;
  const text = splash.querySelector('p'), bar = splash.querySelector('.bar');
  text.hidden = bar.hidden = false;
  text.textContent = m.percent >= 100 ? t('upd.install') : t('upd.down', m.version, m.percent);
  bar.firstElementChild.style.width = Math.min(m.percent, 100) + '%';
}
(async () => {
  setLanguage(systemLanguage());
  const update = call('selfUpdate').catch(() => false);
  // The server is asked at once (who is signed in, what the home page shows) while the ports are looked for.
  const home = call('home').catch(() => null);
  try {
    S = await call('state');
    setLanguage(S.language || systemLanguage());
    render();
    S = await call('scan');
  } catch (e) { toast(errorText(e), 'bad'); }
  scanning = false;
  // The splash stays until the account is known, so that the page is not seen signed out and then drawn again;
  // a server that takes more than six seconds is no longer waited for, and its answer is drawn when it comes.
  const answered = await Promise.race([home, new Promise(done => setTimeout(done, 6000, null))]);
  try { if (answered) S = await call('state'); } catch { }
  render();
  if (await update) return;  // the new Solana is starting: this window closes behind its splash
  const splash = $('#splash');
  splash.classList.add('gone');
  setTimeout(() => splash.remove(), 500);
  if (!answered) home.then(late => late && call('state').then(r => { S = r; render(false); })).catch(() => { });
  loadCatalog();
  setInterval(loadCatalog, 30 * 60 * 1000);
  checkQuietly();
  setInterval(checkQuietly, 30 * 60 * 1000);
  tick();
})();
