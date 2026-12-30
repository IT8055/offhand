import { html, useMemo, useState } from '/vendor/preact-htm.js';
import { cls, Icon, Segment } from '/ui.js';
import { buttonGroups, describe, dialGroups } from '/catalog.js';
import { drag } from '/stage.js';

export function Library({ screen, screens, templates, wanted, place }) {
  const [chosen, setChosen] = useState(null);
  const [query, setQuery] = useState('');
  const kind = chosen ?? wanted ?? 'button';
  // Sliders and the rest have a group of their own, so the sets only add their buttons.
  const mine = templates.filter(t => !t.isDefault && t.apps.some(a => screen.apps.includes(a)));

  const groups = useMemo(() => {
    const own = t => ({ name: t.name, items: kind === 'button' ? t.buttons.filter(b => !b.kind) : t.dials });
    const general = kind === 'button' ? buttonGroups : dialGroups;
    const others = templates.filter(t => !t.isDefault && !mine.includes(t)).map(t => ({ ...own(t), folded: true }));
    return [general[0], ...mine.map(own), ...general.slice(1), ...others].filter(g => g.items.length);
  }, [kind, screen.id, screen.apps.join()]);

  const words = query.toLowerCase().split(/\s+/).filter(Boolean);
  const found = !words.length ? groups : groups.map(g => ({ ...g, folded: false, items: g.items.filter(i => {
    const text = `${i.label} ${i.widget ?? ''} ${i.hint ?? ''} ${g.name} ${describe(i.press ?? i.turn, screen, screens)}`.toLowerCase();
    return words.every(w => text.includes(w));
  }) })).filter(g => g.items.length);

  return html`
    <div class="library">
      <div class="library-top">
        <${Segment} label="Kind" value=${kind} options=${[['button', 'Buttons'], ['dial', 'Dials']]} onChange=${setChosen} />
        <div class="search"><${Icon} name="search" /><input type="search" placeholder=${kind === 'button' ? 'Find an action' : 'Find a dial'} value=${query} onInput=${e => setQuery(e.target.value)} /></div>
      </div>
      <p class="tip">Drag onto the preview, or click to add.</p>
      ${found.length ? found.map(g => html`<${Group} key=${g.name + kind + !!words.length} group=${g} kind=${kind} place=${place} screen=${screen} screens=${screens} />`) : html`<p class="tip">Nothing matches. "Shortcut" lets you record any keys.</p>`}
    </div>`;
}

function Group({ group, kind, place, screen, screens }) {
  const [open, setOpen] = useState(!group.folded);
  return html`
    <section class="group">
      <button class="group-head" aria-expanded=${open} onClick=${() => setOpen(!open)}><${Icon} name="chevron-right" /><b>${group.name}</b><span>${group.items.length}</span></button>
      ${open && html`<ul>${group.items.map((item, i) => html`
        <li key=${i}><button draggable title=${describe(item.press ?? item.turn, screen, screens)} onClick=${() => place(item, kind)}
          onDragStart=${e => { drag.current = { kind, item }; e.dataTransfer.setData('text/plain', item.label ?? ''); e.dataTransfer.effectAllowed = 'copyMove'; }} onDragEnd=${() => { drag.current = null; }}>
          <${Icon} name=${item.icon ?? 'square'} style=${item.color && { color: item.color }} /><span><b>${item.label ?? item.widget}</b><small>${item.hint ?? (item.widget ? 'Live' : describe(item.press ?? item.turn, screen, screens))}</small></span></button></li>`)}</ul>`}
    </section>`;
}
