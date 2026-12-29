// The pages of the web interface. They follow the views of the app window one by one (SteamForge.UI/Views).
import {
  ui, T, h, act, pass, col, row, wrap, card, split, adaptive, media, text, title, section, muted, pill, banner, tile, line, primary, btn, danger, chip, chips,
  labelled, picture, gamePicture, input, check, value, checked, forget, switchRow, searchList, matches, toast, ask, copy, open, timer, everySecond, telegram,
} from '/kit.js';

const EVERYONE = 'ASF'; // The name that stands for all accounts in commands.
const run = command => act('command', { command });
const online = () => ui.state.loggedOn;
const toneOf = { OK: 'c-ok', WARN: 'c-warn', ERR: 'c-err', INFO: 'c-soft' };
/** A choice that lives only in the browser, for example a filter. */
const local = (key, initial) => ui.local[key] ?? initial;
const choose = (key, to) => { ui.local[key] = to; ui.render(); };
const tabs = (page, list, initial) => wrap('g6', list.map(([id, label]) => chip(label, (ui.arg[page] ?? initial) === id, () => ui.show(page, id))));
const more = (names, count) => names.slice(0, count).join(', ') + (names.length > count ? ` +${names.length - count}` : '');

// --- Overview ---
function dashboard(d) {
  const { state } = ui, { run: r, auth } = state, active = r.mode !== 'none', farming = r.mode === 'cardFarm', connected = state.connection === 'connected';
  const names = r.games.length ? more(r.games.map(g => g.name), 4) : r.title || '';
  return [
    !connected && adaptive(
      banner(state.connection === 'reconnecting' ? T("Steam'e yeniden bağlanılıyor...") : T('Steam bağlantısı kesildi.'), 'warn'),
      btn(T('Yeniden Bağlan'), () => act('reconnect'))),
    card('col g10',
      split(
        col('g2', text('bold t21 wrap-any', auth.persona || auth.account),
          muted(`Bot: ${state.bot.name} • ${active ? (farming ? r.phase : T('Saat Kasma')) : T('Boşta')}`)),
        active ? pill(r.waitsUntil ? T('Bekliyor') : r.paused ? T('Duraklatıldı') : T('Aktif'), r.paused ? 'warn' : 'ok') : pill(connected ? T('Hazır') : T('Kopuk'), 'acc')),
      active && split(
        col('g3', text('t14 semi wrap-any', names), muted(farming ? T('Düşen: {0} • Kalan: {1}', r.dropped, r.left) : r.waitsUntil ? startsAt(r.waitsUntil) : T('Hedef: {0}', r.target))),
        timer('big')),
      active && r.confirmed && row('', pill(T('Sunucu doğruladı: {0}', r.confirmed), 'ok cut')),
      active
        ? wrap('g8',
          !r.waitsUntil && btn(r.paused ? T('Devam Et') : T('Duraklat'), () => act(r.paused ? 'resume' : 'pause')),
          danger(T('Durdur'), () => act('stop')),
          farming && btn(T('Kartları Şimdi Kontrol Et'), () => act('check')))
        : wrap('g8',
          primary(T('Kart Düşürmeyi Başlat ({0})', d.cards), () => act('farm'), connected),
          btn(T('Saat Kas'), () => ui.show('hours')), btn(T('1:1 Takas Eşleştir'), () => ui.show('matcher')),
          btn(T('Eklentiler'), () => ui.show('plugins')), btn(T('Uzak Ağ / RPi'), () => ui.show('remote')))),
    h('div', { class: 'tiles' },
      tile(T('Kalan Kart'), d.cards, d.cards > 0 ? 'c-acc' : 'c-ok'), tile(T('Kartlı Oyun'), d.gamesWithCards), tile(T('Kütüphane'), d.library), tile(T('Cüzdan'), d.wallet, 'c-ok')),
    state.bots.length > 1 && fleet(false),
    card('col g8',
      split(section(T('Son İşlemler')), btn(T('Tümü'), () => ui.show('logs'))),
      col('g3', d.logs.length ? d.logs.map(logLine) : muted(T('Henüz günlük kaydı yok.')))),
  ];
}
const logLine = (e, i, all, withSource) => text('mono tiny ' + toneOf[e.tag], `[${e.time}] [${e.tag}] ${withSource ? `[${e.source}] ` : ''}${e.text}`);

// --- Accounts ---
function fleet(manage, leftovers = []) {
  const { bots } = ui.state;
  return col('g8',
    bots.length > 1 && card('col g8',
      section(T('Tüm Hesaplar ({0})', bots.length)),
      wrap('g6',
        primary(T('Kart Düşür'), () => run(`!farm ${EVERYONE}`)), btn(T('Saat Kas'), () => run(`!boost ${EVERYONE}`)), btn(T('Duraklat'), () => run(`!pause ${EVERYONE}`)),
        btn(T('Devam Et'), () => run(`!resume ${EVERYONE}`)), btn(T('Durdur'), () => run(`!reset ${EVERYONE}`)), btn(T('Bağlan'), () => run(`!start ${EVERYONE}`)),
        danger(T('Bağlantıyı Kes'), () => run(`!stop ${EVERYONE}`)))),
    bots.map(b => account(b, manage)),
    manage && leftovers.length > 0 && card('', adaptive(
      col('g3', section(T('Silinmiş Botlardan Kalan Veri')), muted(T('Diskte duruyor: {0}', leftovers.join(', ')))),
      danger(T('Kalıcı Olarak Sil'), () => ask(
        T('Şu botların verisi diskten kalıcı olarak silinecek, içinde 2FA anahtarı varsa geri alınamaz: {0}', leftovers.join(', ')), T('Kalıcı Olarak Sil'), () => run('!purge onayla'))))));
}

function account(b, manage) {
  const [label, tone] = !b.loggedIn ? (b.connection === 'reconnecting' ? [T('Yeniden bağlanıyor'), 'warn'] : [T('Kapalı'), ''])
    : b.mode === 'none' ? [T('Boşta'), 'acc'] : b.waitsUntil ? [T('Bekliyor'), 'warn'] : b.paused ? [T('Duraklatıldı'), 'warn'] : b.mode === 'cardFarm' ? [T('Kart düşürüyor'), 'ok'] : [T('Saat kasıyor'), 'ok'];
  const facts = [b.account || T('Giriş yapılmadı'), b.loggedIn && T('{0} kart', b.cards), b.waitsUntil && startsAt(b.waitsUntil), b.wallet, b.keys > 0 && `BGR: ${b.keys}`].filter(Boolean);
  return card('small col g8 ' + (b.selected ? 'hi' : 'up'),
    col('g3',
      wrap('g6', text('t15 bold wrap-any', b.name), pill(label, tone), b.selected && pill(T('Seçili'), 'acc'), b.has2fa && pill('2FA', 'acc')),
      muted(facts.join(' • ')), b.games.length > 0 && muted(more(b.games, 3), 'tiny')),
    wrap('g6',
      !b.selected && btn(T('Seç'), () => ui.select(b.id)),
      !b.loggedIn
        ? b.saved ? primary(T('Bağlan'), () => run(`!start ${b.name}`)) : primary(T('Giriş Yap'), async () => { await ui.select(b.id); ui.show('dashboard'); })
        : [
          b.mode === 'none'
            ? [primary(T('Kart Düşür'), () => run(`!farm ${b.name}`)), btn(T('Saat Kas'), () => run(`!boost ${b.name}`))]
            : [!b.waitsUntil && (b.paused ? primary(T('Devam Et'), () => run(`!resume ${b.name}`)) : btn(T('Duraklat'), () => run(`!pause ${b.name}`))), btn(T('Durdur'), () => run(`!reset ${b.name}`))],
          btn(T('Bağlantıyı Kes'), () => run(`!stop ${b.name}`)),
        ],
      manage && !b.main && danger(T('Sil'), () => ask(
        T('{0} silinecek: oturumu, 2FA anahtarları, CD anahtarları ve ayarları diskten kalıcı olarak gider, geri alınamaz.', b.name), T('Kalıcı Olarak Sil'), () => run(`!removebot ${b.name} onayla`)))));
}

