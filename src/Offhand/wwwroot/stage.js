import { html, useLayoutEffect, useRef, useState } from '/vendor/preact-htm.js';
import { cls, Icon } from '/ui.js';
import { fitGrid, knobSvg, readableOn, widgetText } from '/controls.js';

// What is being dragged. The browser hides the data until the drop, but the drop target needs to know the kind.
export const drag = { current: null };

export function Tile({ button, preview }) {
  if (!button) return html`<div class="tile empty"></div>`;
  if (button.kind) return html`<${KindTile} button=${button} />`;
  const live = button.widget && widgetText(button, { cpu: { s: '24%', v: 0.24 }, ram: { s: '51%', v: 0.51 }, battery: { s: '80%', v: 0.8 } }[button.widget]);
  return html`
    <div class=${cls('tile', button.style, preview && 'still')} style=${{ '--c': button.color ?? 'var(--screen)', '--v': live?.meter }}>
      ${live ? html`<span class="big">${live.big}</span>${live.meter != null && html`<span class="meter"><i></i></span>`}<span class="lbl">${live.label}</span>`
      : html`${button.icon && html`<${Icon} name=${button.icon} />`}${button.label && html`<span class="lbl">${button.label}</span>`}`}
      ${button.press?.type === 'nav' && button.press.op === 'page' ? html`<${Icon} name="chevron-right" class="into" />` : button.hold && html`<span class="more"></span>`}
    </div>`;
}

const isLevel = turn => turn?.type === 'volume' || turn?.type === 'brightness';

const Head = ({ of }) => html`<span class="k-head">${of.icon && html`<${Icon} name=${of.icon} />`}${of.label && html`<span class="lbl">${of.label}</span>`}</span>`;

/** Sliders, pickers and the rest, with an example value. The deck draws them in kinds.js with the same classes. */
function KindTile({ button: b }) {
  const own = b.turn?.type === 'value';
  const low = b.turn?.min ?? 0, high = b.turn?.max ?? 100, step = b.turn?.step || 1;
  const sample = own ? +(low + Math.round((high - low) * 0.6 / step) * step).toFixed(6) + (b.turn.unit ?? '') : isLevel(b.turn) ? '60%' : '';
  const style = { '--c': b.color ?? 'var(--screen)', '--v': 0.6 };
  const face = o => html`${o.icon && html`<${Icon} name=${o.icon} />`}${(o.label || !o.icon) && html`<span class="lbl">${o.label || 'No name'}</span>`}`;
  switch (b.kind) {
    case 'slider': return html`<div class=${cls('tile kind k-slider', !own && !isLevel(b.turn) && 'k-free')} style=${style}><i class="k-fill"></i><div class="k-in"><${Head} of=${b} /><b>${sample}</b></div></div>`;
    case 'stepper': return html`<div class="tile kind k-stepper" style=${style}><div class="k-in"><span class="k-part"><${Icon} name="minus" /></span><div class="k-mid"><b>${sample}</b><${Head} of=${b} /></div><span class="k-part"><${Icon} name="plus" /></span></div></div>`;
    case 'type': return html`<div class=${cls('tile kind k-type', b.wide > 2 && 'k-field')} style=${style}><${Icon} name=${b.icon ?? 'keyboard'} /><span class="lbl">${b.label ?? 'Keyboard'}</span></div>`;
    case 'picker': return b.view === 'row' || b.view === 'all'
      ? html`<div class=${'tile kind k-picker k-' + b.view} style=${style}>${b.label && html`<span class="k-title">${b.label}</span>`}<div class="k-in">${b.options?.length ? b.options.map((o, i) => html`<span class="k-part" key=${o.id} aria-pressed=${i === 0} style=${o.color && { '--c': o.color }}>${face(o)}</span>`) : html`<span class="lbl">${b.source ? 'Filled by your PC' : 'No choices yet'}</span>`}</div></div>`
      : html`<div class="tile kind k-picker k-list" style=${style}><span class="k-now">${b.icon && html`<${Icon} name=${b.icon} />`}<span class="lbl">Choose</span></span><span class="k-title">${b.label}</span><${Icon} name="chevrons-up-down" class="into" /></div>`;
    case 'color': return html`<div class="tile kind k-color" style=${style}><span class="k-well unset"></span><span class="lbl">${b.label ?? 'Colour'}</span></div>`;
    default: return html`<div class="tile kind k-pad" style=${style}><${Head} of=${b} /></div>`;
  }
}

export function Knob({ dial, size }) {
  if (!dial) return html`<div class="dial"><div class="knob ghost" style=${{ width: size }}></div><span class="lbl">\u00a0</span></div>`;
  const level = isLevel(dial.turn);
  return html`
    <div class="dial" style=${{ '--c': dial.color ?? 'var(--screen)' }}>
      <div class="knob" style=${{ width: size }}><span class="art" dangerouslySetInnerHTML=${{ __html: knobSvg({ level, value: 0.6, ticks: 24 }) }}></span>
        <span class="mid">${dial.icon && html`<${Icon} name=${dial.icon} />`}</span></div>
      <span class="lbl">${dial.label ?? ''}</span>
    </div>`;
}

