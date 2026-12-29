import { html, useLayoutEffect, useRef, useState } from '/vendor/preact-htm.js';
import { cls, Icon, TextBox } from '/ui.js';

const MODIFIERS = ['Ctrl', 'Alt', 'Shift', 'Win'];
const CODES = {
  ArrowLeft: 'Left', ArrowRight: 'Right', ArrowUp: 'Up', ArrowDown: 'Down', Escape: 'Esc', Enter: 'Enter', Space: 'Space', Tab: 'Tab', Backspace: 'Backspace', Delete: 'Delete', Insert: 'Insert',
  Home: 'Home', End: 'End', PageUp: 'PageUp', PageDown: 'PageDown', NumpadAdd: 'NumAdd', NumpadSubtract: 'NumSubtract', NumpadMultiply: 'NumMultiply', NumpadDivide: 'NumDivide', NumpadDecimal: 'NumDecimal', NumpadEnter: 'NumEnter',
  PrintScreen: 'PrintScreen', Pause: 'Pause', CapsLock: 'CapsLock', ScrollLock: 'ScrollLock', NumLock: 'NumLock', ContextMenu: 'Menu',
};
const NAMED = { ',': 'Comma', '+': 'Plus', '-': 'Minus' };
let layout = null;
navigator.keyboard?.getLayoutMap?.().then(map => { layout = map; }).catch(() => {});

/** Name of the key in a keyboard event, or null for a modifier on its own. */
function keyName(e) {
  if (['Control', 'Shift', 'Alt', 'Meta', 'AltGraph', 'Dead', 'Process'].includes(e.key)) return null;
  if (/^Key[A-Z]$/.test(e.code) && !e.getModifierState('AltGraph')) return /^[a-z]$/i.test(e.key) ? e.key.toUpperCase() : e.code.slice(3);
  if (/^Digit\d$/.test(e.code) && !e.getModifierState('AltGraph')) return e.code.slice(5);
  if (/^Numpad\d$/.test(e.code)) return 'Num' + e.code.slice(6);
  if (/^F\d+$/.test(e.code)) return e.code;
  if (CODES[e.code]) return CODES[e.code];
  const character = e.getModifierState('AltGraph') ? e.key : layout?.get(e.code) ?? e.key;
  return NAMED[character] ?? (character.length === 1 ? character : null);
}

export function chordOf(e) {
  const name = keyName(e);
  const graph = e.getModifierState('AltGraph');
  const held = [e.ctrlKey && !graph && 'Ctrl', e.altKey && !graph && 'Alt', e.shiftKey && 'Shift', e.metaKey && 'Win'].filter(Boolean);
  return name ? [...held, name].join('+') : null;
}

const presses = text => (text ?? '').split(/(?<=[^+,\s])\s*,\s+/).filter(Boolean);
const parts = press => press.endsWith('++') ? [...press.slice(0, -2).split('+'), 'Plus'] : press.split('+').filter(Boolean);

export const Keycaps = ({ keys }) => html`<span class="caps">${presses(keys).map((p, i) => html`${i > 0 && html`<i>then</i>`}${parts(p).map(k => html`<kbd>${k}</kbd>`)}`)}</span>`;

