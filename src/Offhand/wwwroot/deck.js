import { hmac, unhex, randomHex } from '/crypto.js';
import { Channel } from '/channel.js';
import { fitGrid, iconElement, knobSvg, readableOn, receiveIcons, widgetText } from '/controls.js';
import { createKinds } from '/kinds.js';
import { createSignIn } from '/signin-frame.js';

const $ = id => document.getElementById(id);
const make = (tag, className, text) => { const e = document.createElement(tag); if (className) e.className = className; if (text != null) e.textContent = text; return e; };

// Stored on this device. Dashboard windows on the PC each have their own identity.
const windowNumber = new URLSearchParams(location.search).get('window');
const suffix = windowNumber ? '.' + windowNumber : '';
const store = {
  get: (key, fallback = null) => { try { return JSON.parse(localStorage.getItem('offhand.' + key + suffix)) ?? fallback; } catch { return fallback; } },
  set: (key, value) => { try { localStorage.setItem('offhand.' + key + suffix, JSON.stringify(value)); } catch { /* private mode: works until the page closes */ } },
};
const options = { gesture: 'turn', haptics: true, sound: false, awake: true, theme: 'dark', overview: true, pointer: 1, ...store.get('options', {}) };

// ---------------------------------------------------------------- connection

let device = store.get('device');
if (!device?.id) device = { id: randomHex(8), key: null };
const build = document.documentElement.dataset.build;
let socket = null, channel = null, retry = 400, offlineTimer = 0, lastMessage = 0, refused = false, standingIn = false;

function takePairCode() {
  const match = /[#&]pair=([^&]+)/.exec(location.hash);
  if (!match) return;
  // Keep the code out of the address bar, history and screenshots.
  history.replaceState(null, '', location.pathname + location.search);
  pairWith(decodeURIComponent(match[1]));
}

function pairWith(code) {
  const clean = code.toUpperCase().replace(/[^2-9A-HJ-NP-Z]/g, '');
  device.key = hmac(clean, 'offhand-device:' + device.id);
  device.fresh = true;
}

function deviceName() {
  if (windowNumber) return `Dashboard ${windowNumber} on this PC`;
  const ua = navigator.userAgent;
  if (/iPhone/.test(ua)) return 'iPhone';
  if (/iPad/.test(ua) || (/Macintosh/.test(ua) && navigator.maxTouchPoints > 1)) return 'iPad';
  if (/Android/.test(ua)) return /Mobile/.test(ua) ? 'Android phone' : 'Android tablet';
  return /Windows/.test(ua) ? 'Windows browser' : /Mac/.test(ua) ? 'Mac browser' : 'Browser';
}

function connect() {
  if (!device.key) return showHello();
  if (socket) return;
  refused = false;
  const ws = socket = new WebSocket(`${location.protocol === 'https:' ? 'wss' : 'ws'}://${location.host}/ws`);
  ws.binaryType = 'arraybuffer';
  ws.onmessage = e => {
    if (socket !== ws) return;
    lastMessage = Date.now();
    if (typeof e.data === 'string') return introduce(JSON.parse(e.data));
    const message = channel?.open(e.data);
    if (message) receive(message); else ws.close(); // not from our PC, or changed on the way
  };
  ws.onclose = () => {
    if (socket !== ws) return;
    socket = channel = null;
    standingIn = false;
    if (refused) return;
    drawOffline();
    offlineTimer ||= setTimeout(() => { $('offline').hidden = false; $('deck').classList.add('away'); }, 900);
    setTimeout(connect, retry);
    retry = Math.min(retry * 1.6, 4000);
  };
}

/** Says whether there was a connection to send it over. */
const send = message => { if (!channel || socket?.readyState !== 1) return false; socket.send(channel.seal(message)); return true; };

/** The only messages that are not encrypted: they agree on the keys for this connection. */
function introduce(m) {
  if (channel?.received) return; // the PC has already proved who it is
  if (m.t === 'hello') {
    const nonce = randomHex(16);
    channel = new Channel(device.key, m.nonce, nonce);
    socket.send(JSON.stringify({ t: 'auth', id: device.id, name: deviceName(), pair: !!device.fresh, build, nonce, proof: hmac(unhex(device.key), `${m.nonce}:${nonce}:${device.id}`) }));
  } else if (m.t === 'standin') {
    // Nobody runs Offhand on the PC yet. Its sign-in service answers instead.
    clearTimeout(offlineTimer);
    offlineTimer = 0;
    retry = 400;
    if (device.fresh) return showHello('Nobody is signed in on the PC. Sign in there first, then connect this device.');
    standingIn = true;
    signIn.standIn(m.port);
  } else if (m.t === 'denied') {
    refused = true;
    device = { id: device.id, key: null };
    showHello('That code did not work. Scan the QR code in Offhand on your PC again, or type the code shown there.');
  }
}

/** This page was open while Offhand was updated, so it has to load again. Never twice for the same version. */
function outdated(now) {
  if (!now || now === build || store.get('device')?.key !== device.key) return false;
  try {
    if (sessionStorage.getItem('offhand.build') === now) return false;
    sessionStorage.setItem('offhand.build', now);
    return true;
  } catch { return false; }
}

function wake() {
  if (document.hidden) return;
  // A phone that slept can hold a dead connection. Ask, and start again if there is no answer.
  if (socket?.readyState === 1) {
    const asked = Date.now();
    send({ t: 'ping' });
    setTimeout(() => { if (lastMessage < asked && socket) { const dead = socket; socket = channel = null; dead.close(); connect(); } }, 1500);
  } else if (!socket) { retry = 400; connect(); }
  keepAwake();
}
document.addEventListener('visibilitychange', wake);
addEventListener('pageshow', wake);
addEventListener('online', wake);

function receive(m) {
  switch (m.t) {
    case 'ok':
      device.fresh = false;
      store.set('device', device);
      if (outdated(m.build)) return location.reload();
      clearTimeout(offlineTimer);
      offlineTimer = 0;
      retry = 400;
      $('offline').hidden = $('hello').hidden = true;
      $('deck').hidden = false;
      $('deck').classList.remove('away');
      // A phone that was locked for a while comes back to the screen it was on.
      if (store.get('quick')) send({ t: 'visit', id: store.get('quick') });
      signIn.connected();
      break;
    case 'signin': signIn.update(m); break;
    case 'bye':
      refused = true;
      device = { id: randomHex(8), key: null };
      store.set('device', device);
      showHello('This device was removed on the PC. Scan the QR code again to connect it.');
      break;
    case 'icons': receiveIcons(m.items); break;
    case 'screens': screens = m.items; drawQuick(); break;
    case 'focus':
      focus = m;
      store.set('quick', m.quick ?? null);
      kinds.typer.show(m.name);
      showFocus();
      drawQuick();
      break;
    case 'screen': showScreen(m.screen ?? null); break;
    case 'page': dynamic.set(m.id, m.items); render(); break;
    case 'state': for (const [id, value] of Object.entries(m.values)) { values.set(id, value); views.get(id)?.forEach(v => v.update()); } break;
    case 'nav': navigate(m.op, m.target); break;
    case 'toast': toast(m.text, m.problem); break;
  }
}

/** What to say while there is no deck: the PC is away, or it is there but nobody has signed in. */
function drawOffline() {
  const offer = standingIn && signIn.offer;
  $('offline').querySelector('i').hidden = standingIn;
  $('offline').querySelector('span').textContent = !standingIn ? 'Looking for your PC' : 'Offhand is not running on the PC';
  $('offline').querySelector('small').hidden = !standingIn || !signIn.mayNot;
  const b = $('offline').querySelector('button');
  b.hidden = !offer;
  if (standingIn) { $('offline').hidden = false; $('deck').classList.add('away'); }
}
$('offline').querySelector('button').onclick = () => { feedback(); signIn.open(); };

const signIn = createSignIn({
  $, make, send, feedback, me: () => device,
  look: () => ({ pointer: options.pointer, haptics: options.haptics, theme: document.documentElement.dataset.theme }),
  changed: () => { drawQuick(); if (standingIn) drawOffline(); },
});

function showHello(text) {
  kinds.typer.close();
  $('deck').hidden = $('offline').hidden = true;
  $('hello').hidden = false;
  $('hello-text').textContent = text ?? 'Open Offhand on your PC, choose Connect a device, and scan the QR code with this device\u2019s camera. You can also type the code.';
}
$('pair').onsubmit = e => {
  e.preventDefault();
  if (!$('code').value.trim()) return $('code').focus();
  pairWith($('code').value);
  $('code').value = '';
  $('hello-text').textContent = 'Connecting';
  connect();
};

let toastTimer = 0;
function toast(text, problem) {
  $('toast').textContent = text;
  $('toast').classList.add('show');
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => $('toast').classList.remove('show'), problem ? 5200 : 2200);
}