// --- Card farming ---
function cards(d) {
  const { run: r } = ui.state, farming = r.mode === 'cardFarm', connected = ui.state.connection === 'connected', first = r.games[0];
  const set = values => act('settings', { values, quiet: true });
  return [
    banner(d.error, 'err'),
    card('col g10',
      split(
        col('g2', title(T('Kart Düşürme')), muted(T('{0} oyun • {1} kalan kart • Öncelik: {2} • Hariç: {3}', d.badges.length, d.total, d.priority, d.excluded))),
        farming ? timer('t21') : text('mono c-acc t21', '00:00')),
      wrap('g6',
        farming ? danger(T('Durdur'), () => act('stop')) : primary(T('Kart Kasmayı Başlat'), () => act('farm'), connected && d.badges.length > 0),
        farming && btn(r.paused ? T('Devam') : T('Duraklat'), () => act(r.paused ? 'resume' : 'pause')),
        farming && btn(T('Şimdi Kontrol Et'), () => act('check')),
        btn(T('Yenile'), () => act('refresh-badges'), connected && !d.loading),
        btn(T('Token Yenile'), () => act('refresh-badges', { token: true }), connected && !d.loading)),
      labelled(T('Strateji'), chips(d.strategies, d.strategy, id => set({ cardStrategy: id }))),
      labelled(T('ASF Sıralama (FarmingOrders)'), chips(d.orders, d.order, id => set({ cardSortOrder: id })))),
    farming && first && card('up', media(
      gamePicture({ id: first.appId, pic: d.badges.find(b => b.id === first.appId)?.pic }, 'p138'),
      col('g3', row('', pill(r.phase, 'ok')), text('t15 bold wrap-any', first.name + (r.games.length > 1 ? ' ' + T('(+{0} oyun)', r.games.length - 1) : '')),
        muted(T('Bu oturum düşen: {0} • Kalan: {1}', r.dropped, r.left))))),
    ...searchList('badge-search', T('Rozet / oyun adı veya AppID ara...'), q => {
      const shown = d.badges.filter(b => matches(q, b.name, b.id));
      if (!shown.length) return [card('', muted(d.badges.length ? T('Aramayla eşleşen oyun yok.') : T('Düşürülecek kart hakkı olan oyun bulunamadı.')))];
      return shown.slice(0, 150).map(b => card('thin ' + (b.off ? 'deep' : 'up'), adaptive(
        media(gamePicture(b, 'p78'), col('g2', text('semi wrap-any' + (b.off ? ' c-muted' : ''), b.name),
          muted(`ID ${b.id} • ${b.hours} • ${T('{0} kart kaldı', b.left)}` + (b.level > 0 ? ' • ' + T('Sv.{0}', b.level) : ''), 'tiny'))),
        row('g6',
          chip(b.prio ? T('★ Öncelik') : T('☆ Öncelik'), b.prio, () => act('priority', { app: b.id })),
          chip(b.off ? T('Hariç') : T('Dahil'), b.off, () => act('exclude', { app: b.id }))))));
    }),
  ];
}

// --- Hours ---
const startsAt = time => T('Saat {0} olunca başlar', time);

/** Boost only at these hours. The server knows them as minutes of the day. */
function boostHours(d) {
  const set = (values, quiet, fields) => act('settings', { values, quiet }, fields);
  const minute = key => { const [h, m] = value(key).split(':'); return m === undefined ? NaN : h * 60 + +m; };
  const save = () => {
    const [from, until] = [minute('hours-from'), minute('hours-until')];
    if (isNaN(from) || isNaN(until)) return toast(T('Saati 22:00 biçiminde yazın.'), true);
    set({ boostFromMinute: from, boostUntilMinute: until }, false, ['hours-from', 'hours-until']);
  };
  const field = (key, label, time) => labelled(label, input(key, label, { kind: 'time', value: time, enter: save }));
  return col('g6',
    switchRow(T('Yalnız belirli saatlerde kas'), T("Bu saatlerin dışında bekler, her gün kendiliğinden devam eder. SteamForge'un çalıştığı cihazın saati geçerlidir."), d.hoursOnly, on => set({ boostHoursOnly: on }, true)),
    d.hoursOnly && h('div', { class: 'fields hours' }, field('hours-from', T('Başlangıç'), d.from), field('hours-until', T('Bitiş'), d.until), btn(T('Saatleri Kaydet'), save)),
    ui.state.run.waitsUntil && banner(startsAt(ui.state.run.waitsUntil), 'warn'));
}

function hours(d) {
  const boosting = ui.state.run.mode === 'hourBoost', connected = ui.state.connection === 'connected', selected = new Set(d.selected), order = local('hourOrder', 'selected');
  const byName = (a, b) => a.name.localeCompare(b.name, 'tr');
  const sorted = [...d.games].sort({
    selected: (a, b) => selected.has(b.id) - selected.has(a.id) || b.minutes - a.minutes || byName(a, b),
    most: (a, b) => b.minutes - a.minutes || byName(a, b), least: (a, b) => a.minutes - b.minutes || byName(a, b), name: byName,
  }[order]);
  const add = () => act('add-game', { app: value('manual-id'), name: value('manual-name') }, ['manual-id', 'manual-name']);
  return [
    banner(d.error, 'warn'),
    card('col g10',
      split(col('g2', title(T('Saat Kasma')), muted(T('{0} / {1} oyun seçili • Kütüphane: {2}', selected.size, d.max, d.games.length))),
        btn(T('Kütüphaneyi Yenile'), () => act('refresh-games'), connected && !d.loading)),
      labelled(T('Hedef Süre'), chips(d.targets, d.target, id => act('settings', { values: { targetDurationMinutes: id }, quiet: true }))),
      boostHours(d),
      input('hour-title', T('Özel oyun başlığı (opsiyonel, ör. SteamForge ile boşta)'), { value: d.title }),
      wrap('g8',
        boosting ? danger(T('Durdur'), () => act('stop')) : primary(T('Saat Kasmayı Başlat'), () => act('boost', { title: value('hour-title') }, ['hour-title']), connected),
        boosting && btn(T('Listeyi Canlı Uygula'), () => act('boost-apply', { title: value('hour-title') }, ['hour-title']), connected),
        selected.size > 0 && btn(T('Seçimi Temizle'), () => act('boost-clear'))),
      h('div', { class: 'fields' }, input('manual-id', T('Manuel AppID (ör. 730)'), { enter: add }), input('manual-name', T('Oyun adı (opsiyonel)'), { enter: add }), btn(T('+ Manuel Ekle'), add))),
    chips([{ id: 'selected', label: T('Seçili Önce') }, { id: 'most', label: T('Süre ↓') }, { id: 'least', label: T('Süre ↑') }, { id: 'name', label: T('Ad A-Z') }], order, id => choose('hourOrder', id)),
    ...searchList('game-search', T('Oyun adı veya AppID ara...'), q => {
      const shown = sorted.filter(g => matches(q, g.name, g.id));
      return [
        ...shown.slice(0, 200).map(g => {
          const on = selected.has(g.id);
          const box = h('input', { type: 'checkbox', checked: on, 'aria-label': g.name, onchange: async () => { if (!(await act('boost-select', { app: g.id, on: box.checked })).ok) box.checked = on; } });
          return card('thin ' + (on ? 'hi' : 'up'), split(
            h('label', { class: 'media' }, row('g10', box, gamePicture(g, 'p78')),
              col('g2', text('wrap-any', g.name), muted(`ID ${g.id} • ${g.hours}` + (g.manual ? ' • ' + T('Manuel') : ''), 'tiny'))),
            g.manual && danger(T('Sil'), () => act('remove-game', { app: g.id }))));
        }),
        !shown.length && d.games.length > 0 && card('', muted(T('Aramayla eşleşen oyun yok.'))),
        shown.length > 200 && muted(T('İlk {0} / {1} oyun gösteriliyor. Diğerleri için arama kutusunu kullanın.', 200, shown.length), 'tiny'),
      ];
    }),
  ];
}