/** Records a shortcut. Keys that Windows keeps for itself can be added with the buttons below the box. */
export function KeysInput({ value, onChange, names }) {
  const [recording, setRecording] = useState(false);
  const [adding, setAdding] = useState(false);
  const [typing, setTyping] = useState(false);
  const box = useRef();
  const alone = useRef(null);
  const list = presses(value);
  const last = list.at(-1) ?? '';

  const finish = chord => {
    onChange(adding && value ? `${value}, ${chord}` : chord);
    setRecording(false);
    setAdding(false);
  };
  // Layout effects run before the next key can arrive, so the first press is never missed.
  useLayoutEffect(() => { if (recording) box.current?.focus(); }, [recording]);

  function onKeyDown(e) {
    if (!recording) { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); setRecording(true); } return; }
    e.preventDefault();
    e.stopPropagation();
    const chord = chordOf(e);
    if (chord) { alone.current = null; finish(chord); } else if (!e.repeat) alone.current = [e.ctrlKey && 'Ctrl', e.altKey && 'Alt', e.shiftKey && 'Shift', e.metaKey && 'Win'].filter(Boolean).join('+');
  }
  function onKeyUp(e) {
    if (!recording) return;
    e.preventDefault();
    if (alone.current) { finish(alone.current); alone.current = null; }
  }
  function toggle(modifier) {
    const now = parts(last);
    const next = now.includes(modifier) ? now.filter(k => k !== modifier) : [...MODIFIERS.filter(m => m === modifier || now.includes(m)), ...now.filter(k => !MODIFIERS.includes(k))];
    onChange([...list.slice(0, -1), next.join('+')].filter(Boolean).join(', '));
  }

  return html`
    <div class="keys-input">
      ${typing ? html`<${TextBox} value=${value} onChange=${onChange} placeholder="Ctrl+Shift+S" spellcheck="false" aria-label="Shortcut" />`
      : html`<div ref=${box} tabindex="0" role="button" class=${cls('recorder', recording && 'live')} data-recording=${recording || null} onKeyDown=${onKeyDown} onKeyUp=${onKeyUp} onBlur=${() => { setRecording(false); setAdding(false); }}
          onClick=${() => setRecording(!recording)}>${recording ? html`<span>${adding ? 'Press the next keys' : 'Press the keys'}</span>` : value ? html`<${Keycaps} keys=${value} />` : html`<span>Click, then press the keys</span>`}</div>`}
      <div class="keys-row">
        ${MODIFIERS.map(m => html`<button type="button" class="chip-btn" aria-pressed=${parts(last).includes(m)} onClick=${() => toggle(m)}>${m}</button>`)}
        <select aria-label="Special key" value="" onChange=${e => { const held = parts(last).filter(k => MODIFIERS.includes(k)); onChange([...list.slice(0, -1), [...held, e.target.value].join('+')].join(', ')); e.target.value = ''; }}>
          <option value="">Key</option>${names.map(n => html`<option value=${n}>${n}</option>`)}</select>
      </div>
      <div class="keys-row">
        ${value && html`<button type="button" class="link" onMouseDown=${e => e.preventDefault()} onClick=${() => { setAdding(true); setRecording(true); }}>Add another press</button>`}
        <button type="button" class="link" onClick=${() => setTyping(!typing)}>${typing ? 'Record instead' : 'Type it instead'}</button>
        ${value && html`<button type="button" class="link" onClick=${() => onChange('')}>Clear</button>`}
      </div>
    </div>`;
}

/** Records a run of key presses, with the pauses between them, as macro steps. */
export function MacroRecorder({ onSteps }) {
  const [steps, setSteps] = useState(null);
  const [timed, setTimed] = useState(false);
  const at = useRef(0);
  const box = useRef();
  useLayoutEffect(() => { if (steps && box.current !== document.activeElement) box.current?.focus(); });
  if (!steps) return html`<button type="button" class="soft" onClick=${() => { at.current = 0; setSteps([]); }}><${Icon} name="circle-dot" />Record keys</button>`;
  const onKeyDown = e => {
    e.preventDefault();
    e.stopPropagation();
    const chord = chordOf(e);
    if (!chord || e.repeat) return;
    const pause = at.current ? Math.round((performance.now() - at.current) / 10) * 10 : 0;
    at.current = performance.now();
    setSteps(list => [...list, ...(timed && pause > 30 ? [{ type: 'delay', ms: Math.min(pause, 5000) }] : []), { type: 'keys', keys: chord }]);
  };
  return html`
    <div class="recorder-panel" data-recording>
      <div ref=${box} tabindex="0" class="recorder live" onKeyDown=${onKeyDown} aria-label="Recording keys">${steps.some(s => s.type === 'keys') ? html`<${Keycaps} keys=${steps.filter(s => s.type === 'keys').slice(-4).map(s => s.keys).join(', ')} />` : html`<span>Press the keys in order</span>`}</div>
      <label class="check"><input type="checkbox" checked=${timed} onChange=${e => setTimed(e.target.checked)} />Keep the pauses between them</label>
      <div class="keys-row"><button type="button" class="primary small" onClick=${() => { onSteps(steps); setSteps(null); }}>Done</button><button type="button" class="link" onClick=${() => setSteps(null)}>Cancel</button></div>
    </div>`;
}
