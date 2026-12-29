// The frame around the pages: signing in, loading, the side bar of a wide screen and the bottom bar of a phone.
// It follows MainView and LoginView of the app window.
import {
  ui, T, h, act, request, pass, useLanguage, telegram, icon, col, row, wrap, card, split, text, title, muted, pill, banner, primary, btn, danger, chip, input, check, value, checked,
  forget, forgetAll, clearFields, clearTicks, newDrawing, picture, everySecond, elapsed, duration, typing, toast, showBusy, wait,
} from '/kit.js';
import { pages, languages } from '/pages.js';

const ICONS = {
  dashboard: 'M3 13h8V3H3v10zm0 8h8v-6H3v6zm10 0h8V11h-8v10zm0-18v6h8V3h-8z',
  cards: 'M20 4H4c-1.1 0-2 .9-2 2v12c0 1.1.9 2 2 2h16c1.1 0 2-.9 2-2V6c0-1.1-.9-2-2-2zm0 14H4V8h16v10zm-8-7l3 4H9l3-4z',
  clock: 'M12 2C6.5 2 2 6.5 2 12s4.5 10 10 10 10-4.5 10-10S17.5 2 12 2zm0 18c-4.4 0-8-3.6-8-8s3.6-8 8-8 8 3.6 8 8-3.6 8-8 8zm.5-13H11v6l5.2 3.2.8-1.3-4.5-2.7V7z',
  heart: 'M12 21.35l-1.45-1.32C5.4 15.36 2 12.28 2 8.5 2 5.42 4.42 3 7.5 3c1.74 0 3.41.81 4.5 2.09C13.09 3.81 14.76 3 16.5 3 19.58 3 22 5.42 22 8.5c0 3.78-3.4 6.86-8.55 11.54L12 21.35z',
  swap: 'M6.99 11L3 15l3.99 4v-3H14v-2H6.99v-3zM21 9l-3.99-4v3H10v2h7.01v3L21 9z',
  trophy: 'M19 5h-2V3H7v2H5c-1.1 0-2 .9-2 2v1c0 2.55 1.92 4.63 4.39 4.94A5.01 5.01 0 0011 15.9V19H7v2h10v-2h-4v-3.1a5.01 5.01 0 003.61-2.96C19.08 12.63 21 10.55 21 8V7c0-1.1-.9-2-2-2zM5 8V7h2v3.82C5.84 10.4 5 9.3 5 8zm14 0c0 1.3-.84 2.4-2 2.82V7h2v1z',
  bot: 'M12 2a2 2 0 012 2c0 .74-.4 1.39-1 1.73V7h4a3 3 0 013 3v7a3 3 0 01-3 3H7a3 3 0 01-3-3v-7a3 3 0 013-3h4V5.73A2 2 0 0110 4a2 2 0 012-2zm-3 10a1.5 1.5 0 100 3 1.5 1.5 0 000-3zm6 0a1.5 1.5 0 100 3 1.5 1.5 0 000-3z',
  plugin: 'M20.5 11H19V7c0-1.1-.9-2-2-2h-4V3.5a2.5 2.5 0 00-5 0V5H4c-1.1 0-1.99.9-1.99 2v3.8H3.5c1.49 0 2.7 1.21 2.7 2.7s-1.21 2.7-2.7 2.7H2V20c0 1.1.9 2 2 2h3.8v-1.5c0-1.49 1.21-2.7 2.7-2.7s2.7 1.21 2.7 2.7V22H17c1.1 0 2-.9 2-2v-4h1.5a2.5 2.5 0 000-5z',
  network: 'M19.35 10.04A7.49 7.49 0 0012 4C9.11 4 6.6 5.64 5.35 8.04A5.994 5.994 0 000 14c0 3.31 2.69 6 6 6h13c2.76 0 5-2.24 5-5 0-2.64-2.05-4.78-4.65-4.96z',
  tv: 'M21 6h-7.59l3.29-3.29L16 2l-4 4-4-4-.71.71L10.59 6H3a2 2 0 00-2 2v12a2 2 0 002 2h18a2 2 0 002-2V8a2 2 0 00-2-2zm0 14H3V8h18v12zM9 10v8l7-4-7-4z',
  gift: 'M20 6h-2.18c.11-.31.18-.65.18-1a2.996 2.996 0 00-5.5-1.65l-.5.67-.5-.68C10.96 2.54 10.05 2 9 2 7.34 2 6 3.34 6 5c0 .35.07.69.18 1H4c-1.11 0-1.99.89-1.99 2L2 19c0 1.11.89 2 2 2h16c1.11 0 2-.89 2-2V8c0-1.11-.89-2-2-2zm-5-2c.55 0 1 .45 1 1s-.45 1-1 1-1-.45-1-1 .45-1 1-1zM9 4c.55 0 1 .45 1 1s-.45 1-1 1-1-.45-1-1 .45-1 1-1zm11 15H4v-2h16v2zm0-5H4V8h5.08L7 10.83 8.62 12 11 8.76l1-1.36 1 1.36L15.38 12 17 10.83 14.92 8H20v6z',
  terminal: 'M20 4H4a2 2 0 00-2 2v12a2 2 0 002 2h16a2 2 0 002-2V6a2 2 0 00-2-2zm0 14H4V8h16v10zM6 17l4-4-4-4-1.4 1.4L7.2 13l-2.6 2.6L6 17zm6-2h6v2h-6v-2z',
  settings: 'M19.14 12.94c.04-.31.06-.63.06-.94s-.02-.63-.06-.94l2.03-1.58a.49.49 0 00.12-.61l-1.92-3.32a.49.49 0 00-.59-.22l-2.39.96a7.03 7.03 0 00-1.62-.94l-.36-2.54a.484.484 0 00-.48-.41h-3.84c-.24 0-.43.17-.47.41l-.36 2.54c-.59.24-1.13.57-1.62.94l-2.39-.96a.49.49 0 00-.59.22L2.74 8.87c-.12.21-.08.47.12.61l2.03 1.58c-.04.31-.06.63-.06.94s.02.63.06.94l-2.03 1.58a.49.49 0 00-.12.61l1.92 3.32c.12.22.37.29.59.22l2.39-.96c.5.38 1.03.7 1.62.94l.36 2.54c.05.24.24.41.48.41h3.84c.24 0 .44-.17.47-.41l.36-2.54c.59-.24 1.13-.56 1.62-.94l2.39.96c.22.08.47 0 .59-.22l1.92-3.32a.49.49 0 00-.12-.61l-2.01-1.58zM12 15.6A3.6 3.6 0 1115.6 12 3.6 3.6 0 0112 15.6z',
  apps: 'M4 8h4V4H4v4zm6 12h4v-4h-4v4zm-6 0h4v-4H4v4zm0-6h4v-4H4v4zm6 0h4v-4h-4v4zm6-10v4h4V4h-4zm-6 4h4V4h-4v4zm6 6h4v-4h-4v4zm0 6h4v-4h-4v4z',
  back: 'M20 11H7.83l5.59-5.59L12 4l-8 8 8 8 1.41-1.41L7.83 13H20v-2z',
  gamepad: 'M21 6H3c-1.1 0-2 .9-2 2v8c0 1.1.9 2 2 2h18c1.1 0 2-.9 2-2V8c0-1.1-.9-2-2-2zm-10 7H8v3H6v-3H3v-2h3V8h2v3h3v2zm4.5 2c-.83 0-1.5-.67-1.5-1.5s.67-1.5 1.5-1.5 1.5.67 1.5 1.5-.67 1.5-1.5 1.5zm4-3c-.83 0-1.5-.67-1.5-1.5S18.67 9 19.5 9s1.5.67 1.5 1.5-.67 1.5-1.5 1.5z',
  lock: 'M18 8h-1V6c0-2.76-2.24-5-5-5S7 3.24 7 6v2H6c-1.1 0-2 .9-2 2v10c0 1.1.9 2 2 2h12c1.1 0 2-.9 2-2V10c0-1.1-.9-2-2-2zm-6 9c-1.1 0-2-.9-2-2s.9-2 2-2 2 .9 2 2-.9 2-2 2zm3.1-9H8.9V6c0-1.71 1.39-3.1 3.1-3.1s3.1 1.39 3.1 3.1v2z',
};
const NAV = [
  { id: 'dashboard', label: 'Özet', short: 'Özet', icon: ICONS.dashboard },
  { id: 'cards', label: 'Kartlar', short: 'Kartlar', icon: ICONS.cards },
  { id: 'hours', label: 'Saat Kas', short: 'Saat', icon: ICONS.clock },
  { id: 'wishlist', label: 'İstek Listesi', short: 'İstek', icon: ICONS.heart },
  { id: 'matcher', label: '1:1 Takas', about: 'Botlar, ZeroTier & MatchHub eşleştirici', icon: ICONS.swap },
  { id: 'achievements', label: 'Başarımlar', about: 'SAM tarzı başarım & istatistik', icon: ICONS.trophy },
  { id: 'asf', label: 'Botlar & ASF', about: 'Çoklu bot, konsol, 2FA, BGR', icon: ICONS.bot },
  { id: 'plugins', label: 'Eklentiler', about: 'Dinamik C# eklenti (.dll) yöneticisi', icon: ICONS.plugin },
  { id: 'remote', label: 'Uzak Ağ', about: 'Raspberry Pi, LAN, ZeroTier & VPN', icon: ICONS.network },
  { id: 'broadcast', label: 'Yayın İzle', about: 'Düşük veri Steam yayını takipçisi', icon: ICONS.tv },
  { id: 'drops', label: 'Droplar', about: 'Twitch & Kick (bilgilendirme)', icon: ICONS.gift },
  { id: 'logs', label: 'Günlük', about: 'Canlı bağlantı ve işlem kayıtları', icon: ICONS.terminal },
  { id: 'settings', label: 'Ayarlar', about: 'Gelişmiş bot, bildirim ve hesap', icon: ICONS.settings },
];
const PRIMARY = ['dashboard', 'cards', 'hours', 'wishlist']; // On the bottom bar of a phone; the rest is under "Araçlar".
const WITHOUT_STEAM = ['asf', 'remote', 'drops', 'wishlist', 'plugins', 'logs', 'settings'];
const POLL = 2000;