// --- Achievements ---
function achievements(d) {
  const load = (app, name = '') => act('ach-load', { app, name }, ['ach-app']);
  const head = card('col g8',
    title(T('Başarımlar & İstatistikler (SAM)')), muted(T('Sunucu korumalı (permission ≠ 0) başarım ve istatistikler salt okunur işaretlenir ve değiştirilmez.')),
    split(input('ach-app', T('AppID girin (ör. 730)'), { value: d.game ? String(d.game.app) : '', enter: () => load(value('ach-app')) }), primary(T('Yükle'), () => load(value('ach-app')), online())));
  if (!d.game) {
    return [banner(d.error, 'err'), head, section(T('Kütüphaneden Hızlı Seç')), ...(d.games || []).map(g => card('thin up', split(
      media(gamePicture(g, 'p72'), col('g1', text('wrap-any', g.name), muted(`ID ${g.id} • ${g.hours}`, 'tiny'))), btn(T('Aç'), () => load(g.id, g.name), online()))))];
  }

  // What was changed but not saved. It belongs to this state of this game, so loading or saving starts anew.
  if (ui.edit?.game !== d.game) ui.edit = { game: d.game, on: new Map(d.game.achievements.map(a => [a.id, a.on])), stats: {} };
  const { edit } = ui, list = d.game.achievements, tab = local('achTab', 'list'), filter = local('achFilter', 'all'), reveal = local('achHidden', false);
  const setAll = to => { for (const a of list) if (!a.locked) edit.on.set(a.id, to(a)); ui.render(); };
  const save = reset => act('ach-save', { app: d.game.app, reset, achievements: Object.fromEntries(edit.on), stats: edit.stats });
  const shown = list.filter(a => ({ all: true, on: edit.on.get(a.id), off: !edit.on.get(a.id), hidden: a.hidden, locked: a.locked })[filter]);
  return [
    banner(d.error, 'err'), head,
    card('col g10',
      split(col('g2', section(`${d.game.name} (ID ${d.game.app})`), muted(T('{0} / {1} başarım açık • {2} istatistik', [...edit.on.values()].filter(Boolean).length, list.length, d.game.stats.length))),
        btn(T('Oyun Değiştir'), () => act('ach-close', {}, ['ach-app']))),
      wrap('g6',
        chip(T('Başarımlar ({0})', list.length), tab === 'list', () => choose('achTab', 'list')), chip(T('İstatistikler ({0})', d.game.stats.length), tab === 'stats', () => choose('achTab', 'stats')),
        primary(T('Değişiklikleri Kaydet'), () => save(false), online()),
        btn(T('Hepsini Aç'), () => setAll(() => true)), btn(T('Hepsini Kilitle'), () => setAll(() => false)), btn(T('Tersine Çevir'), () => setAll(a => !edit.on.get(a.id))),
        chip(reveal ? T('Gizliler Açık') : T('Gizlileri Göster'), reveal, () => choose('achHidden', !reveal)),
        danger(T('Tümünü Sıfırla'), () => ask(T('Bu oyunun bütün başarımları ve istatistikleri Steam\'de sıfırlanacak, geri alınamaz.'), T('Tümünü Sıfırla'), () => save(true)), online())),
      tab === 'list' && chips([{ id: 'all', label: T('Tümü') }, { id: 'on', label: T('Açık') }, { id: 'off', label: T('Kilitli') }, { id: 'hidden', label: T('Gizli') }, { id: 'locked', label: T('Korumalı') }],
        filter, id => choose('achFilter', id))),
    ...(tab === 'list'
      ? shown.slice(0, 300).map(a => {
        const on = edit.on.get(a.id);
        return card('thin up', split(
          h('label', { class: 'media' },
            row('g10', h('input', { type: 'checkbox', checked: on, disabled: a.locked, 'aria-label': a.name, onchange: event => { edit.on.set(a.id, event.target.checked); ui.render(); } }), picture(on ? a.icon : a.gray, 'p38')),
            col('g2', wrap('g6', text('semi wrap-any', a.name), a.locked && pill(T('Korumalı'), 'warn s'), a.hidden && pill(T('Gizli'), 's')),
              muted(a.hidden && !on && !reveal ? T("Gizli başarım (görmek için 'Gizlileri Göster')") : a.text || a.id, 'tiny'))),
          a.on !== on && pill(T('Değişti'), 'acc s')));
      })
      : d.game.stats.slice(0, 200).map(s => card('thin up', split(
        col('g1', wrap('g6', text('wrap-any', s.name), pill(s.type, 'acc s'), s.locked && pill(T('Korumalı'), 'warn s'), s.up && pill(T('Sadece Artar'), 's')), muted(`${s.apiName} (ID ${s.id})`, 'tiny')),
        input(`stat:${d.game.app}:${s.id}`, T('Değer'), { value: edit.stats[s.id] ?? s.value, cls: 'narrow', enabled: !s.locked, change: v => { edit.stats[s.id] = v; } }))))),
  ];
}