// ---------------------------------------------------------------- state

let screens = [], focus = {}, screen = null;
let pageId = null, dialPageId = null, folder = null, fn = false;
const values = new Map(), dynamic = new Map(), views = new Map(), places = new Map(), watches = store.get('watches', {}), wheelChoice = {};

const mainPages = () => screen.pages.filter(p => !p.folder);
const pageOf = id => screen.pages.find(p => p.id === id);

function showScreen(next) {
  const same = screen && next && screen.id === next.id;
  if (screen && !same) places.set(screen.id, { pageId, dialPageId });
  screen = next;
  if (!same) { values.clear(); dynamic.clear(); folder = null; fn = false; kinds.close(); }
  if (!screen) return render();
  const place = same ? { pageId, dialPageId } : places.get(screen.id);
  pageId = mainPages().some(p => p.id === place?.pageId) ? place.pageId : mainPages()[0]?.id ?? null;
  const linked = pageOf(pageId)?.dialPageId;
  dialPageId = [place?.dialPageId, linked, screen.dialPages[0]?.id].find(id => screen.dialPages.some(p => p.id === id)) ?? null;
  if (folder && !pageOf(folder)) folder = null;
  document.body.style.setProperty('--screen', screen.color);
  document.body.style.setProperty('--on-screen', readableOn(screen.color));
  showFocus();
  render();
}

function showFocus() {
  $('who-name').textContent = screen?.name ?? 'Offhand';
  $('who-title').textContent = focus.pinned ? 'Always shown here' : focus.title || focus.name || '';
  $('who-icon').replaceChildren(iconElement(screen?.icon ?? focus.icon ?? 'app-window'));
}

