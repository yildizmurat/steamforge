// Shared parts of the web interface: talking to the server, translation, and the building blocks of the pages.
// Everything from the server is shown as text and never as HTML, because names and messages come from strangers.

// --- Telegram ---
// The messages of Telegram's own script, so that no foreign script has to be loaded.
// Telegram adds the data only when it opens the page, so it is kept for a reload.
const launch = new URLSearchParams(location.hash.slice(1));
function launchData() {
  const fresh = launch.get('tgWebAppData') || '';
  try {
    if (fresh) sessionStorage.setItem('telegram', fresh);
    return location.pathname === '/mini' ? fresh || sessionStorage.getItem('telegram') || '' : '';
  } catch { return fresh; }
}
export const telegram = { data: launchData(), on: {} };
telegram.active = telegram.data.length > 0;
telegram.post = (type, data = {}) => {
  if (!telegram.active) return;
  try {
    if (window.TelegramWebviewProxy) window.TelegramWebviewProxy.postEvent(type, JSON.stringify(data));
    else if (window.external && 'notify' in window.external) window.external.notify(JSON.stringify({ eventType: type, eventData: data }));
    else if (window.parent !== window) window.parent.postMessage(JSON.stringify({ eventType: type, eventData: data }), 'https://web.telegram.org');
  } catch { /* An older Telegram does not know every message. */ }
};
if (telegram.active) {
  const receiveEvent = (type, data) => telegram.on[type]?.(data);
  window.Telegram = { WebView: { receiveEvent } };
  window.TelegramGameProxy = { receiveEvent };
  window.TelegramGameProxy_receiveEvent = receiveEvent;
  window.addEventListener('message', event => {
    if (event.source !== window.parent) return;
    try { const m = JSON.parse(event.data); receiveEvent(m.eventType, m.eventData); } catch { /* Not one of Telegram's messages. */ }
  });
  if (launch.has('tgWebAppData')) history.replaceState(null, '', location.pathname); // It must not stay in the address.
}

// --- State ---
export const ui = {
  state: null, data: null, live: {}, page: 'dashboard', arg: {}, compact: false, local: {},
  render() {}, refresh() {}, signedOut() {},
};
export const wait = ms => new Promise(done => setTimeout(done, ms));

const store = {
  get() { try { return sessionStorage.getItem('pass') || localStorage.getItem('pass') || ''; } catch { return store.memory || ''; } },
  set(pass, keep) {
    store.memory = pass;
    try {
      sessionStorage.removeItem('pass'); localStorage.removeItem('pass');
      if (pass) (keep ? localStorage : sessionStorage).setItem('pass', pass);
    } catch { /* A private window may refuse to store anything. */ }
  },
  kept() { try { return !!localStorage.getItem('pass'); } catch { return false; } },
};
export const pass = store;

// --- Server ---
export async function request(path, body) {
  const headers = {};
  if (store.get()) headers.Authorization = 'Bearer ' + store.get();
  if (body) headers['Content-Type'] = 'application/json';
  const response = await fetch(path, { method: body ? 'POST' : 'GET', headers, body: body && JSON.stringify(body), cache: 'no-store' });
  let json = {};
  try { json = await response.json(); } catch { /* An error page of the tunnel is not JSON. */ }
  return { status: response.status, json };
}

const running = new Set();
/** Runs an action on the server, shows its message and reloads the page. `fields` are emptied when it worked. */
export async function act(action, args = {}, fields = [], { quiet = false } = {}) {
  const key = action + JSON.stringify(args);
  if (running.has(key)) return { ok: false };
  running.add(key);
  showBusy();
  let result;
  try {
    const { status, json } = await request('/api/v1/web/do', { action, bot: ui.state?.bot.id, ...args });
    if (status === 401) { ui.signedOut(); return { ok: false }; }
    result = 'ok' in json ? json : { ok: false, message: json.error || T('İşlem başarısız.') };
  } catch { result = { ok: false, message: T('Sunucuya ulaşılamıyor.') }; }
  finally { running.delete(key); showBusy(); }
  if (result.message && !quiet) toast(result.message, !result.ok, result.undo && { label: T('Geri al'), run: () => act('undo', { id: result.undo }) });
  if (result.ok) forget(...fields);
  await ui.refresh();
  return result;
}
export function showBusy() { document.getElementById('busy').hidden = running.size === 0 && !(ui.live.busy?.length); }