// --- Bots and ASF tools ---
function asf(d, tab) {
  return [
    title(T('Botlar & ASF Araçları')),
    tabs('asf', [['bots', T('Botlar')], ['console', T('Komut Konsolu')], ['guard', T('2FA & Onaylar')], ['keys', T('BGR & Lisans')]], 'bots'),
    ...({ console: asfConsole, guard: asfGuard, keys: asfKeys }[tab] || asfBots)(d),
  ];
}
function asfBots(d) {
  const add = () => act('add-bot', { name: value('bot-name') }, ['bot-name']);
  return [
    card('col g8', section(T('Yeni Bot Profili Ekle')), muted(T("Her bot ayrı şifreli oturum, ayar, 2FA ve BGR deposuna sahiptir. 'main' profili ana depoyu kullanır.")),
      split(input('bot-name', T('Yeni bot adı (ör. yan_hesap)'), { enter: add }), primary(T('+ Ekle'), add))),
    fleet(true, d.leftovers),
  ];
}
function asfConsole(d) {
  const execute = command => act('command', { command }, ['command'], { quiet: true }); // The answer appears in the list below.
  const send = () => value('command').trim() && execute(value('command'));
  return [
    card('col g10',
      split(section(T('ASF Komut Konsolu')), btn(T('Temizle'), () => act('clear-console'))),
      wrap('g6', ['!help', '!sa', '!bots', '!farm', '!pause', '!resume', '!reset', '!2fa', '!balance', '!points', '!match', '!plugins', '!version'].map(c => chip(c, false, () => execute(c)))),
      split(input('command', T('Komut yazın (ör. !status ASF, !play 730, !farm, !ping, !help)...'), { enter: send }), primary(T('Gönder'), send))),
    ...d.history.map(e => card('thin up col g4', text('mono c-acc', `[${e.time}] ${e.command}`), text('mono' + (e.error ? ' c-err' : ''), e.text))),
  ];
}
function asfGuard(d) {
  if (!d.guard) {
    return [card('col g10',
      section(T('2FA (.maFile) İçe Aktar')), muted(T('Sırlar cihazınızda AES-256-GCM ile şifrelenir. Giriş sırasında 2FA kodu otomatik üretilir.')),
      input('mafile', T('.maFile JSON içeriğini yapıştırın...'), { kind: 'area' }), row('', primary(T('.maFile Kaydet'), () => act('guard-import', { json: value('mafile') }, ['mafile']))),
      line(), section(T('Veya Manuel Gir')),
      input('shared', 'shared_secret (Base64)', { kind: 'password' }), input('identity', T('identity_secret (Base64, onaylar için opsiyonel)'), { kind: 'password' }),
      input('device', T("device_id (boş bırakılırsa SteamID'den üretilir)")),
      row('', btn(T('Manuel Anahtar Kaydet'), () => act('guard-manual', { shared: value('shared'), identity: value('identity'), device: value('device') }, ['shared', 'identity', 'device']))))];
  }
  const left = text('muted', ''), bar = h('i');
  everySecond(() => {
    const seconds = Math.max(0, Math.ceil(d.guard.until - Date.now() / 1000));
    left.textContent = T('{0} sn kaldı', Math.min(30, seconds));
    bar.style.width = Math.min(100, seconds / 30 * 100) + '%';
  });
  return [
    card('col g10',
      split(section(T('Aktif Steam Guard (TOTP)')), danger(T('2FA Kaldır'), () => ask(T('Bu hesabın 2FA anahtarı bu cihazdan silinecek. Yedeğiniz yoksa geri alınamaz.'), T('2FA Kaldır'), () => act('guard-remove')))),
      split(col('g2', text('mono c-acc big', d.guard.code), left), primary(T('Kodu Kopyala'), () => copy(d.guard.code, T('2FA kodu kopyalandı.')))),
      h('div', { class: 'bar' }, bar),
      wrap('g8', btn(T('Mobil Onayları Yenile'), () => act('confirm-list'), online()),
        primary(T('Tümünü Onayla'), () => ask(T('Bekleyen bütün mobil onaylar kabul edilecek, takaslar ve satışlar dahil.'), T('Tümünü Onayla'), () => act('confirm-all')), online()))),
    ...d.confirmations.map(c => card('thin up', adaptive(col('g2', text('semi wrap-any', c.title), muted([c.type, c.summary].filter(Boolean).join(' • '), 'tiny')),
      row('g6', primary(T('Onayla'), () => act('confirm-one', { id: c.id, allow: true })), danger(T('İptal'), () => act('confirm-one', { id: c.id, allow: false })))))),
  ];
}
function asfKeys(d) {
  const tone = { used: 'ok', unused: 'acc' };
  return [
    card('col g10',
      section(T('BGR — Arka Plan Anahtar Etkinleştirici ({0} bekliyor)', d.unused)),
      input('keys', T('Steam CD anahtarlarını yapıştırın (satır başına 1 veya virgülle; ör. AAAAA-BBBBB-CCCCC Oyun Adı)'), { kind: 'area' }),
      wrap('g8', primary(T('Kuyruğa Ekle'), () => act('keys-add', { text: value('keys') }, ['keys'])),
        d.running ? danger(T('BGR Durdur'), () => act('keys-stop')) : btn(T('BGR Başlat'), () => act('keys-start'), online() && d.unused > 0),
        btn(T('Tamamlananları Sil'), () => act('keys-clear'))),
      line(), section(T('Ücretsiz Lisans Ekle (!addlicense)')),
      split(input('license', T("Ücretsiz AppID'ler (ör. 730, 570, 440)")), btn(T('Lisans Ekle'), () => act('license', { text: value('license') }, ['license']), online()))),
    ...d.keys.map(k => card('thin up', split(col('g2', text('mono', k.key + (k.note ? ` — ${k.note}` : '')), muted(k.detail, 'tiny')), pill(k.status, tone[k.status] || 'warn')))),
  ];
}