/** Screens with a button of their own: one tap to get there, another to go back. */
function drawQuick() {
  const offer = signIn.offer, extra = [];
  if (offer) {
    const b = make('button', 'tool urgent');
    b.append(iconElement(offer.icon));
    b.title = offer.label;
    b.setAttribute('aria-label', offer.label);
    b.onclick = () => { feedback(); signIn.open(); };
    extra.push(b);
  }
  $('quick').replaceChildren(...extra, ...screens.filter(s => s.quick && s.id !== focus.pinned).slice(0, 3).map(s => {
    const b = make('button', 'tool'), on = focus.quick === s.id;
    b.append(iconElement(s.icon ?? 'layout-grid'));
    b.style.setProperty('--c', s.color);
    b.title = on ? 'Back to the program in front' : s.name;
    b.setAttribute('aria-label', s.name);
    b.setAttribute('aria-pressed', on);
    b.onclick = () => { feedback(); send({ t: 'visit', id: on ? '' : s.id }); };
    return b;
  }));
}

function navigate(op, target) {
  const pages = screen ? mainPages() : [];
  const step = (list, id, by) => list[(list.findIndex(p => p.id === id) + by + list.length) % list.length]?.id;
  switch (op) {
    case 'page':
      if (!pageOf(target)) return;
      if (pageOf(target).folder) { folder = target; useLinkedDials(target); render(); } else openPage(target);
      break;
    case 'nextPage': openPage(step(pages, pageId, 1)); break;
    case 'prevPage': openPage(step(pages, pageId, -1)); break;
    case 'back': folder = null; render(); break;
    case 'dials': if (screen.dialPages.some(p => p.id === target)) { dialPageId = target; render(); } break;
    case 'nextDials': dialPageId = step(screen.dialPages, dialPageId, 1) ?? null; render(); break;
    case 'prevDials': dialPageId = step(screen.dialPages, dialPageId, -1) ?? null; render(); break;
  }
}

function useLinkedDials(id) {
  const linked = pageOf(id)?.dialPageId;
  if (linked && linked !== dialPageId && screen.dialPages.some(p => p.id === linked)) { dialPageId = linked; return true; }
  return false;
}

function openPage(id) {
  if (!id) return;
  const redraw = folder || useLinkedDials(id);
  folder = null;
  pageId = id;
  if (redraw) render();
  else {
    const target = document.querySelector(`.page[data-id="${id}"]`);
    if (target) $('pages').scrollTo({ left: target.offsetLeft - $('pages').firstElementChild.offsetLeft, behavior: 'smooth' });
    drawTabs();
  }
}

// ---------------------------------------------------------------- layout

function measure() {
  const w = innerWidth, h = innerHeight;
  if (w >= 1000 && h >= 600) return { name: 'wall', w, h };
  if (w > h * 1.15 && h < 620) return { name: 'flat', w, h };
  return { name: 'tall', w, h };
}

function render() {
  views.clear();
  const deck = $('deck');
  const layout = measure();
  deck.dataset.layout = layout.name;
  const dialPage = screen?.dialPages.find(p => p.id === dialPageId);
  deck.classList.toggle('no-dials', !dialPage);
  deck.classList.toggle('paneled', layout.name === 'flat' && !!dialPage && (dialPage.view !== 'knobs' || !!dialPage.dynamic));
  $('fn').hidden = !screen?.hasFn;
  $('fn').setAttribute('aria-pressed', fn);
  drawTabs();
  drawDials(layout, dialPage);
  drawPages(layout);
}

function drawTabs() {
  const tabs = $('tabs');
  if (!screen) return tabs.replaceChildren();
  if (folder) {
    const back = make('button', 'back');
    back.append(iconElement('arrow-left'), make('span', '', pageOf(folder).name));
    back.setAttribute('aria-label', 'Back');
    back.onclick = () => navigate('back');
    tabs.hidden = false;
    return tabs.replaceChildren(back);
  }
  const pages = mainPages();
  tabs.hidden = pages.length < 2 || pagesPerView >= pages.length;
  fillTabs(tabs, pages, pageId, openPage);
}

function fillTabs(nav, pages, current, open) {
  nav.replaceChildren(...pages.map(p => {
    const b = make('button', '', p.name);
    b.setAttribute('role', 'tab');
    b.setAttribute('aria-selected', p.id === current);
    b.onclick = () => open(p.id);
    if (p.id === current) requestAnimationFrame(() => { if (b.isConnected) nav.scrollTo({ left: b.offsetLeft - nav.offsetLeft - nav.clientWidth / 2 + b.offsetWidth / 2, behavior: 'smooth' }); });
    return b;
  }));
}

let pagesPerView = 1;

function drawPages(layout) {
  const host = $('pages');
  if (!screen) return host.replaceChildren(make('p', 'nothing', 'No screen yet. Create one in Offhand on your PC.'));
  const pages = folder ? [pageOf(folder)] : mainPages();
  // On a monitor, show as many pages next to each other as there is room for.
  pagesPerView = layout.name === 'wall' && options.overview ? Math.max(1, Math.min(pages.length, Math.floor(layout.w / 430))) : 1;
  const gap = layout.name === 'wall' ? 26 : 10;
  host.style.setProperty('--page-width', `calc((100% - ${gap * (pagesPerView - 1)}px) / ${pagesPerView})`);
  host.replaceChildren(...pages.map(p => {
    const page = make('section', 'page');
    page.dataset.id = p.id;
    if (pagesPerView > 1) page.append(make('h2', '', p.name));
    const grid = make('div', 'grid');
    page.append(grid);
    return page;
  }));
  if (!folder) drawTabs();
  for (const p of pages) fillGrid(host.querySelector(`[data-id="${p.id}"] .grid`), p, layout);
  const current = host.querySelector(`[data-id="${pageId}"]`);
  if (current) host.scrollLeft = current.offsetLeft - host.firstElementChild.offsetLeft;
}