// --- Language ---
let english = null;
export async function useLanguage(language) {
  document.documentElement.lang = language;
  if (language !== 'en') english = null;
  else if (!english) english = await (await fetch('/en.json')).json();
}
/** Translates a Turkish text. `{0}`, `{1}` stand for the values after it. */
export function T(text, ...values) {
  return find(text).replace(/\{(\d)\}/g, (all, n) => values[n] ?? '');
}
function find(text) {
  if (!english || !text) return text ?? '';
  if (english[text]) return english[text];
  for (const between of [' • ', ' | ', ' — ']) if (text.includes(between)) return text.split(between).map(findPart).join(between);
  return text;
}
function findPart(part) {
  const numbers = []; // The parts are listed on their own, each counting from {0}.
  const key = part.replace(/\{(\d)\}/g, (all, n) => `{${numbers.includes(n) ? numbers.indexOf(n) : numbers.push(n) - 1}}`);
  return (english[key] ?? key).replace(/\{(\d)\}/g, (all, i) => `{${numbers[i]}}`);
}

// --- Elements ---
export function h(tag, props, ...children) {
  const el = document.createElement(tag);
  for (const [name, value] of Object.entries(props || {})) {
    if (value === undefined || value === null || value === false) continue;
    if (name === 'class') el.className = value;
    else if (name.startsWith('on')) el.addEventListener(name.slice(2), value);
    else if (name in el && name !== 'list') el[name] = value;
    else el.setAttribute(name, value);
  }
  el.append(...children.flat(3).filter(c => c !== null && c !== undefined && c !== false && c !== ''));
  return el;
}
const box = kind => (cls, ...children) => h('div', { class: `${kind} ${cls}` }, ...children);
export const col = box('col'), row = box('row'), wrap = box('wrap'), card = box('card');
export const split = (left, right) => h('div', { class: 'split' }, left, right || h('span'));
/** Side by side on a wide screen, below each other on a phone. */
export const adaptive = (left, right) => h('div', { class: 'split stack' }, left, right);
export const media = (left, right) => h('div', { class: 'media' }, left, right);
export const text = (cls, value) => h('div', { class: cls }, value);
export const title = value => h('h1', null, value);
export const section = value => h('h2', null, value);
export const muted = (value, cls = '') => value ? text('muted ' + cls, value) : null;
export const pill = (value, tone = '') => h('span', { class: 'pill ' + tone }, value);
export const banner = (value, tone) => value ? text('banner ' + tone, value) : null;
export const tile = (label, value, tone = '') => h('div', { class: 'tile' }, text('muted tiny cut', label), h('b', { class: tone, title: String(value) }, String(value)));
export const line = () => h('div', { class: 'line' });
const button = kind => (label, onclick, enabled = true) => h('button', { type: 'button', class: kind, onclick, disabled: !enabled }, label);
export const primary = button('btn primary'), btn = button('btn'), danger = button('btn danger');
export const chip = (label, on, onclick) => h('button', { type: 'button', class: 'chip' + (on ? ' on' : ''), 'aria-pressed': String(!!on), onclick }, label);
export const chips = (list, value, pick) => wrap('g6', list.map(o => chip(o.label, o.id === value, () => pick(o.id))));
export const labelled = (label, content) => col('g4', muted(label, 'tiny'), content);

export function icon(path, size = 18) {
  const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
  svg.setAttribute('viewBox', '0 0 24 24'); svg.setAttribute('width', size); svg.setAttribute('height', size); svg.setAttribute('aria-hidden', 'true');
  const p = document.createElementNS('http://www.w3.org/2000/svg', 'path');
  p.setAttribute('d', path);
  svg.append(p);
  return svg;
}

// Pictures are kept between two drawings of a page, so that they do not flicker.
const pictures = new Map();
let drawing = 0;
export function newDrawing() {
  drawing++;
  if (pictures.size > 1500) pictures.clear();
}
export function picture(url, cls) {
  const key = cls + url;
  const known = pictures.get(key) || pictures.set(key, []).get(key);
  let entry = known.find(e => e.used !== drawing);
  if (!entry) {
    const img = h('img', { class: 'pic ' + cls, alt: '', loading: 'lazy', decoding: 'async', referrerPolicy: 'no-referrer' });
    img.addEventListener('error', () => img.classList.add('broken'));
    if (/^(https:\/\/|data:image\/png;)/.test(url || '')) img.src = url; else img.classList.add('broken');
    known.push(entry = { img });
  }
  entry.used = drawing;
  return entry.img;
}
export const gamePicture = (game, cls) => picture(game.pic || `https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/${game.id}/header.jpg`, cls);

// --- Fields ---
// What was typed stays until it is saved or the page is left, also when new data draws the page again.
const drafts = new Map();
let fields = new Map();
export const typing = { at: 0 };
export function clearFields() { fields = new Map(); }
export function forget(...keys) { for (const key of keys) drafts.delete(key); }
export function forgetAll() { drafts.clear(); }
export const value = key => fields.get(key)?.value ?? '';
export const checked = key => fields.get(key)?.checked ?? false;

