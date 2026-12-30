import { html, useState } from '/vendor/preact-htm.js';
import { api, cls, Field, Icon, Segment, Select, Switch, TextBox, toast } from '/ui.js';
import { ActionEditor, TryButton, TurnEditor } from '/action.js';
import { slotsOf } from '/controls.js';
import { newId } from '/editor.js';
import { palette, starterActions } from '/catalog.js';
import { IconDialog, ProgramDialog } from '/dialogs.js';

const clone = v => JSON.parse(JSON.stringify(v));

function Colors({ value, onChange, inherit }) {
  return html`<div class="field"><span>Colour</span><div class="colors">
    ${inherit && html`<button type="button" class="color none" title="Same as the screen" aria-label="Same as the screen" aria-pressed=${!value} onClick=${() => onChange(undefined)}><${Icon} name="link" /></button>`}
    ${palette.map(c => html`<button type="button" class="color" style=${{ background: c }} title=${c} aria-label=${c} aria-pressed=${value?.toLowerCase() === c.toLowerCase()} onClick=${() => onChange(c)}></button>`)}
    <label class="color custom" title="Any colour"><${Icon} name="pipette" /><input type="color" value=${value ?? '#ff8f4a'} onChange=${e => onChange(e.target.value.toUpperCase())} /></label>
  </div></div>`;
}

function IconField({ value, onChange, setDialog, picture }) {
  return html`<button type="button" class="icon-pick" title="Change the icon" aria-label="Change the icon" onClick=${() => setDialog({ type: 'custom', render: close => html`<${IconDialog} value=${value} picture=${picture} close=${close} choose=${v => { onChange(v); close(); }} />` })}>
    ${value ? html`<${Icon} name=${value} />` : html`<${Icon} name="image-plus" />`}</button>`;
}


/** A part of a control that is optional: it can be added and removed. */
function Optional({ title, note, on, add, remove, children }) {
  return html`<section class="part">${on ? html`<div class="part-head"><h3>${title}</h3><button type="button" class="link" onClick=${remove}>Remove</button></div>${children}`
    : html`<button type="button" class="add-part" onClick=${add}><${Icon} name="plus" /><span><b>${title}</b><small>${note}</small></span></button>`}</section>`;
}

const sizes = [[1, 1], [2, 1], [3, 1], [4, 1], [1, 2], [2, 2], [3, 2], [4, 2], [1, 3], [2, 3], [3, 3], [4, 3], [4, 4]];

const SizeField = ({ button, resize }) => html`<${Field} label="Size"><${Select} value=${`${button.wide ?? 1}x${button.tall ?? 1}`}
  options=${sizes.map(([w, h]) => [`${w}x${h}`, w * h === 1 ? 'One slot' : h === 1 ? `${w} slots wide` : w === 1 ? `${h} slots high` : `${w} wide, ${h} high`])}
  onChange=${v => resize(...v.split('x').map(Number))} /><//>`;

const kindNames = { slider: 'slider', stepper: 'stepper', picker: 'picker', color: 'colour picker', pad: 'trackpad', type: 'keyboard' };