export function Stage(props) {
  const { screen, page, dialPage, view, picked, pressed, pick, openPage, setDialPageId, addPage } = props;
  const box = useRef();
  const [room, setRoom] = useState({ w: 700, h: 600 });
  useLayoutEffect(() => {
    const watch = new ResizeObserver(([entry]) => setRoom({ w: entry.contentRect.width, h: entry.contentRect.height }));
    watch.observe(box.current);
    return () => watch.disconnect();
  }, []);

  // The preview keeps the proportions of the real thing and fills the space it gets.
  const shape = { tall: [390, 800], flat: [844, 390], wall: [1600, 900] }[view];
  const scale = Math.min((room.w - 48) / shape[0], (room.h - 24) / shape[1], view === 'wall' ? 1 : 1.15);
  const w = Math.round(shape[0] * scale), h = Math.round(shape[1] * scale);
  const pages = view === 'wall' && !page.folder ? screen.pages.filter(p => !p.folder).slice(0, 4) : [page];
  const dialPages = view === 'wall' && screen.dialPages.length < 4 ? screen.dialPages : dialPage ? [dialPage] : [];
  const sides = view === 'flat' && dialPage && dialPage.view === 'knobs' && !dialPage.dynamic;

  return html`
    <div class="stage" style=${{ '--screen': screen.color, '--on-screen': readableOn(screen.color) }} onClick=${e => { if (e.target.closest('.device, .strip')) return; props.pick && picked && pick({ kind: 'page', pageId: page.id }); }}>
      <${Strip} label="Pages" items=${screen.pages} current=${page.id} kind="page" picked=${picked} open=${openPage} pick=${pick} add=${() => addPage('button')} />
      <div class="stage-room" ref=${box}>
        <div class=${cls('device', view, sides && 'sides', !dialPage && 'plain')} style=${{ width: w, height: h, '--s': scale }}>
          ${sides && html`<${DialSet} ...${props} page=${dialPage} part="left" area=${{ w: w * 0.17, h: h - 24 }} view=${view} />`}
          <div class="device-pages">${pages.map(p => html`
            <div class="device-page" key=${p.id}>${pages.length > 1 && html`<h3>${p.name}</h3>`}<${ButtonGrid} ...${props} page=${p} /></div>`)}</div>
          ${sides ? html`<${DialSet} ...${props} page=${dialPage} part="right" area=${{ w: w * 0.17, h: h - 24 }} view=${view} />`
          : dialPages.length > 0 && html`<div class="device-dials">${dialPages.map(p => html`<${DialSet} key=${p.id} ...${props} page=${p} area=${{ w: (view === 'flat' ? w * 0.4 : w - 40) / (view === 'flat' ? 1 : dialPages.length), h: view === 'flat' ? h - 40 : h * (view === 'wall' ? 0.2 : 0.33) }} view=${view} />`)}</div>`}
        </div>
      </div>
      <${Strip} label="Dials" items=${screen.dialPages} current=${dialPage?.id} kind="dialPage" picked=${picked} open=${setDialPageId} pick=${pick} add=${() => addPage('dial')} />
    </div>`;
}

function Strip({ label, items, current, kind, picked, open, pick, add }) {
  return html`
    <div class="strip"><span>${label}</span>
      <div class="strip-tabs">
        ${items.map(p => html`<div key=${p.id} class=${cls('strip-tab', p.id === current && 'on', picked?.kind === kind && picked.pageId === p.id && 'picked')}>
          <button onClick=${() => open(p.id)} onDblClick=${() => pick({ kind, pageId: p.id })}>${p.folder && html`<${Icon} name="folder" />`}${p.name}</button>
          ${p.id === current && html`<button class="gear" title="Page settings" aria-label=${`Settings of ${p.name}`} onClick=${() => { open(p.id); pick({ kind, pageId: p.id }); }}><${Icon} name="settings-2" /></button>`}
        </div>`)}
        <button class="quiet" title=${kind === 'page' ? 'Add a page' : 'Add a page of dials'} aria-label=${kind === 'page' ? 'Add a page' : 'Add a page of dials'} onClick=${add}><${Icon} name="plus" /></button>
      </div>
    </div>`;
}