export function input(key, placeholder, { value: initial = '', kind = 'text', enter, change, cls = '', enabled = true } = {}) {
  const area = kind === 'area';
  const el = h(area ? 'textarea' : 'input', {
    class: cls, placeholder, disabled: !enabled, type: area ? undefined : kind === 'code' ? 'text' : kind, value: drafts.get(key) ?? initial, spellcheck: false, autocapitalize: 'none',
    autocomplete: kind === 'password' ? 'current-password' : kind === 'code' ? 'one-time-code' : 'off', 'aria-label': placeholder,
    oninput: () => { typing.at = Date.now(); drafts.set(key, el.value); change?.(el.value); },
    onkeydown: enter && (event => { if (event.key === 'Enter') { event.preventDefault(); enter(); } }),
  });
  el.dataset.key = key;
  fields.set(key, el);
  return el;
}
export function check(key, label, initial = false) {
  const el = h('input', { type: 'checkbox', checked: drafts.get(key) ?? initial, onchange: () => drafts.set(key, el.checked) });
  fields.set(key, el);
  return h('label', { class: 'check' }, el, label);
}
export function switchRow(label, hint, on, change) {
  const el = h('button', { type: 'button', class: 'switch', role: 'switch', 'aria-checked': String(!!on), 'aria-label': label, onclick: () => {
    const next = el.getAttribute('aria-checked') !== 'true';
    el.setAttribute('aria-checked', String(next));
    change(next);
  } });
  return split(col('g2', text('', label), muted(hint, 'tiny')), el);
}
/** A search box that redraws only its list, so that the keyboard of a phone stays open. */
export function searchList(key, placeholder, rows) {
  const list = col('g8');
  const fill = () => { newDrawing(); list.replaceChildren(...rows((drafts.get(key) ?? '').trim().toLocaleLowerCase('tr')).filter(Boolean)); };
  let timer;
  const el = input(key, placeholder, { kind: 'search', change: () => { clearTimeout(timer); timer = setTimeout(fill, 120); }, enter: () => el.blur() });
  fill();
  return [el, list];
}
export const matches = (query, ...texts) => !query || texts.some(t => String(t).toLocaleLowerCase('tr').includes(query));

// --- Messages ---
let toastTimer;
export function toast(message, isError = false, action = null) {
  const el = document.getElementById('toast');
  clearTimeout(toastTimer);
  const close = () => { el.hidden = true; };
  el.className = isError ? 'err' : '';
  el.replaceChildren(h('span', null, message));
  if (action) el.append(btn(action.label, () => { close(); action.run(); }));
  el.hidden = false;
  toastTimer = setTimeout(close, action ? 12000 : Math.min(12000, 3500 + message.length * 35));
  el.onclick = event => { if (event.target.tagName !== 'BUTTON') close(); };
}
/** For steps that cannot be undone: nothing happens until the button in the message is pressed. */
export const ask = (message, label, run) => toast(message, true, { label, run });

export async function copy(value, message) {
  try {
    if (navigator.clipboard) await navigator.clipboard.writeText(value);
    else { // Browsers offer the clipboard only on https and localhost.
      const area = h('textarea', { value });
      document.body.append(area);
      area.select();
      const ok = document.execCommand('copy');
      area.remove();
      if (!ok) throw new Error();
    }
    toast(message);
  } catch { toast(T('Panoya kopyalanamadı.'), true); }
}
export function open(url) {
  if (!/^https?:\/\//.test(url)) return;
  if (telegram.active) telegram.post('web_app_open_link', { url }); else window.open(url, '_blank', 'noopener,noreferrer');
}

export function duration(seconds) {
  const two = n => String(n).padStart(2, '0');
  const s = Math.max(0, Math.floor(seconds)), hours = Math.floor(s / 3600);
  return (hours ? two(hours) + ':' : '') + two(Math.floor(s % 3600 / 60)) + ':' + two(s % 60);
}

// Texts that change every second. A page adds them while it is drawn.
let ticks = [];
export function clearTicks() { ticks = []; }
export function everySecond(update) { ticks.push(update); update(); }
setInterval(() => ticks.forEach(update => update()), 1000);
export function elapsed() {
  const { run } = ui.state;
  return run.mode === 'none' ? 0 : ui.live.elapsed + (run.paused ? 0 : (performance.now() - ui.live.at) / 1000);
}
export function timer(cls) {
  const el = text('mono c-acc ' + cls, '');
  everySecond(() => { el.textContent = duration(elapsed()); });
  return el;
}