function fillGrid(grid, page, layout) {
  const buttons = page.dynamic ? dynamic.get(page.id) ?? [] : page.buttons;
  if (page.dynamic && !buttons.length) return grid.replaceWith(make('p', 'nothing', 'No open windows.'));
  const gap = layout.name === 'wall' ? 12 : 8;
  const w = grid.clientWidth, h = grid.clientHeight;
  const { columns, rows, places } = fitGrid(buttons, w, h, page.columns);
  let at = places;
  let tileWidth = (w - gap * (columns - 1)) / columns, tileHeight = (h - gap * (rows - 1)) / rows;
  const least = Math.min(...buttons.map(b => Math.min(tileWidth * (b?.wide ?? 1) + gap * ((b?.wide ?? 1) - 1), tileHeight * (b?.tall ?? 1) + gap * ((b?.tall ?? 1) - 1))));
  if (least < 58) {
    // Too many to fit: scroll instead of shrinking below a comfortable touch size.
    const across = Math.max(1, Math.floor((w + gap) / 104));
    grid.classList.add('long');
    grid.style.gridTemplateColumns = `repeat(${across}, minmax(0, 1fr))`;
    grid.style.gridAutoRows = '92px';
    at = fitGrid(buttons, w, h, across).places;
  } else {
    const limit = layout.name === 'wall' ? 190 : 220;
    tileWidth = Math.min(tileWidth, limit * 1.25);
    tileHeight = Math.min(tileHeight, limit);
    grid.style.gridTemplateColumns = `repeat(${columns}, ${tileWidth}px)`;
    grid.style.gridAutoRows = `${tileHeight}px`;
  }
  grid.replaceChildren(...buttons.map((b, i) => { const el = tile(b); Object.assign(el.style, at[i]); return el; }));
}

$('pages').addEventListener('scroll', () => {
  clearTimeout(scrollTimer);
  scrollTimer = setTimeout(() => {
    const host = $('pages');
    if (folder || pagesPerView > 1 || !host.clientWidth) return;
    const at = [...host.children].reduce((a, b) => Math.abs(b.offsetLeft - host.offsetLeft - host.scrollLeft) < Math.abs(a.offsetLeft - host.offsetLeft - host.scrollLeft) ? b : a);
    if (!at.dataset.id || at.dataset.id === pageId) return;
    pageId = at.dataset.id;
    if (useLinkedDials(pageId)) drawDialsOnly();
    drawTabs();
  }, 90);
}, { passive: true });
let scrollTimer = 0;

function drawDialsOnly() {
  const dialPage = screen.dialPages.find(p => p.id === dialPageId);
  const paneled = $('deck').dataset.layout === 'flat' && (dialPage.view !== 'knobs' || !!dialPage.dynamic);
  if (paneled !== $('deck').classList.contains('paneled')) return render();
  drawDials(measure(), dialPage);
}

// ---------------------------------------------------------------- buttons

function register(id, view) {
  if (!views.has(id)) views.set(id, []);
  views.get(id).push(view);
  view.update();
}

function tile(b) {
  if (!b) return make('div', 'tile empty');
  if (b.kind) return kinds.draw(b);
  const useFn = fn && b.fn;
  const el = make('button', 'tile' + (b.style ? ' ' + b.style : ''));
  if (b.color) el.style.setProperty('--c', b.color);
  const icon = iconElement((useFn && b.fn.icon) || b.icon);
  const label = (useFn && b.fn.label) || b.label;
  if (b.widget && !useFn) {
    const big = make('span', 'big'), text = make('span', 'lbl'), meter = make('span', 'meter');
    meter.append(make('i'));
    el.append(big, meter, text);
    register(b.id, { widget: true, update() {
      const t = widgetText(b, values.get(b.id), watches[b.id]);
      big.textContent = t.big;
      text.textContent = t.label;
      meter.hidden = t.meter == null;
      if (t.meter != null) el.style.setProperty('--v', t.meter);
      el.classList.toggle('on', !!watches[b.id]?.since);
    } });
  } else {
    if (icon) el.append(icon);
    if (label) el.append(make('span', 'lbl', label));
    register(b.id, { update() { el.classList.toggle('on', !!values.get(b.id)?.on); } });
  }
  if (!icon && !label && !b.widget) el.setAttribute('aria-label', 'Button without a label');
  if (b.folder && !b.widget) el.append(Object.assign(iconElement('chevron-right'), { className: 'ico into' }));
  else if (b.hold) el.append(make('span', 'more'));
  if (b.idle) el.style.opacity = .55;
  press(el, b, () => fn && !!b.fn);
  return el;
}

let lastLift = -1000;