const root = document.getElementById('root');
const narrow = matchMedia('(max-width: 779.9px)');
let signIn = null; // What the sign-in page shows, or null while signed in.
let marks = { state: '', notice: '' }, loaded = new Map(), failures = 0, loading = null;

// --- Which page ---
const signedIn = () => ui.state?.auth.signedIn;
const known = page => page === 'tools' || page in pages;
/** The page that is really shown: some need a Steam account, and "Araçlar" is only for phones. */
function current() {
  if (!signedIn()) return WITHOUT_STEAM.includes(ui.page) ? ui.page : 'login';
  return ui.page === 'tools' && !ui.compact ? 'dashboard' : ui.page;
}
const viewKey = () => `${ui.state?.bot.id}|${current()}|${ui.arg[current()] ?? ''}`;

ui.show = (page, arg) => {
  if (page !== ui.page || (arg !== undefined && arg !== ui.arg[page])) forgetAll();
  ui.page = page;
  if (arg !== undefined) ui.arg[page] = arg;
  const hash = '#' + page + (ui.arg[page] ? '/' + ui.arg[page] : '');
  if (location.hash !== hash) history.pushState(null, '', hash);
  render();
  load();
};
ui.select = async id => {
  if (id === ui.state.bot.id) return;
  forgetAll();
  await act('select-bot', { id });
};
function readAddress() {
  const [page, arg] = location.hash.slice(1).split('/');
  if (!known(page)) { ui.page = 'dashboard'; return; }
  ui.page = page;
  if (/^[a-zA-Z]+$/.test(arg || '')) ui.arg[page] = arg;
}
window.addEventListener('popstate', () => { forgetAll(); readAddress(); if (ui.state) { render(); load(); } });

