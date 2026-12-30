import { html, useState, useEffect, useRef } from '/vendor/preact-htm.js';
import { iconSource } from '/controls.js';

export const cls = (...names) => names.filter(Boolean).join(' ');

/** The key arrives in the address, after the #. It is kept for this window only. */
export function setKey() {
  const match = /[#&]k=([0-9a-f]+)/.exec(location.hash);
  if (!match) return;
  sessionStorage.setItem('offhand.key', match[1]);
  history.replaceState(null, '', location.pathname);
}

export async function api(path, { method = 'GET', body, text, data } = {}) {
  const response = await fetch('/api' + path, {
    method,
    headers: { 'X-Offhand-Key': sessionStorage.getItem('offhand.key') ?? '', ...(body !== undefined ? { 'Content-Type': 'application/json' } : {}) },
    body: body !== undefined ? JSON.stringify(body) : text ?? data,
  });
  const reply = await response.text();
  const value = reply ? JSON.parse(reply) : null;
  if (response.status === 403) throw new Error('Open the editor from the Offhand icon near the clock.');
  if (!response.ok) throw new Error(value?.error ?? `The app answered with an error (${response.status}).`);
  return value;
}

export function Icon({ name, style, class: className }) {
  const source = iconSource(name);
  if (!source) return null;
  return source.image ? html`<img class=${cls('ico', className)} src=${source.image} alt="" draggable=${false} />`
    : html`<i class=${cls('ico', className)} style=${{ '--src': source.mask, ...style }}></i>`;
}

export function Modal({ title, close, children, wide, footer }) {
  const ref = useRef();
  useEffect(() => { ref.current.showModal(); }, []);
  return html`
    <dialog ref=${ref} class=${cls('modal', wide && 'wide')} onClose=${close} onCancel=${close} onMouseDown=${e => { if (e.target === ref.current) close(); }}>
      <div class="modal-in">
        <header><h2>${title}</h2><button class="quiet" aria-label="Close" onClick=${close}><${Icon} name="x" /></button></header>
        <div class="modal-body">${children}</div>
        ${footer && html`<footer>${footer}</footer>`}
      </div>
    </dialog>`;
}

let push = () => {};
export function toast(text, problem = false, action = null) { push({ text, problem, action, id: Math.random() }); }

export function Toasts() {
  const [item, setItem] = useState(null);
  const ref = useRef();
  push = setItem;
  useEffect(() => {
    if (!item) return;
    // A popover sits above open dialogs.
    ref.current?.showPopover?.();
    const timer = setTimeout(() => setItem(null), item.action || item.problem ? 7000 : 2600);
    return () => clearTimeout(timer);
  }, [item]);
  return item && html`<div class=${cls('note', item.problem && 'problem')} role="status" popover="manual" ref=${ref} key=${item.id}><span>${item.text}</span>
    ${item.action && html`<button onClick=${() => { setItem(null); item.action.run(); }}>${item.action.label}</button>`}</div>`;
}

export const Field = ({ label, note, children }) => html`<label class="field"><span>${label}</span>${children}${note && html`<small>${note}</small>`}</label>`;

export const Select = ({ value, options, onChange, ...rest }) => html`
  <select value=${value ?? ''} onChange=${e => onChange(e.target.value)} ...${rest}>${options.map(([v, label]) => html`<option value=${v} selected=${(value ?? '') === v}>${label}</option>`)}</select>`;

/** Shows what is true, not what was clicked: the click only asks for a change. */
export const Switch = ({ label, note, checked, disabled, onChange }) => html`
  <label class="switch-row"><span>${label}${note && html`<small>${note}</small>`}</span><input type="checkbox" class="switch" checked=${checked} disabled=${disabled} onChange=${e => { const on = e.target.checked; e.target.checked = !!checked; onChange(on); }} /></label>`;

export const Segment = ({ value, options, onChange, label }) => html`
  <div class="seg" role="group" aria-label=${label}>${options.map(([v, text]) => html`<button type="button" aria-pressed=${value === v} onClick=${() => onChange(v)}>${text}</button>`)}</div>`;

/** A text box that reports its value while typing, without losing the cursor when the screen redraws. */
export function TextBox({ value, onChange, rows, ...rest }) {
  const [text, setText] = useState(value ?? '');
  const typed = useRef(value ?? '');
  useEffect(() => { if ((value ?? '') !== typed.current) { typed.current = value ?? ''; setText(value ?? ''); } }, [value]);
  const input = e => { typed.current = e.target.value; setText(e.target.value); onChange(e.target.value); };
  return rows ? html`<textarea rows=${rows} value=${text} onInput=${input} ...${rest}></textarea>` : html`<input type="text" value=${text} onInput=${input} ...${rest} />`;
}
