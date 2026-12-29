import { html, useState } from '/vendor/preact-htm.js';
import { api, cls, Field, Icon, Select, Switch, TextBox, toast } from '/ui.js';
import { KeysInput, MacroRecorder } from '/keys.js';
import { actionTypes, describe, starterActions, systemOps } from '/catalog.js';
import { ProgramDialog } from '/dialogs.js';

const clone = v => JSON.parse(JSON.stringify(v));
const number = (value, fallback) => { const n = parseFloat(value); return Number.isFinite(n) ? n : fallback; };

const volumeTargets = [['master', 'Speakers'], ['mic', 'Microphone'], ['focused', 'The program in front'], ['system', 'Windows sounds'], ['app', 'One program']];

function VolumeTarget({ action, set, setDialog }) {
  const known = volumeTargets.some(([v]) => v === (action.target ?? 'master') && v !== 'app');
  return html`
    <${Field} label="Volume of"><${Select} value=${known ? action.target ?? 'master' : 'app'} options=${volumeTargets} onChange=${v => set({ target: v === 'app' ? '' : v })} /><//>
    ${!known && html`<${ProgramField} label="Program" value=${action.target} setDialog=${setDialog} onChange=${app => set({ target: app.exe })} />`}`;
}

function ProgramField({ label, value, setDialog, onChange }) {
  return html`<div class="field"><span>${label}</span><button type="button" class="pick" onClick=${() => setDialog({ type: 'custom', render: close => html`<${ProgramDialog} close=${close} choose=${app => { onChange(app); close(); }} />` })}>
    <span>${value || 'Choose a program'}</span><${Icon} name="chevron-right" /></button></div>`;
}

function PathField({ value, onChange }) {
  const browse = async kind => { const { path } = await api('/browse/' + kind, { method: 'POST' }); if (path) onChange(path); };
  return html`<${Field} label="What to open"><${TextBox} value=${value} onChange=${onChange} placeholder="https://, a program, file or folder" spellcheck="false" /><//>
    <div class="keys-row"><button type="button" class="chip-btn" onClick=${() => browse('program')}>Program</button><button type="button" class="chip-btn" onClick=${() => browse('file')}>File</button><button type="button" class="chip-btn" onClick=${() => browse('folder')}>Folder</button></div>`;
}