/** Does what the back arrow of the app does. False on a start page. */
function goBack() {
  const page = current();
  if (page === 'dashboard' || page === 'login') return false;
  ui.show(signedIn() && ui.compact && page !== 'tools' && !PRIMARY.includes(page) ? 'tools' : 'dashboard');
  return true;
}
telegram.on.back_button_pressed = goBack;

// --- Loading ---
/** Asks for what changed since the last answer. Only one request at a time; a later call waits and asks again. */
async function load() {
  while (loading) await loading;
  let done;
  loading = new Promise(resolve => { done = resolve; });
  try { return await loadNow(); } finally { loading = null; done(); }
}
async function loadNow() {
  const page = current(), key = viewKey(), before = loaded.get(key);
  const query = new URLSearchParams({ page, arg: ui.arg[page] ?? '', state: marks.state, data: before?.mark ?? '', notice: marks.notice });
  let answer;
  try { answer = await request('/api/v1/web/view?' + query); } catch { answer = { status: 0 }; }
  if (answer.status === 401) { await signedOut(); return false; }
  if (answer.status !== 200 || !answer.json.stateMark) {
    if (++failures === 2) requestRender();
    return false;
  }
  const { json } = answer;
  let changed = failures > 1;
  failures = 0;
  signIn = null;
  ui.live = { ...json.live, at: performance.now() };
  if (json.state) {
    const language = ui.state?.language;
    ui.state = json.state;
    marks.state = json.stateMark;
    if (language !== json.state.language) { await useLanguage(json.state.language); loaded.clear(); }
    changed = true;
  }
  // The account may have changed meanwhile, so the answer is filed under the account it belongs to.
  if (json.data) {
    loaded.set(`${ui.state.bot.id}|${page}|${ui.arg[page] ?? ''}`, { mark: json.dataMark, data: json.data });
    changed = true;
  }
  marks.notice = json.notice;
  if (json.notices.length) toast(json.notices.map(n => n.text).join('\n'), json.notices.some(n => n.isError));
  showBusy();
  if (changed) requestRender();
  return true;
}
ui.refresh = async () => { if (await load() && !signIn) { if (!loaded.has(viewKey())) await load(); render(); } };