// --- Trades ---
function matcher(d, tab) {
  return [
    title(T('1:1 Kart Takas Eşleştirici (Kendi Motorumuz)')),
    muted(T('Üçüncü parti SteamTradeMatcher yerine kendi botlarınız, bağlı SteamForge/ZeroTier düğümleriniz ve isteğe bağlı kendi barındırdığınız MatchHub sunucunuz arasında aynı oyun, tür ve nadirlikte 1:1 adil takaslar planlar.')),
    tabs('matcher', [['plans', T('Eşleştir & Envanter')], ['offers', T('Gelen Takaslar & Booster')], ['rules', T('MatchHub & Ayarlar')]], 'plans'),
    ...({ offers: matchOffers, rules: matchRules }[tab] || matchPlans)(d),
  ];
}
function matchPlans(d) {
  return [
    banner(d.status, 'acc'),
    card('', adaptive(
      col('g2', section(T('Envanter: {0} öğe', d.items)), muted(T('{0} set • {1} takas edilebilir çift öğe • Eşleşme: {2} plan', d.setCount, d.spare, d.plans.length))),
      wrap('g6', btn(T('Envanteri Yenile'), () => act('inventory'), online()), primary(T('1:1 Eşleşmeleri Tara'), () => act('match-scan'), online()), btn(T('Nötr Dahil Tara'), () => act('match-scan', { neutral: true }), online())))),
    d.plans.length > 0 && section(T('Bulunan Takas Planları ({0})', d.plans.length)),
    ...d.plans.map(p => card('up col g6',
      split(col('g2', text('t14 bold wrap-any', `${p.from} ↔ ${p.to}`), muted(p.reason, 'tiny')),
        primary(T('Teklif Gönder'), () => ask(T('{0} öğe verip {1} öğe alan takas teklifi {2} hesabına gönderilecek.', p.give.length, p.take.length, p.to), T('Teklif Gönder'), () => act('match-send', { id: p.id })))),
      text('t12 c-warn', T('Verilecek: {0}', more(p.give, 6))), text('t12 c-ok', T('Alınacak: {0}', more(p.take, 6))))),
    d.sets.length > 0 && section(T('Set & Çift Kart Özeti')),
    ...d.sets.map(s => card('thin up', split(col('g1', text('', `App ${s.app} • ${s.type}`), muted(T('Toplam: {0} • Benzersiz: {1} • Çift: {2}', s.total, s.unique, s.twice), 'tiny')), pill(T('{0} fazla', s.spare), s.spare > 0 ? 'ok' : '')))),
  ];
}
function matchOffers(d) {
  return [
    card('wrap g8', primary(T("Takasları & Booster'ları Yenile"), () => act('offers'), online()), btn(T('Gelenleri Otomatik İşle'), () => act('offers-auto'), online()),
      btn(T('Booster Aç ({0})', d.boosters), () => act('boosters'), online()), btn(T('Keşif Kuyruğu Tara'), () => act('explore'), online())),
    ...(d.offers.length ? d.offers.map(o => card('thin up', split(
      col('g2', wrap('g6', text('semi', T('Teklif #{0} ({1} ver / {2} al)', o.id, o.give, o.take)), pill(o.gift ? T('Hediye') : o.fair ? T('Adil 1:1') : T('Dengesiz'), o.fair ? 'ok' : 'warn')),
        muted(o.reason + (o.text ? ` • "${o.text}"` : ''), 'tiny')),
      primary(T('Kabul Et'), () => o.fair ? act('offer-accept', { id: o.id })
        : ask(T('Bu takas dengesiz: {0} öğe verip {1} öğe alacaksınız.', o.give, o.take), T('Yine de kabul et'), () => act('offer-accept', { id: o.id })))))) : [card('', muted(T('Bekleyen gelen takas teklifi yok.')))]),
  ];
}
function matchRules(d) {
  const set = values => act('settings', { values, quiet: true });
  return [card('col g10',
    section(T('Eşleştirme Kuralları (Güvenlik: Varsayılan Kapalı)')),
    labelled(T('İzin verilen öğe türleri (CS2/TF2 vb. 753 dışı öğeler asla takas edilmez)'), wrap('g6', d.types.map(t => chip(t.label, t.on, () => act('match-type', { type: t.id }))))),
    switchRow(T('Ücretsiz hediye takaslarını otomatik kabul et'), T('Karşıdan öğe gelip bizden 0 öğe giden teklifler.'), d.donations, v => set({ autoAcceptDonations: v })),
    switchRow(T('Adil 1:1 aynı set takasları otomatik kabul et'), T('sum(count^2) kuralıyla set dengesini bozmayan teklifler.'), d.fair, v => set({ autoAcceptFairMatches: v })),
    switchRow(T('Eşleşme takaslarını 2FA ile otomatik onayla'), T('Yalnızca .maFile içe aktarılmışsa çalışır.'), d.confirm, v => set({ autoConfirmMatchTrades: v })),
    input('trade-token', T("Steam takas token'ınız (trade URL'deki ?token=...)"), { value: d.token }),
    line(), section(T('Kendi Barındırdığın MatchHub Sunucusu')),
    muted(T("Yalnızca fazla/sahip olunan kart meta verisi ve takas token'ı paylaşılır; parola veya oturum belirteci asla gönderilmez."), 'tiny'),
    switchRow(T('MatchHub eşleştirmesini etkinleştir'), T("Tarama sırasında MatchHub'daki diğer SteamForge düğümlerini de dahil eder."), d.hub, v => set({ matchHubEnabled: v })),
    input('hub-url', T('MatchHub URL (ör. http://10.147.x.x:{0})', 12430), { value: d.hubUrl }),
    input('hub-key', d.hasHubKey ? T('MatchHub API Anahtarı ayarlı (değiştirmek için yazın)') : T('MatchHub API Anahtarı (opsiyonel)'), { kind: 'password' }),
    wrap('g8', primary(T('Ayarları Kaydet'), () => act('match-save', { token: value('trade-token'), hubUrl: value('hub-url'), hubKey: value('hub-key') }, ['trade-token', 'hub-url', 'hub-key'])),
      btn(T("Hub'a Şimdi Yayınla"), () => act('match-publish'), online())))];
}

// --- Wishlist ---
function wishlist(d) {
  const filter = local('wishFilter', 'all'), sale = d.items.filter(i => i.off > 0).length;
  const add = () => act('wish-add', { app: value('wish-app') }, ['wish-app']);
  const list = d.items.filter(i => filter === 'sale' ? i.off > 0 : filter === 'hit' ? i.hit : true);
  return [
    banner(d.error, 'warn'),
    card('col g10',
      split(col('g2', title(T('İstek Listesi ({0})', d.items.length)), muted(T('{0} indirimde', sale) + (d.updated ? ' • ' + T('Son: {0}', d.updated) : ''))), primary(T("Steam'den Eşitle"), () => act('wish-sync'))),
      labelled(T('Mağaza Bölgesi'), chips([{ id: 'TR', label: 'TR (MENA-USD)' }, { id: 'US', label: 'US' }, { id: 'DE', label: 'EU' }, { id: 'GB', label: 'UK' }, { id: 'UA', label: 'UA' }], d.region, id => act('wish-region', { value: id }))),
      labelled(T('Yerel Para Birimi'), chips(['TRY', 'USD', 'EUR', 'GBP'].map(id => ({ id, label: id })), d.currency, id => act('wish-currency', { value: id }))),
      switchRow(T('İndirim / hedef fiyat bildirimleri'), T('Her {0} dk arka planda kontrol eder.', d.interval), d.notify, v => act('settings', { values: { wishlistNotificationsEnabled: v }, quiet: true })),
      split(input('wish-app', T('Manuel AppID ekle (ör. 1245620)'), { enter: add }), btn(T('+ Ekle'), add))),
    chips([{ id: 'all', label: T('Tümü ({0})', d.items.length) }, { id: 'sale', label: T('İndirimde ({0})', sale) }, { id: 'hit', label: T('Hedef Fiyatta') }], filter, id => choose('wishFilter', id)),
    ...searchList('wish-search', T('Oyun ara...'), q => {
      const shown = list.filter(i => matches(q, i.name, i.id));
      if (!shown.length) return [card('', muted(d.items.length ? T('Sonuç yok. Aramayı veya süzgeci değiştirin.') : T("Henüz oyun yok. 'Steam'den Eşitle'ye basın veya AppID ekleyin.")))];
      return shown.slice(0, 200).map(i => {
        const key = `target:${i.id}:${d.currency}`, target = () => act('wish-target', { app: i.id, text: value(key) }, [key]);
        return card('thin up', adaptive(
          media(gamePicture(i, 'p86'), col('g2', text('semi wrap-any', i.name), wrap('g6',
            i.off > 0 && pill(`-%${i.off}`, 'ok s'), text('t12 semi', i.price), i.local && text('t12 bold ' + (i.hit || i.off > 0 ? 'c-ok' : 'c-acc'), `≈ ${i.local}`), i.hit && pill(T('HEDEF!'), 'warn s')))),
          row('g6', input(key, T('Hedef ({0})', d.currency), { value: i.target, cls: 'narrow', enter: target }), btn(T('Alarm'), target),
            btn(T('Aç'), () => open(`https://store.steampowered.com/app/${i.id}/`)), i.manual && danger('×', () => act('wish-remove', { app: i.id })))));
      });
    }),
  ];
}