/** Sliders, steppers, pickers, colours and the trackpad. */
function KindInspector({ button: b, change, resize, remove, ...context }) {
  const { setDialog } = context;
  const speed = note => html`<${Field} label="Speed" note=${note}><input type="range" min="-2" max="2" step="1" value=${Math.round(Math.log2(b.speed || 1))} onInput=${e => change(x => { x.speed = 2 ** +e.target.value; })} /><//>`;
  return html`
    <div class="inspector">
      <div class="identity">
        ${b.kind !== 'color' && html`<${IconField} value=${b.icon} setDialog=${setDialog} picture=${b.kind === 'picker'} onChange=${v => change(x => { x.icon = v; })} />`}
        <${TextBox} value=${b.label} onChange=${v => change(x => { x.label = v || undefined; })} placeholder="Label" aria-label="Label" />
      </div>
      ${b.kind !== 'color' && html`<${Colors} inherit value=${b.color} onChange=${v => change(x => { x.color = v; })} />`}
      <${SizeField} button=${b} resize=${resize} />
      ${(b.kind === 'slider' || b.kind === 'stepper') && html`<section class="part">
        <div class="part-head"><h3>What it changes</h3></div>
        <${TurnEditor} turn=${b.turn} context=${context} slider=${b.kind} onChange=${v => change(x => { x.turn = v; })} />
        ${b.kind === 'slider' && speed('For the same movement of your finger')}
      </section>`}
      ${b.kind === 'picker' && html`<section class="part">
        <div class="part-head"><h3>Choices</h3></div>
        <${Field} label="Choose from"><${Select} value=${b.source ?? ''} options=${[['', 'My own list'], ['output', 'Speakers and headphones'], ['input', 'Microphones'], ['display', 'Monitors and TVs']]} onChange=${v => change(x => { x.source = v || undefined; })} /><//>
        <div class="field"><span>Shown as</span><${Segment} label="Shown as" value=${b.view ?? 'list'} options=${[['list', 'Opens'], ['row', 'Side by side'], ['all', 'All in a list']]} onChange=${v => change(x => { x.view = v === 'list' ? undefined : v; })} /></div>
        ${!b.source && html`<${OptionList} options=${b.options ?? []} context=${context} change=${f => change(x => { x.options ??= []; f(x.options); })} />`}
        ${b.source === 'display' && html`<p class="tip">Changes which monitor or TV is used. If a picture does not come back, choose another one on your device.</p>`}
        ${b.source === 'output' && html`<p class="tip">With a picker for the screen too, each screen remembers the sound you chose there.</p>`}
      </section>`}
      ${b.kind === 'color' && html`<section class="part">
        <div class="part-head"><h3>With the colour</h3></div>
        <${ActionEditor} action=${b.press} context=${context} step only=${['text', 'command', 'open']} onChange=${v => change(x => { x.press = v; })} />
        <p class="tip"><code>{value}</code> becomes the colour, for example #FF8F4A. You can also use <code>{hex}</code> without the #, and <code>{r}</code>, <code>{g}</code> and <code>{b}</code> from 0 to 255.</p>
      </section>`}
      ${b.kind === 'type' && html`
        <p class="tip">Tap it to type on this PC with the keyboard of your phone or tablet. If the screen also has a trackpad, you can use both together.</p>
        <${Optional} title="Shortcut first" note="For example Ctrl+L, to type a web address" on=${b.press} add=${() => change(x => { x.press = clone(starterActions.keys); })} remove=${() => change(x => { delete x.press; })}>
          <${ActionEditor} action=${b.press} context=${context} step only=${['keys', 'open', 'focusApp', 'system', 'macro']} onChange=${v => change(x => { x.press = v; })} /><//>`}
      ${b.kind === 'pad' && html`<section class="part">
        ${speed('How far the pointer goes')}
        <p class="tip">Move one finger to move the pointer. Tap to click, tap with two fingers to right-click, and move two fingers to scroll. To drag, tap, then touch again and move.</p>
      </section>`}
      <button type="button" class="remove" onClick=${remove}><${Icon} name="trash" />Remove ${kindNames[b.kind]}</button>
    </div>`;
}

function OptionList({ options, context, change }) {
  const [open, setOpen] = useState(null);
  const move = (from, to) => change(list => { list.splice(to, 0, ...list.splice(from, 1)); });
  return html`
    <ol class="steps">${options.map((o, i) => html`
      <li key=${o.id} class=${cls(open === o.id && 'open')}>
        <div class="step-head"><button type="button" class="step-name" aria-expanded=${open === o.id} onClick=${() => setOpen(open === o.id ? null : o.id)}>${o.icon ? html`<${Icon} name=${o.icon} />` : html`<b>${i + 1}</b>`}<span>${o.label || 'No name'}</span></button>
          <button type="button" class="quiet" title="Move up" aria-label="Move up" disabled=${i === 0} onClick=${() => move(i, i - 1)}><${Icon} name="chevron-up" /></button>
          <button type="button" class="quiet" title="Remove choice" aria-label="Remove choice" onClick=${() => change(list => { list.splice(i, 1); })}><${Icon} name="x" /></button></div>
        ${open === o.id && html`<div class="action">
          <div class="identity"><${IconField} value=${o.icon} setDialog=${context.setDialog} picture onChange=${v => change(list => { list[i].icon = v; })} />
            <${TextBox} value=${o.label} placeholder="Name" aria-label="Name of the choice" onChange=${v => change(list => { list[i].label = v || undefined; })} /></div>
          <${ActionEditor} action=${o.press} context=${context} tap onChange=${v => change(list => { list[i].press = v; })} />
          <${Colors} inherit value=${o.color} onChange=${v => change(list => { list[i].color = v; })} /></div>`}
      </li>`)}</ol>
    <button type="button" class="soft" disabled=${options.length >= 40} onClick=${() => { const id = newId(); change(list => { list.push({ id, label: `Choice ${list.length + 1}`, press: clone(starterActions.keys) }); }); setOpen(id); }}><${Icon} name="plus" />Add a choice</button>`;
}

export function ButtonInspector(props) {
  if (props.button.kind) return html`<${KindInspector} ...${props} />`;
  const { button, change, resize, remove, ...context } = props;
  const { setDialog } = context;
  const picture = button.icon?.startsWith('img:');
  return html`
    <div class="inspector">
      <div class="identity">
        <${IconField} value=${button.icon} setDialog=${setDialog} picture onChange=${v => change(b => { b.icon = v; if (!v?.startsWith('img:') && b.style === 'image') delete b.style; })} />
        <${TextBox} value=${button.label} onChange=${v => change(b => { b.label = v || undefined; })} placeholder="Label" aria-label="Label" />
      </div>
      <${Colors} inherit value=${button.color} onChange=${v => change(b => { b.color = v; })} />
      ${!button.widget && html`<div class="field"><span>Look</span><${Segment} label="Look" value=${button.style ?? 'glyph'} options=${[['glyph', 'Icon'], ['solid', 'Filled'], ...(picture ? [['image', 'Picture']] : [])]} onChange=${v => change(b => { b.style = v === 'glyph' ? undefined : v; })} /></div>`}
      <${SizeField} button=${button} resize=${resize} />

      <section class="part">
        <div class="part-head"><h3>${button.widget ? 'When tapped' : 'Tap'}</h3>${button.press && html`<${TryButton} action=${button.press} />`}</div>
        ${button.widget === 'stopwatch' ? html`<p class="tip">Tap to start and stop. Hold to reset.</p>` : html`<${ActionEditor} action=${button.press} context=${context} onChange=${v => change(b => { b.press = v; })} />`}
        ${button.press && !button.hold && button.press.mode !== 'hold' && !['macro', 'toggle', 'nav'].includes(button.press.type) && html`<${Switch} label="Repeat while held" checked=${!!button.repeat} onChange=${v => change(b => { b.repeat = v || undefined; if (v) delete b.confirm; })} />`}
        ${button.press && !button.widget && button.press.mode !== 'hold' && html`<${Switch} label="Ask first" note="Needs a second tap" checked=${!!button.confirm} onChange=${v => change(b => { b.confirm = v || undefined; if (v) delete b.repeat; })} />`}
      </section>
      ${!button.widget && html`
        <${Optional} title="Hold" note="A second action when the button is held" on=${button.hold} add=${() => change(b => { b.hold = clone(starterActions.keys); delete b.repeat; })} remove=${() => change(b => { delete b.hold; })}>
          <${ActionEditor} action=${button.hold} context=${context} step onChange=${v => change(b => { b.hold = v; })} /><//>
        <${Optional} title="Fn layer" note="What it does while Fn is on" on=${button.fn} add=${() => change(b => { b.fn = { label: '', press: clone(starterActions.keys) }; })} remove=${() => change(b => { delete b.fn; })}>
          <${FnIdentity} fn=${button.fn} setDialog=${setDialog} change=${f => change(b => f(b.fn))} />
          <${ActionEditor} action=${button.fn?.press} context=${context} onChange=${v => change(b => { b.fn.press = v; })} /><//>`}
      <button type="button" class="remove" onClick=${remove}><${Icon} name="trash" />Remove button</button>
    </div>`;
}

const FnIdentity = ({ fn, setDialog, change }) => fn && html`<div class="identity"><${IconField} value=${fn.icon} setDialog=${setDialog} onChange=${v => change(f => { f.icon = v; })} />
  <${TextBox} value=${fn.label} placeholder="Label while Fn is on" aria-label="Label while Fn is on" onChange=${v => change(f => { f.label = v; })} /></div>`;

export function DialInspector({ dial, change, remove, ...context }) {
  const { setDialog } = context;
  return html`
    <div class="inspector">
      <div class="identity">
        <${IconField} value=${dial.icon} setDialog=${setDialog} onChange=${v => change(d => { d.icon = v; })} />
        <${TextBox} value=${dial.label} onChange=${v => change(d => { d.label = v || undefined; })} placeholder="Label" aria-label="Label" />
      </div>
      <${Colors} inherit value=${dial.color} onChange=${v => change(d => { d.color = v; })} />
      <section class="part">
        <div class="part-head"><h3>Turn</h3></div>
        <${TurnEditor} turn=${dial.turn} context=${context} onChange=${v => change(d => { d.turn = v; })} />
        <${Field} label="Speed" note=${dial.speed < 1 ? 'Finer: turn further for each step' : dial.speed > 1 ? 'Faster: more steps for each click' : 'One step for each click of the dial'}>
          <input type="range" min="-2" max="2" step="1" value=${Math.round(Math.log2(dial.speed || 1))} onInput=${e => change(d => { d.speed = 2 ** +e.target.value; })} /><//>
      </section>
      <${Optional} title="Press" note="What tapping the dial does" on=${dial.press} add=${() => change(d => { d.press = clone(starterActions.keys); })} remove=${() => change(d => { delete d.press; })}>
        <${ActionEditor} action=${dial.press} context=${context} step onChange=${v => change(d => { d.press = v; })} /><//>
      <${Optional} title="Fn layer" note="What it does while Fn is on" on=${dial.fn} add=${() => change(d => { d.fn = { label: '', turn: { type: 'pair', left: clone(starterActions.keys), right: clone(starterActions.keys) } }; })} remove=${() => change(d => { delete d.fn; })}>
        <${FnIdentity} fn=${dial.fn} setDialog=${setDialog} change=${f => change(d => f(d.fn))} />
        <${TurnEditor} turn=${dial.fn?.turn} context=${context} onChange=${v => change(d => { d.fn.turn = v; })} /><//>
      <button type="button" class="remove" onClick=${remove}><${Icon} name="trash" />Remove dial</button>
    </div>`;
}

export function PageInspector({ screen, at, edit, setPicked, openPage, setDialPageId }) {
  const isButtons = at.kind === 'page';
  const list = isButtons ? 'pages' : 'dialPages';
  const index = screen[list].findIndex(p => p.id === at.pageId);
  const page = screen[list][index];
  if (!page) return null;
  const change = f => edit(s => f(s[list][index], s));
  const move = by => edit(s => { const [p] = s[list].splice(index, 1); s[list].splice(index + by, 0, p); });
  const used = (isButtons ? page.buttons : page.dials).filter(Boolean).length;
  function remove() {
    edit(s => {
      s[list].splice(index, 1);
      if (!isButtons) for (const p of s.pages) if (p.dialPageId === page.id) delete p.dialPageId;
    });
    const next = screen[list][index === 0 ? 1 : index - 1];
    setPicked(null);
    isButtons ? openPage(next?.id) : setDialPageId(next?.id ?? null);
  }
  function resize(count) {
    const filled = page.buttons.filter(Boolean).reduce((n, b) => n + slotsOf(b), 0);
    if (filled > count) return toast(`The controls on this page fill ${filled} slots. Remove some before making it smaller.`, true);
    change(p => {
      p.slots = count;
      // Empty slots come and go. Controls stay, in the same order.
      let used = p.buttons.reduce((n, b) => n + slotsOf(b), 0);
      for (; used < count; used++) p.buttons.push(null);
      for (; used > count; used--) p.buttons.splice(p.buttons.lastIndexOf(null), 1);
    });
  }
  return html`
    <div class="inspector">
      <${Field} label="Page name"><${TextBox} value=${page.name} onChange=${v => change(p => { p.name = v; })} /><//>
      ${isButtons ? html`
        <${Field} label="Fill with"><${Select} value=${page.dynamic ?? ''} options=${[['', 'My own buttons'], ['windows', 'Open windows']]} onChange=${v => change(p => { p.dynamic = v || undefined; })} /><//>
        ${!page.dynamic && html`
          <${Field} label="Slots"><${Select} value=${String(page.slots)} options=${[...new Set([4, 6, 8, 9, 12, 15, 16, 20, 24, 30, 40, page.slots])].sort((a, b) => a - b).map(n => [String(n), String(n)])} onChange=${v => resize(+v)} /><//>
          <${Field} label="Columns" note="Automatic gives the largest buttons for each device"><${Select} value=${String(page.columns ?? 0)} options=${[['0', 'Automatic'], ...[2, 3, 4, 5, 6, 8].map(n => [String(n), String(n)])]} onChange=${v => change(p => { p.columns = +v; })} /><//>`}
        <${Field} label="Dials for this page" note="Shown when the page opens"><${Select} value=${page.dialPageId ?? ''} options=${[['', 'Leave as they are'], ...screen.dialPages.map(p => [p.id, p.name])]} onChange=${v => change(p => { p.dialPageId = v || undefined; })} /><//>
        ${index > 0 && html`<${Switch} label="Folder" note="Hidden from the tabs. Open it from a button with Go to page." checked=${!!page.folder} onChange=${v => change(p => { p.folder = v || undefined; })} />`}`
      : html`
        <${Field} label="Fill with"><${Select} value=${page.dynamic ?? ''} options=${[['', 'My own dials'], ['mixer', 'Volume of every program']]} onChange=${v => change(p => { p.dynamic = v || undefined; if (v && p.view === 'wheel') p.view = 'faders'; })} /><//>
        <div class="field"><span>Shown as</span><${Segment} label="Shown as" value=${page.view} options=${[['knobs', 'Dials'], ['faders', 'Faders'], ...(page.dynamic ? [] : [['wheel', 'Jog wheel']])]} onChange=${v => {
          if (v === 'wheel' && page.dials.slice(4).some(Boolean)) return toast('A jog wheel holds four functions. Remove the last two dials first.', true);
          change(p => { p.view = v; p.dials = Array.from({ length: v === 'wheel' ? 4 : 6 }, (_, i) => p.dials[i] ?? null); });
        }} /></div>`}
      <div class="keys-row">
        <button type="button" class="soft" disabled=${index === 0} onClick=${() => move(-1)}><${Icon} name="arrow-left" />Move left</button>
        <button type="button" class="soft" disabled=${index === screen[list].length - 1} onClick=${() => move(1)}>Move right<${Icon} name="arrow-right" /></button>
      </div>
      <button type="button" class="remove" disabled=${isButtons && screen.pages.length === 1} onClick=${remove}><${Icon} name="trash" />Remove page${used ? ` and its ${used} ${isButtons ? 'buttons' : 'dials'}` : ''}</button>
    </div>`;
}

export function ScreenInspector({ screen, devices, edit, setDialog, duplicateScreen, deleteScreen, exportScreen }) {
  const addProgram = () => setDialog({ type: 'custom', render: close => html`<${ProgramDialog} close=${close} choose=${async app => {
    close();
    const { icon } = app.path ? await api('/app-icon', { method: 'POST', body: { id: app.path } }) : {};
    edit(s => { if (!s.apps.includes(app.exe)) s.apps.push(app.exe); if (icon && (!s.icon || s.icon.startsWith('lucide:'))) s.icon = icon; });
  }} />` });
  return html`
    <div class="inspector">
      <div class="identity">
        <${IconField} value=${screen.icon} setDialog=${setDialog} onChange=${v => edit(s => { s.icon = v; })} />
        <${TextBox} value=${screen.name} onChange=${v => edit(s => { s.name = v; })} placeholder="Name" aria-label="Name" />
      </div>
      <${Colors} value=${screen.color} onChange=${v => edit(s => { s.color = v; })} />
      <section class="part">
        <div class="part-head"><h3>Opens with</h3></div>
        <ul class="apps">${screen.apps.map(a => html`<li key=${a}><${Icon} name="app-window" /><span>${a}</span><button type="button" class="quiet" aria-label=${`Remove ${a}`} onClick=${() => edit(s => { s.apps = s.apps.filter(x => x !== a); })}><${Icon} name="x" /></button></li>`)}</ul>
        <button type="button" class="soft" onClick=${addProgram}><${Icon} name="plus" />Add a program</button>
        ${screen.apps.length > 0 && html`<${Field} label="Only when the window title contains" note='Optional. "YouTube" makes a screen just for that site.'><${TextBox} value=${screen.titleContains} onChange=${v => edit(s => { s.titleContains = v || undefined; })} /><//>`}
        <${Switch} label="Use when no other screen fits" checked=${screen.isDefault} onChange=${v => edit(s => { s.isDefault = v; })} />
        <${Switch} label="Button at the top of devices" note="One tap opens it, whatever program is in front" checked=${!!screen.quick} onChange=${v => edit(s => { s.quick = v || undefined; })} />
        <${Switch} label="In use" note="Turn off to keep the screen without showing it" checked=${screen.enabled} onChange=${v => edit(s => { s.enabled = v; })} />
      </section>
      ${devices.length > 0 && html`<section class="part">
        <div class="part-head"><h3>Shows on</h3></div>
        <p class="tip">${screen.devices.length ? 'Only the devices you ticked.' : 'All devices. Tick some to make this screen just for them.'}</p>
        ${devices.map(d => html`<label class="check" key=${d.id}><input type="checkbox" checked=${screen.devices.includes(d.id)} onChange=${e => edit(s => { s.devices = e.target.checked ? [...s.devices, d.id] : s.devices.filter(x => x !== d.id); })} />${d.name}</label>`)}
      </section>`}
      <section class="part">
        <div class="part-head"><h3>Export</h3></div>
        <${Field} label="About this screen"><${TextBox} rows="2" value=${screen.description} onChange=${v => edit(s => { s.description = v || undefined; })} /><//>
        <${Field} label="Made by"><${TextBox} value=${screen.author} onChange=${v => edit(s => { s.author = v || undefined; })} /><//>
        <div class="keys-row"><button type="button" class="soft" onClick=${exportScreen}><${Icon} name="share" />Export</button><button type="button" class="soft" onClick=${duplicateScreen}><${Icon} name="copy-plus" />Duplicate</button></div>
      </section>
      <button type="button" class="remove" onClick=${deleteScreen}><${Icon} name="trash" />Delete screen</button>
    </div>`;
}