/** Wraps a control so it can be picked, dragged and dropped on. */
function Slot({ at, picked, pressed, control, pick, place, move, style, children }) {
  const [over, setOver] = useState(false);
  const accepts = () => drag.current && drag.current.kind === at.kind;
  return html`
    <div class=${cls('slot', picked?.kind === at.kind && picked.pageId === at.pageId && picked.index === at.index && 'picked', over && 'over', control && pressed === control.id && 'pressed')}
      style=${style} role="button" tabindex="0" aria-label=${control ? control.label || 'Control without a label' : 'Empty slot'} draggable=${!!control}
      onClick=${() => pick(at)} onKeyDown=${e => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); pick(at); } }}
      onDragStart=${e => { drag.current = { kind: at.kind, from: at }; e.dataTransfer.setData('text/plain', control.label ?? ''); e.dataTransfer.effectAllowed = 'move'; }}
      onDragEnd=${() => { drag.current = null; }}
      onDragOver=${e => { if (accepts()) { e.preventDefault(); setOver(true); } }} onDragLeave=${() => setOver(false)}
      onDrop=${e => { setOver(false); if (!accepts()) return; e.preventDefault(); const d = drag.current; drag.current = null; d.from ? move(d.from, at) : place(d.item, d.kind, at); }}>
      ${children}${!control && html`<${Icon} name="plus" class="add" />`}
    </div>`;
}

function ButtonGrid(props) {
  const { page } = props;
  const ref = useRef();
  const [size, setSize] = useState(null);
  useLayoutEffect(() => {
    const watch = new ResizeObserver(([entry]) => setSize({ w: entry.contentRect.width, h: entry.contentRect.height }));
    watch.observe(ref.current);
    return () => watch.disconnect();
  }, []);
  if (page.dynamic) return html`<div class="device-grid self" ref=${ref}><p><${Icon} name="app-window" />Shows your open windows. Tap one to switch to it.</p></div>`;
  const { columns, rows, places } = fitGrid(page.buttons, size?.w ?? 1, size?.h ?? 1, page.columns);
  return html`
    <div class="device-grid" ref=${ref} style=${{ gridTemplateColumns: `repeat(${columns}, minmax(0, 1fr))`, gridTemplateRows: `repeat(${rows}, minmax(0, 1fr))` }}>
      ${size && page.buttons.map((b, i) => html`<${Slot} key=${i} ...${props} at=${{ kind: 'button', pageId: page.id, index: i }} control=${b} style=${places[i]}><${Tile} button=${b} /><//>`)}
    </div>`;
}

function DialSet(props) {
  const { page, part, area, view } = props;
  if (page.dynamic) return html`<div class="device-dialset self"><p><${Icon} name="audio-lines" />Shows a fader for every program that plays sound.</p></div>`;
  const slot = (d, i, inner) => html`<${Slot} key=${i} ...${props} at=${{ kind: 'dial', pageId: page.id, index: i }} control=${d}>${inner}<//>`;
  const all = page.dials.map((d, i) => [d, i]);
  if (part) {
    const size = Math.min(area.w - 8, area.h / 3 - 26);
    return html`<div class="device-side">${all.filter(([, i]) => (i < 3) === (part === 'left')).map(([d, i]) => slot(d, i, html`<${Knob} dial=${d} size=${size} />`))}</div>`;
  }
  if (page.view === 'wheel') {
    const chosen = props.picked?.kind === 'dial' && props.picked.pageId === page.id ? props.picked.index : 0;
    const size = Math.max(60, Math.min(area.w * 0.6, area.h - 54));
    return html`<div class="device-dialset wheelset"><div class="chips">${all.map(([d, i]) => slot(d, i, html`<span class=${cls('chip', i === chosen && d && 'on')}>${d ? d.label || `Dial ${i + 1}` : '\u00a0'}</span>`))}</div>
      <div class="dial" style=${{ '--c': page.dials[chosen]?.color ?? 'var(--screen)' }}><div class="knob" style=${{ width: size }}><span class="art" dangerouslySetInnerHTML=${{ __html: knobSvg({ ticks: 48 }) }}></span><span class="mid">${page.dials[chosen]?.icon && html`<${Icon} name=${page.dials[chosen].icon} />`}</span></div></div></div>`;
  }
  if (page.view === 'faders') return html`<div class="device-dialset faderset" style=${{ height: area.h }}>${all.map(([d, i]) => slot(d, i, html`
    <div class="fader" style=${{ '--c': d?.color ?? 'var(--screen)', '--v': 0.6 }}><div class=${cls('rail', d && !isLevel(d.turn) && 'free')}>${d && html`<i></i>`}</div><span class="lbl">${d?.label ?? '\u00a0'}</span></div>`))}</div>`;
  const across = view === 'tall' || view === 'flat' ? 3 : 6;
  const size = Math.max(34, Math.min(area.w / across - 14, area.h / (6 / across) - 26));
  return html`<div class="device-dialset" style=${{ gridTemplateColumns: `repeat(${across}, minmax(0, 1fr))` }}>${all.map(([d, i]) => slot(d, i, html`<${Knob} dial=${d} size=${size} />`))}</div>`;
}