/** Tap, hold, repeat and hold-down. Swiping across a button changes the page instead of pressing it. */
function press(el, b, usesFn) {
  let start = null, timer = 0, repeat = 0, done = false, calm = null;
  const momentary = () => usesFn() ? b.fn.momentary : b.momentary;
  /** For a button that asks first: the second tap has to follow within three seconds. */
  const ask = () => {
    const words = el.querySelector('.lbl') ?? el.appendChild(make('span', 'lbl')), before = words.textContent;
    words.textContent = 'Sure?';
    el.classList.add('sure');
    const timeout = setTimeout(() => calm?.(), 3000);
    calm = () => { clearTimeout(timeout); calm = null; words.textContent = before; el.classList.remove('sure'); };
  };
  const tap = () => {
    feedback();
    if (b.confirm && !usesFn()) {
      if (!calm) return ask();
      calm();
    }
    if (b.widget === 'stopwatch' && !usesFn()) return toggleWatch(b.id);
    send({ t: 'tap', id: b.id, fn: usesFn() });
  };
  const stop = () => {
    clearTimeout(timer);
    clearInterval(repeat);
    el.classList.remove('down');
    if (start?.holding) send({ t: 'up', id: b.id, fn: start.fn });
    start = null;
  };
  if (b.momentary || b.fn?.momentary) el.style.touchAction = 'none';
  el.addEventListener('pointerdown', e => {
    if (e.button || start) return;
    done = false;
    start = { pointer: e.pointerId, x: e.clientX, y: e.clientY, fn: usesFn() };
    el.classList.add('down');
    if (momentary()) {
      el.setPointerCapture(e.pointerId);
      start.holding = true;
      feedback();
      send({ t: 'down', id: b.id, fn: start.fn });
      done = true;
    } else if (b.repeat) {
      timer = setTimeout(() => { done = true; tap(); repeat = setInterval(tap, 90); }, 420);
    } else if (b.hold || b.widget === 'stopwatch') {
      timer = setTimeout(() => {
        done = true;
        feedback(18);
        if (b.widget === 'stopwatch') { delete watches[b.id]; store.set('watches', watches); views.get(b.id)?.forEach(v => v.update()); }
        if (b.hold) send({ t: 'long', id: b.id });
        el.classList.remove('down');
      }, 480);
    }
  });
  el.addEventListener('pointermove', e => {
    if (start && !start.holding && Math.hypot(e.clientX - start.x, e.clientY - start.y) > 14) { stop(); done = true; }
  });
  // Acts when the finger lifts, not on "click": browsers only make a click for the first finger, and here one
  // hand can be turning a dial while the other presses buttons.
  el.addEventListener('pointerup', e => {
    const pressed = start && !done && e.pointerId === start.pointer;
    lastLift = performance.now();
    stop();
    if (pressed) tap();
  });
  el.addEventListener('pointercancel', () => { stop(); done = true; });
  el.addEventListener('pointerleave', () => { if (start && !start.holding) { stop(); done = true; } });
  el.addEventListener('click', e => {
    // Only for the keyboard and screen readers. A click that belongs to a touch was handled when the finger lifted.
    if (e.detail !== 0 && performance.now() - lastLift < 800) return;
    if (momentary()) { send({ t: 'down', id: b.id, fn: usesFn() }); setTimeout(() => send({ t: 'up', id: b.id }), 60); return; }
    tap();
  });
  el.addEventListener('contextmenu', e => e.preventDefault());
}

const kinds = createKinds({ make, send, feedback, register, values, store, sheet: $('sheet'), toast, turn: (id, ticks) => queueTurn(id, ticks, false),
  pointerSpeed: () => options.pointer, padOf: () => controls().find(b => b?.kind === 'pad') });

/** Every control on the screen that is shown. */
const controls = () => screen?.pages.flatMap(p => p.buttons) ?? [];

function toggleWatch(id) {
  const w = watches[id] ??= { total: 0, since: 0 };
  if (w.since) { w.total += Date.now() - w.since; w.since = 0; } else w.since = Date.now();
  store.set('watches', watches);
  views.get(id)?.forEach(v => v.update());
}

setInterval(() => { for (const list of views.values()) for (const v of list) if (v.widget) v.update(); }, 500);

// ---------------------------------------------------------------- dials

function drawDials(layout, page) {
  for (const id of ['side-left', 'side-right', 'dials']) $(id).replaceChildren();
  if (!page) return;
  const knobsAtSides = layout.name === 'flat' && page.view === 'knobs' && !page.dynamic;
  if (knobsAtSides) {
    page.dials.forEach((d, i) => $(i % 6 < 3 ? 'side-left' : 'side-right').append(d ? knobView(d) : make('div')));
    // No room for tabs beside the dials, so they join the page tabs.
    if (screen.dialPages.length > 1) {
      const next = make('button', 'dials-switch', page.name);
      next.prepend(Object.assign(iconElement('gauge'), { style: iconElement('gauge').style.cssText + ';width:15px;height:15px;vertical-align:-2px;margin-right:6px' }));
      next.onclick = () => navigate('nextDials');
      $('dial-tabs').replaceChildren();
      requestAnimationFrame(() => { if ($('deck').dataset.layout === 'flat') { $('tabs').hidden = false; $('tabs').append(next); } });
    }
    return;
  }
  // On a monitor, show several dial pages at once when they fit.
  const fits = layout.name === 'wall' && options.overview ? Math.max(1, Math.floor((layout.w - 90) / 560)) : 1;
  const list = fits >= screen.dialPages.length ? screen.dialPages : [page];
  $('dial-tabs').hidden = list.length > 1 || screen.dialPages.length < 2;
  fillTabs($('dial-tabs'), screen.dialPages, dialPageId, id => { dialPageId = id; render(); });
  $('dials').style.setProperty('--tall', layout.name === 'wall' ? '270px' : `${Math.round(Math.min(280, Math.max(190, layout.h * 0.32)))}px`);
  for (const p of list) $('dials').append(dialSet(p, layout, list.length));
}

