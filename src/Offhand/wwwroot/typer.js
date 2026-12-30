// The keyboard control. It covers the deck, stays above the phone's own keyboard, and types on the PC what is typed here.
import { iconElement } from '/controls.js';

// Two invisible characters stay in the box, so Backspace always has something to take away.
const padding = '\u2007\u2007';

/** What to do on the PC so that a text it has becomes another: take back characters from the end, then type. */
export function edit(before, after) {
  const a = Array.from(before), b = Array.from(after);
  let same = 0;
  while (same < a.length && same < b.length && a[same] === b[same]) same++;
  return { back: a.length - same, text: b.slice(same).join('').replaceAll('\u2007', '') };
}

// Keys of a real keyboard on the device that have no place in the box.
const outside = { ArrowLeft: 'Left', ArrowRight: 'Right', ArrowUp: 'Up', ArrowDown: 'Down', Escape: 'Esc', Tab: 'Tab', Delete: 'Delete', Home: 'Home', End: 'End', PageUp: 'PageUp', PageDown: 'PageDown', Insert: 'Insert' };
const nameOf = character => ({ ' ': 'Space', '+': 'Plus', ',': 'Comma' })[character] ?? character;

export function createTyper({ make, send, feedback, tapping }) {
  let root = null, close = () => {};

  /** Options: secret hides the text from the start, keys replaces keys by others, focus: false leaves the phone's keyboard closed, close is called instead of closing. */
  function open(b, trackpad, { secret: hidden = false, keys: other = {}, focus = true, close: leave } = {}) {
    close();
    root = make('section');
    root.id = 'typer';
    root.setAttribute('aria-label', 'Keyboard');
    const held = new Set(); // Ctrl, Alt and Shift wait for the key that follows
    let was = padding;

    const box = make('input');
    Object.assign(box, { type: hidden ? 'password' : 'text', autocomplete: 'off', spellcheck: false, enterKeyHint: 'enter' });
    box.setAttribute('autocorrect', 'off');
    box.setAttribute('autocapitalize', 'off');
    box.setAttribute('aria-label', 'Type here');
    const reset = () => {
      box.value = was = padding;
      try { box.setSelectionRange(2, 2); } catch { /* not shown yet */ }
      field.classList.add('blank');
    };

    const key = keys => {
      sync();
      send({ t: 'key', id: b.id, o: [...held, keys].join('+') });
      release();
      reset(); // the cursor on the PC may be somewhere else now
    };
    const release = () => { held.clear(); for (const m of root.querySelectorAll('[aria-pressed="true"].t-hold')) m.setAttribute('aria-pressed', false); };

    /** Sends the difference between the box and what the PC has. That way swipe typing and corrections work too. */
    function sync() {
      const { back, text } = edit(was, box.value);
      if (held.size && text) {
        const keys = [...held, nameOf(Array.from(text)[0])].join('+');
        release();
        reset();
        return send({ t: 'key', id: b.id, o: keys });
      }
      if (!back && !text) return;
      const parts = Array.from(text);
      let sent = send({ t: 'type', id: b.id, back, text: parts.splice(0, 500).join('') });
      while (sent && parts.length) sent = send({ t: 'type', id: b.id, back: 0, text: parts.splice(0, 500).join('') });
      if (sent) was = box.value; // without a connection it stays due
      field.classList.toggle('blank', !box.value.replaceAll('\u2007', ''));
    }

    const button = (className, words, act, face = words, repeats = false) => {
      const e = make('button', className);
      e.type = 'button';
      e.setAttribute('aria-label', words);
      e.append(typeof face === 'string' ? make('span', '', face) : face);
      tapping(e, act, repeats);
      return e;
    };
    const icon = name => iconElement(name);

    const head = make('header'), to = make('span', 't-to'), into = make('b');
    to.append(make('small'), into);
    const secret = button('tool', 'Hide what I type', () => {
      const hide = box.type !== 'password';
      box.type = hide ? 'password' : 'text';
      secret.setAttribute('aria-pressed', hide);
      reset();
      box.focus();
    }, icon('eye-off'));
    secret.setAttribute('aria-pressed', hidden);
    // On the click, because after the lift of the finger the same tap would still reach the button below it.
    const shut = make('button', 'tool');
    shut.type = 'button';
    shut.setAttribute('aria-label', 'Close');
    shut.append(icon('x'));
    shut.onclick = () => { feedback(); (leave ?? close)(); };
    head.append(to, secret, shut);

    const hold = name => {
      const e = button('t-key t-hold', name, () => {
        if (!held.delete(name)) held.add(name);
        e.setAttribute('aria-pressed', held.has(name));
      });
      e.setAttribute('aria-pressed', false);
      return e;
    };
    const press = (keys, face, repeats) => button('t-key', keys, () => key(keys), face, repeats);
    const keys = make('div', 't-keys');
    keys.append(
      press('Esc'), press('Tab'), other.Win === 'CapsLock' ? press('CapsLock', 'Caps') : press('Win'), press('Home'), press('Up', icon('arrow-up'), true), press('End'), press('Delete', 'Del', true),
      hold('Ctrl'), hold('Alt'), hold('Shift'), press('Left', icon('arrow-left'), true), press('Down', icon('arrow-down'), true), press('Right', icon('arrow-right'), true), press('Enter', icon('corner-down-left')));

    const field = make('form', 't-box blank');
    field.append(box);
    field.onsubmit = e => { e.preventDefault(); feedback(); key('Enter'); };

    root.append(head);
    if (trackpad) {
      const room = make('div', 't-pad');
      room.append(trackpad);
      root.append(room);
    }
    root.append(keys, field);

    box.addEventListener('input', e => { sync(); if (!e.isComposing && !box.value.startsWith(padding)) reset(); });
    box.addEventListener('focus', () => setTimeout(() => { if (box.value.length < 2) reset(); }, 0));
    box.addEventListener('keydown', e => {
      if (e.isComposing || e.metaKey || e.getModifierState?.('AltGraph')) return;
      const named = outside[e.key] ?? (/^F\d+$/.test(e.key) ? e.key : null);
      const shortcut = (e.ctrlKey || e.altKey) && (e.key.length === 1 || e.key === 'Backspace' || e.key === 'Enter');
      if (!named && !shortcut) return;
      e.preventDefault();
      if (e.ctrlKey) held.add('Ctrl');
      if (e.altKey) held.add('Alt');
      if (e.shiftKey) held.add('Shift');
      key(named ?? nameOf(e.key.length === 1 ? e.key.toUpperCase() : e.key));
    });
    // A touch outside the box must not close the phone's keyboard.
    for (const type of ['pointerdown', 'mousedown']) root.addEventListener(type, e => { if (e.target !== box) e.preventDefault(); });

    // The part of the page that is left above the phone's keyboard.
    const view = window.visualViewport;
    const fit = () => {
      root.style.height = view ? view.height + 'px' : '100%';
      root.style.top = view ? view.offsetTop + 'px' : '0';
      root.classList.toggle('short', (view?.height ?? innerHeight) < 300);
    };
    for (const type of ['resize', 'scroll']) view?.addEventListener(type, fit);
    fit();
    close = () => {
      for (const type of ['resize', 'scroll']) view?.removeEventListener(type, fit);
      root?.remove();
      root = null;
      close = () => {};
    };
    document.body.append(root);
    reset();
    show(name, words);
    if (b.first) send({ t: 'tap', id: b.id });
    if (focus) box.focus(); // inside the tap, or phones do not open their keyboard
  }

  let name = '', words = 'Typing in';
  /** The program that gets the text. */
  const show = (program, note = 'Typing in') => {
    [name, words] = [program, note];
    const to = root?.querySelector('.t-to');
    if (to) { to.firstChild.textContent = note; to.lastChild.textContent = program || 'your PC'; }
  };

  return { open, show, close: () => close(), get isOpen() { return !!root; } };
}