// --- Plugins ---
function plugins(d) {
  return [
    card('col g10',
      split(col('g2', title(T('C# Eklentiler (SteamForge.Sdk)')), muted(T('Dinamik AssemblyLoadContext eklenti motoru (ABI v{0}).', d.abi))), pill(T('{0} aktif / {1}', d.plugins.filter(p => p.loaded).length, d.plugins.length), 'acc')),
      text('mono tiny c-soft', d.folder), row('', primary(T('Yeniden Tara / Yükle'), () => act('plugins-reload'))),
      muted(T('Güvenlik notu: Eklentiler tam .NET kodu çalıştırır; yalnızca kendi derlediğiniz veya güvendiğiniz .dll dosyalarını yükleyin.'), 'tiny')),
    ...(d.plugins.length ? d.plugins.map(p => card('up col g6',
      split(col('g2', wrap('g6', text('t14 bold wrap-any', `${p.name} v${p.version}`), pill(p.loaded ? T('Aktif') : p.error ? T('Hata') : T('Pasif'), p.loaded ? 'ok' : p.error ? 'err' : '')),
        muted(`${p.id} • ${p.author}`, 'tiny'), text('t12 c-soft', p.text)), btn(p.enabled ? T('Devre Dışı Bırak') : T('Etkinleştir'), () => act('plugin', { id: p.id, on: !p.enabled }))),
      wrap('g4', p.capabilities.map(c => pill(c, 'acc s'))), banner(p.error, 'err')))
      : [card('', muted(T('Henüz eklenti yok. .dll dosyalarını yukarıdaki klasöre koyup yeniden tarayın.')))]),
  ];
}

// --- Other devices, tunnel and Telegram ---
function remote(d) {
  const { ipc, telegram: bot, tunnel } = d;
  const state = (on, running, error, label) => !on ? pill(T('Kapalı')) : running ? pill(label, 'ok') : error ? pill(T('Hata'), 'err') : pill(T('Bağlanıyor'), 'warn');
  const add = () => act('node-add', { name: value('node-name'), url: value('node-url'), password: value('node-password'), tag: value('node-tag'), asf: checked('node-asf'), matching: checked('node-matching') },
    ['node-name', 'node-url', 'node-password', 'node-tag', 'node-asf', 'node-matching']);
  return [
    card('col g8',
      split(section(T('İnternetten Erişim (cloudflared)')), state(tunnel.on, tunnel.stage === 'running', tunnel.error, T('Açık'))), tunnel.on && banner(tunnel.error, 'err'),
      tunnel.url && adaptive(text('mono c-ok', tunnel.url), row('g6', btn(T('Adresi Kopyala'), () => copy(tunnel.url, T('Kopyalandı: {0}', tunnel.url))), btn(T('Aç'), () => open(tunnel.url)))),
      tunnel.on && row('', btn(T('Tüneli yeniden başlat'), () => ask(
        tunnel.isFixed ? T('Tünel kısa süre kapanıp aynı adresle yeniden açılacak.') : T('Adres değişecek ve bu adresten açılan sayfalar kapanacak. Yeni adresi Telegram botu gönderir.'), T('Yeniden başlat'), () => act('tunnel-restart'))))),
    card('col g8',
      split(section(T('Telegram Botu')), state(bot.on, bot.running, bot.error, T('Açık @{0}', bot.name))), bot.on && banner(bot.error, 'err'),
      muted(T('İzinli kullanıcı sayısı: {0}. Bot yalnız onlara, yalnız özel sohbette yanıt verir ve eklendiği gruplardan çıkar.', bot.users + bot.guests)),
      wrap('g6', pill(bot.pin ? T('PIN kilidi açık') : T('PIN kilidi kapalı'), bot.pin ? 'ok s' : 'soft s'), pill(T('Sahip: {0}', bot.users), 'soft s'), pill(T('Eklenen kullanıcı: {0}', bot.guests), 'soft s'))),
    card('col g8',
      split(section(T('Bu Cihazın IPC Sunucusu')), pill(ipc.running ? T('Açık :{0}', ipc.port) : T('Kapalı'), ipc.running ? 'ok' : '')),
      muted(T('IPC, tünel ve Telegram ayarları güvenlik için buradan değişmez, yalnız cihazın kendisinden değişir.')),
      ...d.addresses.map(a => split(
        row('g8', pill(a.kind, a.vpn ? 'ok s' : 'acc s'), col('g1', text('mono' + (a.works ? '' : ' c-muted'), a.works ? `http://${a.address}:${ipc.port}` : a.address), muted(a.name, 'tiny'))),
        a.works && btn(T('Kopyala'), () => copy(`http://${a.address}:${ipc.port}`, T('Kopyalandı: {0}', `http://${a.address}:${ipc.port}`)))))),
    card('col g8',
      split(section(T('Uzak Cihaz Ekle / LAN Tara')), btn(T('LAN Tara (UDP)'), () => act('lan-scan'))),
      h('div', { class: 'fields' }, input('node-name', T('Ad (ör. Raspberry Pi)')), input('node-url', 'http://10.147.x.x:1242', { value: 'http://' }), input('node-password', T('IPC Parolası'), { kind: 'password' }), input('node-tag', T('Etiket (LAN / ZeroTier / Tailscale)'), { value: 'ZeroTier' })),
      wrap('g10', check('node-asf', T('Mevcut ArchiSteamFarm (ASF) sunucusu')), check('node-matching', T('Bu düğümle 1:1 kart eşleştir'), true)), row('', primary(T('+ Cihazı Kaydet'), add))),
    ...d.found.map(f => banner(T('Bulundu: {0} — {1}', f.name, `http://${f.host}:${f.port} (${f.platform} v${f.version})`), 'ok')),
    ...d.nodes.map(node),
  ];
}
function node(n) {
  const key = `node-command:${n.id}`, send = command => act('node-command', { id: n.id, command }, [key]), forge = n.type === 'steamForge', logs = local('logs:' + n.id, false), edit = ui.nodeEdit?.id === n.id ? ui.nodeEdit.values : null;
  return card('up col g8',
    adaptive(
      col('g2', wrap('g6', text('t15 bold wrap-any', n.name), pill(n.tag, 'acc s'), pill(forge ? 'SteamForge' : 'ArchiSteamFarm', 'soft s')), text('mono tiny c-muted', n.url)),
      wrap('g6',
        forge && chip(n.matching ? T('1:1 Açık') : T('1:1 Kapalı'), n.matching, () => act('node-matching', { id: n.id, on: !n.matching })),
        forge && btn(T('Ayarlar'), async () => { const { ok, data } = await act('node-settings', { id: n.id }); if (ok) { ui.nodeEdit = { id: n.id, values: data }; ui.render(); } }),
        n.seen?.logs?.length > 0 && btn(T('Günlük'), () => choose('logs:' + n.id, !logs)), btn(T('Yenile'), () => act('node-refresh', { id: n.id })), danger(T('Sil'), () => act('node-remove', { id: n.id })))),
    !n.seen ? muted(T('Henüz sorgulanmadı.'), 'tiny')
      : n.seen.ok ? text('t12 c-ok', T('Çevrimiçi ({0} ms) • {1}', n.seen.ms, `${n.seen.platform} v${n.seen.version} — ${n.seen.text}`)) : text('t12 c-err', T('Erişilemiyor: {0}', n.seen.error)),
    wrap('g6', ['!sa', '!farm', '!pause', '!resume', '!reset', '!2fa', '!match', '!plugins'].map(c => chip(c, false, () => send(c)))),
    split(input(key, T('Uzak komut (ör. !play 730)...'), { enter: () => send(value(key)) }), primary(T('Gönder'), () => send(value(key)))),
    n.reply && card('deep thin', text('mono tiny', n.reply)), logs && card('deep thin', text('mono tiny c-soft', n.seen.logs.join('\n'))),
    edit && nodeSettings(n, edit));
}
function nodeSettings(n, edit) {
  const close = () => { ui.nodeEdit = null; forget('remote-interval', 'remote-idle', 'remote-title'); ui.render(); };
  const toggle = (label, name) => switchRow(label, '', edit[name], v => { edit[name] = v; });
  return card('hi col g8',
    split(section(T('{0} — Uzak Ayarlar', n.name)), btn(T('Kapat'), close)),
    labelled(T('Kontrol aralığı (dk)'), input('remote-interval', '15', { value: String(edit.interval) })), labelled(T("GamesPlayedWhileIdle (AppID'ler)"), input('remote-idle', '730, 570', { value: edit.idleGames })),
    labelled(T('Boşta özel oyun başlığı'), input('remote-title', '', { value: edit.idleTitle })),
    toggle(T('Girişte otomatik kart kas'), 'autoFarmOnLogin'), toggle(T('2 saat altı oyunları da kas'), 'idleRefundableGames'), toggle(T('Hediye takasları kabul et'), 'autoAcceptDonations'), toggle(T('Adil 1:1 takasları kabul et'), 'autoAcceptFairMatches'),
    row('', primary(T('Uzak Cihaza Kaydet'), async () => { if ((await act('node-settings-save', { ...edit, id: n.id, interval: value('remote-interval'), idleGames: value('remote-idle'), idleTitle: value('remote-title') })).ok) close(); })));
}