function dialSet(page, layout, share) {
  const dials = (page.dynamic ? dynamic.get(page.id) ?? [] : page.dials).filter(d => d || !page.dynamic);
  const view = page.dynamic && page.view === 'wheel' ? 'faders' : page.view;
  if (page.dynamic && !dials.length) return make('p', 'nothing', 'No program is playing sound.');
  if (view === 'faders') {
    const set = make('div', 'dialset faders');
    set.append(...dials.filter(Boolean).map(faderView));
    return set;
  }
  if (view === 'wheel') {
    const set = make('div', 'dialset wheels');
    set.append(wheelView(page, dials.filter(Boolean)));
    return set;
  }
  const set = make('div', 'dialset knobs');
  const width = layout.w / share;
  const across = width >= 640 ? Math.max(6, Math.min(dials.length, 8)) : 3;
  set.style.setProperty('--across', across);
  const rows = Math.ceil(dials.length / across);
  const room = layout.name === 'wall' ? 118 : Math.min(layout.h * 0.34 / rows - 26, (width - 50) / across - 10);
  set.style.setProperty('--knob', `${Math.round(Math.max(56, Math.min(room, 124)))}px`);
  set.append(...dials.map(d => d ? knobView(d) : make('div')));
  return set;
}

const dialInfo = d => fn && d.fn ? { label: d.fn.label || d.label, icon: d.fn.icon || d.icon, level: d.fn.level, fn: true } : { label: d.label, icon: d.icon, level: d.level, fn: false };

function knobView(d) {
  const info = dialInfo(d);
  const el = make('div', 'dial');
  if (d.color) el.style.setProperty('--c', d.color);
  const knob = make('div', 'knob');
  el.append(knob, make('span', 'lbl', info.label ?? ''));
  drawKnob(knob, el, d, info);
  return el;
}

function drawKnob(knob, el, d, info, ticksPerTurn = 24) {
  knob.innerHTML = knobSvg({ level: info.level, value: 0, ticks: ticksPerTurn === 24 ? 24 : 48 });
  const mid = make('span', 'mid');
  knob.append(mid);
  const turn = knob.querySelector('.turn'), arc = knob.querySelector('.value');
  let angle = 0, shown = 0;
  const show = v => {
    shown = v;
    turn.style.transform = `rotate(${-135 + v * 270}deg)`;
    arc.style.strokeDashoffset = 100 - v * 100;
    arc.style.opacity = v > 0.002 ? 1 : 0;
  };
  if (info.level && !info.fn) register(d.id, { update() {
    const value = values.get(d.id);
    if (!value) return;
    if (!knob.classList.contains('down') || Math.abs(value.v - shown) > 0.08) show(value.v);
    if (value.s) { mid.textContent = value.s; mid.style.fontSize = `${Math.max(12, knob.clientWidth * (value.s.length > 5 ? 0.13 : 0.19))}px`; }
    else mid.replaceChildren(iconElement(info.icon ?? 'gauge')); // nothing to control right now
    el.classList.toggle('off', !!value.off);
  } });
  else mid.replaceChildren(iconElement(info.icon ?? 'gauge'));
  knob.tabIndex = 0;
  knob.setAttribute('role', 'slider');
  knob.setAttribute('aria-label', info.label ?? 'Dial');
  rotary(knob, ticksPerTurn, ticks => {
    feedback();
    if (info.level && !info.fn) show(Math.min(1, Math.max(0, shown + ticks * (d.step ?? 0.02))));
    else { angle += ticks * (360 / ticksPerTurn); turn.style.transform = `rotate(${angle}deg)`; }
    queueTurn(d.id, ticks, info.fn);
  }, () => { feedback(14); send({ t: 'push', id: d.id, fn: info.fn }); });
}

