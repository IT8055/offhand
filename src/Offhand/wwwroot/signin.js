// The sign-in panel: a trackpad and keyboard for the Windows sign-in screen and approval prompts. The sign-in service
// serves it from a port of its own, and the deck page shows it in a frame. To the browser those are two different
// sites, so the deck page can neither read the key that is kept here nor see what is typed.
import { hmac, unhex, randomHex } from '/crypto.js';
import { Channel } from '/channel.js';
import { createKinds } from '/kinds.js';

const $ = id => document.getElementById(id);
const make = (tag, className, text) => { const e = document.createElement(tag); if (className) e.className = className; if (text != null) e.textContent = text; return e; };
const deckOrigin = `http://${location.hostname}:${+location.port + 1}`;
const tell = (what, more) => parent.postMessage({ offhand: what, ...more }, deckOrigin);

const saved = {
  get: () => { try { return JSON.parse(localStorage.getItem('offhand.signin')); } catch { return null; } },
  set: value => { try { localStorage.setItem('offhand.signin', JSON.stringify(value)); } catch { /* private mode: works until the page closes */ } },
};

const words = {
  signin: ['Windows sign-in', 'Tap the trackpad once, then type'],
  approval: ['Windows asks for approval', 'Answer with the trackpad'],
  '': ['Your PC', 'Typing in'],
};

let me = null, options = { pointer: 1, haptics: true }, socket = null, channel = null, shown = null, retry = 300, stopped = false;

const send = message => { if (!channel?.received || socket?.readyState !== 1) return false; socket.send(channel.seal(message)); return true; };
const feedback = (strength = 7) => { if (options.haptics) navigator.vibrate?.(strength); };
const kinds = createKinds({
  make, send, feedback, register() {}, values: new Map(), store: { get: (_, or) => or, set() {} }, sheet: $('sheet'), turn() {}, toast() {},
  padOf: () => null, pointerSpeed: () => options.pointer,
});

function connect() {
  if (socket || stopped) return;
  const ws = socket = new WebSocket(`ws://${location.host}/ws`);
  ws.binaryType = 'arraybuffer';
  ws.onmessage = e => {
    if (socket !== ws) return;
    if (typeof e.data === 'string') return introduce(JSON.parse(e.data));
    const message = channel?.open(e.data);
    if (message) receive(message); else ws.close(); // not from our PC, or changed on the way
  };
  ws.onclose = () => {
    if (socket !== ws) return;
    socket = channel = shown = null;
    if (stopped) return;
    kinds.typer.close();
    setTimeout(connect, retry);
    retry = Math.min(retry * 1.6, 3000);
  };
}

/** The only messages that are not encrypted: they agree on the keys for this connection. */
function introduce(m) {
  if (channel?.received) return;
  if (m.t === 'hello') {
    const nonce = randomHex(16);
    channel = new Channel(me.key, m.nonce, nonce);
    socket.send(JSON.stringify({ t: 'auth', id: me.id, nonce, proof: hmac(unhex(me.key), `${m.nonce}:${nonce}:${me.id}`) }));
  } else if (m.t === 'denied') {
    stopped = true;
    tell('denied');
  }
}

function receive(m) {
  if (m.t === 'ok') { retry = 300; tell('works'); }
  if (m.t === 'state') show(m.screen, m.ready);
}

function show(screen, ready) {
  const typer = kinds.typer, [title, note] = words[screen] ?? words[''];
  if (shown !== screen || !typer.isOpen) {
    const typing = document.activeElement?.closest('#typer');
    shown = screen;
    typer.open({ id: 'pc' }, kinds.draw({ kind: 'pad', id: 'pad' }), {
      secret: screen !== '', keys: screen ? { Win: 'CapsLock' } : {}, focus: !!typing, close: () => tell('close'),
    });
    tell('screen', { screen });
  }
  typer.show(title, ready ? note : 'Getting ready');
}

addEventListener('message', e => {
  if (e.source !== parent || e.origin !== deckOrigin || e.data?.offhand !== 'init') return;
  const { id, key, pointer, haptics, theme } = e.data;
  options = { pointer: pointer ?? 1, haptics: haptics !== false };
  document.documentElement.dataset.theme = theme === 'light' ? 'light' : 'dark';
  if (key) saved.set({ id, key });
  me = key ? { id, key } : saved.get();
  if (!me?.key || me.id !== id) return tell('nokey');
  stopped = false;
  const old = socket;
  socket = channel = null;
  old?.close();
  connect();
});
document.addEventListener('gesturestart', e => e.preventDefault());
tell('ready');