async function poll() {
  for (;;) {
    await wait(POLL);
    if (!document.hidden && !signIn) await load();
  }
}
document.addEventListener('visibilitychange', () => { if (!document.hidden && !signIn && ui.state) load(); });

// --- Drawing ---
// New data must not pull a button away from under a finger, or disturb someone who types, scrolls or selects text.
let pending = 0, held = false, scrolledAt = 0;
addEventListener('pointerdown', () => { held = true; }, true);
for (const end of ['pointerup', 'pointercancel']) addEventListener(end, () => setTimeout(() => { held = false; }, 50), true);
addEventListener('scroll', () => { scrolledAt = Date.now(); }, true);
function requestRender() { pending ||= Date.now(); drawIfQuiet(); }
function drawIfQuiet() {
  if (!pending) return;
  const now = Date.now();
  if (held || now - typing.at < 1200 || now - scrolledAt < 300) return;
  if (!getSelection().isCollapsed && now - pending < 10000 && !document.activeElement?.dataset.key) return;
  render();
}
setInterval(drawIfQuiet, 250);

let drawnKey = '';
ui.render = render;
function render() {
  pending = 0;
  ui.compact = narrow.matches;
  const key = signIn ? 'sign-in' : viewKey();
  const focus = document.activeElement?.dataset.key, at = focus && [document.activeElement.selectionStart, document.activeElement.selectionEnd];
  const top = key === drawnKey ? root.querySelector('.scroll')?.scrollTop ?? 0 : 0;
  clearTicks(); clearFields(); newDrawing();
  root.replaceChildren(signIn ? signInPage() : !ui.state ? h('div') : shell());
  drawnKey = key;
  const scroll = root.querySelector('.scroll');
  if (scroll) scroll.scrollTop = top;
  const again = focus && root.querySelector(`[data-key="${CSS.escape(focus)}"]`);
  if (again) {
    again.focus({ preventScroll: true });
    try { again.setSelectionRange(...at); } catch { /* A check box has no text cursor. */ }
  }
  telegram.post('web_app_setup_back_button', { is_visible: !signIn && !!ui.state && !['dashboard', 'login'].includes(current()) });
  showTitle();
}
narrow.addEventListener('change', () => { if (ui.state || signIn) render(); });