/** Turns finger movement into detents. The finger may wander off the knob, which gives finer control. */
function rotary(el, ticksPerTurn, onTicks, onPress) {
  const step = 360 / ticksPerTurn;
  let drag = null;
  el.addEventListener('pointerdown', e => {
    if (e.button || drag) return;
    const r = el.getBoundingClientRect();
    drag = { id: e.pointerId, cx: r.left + r.width / 2, cy: r.top + r.height / 2, size: r.width, x: e.clientX, y: e.clientY, sx: e.clientX, sy: e.clientY, sum: 0, moved: false, at: Date.now() };
    el.setPointerCapture(e.pointerId);
    el.classList.add('down');
    e.preventDefault();
  });
  el.addEventListener('pointermove', e => {
    if (!drag || e.pointerId !== drag.id) return;
    if (!drag.moved) {
      if (Math.hypot(e.clientX - drag.sx, e.clientY - drag.sy) < 7) return;
      drag.moved = true;
    }
    if (options.gesture === 'slide') drag.sum += ((e.clientX - drag.x) - (e.clientY - drag.y)) / 11 * step;
    else {
      const a = Math.atan2(drag.y - drag.cy, drag.x - drag.cx), b = Math.atan2(e.clientY - drag.cy, e.clientX - drag.cx);
      let delta = (b - a) * 180 / Math.PI;
      if (delta > 180) delta -= 360;
      if (delta < -180) delta += 360;
      // Close to the middle a tiny movement is a large angle, so it counts for less there.
      const radius = Math.hypot(e.clientX - drag.cx, e.clientY - drag.cy);
      drag.sum += delta * Math.min(1, radius / (drag.size * 0.22));
    }
    drag.x = e.clientX;
    drag.y = e.clientY;
    const ticks = Math.trunc(drag.sum / step);
    if (ticks) { drag.sum -= ticks * step; onTicks(ticks); }
  });
  const end = e => {
    if (!drag || e.pointerId !== drag.id) return;
    if (!drag.moved && e.type === 'pointerup' && Date.now() - drag.at < 700) onPress();
    drag = null;
    el.classList.remove('down');
  };
  el.addEventListener('pointerup', end);
  el.addEventListener('pointercancel', end);
  el.addEventListener('contextmenu', e => e.preventDefault());
  let wheel = 0;
  el.addEventListener('wheel', e => {
    e.preventDefault();
    wheel += e.deltaY;
    const ticks = Math.trunc(wheel / 60);
    if (ticks) { wheel -= ticks * 60; onTicks(-ticks); }
  }, { passive: false });
  el.addEventListener('keydown', e => {
    const by = { ArrowRight: 1, ArrowUp: 1, ArrowLeft: -1, ArrowDown: -1 }[e.key];
    if (by) { e.preventDefault(); onTicks(by); }
    if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); onPress(); }
  });
}

// Movement is sent once per frame, however fast the dial turns.
const waiting = new Map();
function queueTurn(id, ticks, useFn) {
  if (!waiting.size) requestAnimationFrame(() => {
    for (const [key, w] of waiting) if (w.ticks) send({ t: 'turn', id: key, d: w.ticks, fn: w.fn });
    waiting.clear();
  });
  const w = waiting.get(id) ?? { ticks: 0, fn: useFn };
  w.ticks += ticks;
  waiting.set(id, w);
}

function wheelView(page, dials) {
  const el = make('div', 'wheel');
  if (!dials.length) return make('p', 'nothing', 'This wheel has no dials yet.');
  const chosen = Math.min(wheelChoice[page.id] ?? 0, dials.length - 1);
  const chips = make('div', 'chips');
  if (dials.length > 1) dials.forEach((d, i) => {
    const chip = make('button', '', dialInfo(d).label ?? `Dial ${i + 1}`);
    chip.setAttribute('aria-pressed', i === chosen);
    chip.onclick = () => { wheelChoice[page.id] = i; feedback(); el.replaceWith(wheelView(page, dials)); };
    chips.append(chip);
  });
  const room = make('div', 'room'), knob = make('div', 'knob');
  room.append(knob);
  el.append(chips, room);
  if (dials[chosen].color) el.style.setProperty('--c', dials[chosen].color); else el.style.setProperty('--c', 'var(--screen)');
  drawKnob(knob, el, dials[chosen], dialInfo(dials[chosen]), 48);
  return el;
}

function faderView(d) {
  const info = dialInfo(d);
  const el = make('div', 'fader');
  if (d.color) el.style.setProperty('--c', d.color);
  const rail = make('div', 'rail' + (info.level ? '' : ' free')), fill = make('i'), text = make('b');
  const push = make('button', 'push');
  rail.append(fill);
  const icon = iconElement(info.icon);
  if (icon) push.append(icon);
  push.append(make('span', 'lbl', info.label ?? ''));
  push.onclick = () => { feedback(14); send({ t: 'push', id: d.id, fn: info.fn }); };
  if (info.level) el.append(text);
  el.append(rail, push);

  let drag = null, value = 0, sentAt = 0, later = 0;
  const show = v => { value = v; rail.style.setProperty('--v', v); };
  if (info.level) register(d.id, { update() {
    const v = values.get(d.id);
    if (!v) return;
    if (!drag) show(v.v);
    text.textContent = v.s;
    el.classList.toggle('off', !!v.off);
  } });
  rail.addEventListener('pointerdown', e => {
    if (e.button) return;
    drag = { y: e.clientY, from: value, height: rail.clientHeight, sum: 0 };
    rail.setPointerCapture(e.pointerId);
  });
  rail.addEventListener('pointermove', e => {
    if (!drag) return;
    if (info.level) {
      show(Math.min(1, Math.max(0, drag.from + (drag.y - e.clientY) / drag.height)));
      const deliver = () => { sentAt = Date.now(); send({ t: 'set', id: d.id, v: Math.round(value * 100) / 100, fn: info.fn }); };
      clearTimeout(later);
      if (Date.now() - sentAt > 40) deliver(); else later = setTimeout(deliver, 45);
    } else {
      const offset = e.clientY - drag.y;
      rail.style.setProperty('--dy', `${Math.max(-drag.height / 2 + 26, Math.min(drag.height / 2 - 26, offset))}px`);
      const ticks = Math.trunc(-offset / 14) - drag.sum;
      if (ticks) { drag.sum += ticks; feedback(); queueTurn(d.id, ticks, info.fn); }
    }
  });
  const end = () => { drag = null; rail.style.setProperty('--dy', '0px'); };
  rail.addEventListener('pointerup', end);
  rail.addEventListener('pointercancel', end);
  return el;
}

// ---------------------------------------------------------------- feel