// --- Broadcasts ---
function broadcast(d) {
  const mode = local('watchMode', d.mode), watch = target => act('watch', { target, mode }, ['watch-target']);
  const figure = (label, tone, get) => { const el = text('mono mid ' + tone, ''); everySecond(() => { el.textContent = get(); }); return card('deep thin col g2', muted(label, 'tiny'), el); };
  const status = text('', '');
  everySecond(() => { status.textContent = ui.live.watching; });
  return [
    card('col g10',
      title(T('Düşük Veri Steam Yayını İzleyici')), muted(T('Video çözmeden yalnızca DASH manifesti, 30 sn heartbeat ve isteğe bağlı en düşük bit hızındaki tek 64 KB byte-range parçasıyla yayın izler.')),
      input('watch-target', T('Yayıncı SteamID64 veya steamcommunity.com/broadcast/watch/...'), { value: d.id }),
      chips([{ id: 'heartbeatOnly', label: T('Yalnızca Heartbeat (En Düşük Veri)') }, { id: 'lowestManifestAndSample', label: T('Manifest + 64KB Örnek') }], mode, id => choose('watchMode', id)),
      wrap('g8', d.watching ? danger(T('İzlemeyi Durdur'), () => act('watch-stop')) : primary(T('İzlemeyi Başlat'), () => watch(value('watch-target')), online()), btn(T('Canlı Yayınları Tara'), () => act('watch-scan')))),
    card('up col g8', section(d.title || T('Yayın Durumu')), status, banner(d.error, 'err'),
      wrap('g12', figure(T('İndirilen Veri'), 'c-acc', () => ui.live.bytes), figure('Heartbeat', 'c-ok', () => ui.live.beats), figure(T('En Düşük Bit Hızı'), '', () => d.kbps > 0 ? `${d.kbps} kbps` : '—'))),
    d.live.length > 0 && section(T('Canlı Steam Yayınları ({0})', d.live.length)),
    ...d.live.map(b => card('thin up', split(col('g1', text('semi wrap-any', b.title), muted(`${b.game || T('Steam Yayını')} • ${b.id}`, 'tiny')), btn(T('İzle'), () => watch(b.id), online())))),
  ];
}

// --- Drops ---
function drops(d) {
  const platform = local('dropPlatform', 'all'), owned = local('dropOwned', false);
  const list = d.campaigns.filter(c => (platform === 'all' || c.platform === platform) && (!owned || c.owned));
  return [
    banner(d.error, 'warn'),
    card('col g8',
      split(title(T('Twitch & Kick Dropları')), primary(T('Yenile'), () => act('drops'))),
      banner(T('Yalnızca bilgilendirme amaçlıdır — Twitch veya Kick üzerinde otomatik izleme ya da ödül alma yapılmaz. Veri: dropsalerts.com (ETag + 6 dk önbellek){0}.', d.updated ? ' • ' + T('Son: {0}', d.updated) : ''), 'acc'),
      wrap('g6', chips([{ id: 'all', label: T('Tümü') }, { id: 'twitch', label: 'Twitch' }, { id: 'kick', label: 'Kick' }], platform, id => choose('dropPlatform', id)), chip(T('Sadece Sahip Olduklarım'), owned, () => choose('dropOwned', !owned)))),
    ...searchList('drop-search', T('Oyun veya kampanya ara...'), q => {
      const shown = list.filter(c => matches(q, c.game, c.name));
      if (!shown.length) return [card('', muted(owned && !d.hasLibrary ? T('Kütüphaneniz yüklenmediği için bu süzgeç sonuç gösteremez. Önce giriş yapın.')
        : d.campaigns.length ? T('Sonuç yok. Aramayı veya süzgeci değiştirin.') : d.error ? T('Gösterilecek kampanya yok.') : T("Aktif drop kampanyalarını görmek için 'Yenile' butonuna basın.")))];
      return shown.slice(0, 120).map(c => card('thin up col g6',
        wrap('g6', pill(c.platform === 'twitch' ? 'Twitch' : 'Kick', 's ' + c.platform), c.owned && pill(T('Kütüphanende'), 'ok s'), text('t14 bold wrap-any', c.game)), muted(c.name),
        c.rewards.length > 0 && text('t12 c-acc', c.rewards.slice(0, 4).map(r => r.minutes > 0 ? T('{0} ({1} dk)', r.name, r.minutes) : r.name).join(' • ') + (c.rewards.length > 4 ? ` +${c.rewards.length - 4}` : '')),
        (c.details || c.link) && wrap('g6', c.details && btn(T('Detaylar'), () => open(c.details)), c.link && btn(T('Hesap Bağla'), () => open(c.link)))));
    }),
  ];
}

// --- Log ---
function logs(d, tag) {
  return [
    split(title(T('Günlük ({0})', d.count)), row('g6',
      btn(T('Kopyala'), () => copy(d.lines.map(e => `[${e.time}] [${e.tag}] [${e.source}] ${e.text}`).join('\n'), T('Günlük panoya kopyalandı.'))),
      danger(T('Temizle'), () => ask(T('Bu hesabın günlüğü silinecek.'), T('Temizle'), () => act('clear-logs'))))),
    selfCheck(d.check),
    tabs('logs', [['ALL', T('Tümü')], ['INFO', 'INFO'], ['OK', 'OK'], ['WARN', 'WARN'], ['ERR', 'ERR']], 'ALL'),
    card('deep col g3', d.lines.length ? d.lines.map(e => logLine(e, 0, 0, true)) : muted(d.any ? T('Bu türde kayıt yok.') : T('Henüz kayıt yok.'))),
  ];
}