const pauseLabel = run => run.waitsUntil ? T('Bekliyor') : T('Duraklatıldı');
function showTitle() {
  const run = !signIn && ui.state?.run;
  document.title = !run || run.mode === 'none' ? 'SteamForge'
    : `SteamForge — ${run.mode === 'cardFarm' ? T('Kartlar') : T('Saat Kas')} (${run.paused ? pauseLabel(run) : duration(elapsed())})`;
}
setInterval(showTitle, 1000);

// --- The frame ---
const logo = (cls, size) => h('div', { class: 'logo ' + cls }, icon(ICONS.gamepad, size));
const scroller = (...children) => h('div', { class: 'scroll' }, h('div', { class: 'page' }, ...children));
const offline = () => failures > 1 && banner(T('Sunucuya ulaşılamıyor, yeniden deneniyor. Tünel yeniden başladıysa yeni adresi Telegram botundan açın.'), 'warn');

function content(page) {
  const data = loaded.get(viewKey())?.data;
  let body;
  if (page === 'tools') body = tools();
  else if (!data) body = [muted(T('Yükleniyor...'))];
  else {
    try { body = pages[page](data, ui.arg[page]); } catch (error) {
      console.error(error);
      body = [banner(T('Sayfa gösterilemedi: {0}', error.message), 'err')];
    }
  }
  return scroller(offline(), ...body);
}

function shell() {
  const page = current();
  if (!signedIn()) return signedOutShell(page);
  return ui.compact ? compactShell(page) : wideShell(page);
}

function backBar(label) {
  return h('div', { class: 'top' }, h('button', { type: 'button', 'aria-label': T('Geri'), onclick: goBack }, icon(ICONS.back, 19)), text('t15 semi cut', label));
}
const accountChips = () => ui.state.bots.length > 1 && wrap('g6', ui.state.bots.map(b => chip(b.loggedIn ? `${b.name} • ${T('Bağlı')}` : b.name, b.selected, () => ui.select(b.id))));

function signedOutShell(page) {
  if (page !== 'login') return h('div', { class: 'compact' }, backBar(T('{0} — Girişe Dön', T(NAV.find(n => n.id === page).label))), content(page));
  return scroller(offline(), accountChips(), wrap('g6', WITHOUT_STEAM.map(id => chip(T(NAV.find(n => n.id === id).label), false, () => ui.show(id)))), login());
}

function wideShell(page) {
  const { state } = ui, tone = { connected: ['Bağlı', 'ok'], reconnecting: ['Yeniden...', 'warn'] }[state.connection] || ['Kopuk', 'err'];
  return h('div', { class: 'wide' },
    h('div', { class: 'rail' },
      h('header', null, row('g10', logo('', 20), col('g1', text('t15 bold', state.app), text('muted tiny cut', state.bots.length > 1 ? 'Bot: ' + state.bot.name : 'v' + state.version)))),
      h('nav', null, NAV.map(n => h('button', { type: 'button', class: 'nav' + (n.id === page ? ' on' : ''), 'aria-current': n.id === page ? 'page' : null, onclick: () => ui.show(n.id) }, icon(n.icon, 17), T(n.label)))),
      h('footer', null, row('g6', pill(T(tone[0]), tone[1]), state.port > 0 && muted('IPC:' + state.port, 'tiny')))),
    h('div', { class: 'main' }, content(page), activeBar(page)));
}

