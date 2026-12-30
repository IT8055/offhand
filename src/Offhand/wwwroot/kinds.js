// The controls that are more than a button: slider, stepper, picker, colour picker, trackpad and keyboard.
// Each one only says what happened to it. What that does is decided on the PC.
import { hexToHsv, hsvToHex, iconElement, readableOn, swatches } from '/controls.js';
import { createTyper } from '/typer.js';

const limit = (v, low, high) => Math.min(high, Math.max(low, v));

export function createKinds({ make, send, feedback, register, values, store, sheet, turn, toast, padOf, pointerSpeed }) {
  // Movement goes out once per frame, however many events the finger makes.
  const moves = new Map();
  function queueMove(type, id, x, y) {
    if (!moves.size) requestAnimationFrame(() => {
      for (const m of moves.values()) if (m.x || m.y) send({ t: m.type, id: m.id, x: Math.round(m.x * 100) / 100, y: Math.round(m.y * 100) / 100 });
      moves.clear();
    });
    const m = moves.get(type + id) ?? { type, id, x: 0, y: 0 };
    m.x += x;
    m.y += y;
    moves.set(type + id, m);
  }

  function frame(b, className) {
    const el = make('div', 'tile kind k-' + className);
    if (b.color) el.style.setProperty('--c', b.color);
    return el;
  }

  /** Icon and label, as used on sliders, steppers and pickers. */
  function heading(b) {
    const head = make('span', 'k-head');
    const icon = iconElement(b.icon);
    if (icon) head.append(icon);
    if (b.label) head.append(make('span', 'lbl', b.label));
    return head;
  }

  // Slider

  function slider(b) {
    const el = frame(b, 'slider' + (b.level ? '' : ' k-free'));
    const text = make('b'), inner = make('div', 'k-in');
    inner.append(heading(b), text);
    el.append(make('i', 'k-fill'), inner);
    let drag = null, value = 0, sentAt = 0, later = 0, shownUntil = 0;
    const show = v => { value = v; el.style.setProperty('--v', v); el.setAttribute('aria-valuenow', Math.round(v * 100)); };
    const r = b.range, span = r && r.max - r.min;
    /** The number the PC will make of a position. */
    const number = v => v >= 1 ? r.max : Math.min(r.max, r.min + Math.round(v * span / r.step) * r.step);
    // While the finger is down, the number follows it without waiting for the PC.
    const words = v => r ? +number(v).toFixed(6) + (b.unit ?? '') : Math.round(v * 100) + '%';
    const update = () => {
      const v = values.get(b.id);
      if (!v || drag || Date.now() < shownUntil) return;
      show(v.v);
      text.textContent = v.s;
      el.classList.toggle('off', !!v.off);
    };
    const deliver = () => {
      clearTimeout(later);
      sentAt = Date.now();
      shownUntil = sentAt + 400; // older answers of the PC must not pull it back
      setTimeout(update, 420);
      send({ t: 'set', id: b.id, v: Math.round(value * 10000) / 10000 });
    };
    const change = v => {
      show(limit(v, 0, 1));
      text.textContent = words(value);
      if (b.onRelease && drag) return;
      const wait = b.onRelease ? 300 : r ? 110 : 40;
      clearTimeout(later);
      if (!b.onRelease && Date.now() - sentAt > wait) deliver(); else later = setTimeout(deliver, wait);
    };
    if (b.level) register(b.id, { update });
    el.tabIndex = 0;
    el.setAttribute('role', 'slider');
    el.setAttribute('aria-label', b.label ?? 'Slider');
    const step = b.step ?? 0.02;
    const nudge = by => { feedback(); if (b.level) change(value + by * step); else turn(b.id, by); };

    el.addEventListener('pointerdown', e => {
      if (e.button || drag) return;
      const flat = el.clientWidth >= el.clientHeight;
      drag = { id: e.pointerId, flat, at: flat ? e.clientX : e.clientY, from: value, length: flat ? el.clientWidth : el.clientHeight, ticks: 0, moved: false };
      el.setPointerCapture(e.pointerId);
      el.classList.add('held');
      feedback();
    });
    el.addEventListener('pointermove', e => {
      if (!drag || e.pointerId !== drag.id) return;
      const way = drag.flat ? e.clientX - drag.at : drag.at - e.clientY;
      if (!drag.moved && Math.abs(way) < 4) return;
      drag.moved = true;
      // It moves from where it was, so touching a volume slider never makes it jump.
      if (b.level) return change(drag.from + way / drag.length * (b.speed ?? 1));
      el.style.setProperty('--d', `${limit(way, -drag.length / 2 + 30, drag.length / 2 - 30) * (drag.flat ? 1 : -1)}px`);
      const ticks = Math.trunc(way / 14) - drag.ticks;
      if (ticks) { drag.ticks += ticks; feedback(); turn(b.id, ticks); }
    });
    const end = e => {
      if (!drag || e.pointerId !== drag.id) return;
      const moved = drag.moved;
      drag = null;
      el.classList.remove('held');
      el.style.setProperty('--d', '0px');
      if (!b.level || !moved) return;
      if (r) show((number(value) - r.min) / span);
      deliver();
    };
    el.addEventListener('pointerup', end);
    el.addEventListener('pointercancel', end);
    let wheel = 0;
    el.addEventListener('wheel', e => {
      e.preventDefault();
      wheel += e.deltaY;
      const ticks = Math.trunc(wheel / 60);
      if (ticks) { wheel -= ticks * 60; nudge(-ticks); }
    }, { passive: false });
    el.addEventListener('keydown', e => {
      const by = { ArrowRight: 1, ArrowUp: 1, ArrowLeft: -1, ArrowDown: -1 }[e.key];
      if (by) { e.preventDefault(); nudge(by); }
    });
    return el;
  }

  // Stepper

  /**
   * Acts on a tap, and with repeat again and again while held. Swiping across it changes the page instead.
   * Like buttons it does not wait for "click", which browsers only make for the first finger.
   */
  function tapping(el, act, repeats = false) {
    let start = null, timer = 0, repeat = 0, done = false, lifted = -1000;
    const stop = () => { clearTimeout(timer); clearInterval(repeat); el.classList.remove('down'); start = null; };
    const go = () => { feedback(); act(); };
    el.addEventListener('pointerdown', e => {
      if (e.button || start) return;
      done = false;
      start = { id: e.pointerId, x: e.clientX, y: e.clientY };
      el.classList.add('down');
      if (repeats) timer = setTimeout(() => { done = true; go(); repeat = setInterval(go, 90); }, 420);
    });
    el.addEventListener('pointermove', e => { if (start && Math.hypot(e.clientX - start.x, e.clientY - start.y) > 14) { stop(); done = true; } });
    el.addEventListener('pointerup', e => { const tapped = start && !done && start.id === e.pointerId; lifted = performance.now(); stop(); if (tapped) go(); });
    for (const type of ['pointercancel', 'pointerleave']) el.addEventListener(type, () => { if (start) { stop(); done = true; } });
    el.addEventListener('click', e => { if (e.detail === 0 || performance.now() - lifted > 800) go(); });
    el.addEventListener('contextmenu', e => e.preventDefault());
  }

  function stepper(b) {
    const el = frame(b, 'stepper'), body = make('div', 'k-in');
    const button = (icon, words, by) => {
      const e = make('button', 'k-part');
      e.append(iconElement(icon));
      e.setAttribute('aria-label', `${b.label ?? 'Value'}: ${words}`);
      tapping(e, () => turn(b.id, by), true);
      return e;
    };
    const middle = make('div', 'k-mid'), text = make('b');
    middle.append(text, heading(b));
    if (b.level) register(b.id, { update() { const v = values.get(b.id); text.textContent = v?.s ?? ''; el.classList.toggle('off', !!v?.off); } });
    body.append(button('minus', 'less', -1), middle, button('plus', 'more', 1));
    el.append(body);
    return el;
  }

  // Picker

  const face = o => {
    const parts = [];
    const icon = iconElement(o.icon);
    if (icon) parts.push(icon);
    if (o.label || !icon) parts.push(make('span', 'lbl', o.label ?? 'No name'));
    return parts;
  };

  /** What there is to choose from. With a source it comes from the PC, together with the choice in use. */
  const optionsOf = b => (b.source ? values.get(b.id)?.items : b.options) ?? [];
  const nothing = b => b.source ? 'Nothing found on your PC' : 'No choices yet';

  function picker(b) {
    const choose = o => {
      send({ t: 'pick', id: b.id, o: o.id });
      if (b.source && o.id !== values.get(b.id)?.pick) toast(`Changing to ${o.label}`); // this can take a moment
    };
    if (b.view === 'row' || b.view === 'all') {
      const el = frame(b, 'picker k-' + b.view), body = make('div', 'k-in');
      if (b.label) el.append(make('span', 'k-title', b.label));
      el.append(body);
      let drawn = null, parts = [], reached = null;
      register(b.id, { update() {
        const options = optionsOf(b), all = JSON.stringify(options), now = values.get(b.id)?.pick;
        if (all !== drawn) {
          drawn = all;
          parts = options.map(o => {
            const part = make('button', 'k-part');
            if (o.color) part.style.setProperty('--c', o.color);
            part.append(...face(o));
            if (b.view === 'all') {
              if (o.detail) part.lastChild.append(make('small', '', o.detail));
              part.onclick = () => { feedback(); choose(o); }; // not on touch: the finger may be scrolling the list
            } else tapping(part, () => choose(o));
            return part;
          });
          body.replaceChildren(...(parts.length ? parts : [make('span', 'lbl', nothing(b))]));
        }
        parts.forEach((p, i) => p.setAttribute('aria-pressed', options[i].id === now));
        // A list can be longer than its place. Show the choice in use, but leave the list alone after that.
        const at = parts[options.findIndex(o => o.id === now)];
        if (b.view === 'all' && at && now !== reached) requestAnimationFrame(() => {
          if (!body.clientHeight) return;
          reached = now;
          const from = at.offsetTop - body.offsetTop, to = from + at.offsetHeight;
          if (from < body.scrollTop) body.scrollTop = from; else if (to > body.scrollTop + body.clientHeight) body.scrollTop = to - body.clientHeight;
        });
      } });
      return el;
    }
    const el = make('button', 'tile kind k-picker k-list');
    if (b.color) el.style.setProperty('--c', b.color);
    const chosen = make('span', 'k-now');
    el.append(chosen, make('span', 'k-title', b.label ?? ''), Object.assign(iconElement('chevrons-up-down'), { className: 'ico into' }));
    el.setAttribute('aria-haspopup', 'dialog');
    register(b.id, { update() {
      const now = optionsOf(b).find(o => o.id === values.get(b.id)?.pick);
      el.style.setProperty('--c', now?.color ?? b.color ?? 'var(--screen)');
      const icon = iconElement(now?.icon ?? b.icon);
      chosen.replaceChildren(...(icon ? [icon] : []), make('span', 'lbl', now ? now.label ?? 'No name' : 'Choose'));
    } });
    el.onclick = () => {
      feedback();
      const list = make('div', 'choices'), options = optionsOf(b);
      const now = values.get(b.id)?.pick;
      for (const o of options) {
        const choice = make('button', 'choice');
        if (o.color) choice.style.setProperty('--c', o.color);
        choice.append(...face(o));
        if (o.detail) choice.lastChild.append(make('small', '', o.detail));
        choice.setAttribute('aria-pressed', o.id === now);
        choice.onclick = () => { feedback(); choose(o); sheet.close(); };
        list.append(choice);
      }
      openSheet(b.label ?? 'Choose', options.length ? list : make('p', 'nothing', b.source ? nothing(b) : 'This picker has no choices yet. Add them in Offhand on your PC.'));
    };
    return el;
  }

  // Colour picker

  function color(b) {
    const el = make('button', 'tile kind k-color');
    const well = make('span', 'k-well'), text = make('span', 'lbl');
    el.append(well, text);
    el.setAttribute('aria-haspopup', 'dialog');
    register(b.id, { update() {
      const now = values.get(b.id)?.pick;
      well.style.background = now ?? '';
      well.classList.toggle('unset', !now);
      text.textContent = b.label ?? now ?? 'Colour';
    } });
    el.onclick = () => { feedback(); colorSheet(b); };
    return el;
  }

  function colorSheet(b) {
    let { h, s, v } = hexToHsv(values.get(b.id)?.pick ?? store.get('color') ?? '#FF8F4A');
    const body = make('div', 'colors');
    const field = make('div', 'field2d'), hue = make('div', 'hue'), code = make('input', 'code'), use = make('button', 'primary', 'Use this colour');
    field.append(make('i'));
    hue.append(make('i'));
    code.setAttribute('aria-label', 'Colour code');
    code.maxLength = 7;
    code.spellcheck = false;
    const now = () => hsvToHex(h, s, v);
    const draw = typing => {
      body.style.setProperty('--h', h);
      body.style.setProperty('--now', now());
      field.firstChild.style.cssText = `left:${s * 100}%;top:${(1 - v) * 100}%`;
      hue.firstChild.style.cssText = `left:${h / 360 * 100}%`;
      use.style.background = now();
      use.style.color = readableOn(now());
      if (!typing) code.value = now();
      hue.setAttribute('aria-valuenow', Math.round(h));
    };
    const drag = (area, set) => {
      const follow = e => { const r = area.getBoundingClientRect(); set(limit((e.clientX - r.left) / r.width, 0, 1), limit((e.clientY - r.top) / r.height, 0, 1)); draw(); };
      let id = null;
      area.addEventListener('pointerdown', e => { if (id !== null) return; id = e.pointerId; area.setPointerCapture(id); follow(e); });
      area.addEventListener('pointermove', e => { if (e.pointerId === id) follow(e); });
      for (const type of ['pointerup', 'pointercancel']) area.addEventListener(type, e => { if (e.pointerId === id) id = null; });
    };
    drag(field, (x, y) => { s = x; v = 1 - y; });
    drag(hue, x => { h = Math.min(x * 360, 359.9); });
    const keys = (area, act) => { area.tabIndex = 0; area.setAttribute('role', 'slider'); area.addEventListener('keydown', e => { const by = { ArrowRight: [1, 0], ArrowLeft: [-1, 0], ArrowUp: [0, 1], ArrowDown: [0, -1] }[e.key]; if (by) { e.preventDefault(); act(...by); draw(); } }); };
    keys(field, (x, y) => { s = limit(s + x * 0.02, 0, 1); v = limit(v + y * 0.02, 0, 1); });
    keys(hue, (x, y) => { h = limit(h + (x + y) * 3, 0, 359.9); });
    field.setAttribute('aria-label', 'Strength and brightness');
    hue.setAttribute('aria-label', 'Hue');
    code.oninput = () => { const m = /^#?([0-9a-f]{6})$/i.exec(code.value.trim()); if (m) { ({ h, s, v } = hexToHsv('#' + m[1])); draw(true); } };
    const recent = store.get('colors', []);
    const row = make('div', 'swatches');
    for (const c of [...new Set([...recent, ...swatches])].slice(0, 21)) {
      const swatch = make('button', 'swatch');
      swatch.style.background = c;
      swatch.setAttribute('aria-label', c);
      swatch.onclick = () => { ({ h, s, v } = hexToHsv(c)); feedback(); draw(); };
      row.append(swatch);
    }
    use.onclick = () => {
      const c = now();
      store.set('color', c);
      store.set('colors', [c, ...recent.filter(x => x !== c)].slice(0, 7));
      feedback(14);
      send({ t: 'color', id: b.id, o: c });
      sheet.close();
    };
    const last = make('div', 'use');
    last.append(code, use);
    body.append(field, hue, row, last);
    draw();
    openSheet(b.label ?? 'Colour', body);
  }

  function openSheet(title, content) {
    const body = make('div', 'sheet'), head = make('header'), close = make('button', 'tool');
    close.setAttribute('aria-label', 'Close');
    close.append(iconElement('x'));
    close.onclick = () => sheet.close();
    head.append(make('h2', '', title), close);
    body.append(head, content);
    sheet.dataset.control = '1';
    sheet.replaceChildren(body);
    if (!sheet.open) sheet.showModal();
  }

  // Trackpad

  function pad(b) {
    const el = frame(b, 'pad');
    el.append(heading(b));
    el.setAttribute('aria-label', b.label ?? 'Trackpad');
    const fingers = new Map();
    let most = 0, travelled = 0, began = 0, grabbed = false, wantGrab = false;
    // A tap waits a moment before it clicks. When a drag follows, there must be no click before it: Windows would see
    // a double click, and dragging a window by its title would maximise it.
    let waiting = 0;
    const click = o => send({ t: 'click', id: b.id, o });
    const owed = () => { if (wantGrab) click('left'); wantGrab = false; };
    const drop = () => { if (grabbed) send({ t: 'up', id: b.id }); grabbed = false; el.classList.remove('grab'); };
    el.addEventListener('pointerdown', e => {
      // In a dashboard on the PC itself, a mouse would push itself along.
      if (e.pointerType === 'mouse' && (e.button || location.hostname === 'localhost')) return;
      el.setPointerCapture(e.pointerId);
      fingers.set(e.pointerId, { x: e.clientX, y: e.clientY });
      if (fingers.size === 1) {
        most = 1;
        travelled = 0;
        began = performance.now();
        if (waiting) { clearTimeout(waiting); waiting = 0; wantGrab = true; } // tap, then touch again and move: that drags
        el.classList.add('held');
      } else { most = Math.max(most, fingers.size); owed(); }
    });
    el.addEventListener('pointermove', e => {
      const f = fingers.get(e.pointerId);
      if (!f) return;
      const dx = e.clientX - f.x, dy = e.clientY - f.y;
      f.x = e.clientX;
      f.y = e.clientY;
      travelled += Math.hypot(dx, dy);
      if (travelled < 5) return;
      if (fingers.size > 1) return queueMove('wheel', b.id, -dx / fingers.size / 22, dy / fingers.size / 22);
      if (most > 1) return; // a finger that stays behind after scrolling does not move the pointer
      if (wantGrab) { wantGrab = false; grabbed = true; el.classList.add('grab'); feedback(14); send({ t: 'down', id: b.id }); }
      // Quick movements go further, so the whole screen is within reach.
      const speed = (1.3 + Math.min(2.2, Math.hypot(dx, dy) / 9)) * pointerSpeed();
      queueMove('move', b.id, dx * speed, dy * speed);
    });
    const end = e => {
      if (!fingers.delete(e.pointerId) || fingers.size) return;
      el.classList.remove('held');
      const tapped = e.type === 'pointerup' && travelled < 8 && performance.now() - began < 260;
      const second = wantGrab;
      owed();
      if (tapped) {
        feedback();
        if (most > 1) click('right');
        else if (second) click('left');
        else waiting = setTimeout(() => { waiting = 0; click('left'); }, 200);
      }
      drop();
    };
    el.addEventListener('pointerup', end);
    el.addEventListener('pointercancel', end);
    el.addEventListener('contextmenu', e => e.preventDefault());
    return el;
  }

  // Keyboard

  const typer = createTyper({ make, send, feedback, tapping });

  function type(b) {
    const el = make('button', 'tile kind k-type' + (b.wide > 2 ? ' k-field' : ''));
    if (b.color) el.style.setProperty('--c', b.color);
    el.append(iconElement(b.icon ?? 'keyboard'), make('span', 'lbl', b.label ?? 'Keyboard'));
    // "click" and not the lift of the finger: phones only open their keyboard for a click.
    el.onclick = () => {
      feedback();
      if (location.hostname === 'localhost') return toast('This is for phones and tablets. On this PC, use its own keyboard.');
      const trackpad = padOf();
      typer.open(b, trackpad && pad({ ...trackpad, label: undefined, icon: undefined }));
    };
    el.addEventListener('contextmenu', e => e.preventDefault());
    return el;
  }

  const draw = { slider, stepper, picker, color, pad, type };
  return {
    draw: b => draw[b.kind]?.(b) ?? make('div', 'tile empty'),
    /** Closes a list or colours that belong to a screen that is no longer shown. */
    close() { if (sheet.open && sheet.dataset.control) sheet.close(); },
    typer,
  };
}