/** Looks for problems in the whole program, not only in this account. */
function selfCheck(report) {
  const tones = { error: 'c-err', warning: 'c-warn', info: 'c-muted', ok: 'c-ok' }, signs = { error: '✕', warning: '!', info: 'i', ok: '✓' };
  return card('col g8',
    split(section(T('Hata Denetimi')), row('g6', btn(T('Denetle'), () => act('self-check')),
      report?.canRepair && primary(T('Onar'), () => ask(T('Sorunlu bağlantılar yeniden kurulacak. Tünel onarılırsa adresi değişebilir.'), T('Onar'), () => act('self-repair'))))),
    !report ? muted(T('Steam hesaplarını, tüneli, Telegram botunu, web arayüzünü, depolamayı ve cihazın saatini denetler.')) : [
      text('t14 bold ' + (report.errors ? 'c-err' : report.warnings ? 'c-warn' : 'c-ok'), `${report.summary} (${report.at})`),
      ...report.repaired.map(line => text('t12 c-ok', line)),
      ...report.results.map(r => col('g1', text('t12 ' + tones[r.level], `${signs[r.level]} ${r.area}: ${r.text}`), r.advice && muted(r.advice, 'tiny'))),
    ]);
}

// --- Settings ---
export const languages = () => chips([{ id: 'tr', label: 'Türkçe' }, { id: 'en', label: 'English' }], ui.state.language, id => act('settings', { values: { language: id }, quiet: true }));

function settings(d) {
  const set = values => act('settings', { values, quiet: true });
  const toggle = (label, hint, name) => switchRow(label, hint, d.switches[name], v => set({ [name]: v }));
  const steam = ui.state.auth.signedIn;
  return [
    title(T('Ayarlar ({0})', ui.state.bot.name)),
    card('col g8', section(T('Dil')), languages(), muted(T('Uygulama, web arayüzü, komut yanıtları ve bildirimler için geçerlidir.'), 'tiny')),
    ui.state.hasPassword && webAccess(d),
    card('col g10', section(T('Kart Düşürme')),
      labelled(T('Eşik süresi (2 saat altı toplu ısıtılır)'), chips([0, 2, 3].map(id => ({ id, label: id === 0 ? T('0 saat (Yok)') : T('{0} saat', id) })), d.threshold, id => set({ cardDropThresholdHours: id }))),
      labelled(T('Kontrol aralığı'), chips([5, 10, 15, 20, 30].map(id => ({ id, label: T('{0} dk', id) })), d.interval, id => set({ cardCheckIntervalMinutes: id })))),
    card('col g10', section(T('Bağlantı & Otomasyon')),
      labelled(T('Profil durumu'), chips(d.personas, d.persona, id => set({ personaPreference: id }))), labelled(T('Protokol'), chips(d.protocols, d.protocol, id => act('settings', { values: { protocolPreference: id } }))),
      toggle(T('Başka cihazda oyun açılınca duraklat'), '', 'autoPauseOnOtherSession'), toggle(T('Kapanınca otomatik devam et'), '', 'autoResumeAfterOtherSession'), toggle(T('Kopmada otomatik yeniden bağlan'), T('Artan bekleme süresi (backoff) ile.'), 'autoReconnect')),
    card('col g10', section(T('Gelişmiş ASF & Idle Master Ayarları')),
      toggle(T('2 saat altı (iade edilebilir) oyunları da kas'), T('Kapalıysa yalnızca 2 saat üstü oyunlar kasılır.'), 'idleRefundableGames'), toggle(T('Yalnızca öncelik kuyruğunu kas'), 'ASF IdlePriorityQueueOnly.', 'idlePriorityQueueOnly'),
      toggle(T('Girişte kart düşürmeyi otomatik başlat'), '', 'autoFarmOnLogin'),
      toggle(T('Kartlar bitince saat kasmaya devam et'), T('Saat Kas sayfasındaki seçimle sürer. Seçim yoksa hesap boşta bekler. Her durumda bildirim gelir.'), 'hourBoostAfterFarming'),
      toggle(T('Diğer istemci oyun durumunu yoksay'), T('Dikkatli kullanın.'), 'ignoreClientStatus'), toggle(T('Girişte booster paketlerini otomatik aç'), '', 'autoUnpackBoosters'), toggle(T('Girişte BGR kuyruğunu otomatik başlat'), '', 'autoStartBgr'),
      labelled(T("GamesPlayedWhileIdle (AppID'ler)"), input('idle-games', T('730, 570 (kartlar bitince)'), { value: d.idleGames })), labelled('CustomGamePlayedWhileIdle', input('idle-title', T('Boşta özel oyun başlığı'), { value: d.idleTitle })),
      row('', primary(T('Metin Ayarlarını Kaydet'), () => act('settings', { values: { idleGames: value('idle-games'), customGamePlayedWhileIdle: value('idle-title') } }, ['idle-games', 'idle-title'])))),
    card('col g8', section(T('Hesap')), wrap('g8',
      ui.state.saved && btn(T('Kayıtlı Belirteci Sil'), () => ask(T('Kayıtlı oturum silinecek. Sonraki açılışta Steam\'e yeniden giriş yapmanız gerekir.'), T('Kayıtlı Belirteci Sil'), () => act('forget-session'))),
      steam && btn(T('Sadece Çıkış Yap'), () => act('logout')),
      steam && danger(T('Belirteci Sil ve Çık'), () => ask(T('Hesaptan çıkılacak ve kayıtlı oturum silinecek. Yeniden giriş yapmanız gerekir.'), T('Belirteci Sil ve Çık'), () => act('logout', { forget: true }))))),
    card('up col g4', section(`${ui.state.app} v${ui.state.version}`), muted(`${ui.state.platform} • ${d.runtime} + SteamKit2`)),
  ];
}

/** The password for signing in here. It is separate from the IPC password, which programs use. */
function webAccess(d) {
  const save = async remove => {
    if (!remove && value('web-new') !== value('web-again')) return toast(T('Parolalar aynı değil.'), true);
    const { ok, data } = await act('web-password', { password: remove ? '' : value('web-new'), current: value('web-current') }, ['web-new', 'web-again', 'web-current']);
    if (ok) { pass.set(data.token, pass.kept()); ui.refresh(); }
  };
  return card('col g8',
    split(section(T('Web Giriş Parolası')), pill(d.hasWebPassword ? T('Ayarlı') : T('Ayarlı değil'), d.hasWebPassword ? 'ok' : '')),
    muted(T('Web arayüzüne bu parolayla girersiniz, IPC parolası da çalışmaya devam eder. Kalıcıdır, cihaz yeniden başlasa da değişmez. Değişince bütün web oturumları kapanır.')),
    h('div', { class: 'fields' }, d.askCurrent && input('web-current', T('Mevcut parola'), { kind: 'password' }), input('web-new', T('Yeni parola (en az {0} karakter)', d.minPassword), { kind: 'password' }), input('web-again', T('Yeni parola tekrar'), { kind: 'password' })),
    wrap('g8', primary(T('Parolayı Kaydet'), () => save(false)), d.hasWebPassword && danger(T('Parolayı Kaldır'), () => ask(T('Bundan sonra yalnız IPC parolasıyla girilir.'), T('Parolayı Kaldır'), () => save(true))),
      btn(T('Tüm Oturumları Kapat'), () => ask(T('Bütün tarayıcılardan ve Mini App oturumlarından çıkılacak, bu dahil.'), T('Tüm Oturumları Kapat'), () => act('sign-out-all'))),
      !telegram.active && btn(T('Bu Tarayıcıdan Çık'), () => ui.signedOut())));
}

export const pages = { dashboard, cards, hours, achievements, asf, matcher, wishlist, plugins, remote, broadcast, drops, logs, settings };