function compactShell(page) {
  const isTool = !PRIMARY.includes(page);
  const button = (id, label, path, on) => h('button', { type: 'button', class: on ? 'on' : '', 'aria-current': on ? 'page' : null, onclick: () => ui.show(id) }, icon(path, 18), label);
  return h('div', { class: 'compact' },
    isTool && page !== 'tools' && backBar(T(NAV.find(n => n.id === page).label)),
    content(page), activeBar(page),
    h('nav', { class: 'bottom' }, PRIMARY.map(id => NAV.find(n => n.id === id)).map(n => button(n.id, T(n.short), n.icon, n.id === page)), button('tools', T('Araçlar'), ICONS.apps, isTool)));
}

function activeBar(page) {
  const { run } = ui.state;
  if (page === 'dashboard' || run.mode === 'none') return null;
  const names = run.games.length ? run.games[0].name + (run.games.length > 1 ? ` +${run.games.length - 1}` : '') : run.title || T('Aktif');
  const clock = text('mono c-acc', '');
  everySecond(() => { clock.textContent = run.paused ? pauseLabel(run) : duration(elapsed()); });
  return h('div', { class: 'active' }, split(
    col('g1', text('t12 semi cut', `${run.mode === 'cardFarm' ? T('Kartlar') : T('Saat Kas')}: ${names}`), clock),
    row('g6', !run.waitsUntil && btn(run.paused ? T('Devam') : T('Duraklat'), () => act(run.paused ? 'resume' : 'pause')), danger(T('Durdur'), () => act('stop')))));
}

const tools = () => [
  title(T('Araçlar')), accountChips(),
  h('div', { class: 'tools' }, NAV.filter(n => !PRIMARY.includes(n.id)).map(n =>
    h('button', { type: 'button', class: 'tool', onclick: () => ui.show(n.id) }, icon(n.icon, 22), text('t14 semi', T(n.label)), muted(T(n.about), 'tiny')))),
];

// --- Signing in to Steam ---
const heading = under => row('g10', logo('l', 26), col('g2', text('t21 bold', ui.state ? `${ui.state.app} v${ui.state.version}` : 'SteamForge'), muted(under)));

function login() {
  const { auth, bot, saved, remember } = ui.state;
  const cancel = () => btn(T('İptal'), () => act('login-cancel'));
  const failed = auth.stage === 'error' || auth.wrongCode;
  const code = () => { const typed = value('guard-code'); if (typed.trim()) act('login-code', { code: typed }, ['guard-code']); };
  const enter = async () => {
    const args = { user: value('steam-user'), password: value('steam-password'), remember: checked('steam-remember') };
    forget('steam-password');
    await act('login', args);
  };
  const body = {
    connecting: () => [muted(T('Bağlanıyor')), cancel()],
    awaitingQrScan: () => [auth.qr && h('div', { class: 'qr' }, picture('data:image/png;base64,' + auth.qr, 'code')), muted(T('Steam mobil uygulaması → Steam Guard → QR Kodu Tara.')), cancel()],
    choosingConfirmation: () => [
      primary(T('Mobil Uygulamadan Onayla (Push)'), () => act('login-push', { push: true })), btn(T('5 Haneli 2FA Kodu Gir'), () => act('login-push')), danger(T('İptal'), () => act('login-cancel'))],
    awaitingDeviceConfirmation: () => [muted(T('Telefonunuzdaki Steam bildirimini onaylamanız bekleniyor...')), cancel()],
    awaitingDeviceCode: () => [input('guard-code', T('5 haneli Steam Guard kodu'), { kind: 'code', enter: code }), row('g8', primary(T('Doğrula'), code), cancel())],
    awaitingEmailCode: () => [input('guard-code', T('E-posta kodu'), { kind: 'code', enter: code }), row('g8', primary(T('Doğrula'), code), cancel())],
  }[auth.stage] || (() => [
    !isSecureContext && banner(T('Bu bağlantı şifreli değil, yazdığınız parolayı aynı ağdakiler görebilir. QR kod ile giriş daha güvenli.'), 'warn'),
    input('steam-user', T('Steam kullanıcı adı'), { value: auth.account }),
    input('steam-password', T('Parola (asla kaydedilmez)'), { kind: 'password', enter }),
    check('steam-remember', T('Oturumu hatırla (yalnızca refresh token şifrelenir)'), remember),
    wrap('g8', primary(T('Giriş Yap'), enter), btn(T('QR Kod ile Giriş'), () => act('login-qr', { remember: checked('steam-remember') }))),
    saved && btn(T('Kayıtlı Oturumla Bağlan'), () => act('login-saved')),
  ]);
  return card('login col g14', heading(`Bot: ${bot.name} • ${ui.state.platform}`), auth.message && banner(auth.message, failed ? 'err' : 'acc'), ...body(), languages());
}