let audio = null;
function feedback(strength = 7) {
  if (options.haptics) navigator.vibrate?.(strength);
  if (!options.sound) return;
  audio ??= new AudioContext();
  const t = audio.currentTime, tone = audio.createOscillator(), gain = audio.createGain();
  tone.frequency.setValueAtTime(strength > 10 ? 900 : 1700, t);
  gain.gain.setValueAtTime(0.05, t);
  gain.gain.exponentialRampToValueAtTime(0.0001, t + 0.018);
  tone.connect(gain).connect(audio.destination);
  tone.start(t);
  tone.stop(t + 0.02);
}

let lock = null;
async function keepAwake() {
  if (!options.awake || document.hidden) { lock?.release(); lock = null; $('awake').pause(); return; }
  try {
    if (navigator.wakeLock) { if (!lock || lock.released) lock = await navigator.wakeLock.request('screen'); }
    else await $('awake').play(); // phones on plain http have no wake lock, but a playing video does the same
  } catch { /* needs a touch first */ }
}
addEventListener('pointerup', keepAwake, { passive: true });

$('fn').onclick = () => { fn = !fn; feedback(); render(); };
$('who').onclick = $('menu').onclick = openSheet;

function applyTheme() {
  const light = options.theme === 'light' || (options.theme === 'auto' && matchMedia('(prefers-color-scheme: light)').matches);
  document.documentElement.dataset.theme = light ? 'light' : 'dark';
  document.querySelector('meta[name="theme-color"]').content = light ? '#edf0f5' : '#111318';
}
matchMedia('(prefers-color-scheme: light)').addEventListener('change', applyTheme);

function openSheet() {
  const sheet = $('sheet'), body = make('div', 'sheet');
  const change = (key, value) => { options[key] = value; store.set('options', options); applyTheme(); keepAwake(); render(); openSheet(); };
  const head = make('header');
  head.append(make('h2', '', 'This device'));
  const close = make('button', 'tool');
  close.setAttribute('aria-label', 'Close');
  close.append(iconElement('x'));
  close.onclick = () => sheet.close();
  head.append(close);

  const shows = make('section');
  shows.append(make('h3', '', 'What to show'));
  const choices = make('div', 'choices');
  const choice = (label, icon, id) => {
    const b = make('button', 'choice');
    b.append(iconElement(icon ?? 'layout-grid'), make('span', '', label));
    b.setAttribute('aria-pressed', (focus.pinned ?? '') === id);
    b.onclick = () => { send({ t: 'pin', id }); sheet.close(); };
    return b;
  };
  choices.append(choice('Follow the program in front', 'crosshair', ''), ...screens.map(s => choice(s.name, s.icon, s.id)));
  shows.append(choices);

  const rows = make('div', 'rows');
  const row = (title, note, control) => {
    const r = make('label', 'row'), text = make('span', '', title);
    if (note) text.append(make('small', '', note));
    r.append(text, control);
    rows.append(r);
  };
  const toggle = key => { const c = make('input', 'switch'); c.type = 'checkbox'; c.checked = options[key]; c.onchange = () => change(key, c.checked); return c; };
  const segment = (key, items) => {
    const s = make('span', 'seg');
    for (const [value, label] of items) { const b = make('button', '', label); b.type = 'button'; b.setAttribute('aria-pressed', options[key] === value); b.onclick = () => change(key, value); s.append(b); }
    return s;
  };
  row('Dials', options.gesture === 'turn' ? 'Move your finger around the dial' : 'Slide up or right to turn it up', segment('gesture', [['turn', 'Turn'], ['slide', 'Slide']]));
  if (controls().some(b => b?.kind === 'pad')) {
    const speed = Object.assign(make('input'), { type: 'range', min: 0.4, max: 2.4, step: 0.1, value: options.pointer });
    speed.oninput = () => { options.pointer = +speed.value; store.set('options', options); };
    row('Pointer speed', 'For the trackpad', speed);
  }
  if (navigator.vibrate) row('Vibrate', null, toggle('haptics'));
  row('Click sound', null, toggle('sound'));
  row('Keep the screen on', null, toggle('awake'));
  if (measure().name === 'wall') row('Show pages side by side', 'When there is room', toggle('overview'));
  row('Look', null, segment('theme', [['dark', 'Dark'], ['light', 'Light'], ['auto', 'Auto']]));
  if (document.fullscreenEnabled) {
    const b = make('button', 'tool');
    b.append(iconElement(document.fullscreenElement ? 'minimize' : 'maximize'));
    b.type = 'button';
    b.onclick = () => { document.fullscreenElement ? document.exitFullscreen() : document.documentElement.requestFullscreen(); sheet.close(); };
    row('Full screen', null, b);
  }
  body.append(head, shows, rows);
  delete sheet.dataset.control;
  sheet.replaceChildren(body);
  if (!sheet.open) sheet.showModal();
}
$('sheet').onclick = e => { if (e.target === $('sheet')) $('sheet').close(); };

let resizeTimer = 0;
addEventListener('resize', () => { clearTimeout(resizeTimer); resizeTimer = setTimeout(render, 60); });
document.addEventListener('gesturestart', e => e.preventDefault());

applyTheme();
takePairCode();
addEventListener('hashchange', () => { takePairCode(); if (device.fresh) { socket?.close(); socket = null; connect(); } });
connect();
document.fonts?.ready.then(() => screen && render());