/** Edits one action. Used for taps, holds, dial directions and macro steps. */
export function ActionEditor({ action, onChange, context, step = false, latch = false, wait = false, tap = false, only = null }) {
  const { screen, screens, keys, setDialog } = context;
  const allowed = actionTypes.filter(([t]) => (!only || only.includes(t)) && !(tap && t === 'toggle'));
  if (!action) return html`<div class="field"><${Select} value="" aria-label="Action" options=${[['', 'Choose an action'], ...allowed]} onChange=${t => t && onChange(clone(starterActions[t]))} /></div>`;
  const set = change => onChange({ ...action, ...change });
  const types = only ? allowed : step ? [...actionTypes.filter(([t]) => !['macro', 'toggle'].includes(t)), ['delay', 'Wait']] : allowed;
  return html`
    <div class="action">
      <div class="field"><${Select} value=${action.type} aria-label="Action" options=${types} onChange=${t => onChange(clone(starterActions[t]))} /></div>
      ${action.type === 'keys' && html`
        <${KeysInput} value=${action.keys} names=${keys} onChange=${v => set({ keys: v })} />
        ${latch && html`<${Latch} value=${action.mode} onChange=${mode => set({ mode })} />`}
        ${!step && !tap && html`<${Switch} label="Hold down while pressed" note="Like holding the real key. Good for push to talk or panning." checked=${action.mode === 'hold'} onChange=${v => set({ mode: v ? 'hold' : undefined })} />`}`}
      ${action.type === 'text' && html`
        <${Field} label="Text"><${TextBox} rows="4" value=${action.text} onChange=${v => set({ text: v })} /><//>
        <${Field} label="How" note=${{ paste: 'Faster for long text. Your clipboard text is put back.', copy: 'Puts it on the clipboard of the PC. Nothing is typed.' }[action.mode]}><${Select} value=${action.mode ?? ''} options=${[['', 'Type it'], ['paste', 'Paste it'], ['copy', 'Only copy it']]} onChange=${v => set({ mode: v || undefined, ...(v === 'copy' ? { enter: false } : {}) })} /><//>
        ${action.mode !== 'copy' && html`<${Switch} label="Press Enter afterwards" checked=${!!action.enter} onChange=${v => set({ enter: v })} />`}`}
      ${action.type === 'open' && html`<${PathField} value=${action.target} onChange=${v => set({ target: v })} /><${Field} label="Options" note="Anything to pass to the program"><${TextBox} value=${action.args} onChange=${v => set({ args: v || undefined })} spellcheck="false" /><//>`}
      ${action.type === 'focusApp' && html`<${ProgramField} label="Program" value=${action.target} setDialog=${setDialog} onChange=${app => set({ target: app.exe, cwd: app.path })} />`}
      ${action.type === 'media' && html`<${Field} label="Do"><${Select} value=${action.op} options=${[['playPause', 'Play or pause'], ['next', 'Next track'], ['prev', 'Previous track'], ['stop', 'Stop']]} onChange=${v => set({ op: v })} /><//>`}
      ${action.type === 'volume' && html`<${VolumeTarget} action=${action} set=${set} setDialog=${setDialog} />
        <${Field} label="Do"><${Select} value=${action.op ?? 'up'} options=${[['mute', 'Mute or unmute'], ['up', 'Turn up'], ['down', 'Turn down'], ['set', 'Set to a level']]} onChange=${v => set({ op: v })} /><//>
        ${action.op === 'set' && html`<${Field} label="Level (%)"><input type="number" min="0" max="100" value=${action.value ?? 50} onInput=${e => set({ value: number(e.target.value, 50) })} /><//>`}
        ${['up', 'down'].includes(action.op) && html`<${Field} label="Step (%)"><input type="number" min="1" max="50" value=${action.step ?? 2} onInput=${e => set({ step: number(e.target.value, 2) })} /><//>`}`}
      ${action.type === 'brightness' && html`<${Field} label="Do"><${Select} value=${action.op ?? 'up'} options=${[['up', 'Brighter'], ['down', 'Darker'], ['set', 'Set to a level']]} onChange=${v => set({ op: v })} /><//>
        ${action.op === 'set' ? html`<${Field} label="Level (%)"><input type="number" min="0" max="100" value=${action.value ?? 50} onInput=${e => set({ value: number(e.target.value, 50) })} /><//>`
        : html`<${Field} label="Step (%)"><input type="number" min="1" max="50" value=${action.step ?? 5} onInput=${e => set({ step: number(e.target.value, 5) })} /><//>`}`}
      ${action.type === 'system' && html`<${Field} label="Do"><${Select} value=${action.op} options=${systemOps} onChange=${v => set({ op: v })} /><//>`}
      ${action.type === 'mouse' && html`<${Field} label="Do"><${Select} value=${action.op} options=${[['left', 'Click'], ['right', 'Right click'], ['middle', 'Middle click'], ['double', 'Double click'], ['back', 'Back button'], ['forward', 'Forward button'], ['wheelUp', 'Scroll up'], ['wheelDown', 'Scroll down'], ['wheelLeft', 'Scroll left'], ['wheelRight', 'Scroll right']]} onChange=${v => set({ op: v })} /><//>
        ${latch && ['left', 'right', 'middle'].includes(action.op) && html`<${Latch} value=${action.mode} onChange=${mode => set({ mode })} />`}
        <${Held} value=${action.mods} onChange=${v => set({ mods: v })} />
        ${!step && !tap && ['left', 'right', 'middle'].includes(action.op) && html`<${Switch} label="Hold down while pressed" checked=${action.mode === 'hold'} onChange=${v => set({ mode: v ? 'hold' : undefined })} />`}`}
      ${action.type === 'nav' && html`<${Field} label="Do"><${Select} value=${action.op} options=${[['page', 'Go to a page'], ['dials', 'Show a page of dials'], ['nextPage', 'Next page'], ['prevPage', 'Previous page'], ['nextDials', 'Next dials'], ['prevDials', 'Previous dials'], ['back', 'Back from a folder'], ['screen', 'Show another screen'], ['follow', 'Follow the program in front']]} onChange=${v => set({ op: v, target: undefined })} /><//>
        ${action.op === 'page' && html`<${Field} label="Page"><${Select} value=${action.target ?? ''} options=${[['', 'Choose'], ...screen.pages.map(p => [p.id, p.name])]} onChange=${v => set({ target: v })} /><//>`}
        ${action.op === 'dials' && html`<${Field} label="Dials"><${Select} value=${action.target ?? ''} options=${[['', 'Choose'], ...screen.dialPages.map(p => [p.id, p.name])]} onChange=${v => set({ target: v })} /><//>`}
        ${action.op === 'screen' && html`<${Field} label="Screen" note="Until another program comes to the front"><${Select} value=${action.target ?? ''} options=${[['', 'Choose'], ...screens.map(s => [s.id, s.name])]} onChange=${v => set({ target: v })} /><//>`}`}
      ${action.type === 'command' && html`<${Field} label="Command"><${TextBox} rows="3" class="mono" value=${action.text} onChange=${v => set({ text: v })} spellcheck="false" placeholder="ipconfig /flushdns" /><//>
        <${Field} label="Run with"><${Select} value=${action.shell ?? 'cmd'} options=${[['cmd', 'Command Prompt'], ['powershell', 'PowerShell']]} onChange=${v => set({ shell: v })} /><//>
        <${Field} label="Start in" note="Empty means your own folder"><${TextBox} value=${action.cwd} onChange=${v => set({ cwd: v || undefined })} spellcheck="false" /><//>
        ${wait && html`<${Switch} label="Wait until it finishes" note="Before the next step" checked=${action.mode === 'wait'} onChange=${v => set({ mode: v ? 'wait' : undefined })} />`}
        <${Switch} label="Show the result on the device" note="A short message with what the command printed" checked=${action.op === 'show'} onChange=${v => set({ op: v ? 'show' : undefined, visible: false })} />
        <${Switch} label="Show the window" checked=${!!action.visible} onChange=${v => set({ visible: v, op: undefined })} />`}
      ${action.type === 'delay' && html`<${Field} label="Wait (milliseconds)"><input type="number" min="0" max="60000" step="50" value=${action.ms ?? 200} onInput=${e => set({ ms: number(e.target.value, 200) })} /><//>`}
      ${action.type === 'macro' && html`<${MacroEditor} action=${action} set=${set} context=${context} />`}
      ${action.type === 'toggle' && html`
        <div class="nest"><h4>First press</h4><${ActionEditor} action=${action.a} onChange=${a => set({ a })} context=${context} step latch /></div>
        <div class="nest"><h4>Second press</h4><${ActionEditor} action=${action.b} onChange=${b => set({ b })} context=${context} step latch /></div>`}
    </div>`;
}

const Latch = ({ value, onChange }) => html`<${Field} label="How"><${Select} value=${value ?? ''} options=${[['', 'Press and let go'], ['down', 'Press and keep down'], ['up', 'Let go']]} onChange=${v => onChange(v || undefined)} /><//>`;

const Held = ({ value, onChange }) => html`<div class="field"><span>With keys held</span><div class="keys-row">${['Ctrl', 'Alt', 'Shift', 'Win'].map(m => {
  const now = (value ?? '').split('+').filter(Boolean);
  return html`<button type="button" class="chip-btn" aria-pressed=${now.includes(m)} onClick=${() => onChange((now.includes(m) ? now.filter(k => k !== m) : [...now, m]).join('+') || undefined)}>${m}</button>`;
})}</div></div>`;

function MacroEditor({ action, set, context }) {
  const steps = action.steps ?? [];
  const [open, setOpen] = useState(-1);
  const [from, setFrom] = useState(-1);
  const put = next => set({ steps: next });
  const move = (a, b) => { const next = [...steps]; next.splice(b, 0, ...next.splice(a, 1)); put(next); setOpen(-1); };
  return html`
    <ol class="steps">
      ${steps.map((s, i) => html`
        <li key=${i} class=${cls(open === i && 'open')} draggable=${open !== i} onDragStart=${e => { setFrom(i); e.dataTransfer.effectAllowed = 'move'; e.stopPropagation(); }} onDragOver=${e => { if (from >= 0) e.preventDefault(); }} onDrop=${e => { if (from < 0) return; e.preventDefault(); e.stopPropagation(); move(from, i); setFrom(-1); }}>
          <div class="step-head"><button type="button" class="step-name" aria-expanded=${open === i} onClick=${() => setOpen(open === i ? -1 : i)}><b>${i + 1}</b><span>${describe(s, context.screen, context.screens)}</span></button>
            <button type="button" class="quiet" title="Move up" aria-label="Move up" disabled=${i === 0} onClick=${() => move(i, i - 1)}><${Icon} name="chevron-up" /></button>
            <button type="button" class="quiet" title="Remove step" aria-label="Remove step" onClick=${() => { put(steps.filter((_, n) => n !== i)); setOpen(-1); }}><${Icon} name="x" /></button></div>
          ${open === i && html`<${ActionEditor} action=${s} onChange=${v => put(steps.map((o, n) => n === i ? v : o))} context=${context} step latch wait />`}
        </li>`)}
    </ol>
    ${!steps.length && html`<p class="tip">Steps run from top to bottom. Record keys, or add steps one by one.</p>`}
    <div class="keys-row">
      <${MacroRecorder} onSteps=${more => put([...steps, ...more])} />
      <select class="add-step" aria-label="Add a step" onChange=${e => { if (!e.target.value) return; put([...steps, clone(starterActions[e.target.value])]); setOpen(steps.length); e.target.value = ''; }}>
        <option value="">Add a step</option>${[...actionTypes.filter(([t]) => !['macro', 'toggle'].includes(t)), ['delay', 'Wait']].map(([v, l]) => html`<option value=${v}>${l}</option>`)}</select>
    </div>
    <${Field} label="Repeat"><${Select} value=${String(action.repeat === -1 ? -1 : (action.repeat ?? 1) > 1 ? 2 : 1)} options=${[['1', 'Once'], ['2', 'A number of times'], ['-1', 'Until pressed again']]} onChange=${v => set({ repeat: v === '2' ? 3 : +v })} /><//>
    ${(action.repeat ?? 1) > 1 && html`<${Field} label="Times"><input type="number" min="2" max="1000" value=${action.repeat} onInput=${e => set({ repeat: Math.max(2, number(e.target.value, 2)) })} /><//>`}`;
}

/** What a dial does when it turns. For a slider or stepper it can also be a number of its own. */
export function TurnEditor({ turn, onChange, context, slider }) {
  const kinds = [...(slider ? [['value', 'A number for a command or text']] : []), ['pair', 'Two actions, one each way'], ['volume', 'Volume'], ['brightness', 'Screen brightness'], ['scroll', 'Mouse wheel']];
  const starters = { pair: { type: 'pair', left: starterActions.keys, right: starterActions.keys }, volume: { type: 'volume', target: 'master', step: 2 }, brightness: { type: 'brightness', step: 5 }, scroll: { type: 'scroll', step: 1 }, value: { type: 'value', min: 0, max: 100, step: 1, a: { type: 'command', text: '' } } };
  const [less, more] = slider === 'slider' ? ['Left or down', 'Right or up'] : slider ? ['Less', 'More'] : ['Turn left', 'Turn right'];
  const box = (key, label, fallback) => html`<${Field} label=${label}><input type="number" step="any" value=${turn[key] ?? fallback} onInput=${e => set({ [key]: number(e.target.value, fallback) })} /><//>`;
  const set = change => onChange({ ...turn, ...change });
  return html`
    <div class="action">
      <div class="field"><${Select} value=${turn?.type ?? ''} aria-label="What turning does" options=${turn ? kinds : [['', 'Choose what turning does'], ...kinds]} onChange=${t => t && onChange(clone(starters[t]))} /></div>
      ${turn?.type === 'pair' && html`
        <div class="nest"><h4><${Icon} name=${slider ? 'minus' : 'rotate-ccw'} />${less}</h4><${ActionEditor} action=${turn.left} onChange=${left => set({ left })} context=${context} step /></div>
        <div class="nest"><h4><${Icon} name=${slider ? 'plus' : 'rotate-cw'} />${more}</h4><${ActionEditor} action=${turn.right} onChange=${right => set({ right })} context=${context} step /></div>`}
      ${turn?.type === 'value' && html`
        <div class="four">${box('min', 'From', 0)}${box('max', 'To', 100)}${box('step', 'Step', 1)}<${Field} label="Unit"><${TextBox} value=${turn.unit} maxlength="8" placeholder="%" onChange=${v => set({ unit: v || undefined })} /><//></div>
        ${turn.min >= turn.max && html`<p class="tip">"To" has to be higher than "From".</p>`}
        <${ActionEditor} action=${turn.a} onChange=${a => set({ a })} context=${context} step only=${['command', 'text', 'open']} />
        <p class="tip"><code>{value}</code> becomes the number.</p>
        ${slider === 'slider' && html`<${Switch} label="Also while it moves" note="Otherwise only when you let go" checked=${turn.mode === 'live'} onChange=${v => set({ mode: v ? 'live' : undefined })} />`}`}
      ${turn?.type === 'volume' && html`<${VolumeTarget} action=${turn} set=${set} setDialog=${context.setDialog} /><${Field} label="Step (%)"><input type="number" min="1" max="25" value=${turn.step ?? 2} onInput=${e => set({ step: number(e.target.value, 2) })} /><//>`}
      ${turn?.type === 'brightness' && html`<${Field} label="Step (%)"><input type="number" min="1" max="25" value=${turn.step ?? 5} onInput=${e => set({ step: number(e.target.value, 5) })} /><//>`}
      ${turn?.type === 'scroll' && html`<${Field} label="Direction"><${Select} value=${turn.op ?? ''} options=${[['', 'Up and down'], ['horizontal', 'Sideways']]} onChange=${v => set({ op: v || undefined })} /><//>
        <${Held} value=${turn.mods} onChange=${mods => set({ mods })} /><${Switch} label="Reverse" checked=${!!turn.invert} onChange=${invert => set({ invert })} />`}
    </div>`;
}

export function TryButton({ action }) {
  const [busy, setBusy] = useState(false);
  return html`<button type="button" class="soft" disabled=${!action || busy} title="Runs it in the program you used last" onClick=${async () => {
    setBusy(true);
    try { const { message } = await api('/test', { method: 'POST', body: action }); if (message) toast(message, true); } catch (e) { toast(e.message, true); }
    setBusy(false);
  }}><${Icon} name="play" />Try it</button>`;
}