// --- Signing in to this page ---
function signInPage() {
  const enter = async () => {
    const [password, remember] = [value('web-password'), checked('web-remember')];
    if (!password) return;
    forget('web-password');
    const problem = await openSession({ password, remember });
    if (problem) { signIn = { ...signIn, problem }; render(); root.querySelector('input')?.focus(); }
  };
  return h('div', { class: 'scroll' }, h('div', { class: 'page loginpage' }, card('login col g14',
    heading(T('Web arayüzü')), banner(signIn.problem, 'err'),
    input('web-password', T('Web giriş parolası veya IPC parolası'), { kind: 'password', enter }),
    !telegram.active && check('web-remember', T('Bu cihazda hatırla (30 gün)')),
    primary(T('Giriş Yap'), enter))));
}

/** Null when it worked, otherwise what to tell the user. */
async function openSession(body) {
  try {
    const { status, json } = await request('/api/v1/session', body);
    if (status === 404) { pass.set('', false); return await start(); } // No password is set on this device.
    if (!json.token) return json.error || T('Sunucuya ulaşılamıyor.');
    pass.set(json.token, !!body.remember);
    return await start();
  } catch { return T('Sunucuya ulaşılamıyor.'); }
}
async function start() {
  marks = { state: '', notice: '' };
  loaded.clear();
  return await load() ? (render(), null) : T('Sunucuya ulaşılamıyor.');
}

let renewing = false;
async function signedOut() {
  const had = pass.get();
  pass.set('', false);
  if (telegram.active && had && !renewing) { // Telegram's data may still be fresh enough for a new pass.
    renewing = true;
    const { json } = await request('/api/v1/session', { initData: telegram.data }).catch(() => ({ json: {} }));
    renewing = false;
    if (json.token) { pass.set(json.token, false); return; }
  }
  ui.state = null;
  forgetAll();
  loaded.clear();
  signIn ??= { problem: telegram.active && had ? T('Oturum sona erdi. Mini App\'i bottan yeniden açın.') : '' };
  render();
}
ui.signedOut = signedOut;

// --- Start ---
(async () => {
  telegram.post('web_app_ready');
  telegram.post('web_app_expand');
  telegram.post('web_app_set_header_color', { color: '#151f2a' });
  telegram.post('web_app_set_background_color', { color: '#0d131a' });
  telegram.post('web_app_setup_swipe_behavior', { allow_vertical_swipe: false }); // Scrolling up must not close the app.
  readAddress();
  try { await useLanguage((await request('/api/v1/health')).json.language); } catch { /* The page says so below. */ }
  if (telegram.active) {
    const problem = await openSession({ initData: telegram.data });
    if (problem) { signIn = { problem }; render(); }
  } else if (await start() && !signIn) { signIn = { problem: T('Sunucuya ulaşılamıyor.') }; render(); }
  poll();
})();
