import { html, render, useState, useEffect, useRef, useMemo, useCallback } from '/vendor/preact-htm.js';
import { api, cls, Icon, Modal, toast, Toasts, setKey } from '/ui.js';
import { slotsOf } from '/controls.js';
import { Stage } from '/stage.js';
import { Library } from '/library.js';
import { ButtonInspector, DialInspector, PageInspector, ScreenInspector } from '/inspector.js';
import { AboutDialog, ConnectDialog, ImportDialog, NewScreenDialog, SettingsDialog } from '/dialogs.js';

const clone = value => JSON.parse(JSON.stringify(value));
export const newId = () => Array.from(crypto.getRandomValues(new Uint8Array(6)), b => b.toString(16).padStart(2, '0')).join('');

/**
 * Puts a control, or nothing, at a place in a page of buttons and keeps the page the same size: a big control uses up
 * empty slots, and taking one away gives them back. Returns where it ended up, or -1 when there is no room.
 */
export function putButton(buttons, index, control) {
  let more = slotsOf(control) - slotsOf(buttons[index]);
  const empty = buttons.filter((b, i) => !b && i !== index).length;
  if (more > empty) return -1;
  buttons[index] = control;
  for (; more < 0; more++) buttons.splice(index + 1, 0, null);
  for (; more > 0; more--) {
    // The empty slots after it first, so everything before it stays where it is.
    let at = buttons.indexOf(null, index + 1);
    if (at < 0) at = buttons.lastIndexOf(null, index - 1);
    buttons.splice(at, 1);
    if (at < index) index--;
  }
  return index;
}

function App() {
  const [data, setData] = useState(null);
  const [screens, setScreens] = useState([]);
  const [selectedId, setSelectedId] = useState(null);
  const [pageId, setPageId] = useState(null);
  const [dialPageId, setDialPageId] = useState(null);
  const [picked, setPicked] = useState(null);           // { kind: 'button' | 'dial' | 'page' | 'dialPage', pageId, index }
  const [tab, setTab] = useState('actions');
  const [view, setView] = useState('tall');
  const [dialog, setDialog] = useState(null);
  const [focus, setFocus] = useState(null);
  const [connected, setConnected] = useState([]);
  const [devices, setDevices] = useState([]);
  const [pressed, setPressed] = useState(null);
  const [update, setUpdate] = useState(null);
  const history = useRef({ past: [], future: [] });
  const pending = useRef(new Map());                    // screens with edits that are not saved yet
  const saves = useRef(Promise.resolve());
  const changes = useRef(0);                            // goes up with every change made here
  const ownSave = useRef(0);
  const onKey = useRef(null);
  const clipboard = useRef(null);

  // With onlyIfIdle, edits made here while the answer was on its way are kept, and it tries again later.
  const load = useCallback(async (onlyIfIdle = false) => {
    const before = changes.current;
    const start = await api('/start');
    if (onlyIfIdle && (pending.current.size || changes.current !== before)) { refreshSoon(); return start; }
    setData(start);
    setScreens(start.screens);
    setFocus(start.focus);
    setDevices(start.devices);
    if (start.settings.theme) document.documentElement.dataset.theme = start.settings.theme;
    return start;
  }, []);

  const refreshTimer = useRef(0);
  function refreshSoon() {
    clearTimeout(refreshTimer.current);
    refreshTimer.current = setTimeout(() => { if (pending.current.size) refreshSoon(); else load(true).catch(() => {}); }, 400);
  }

  useEffect(() => {
    load().then(start => {
      if (start.settings.checkUpdates) api('/update').then(setUpdate).catch(() => {});
      choose(start.screens.find(s => s.id === start.focus.screenId) ?? start.screens[0]);
    }).catch(e => toast(e.message, true));
    const events = new EventSource('/api/events?k=' + encodeURIComponent(sessionStorage.getItem('offhand.key') ?? ''));
    events.addEventListener('focus', e => setFocus(JSON.parse(e.data)));
    events.addEventListener('devices', e => { setConnected(JSON.parse(e.data)); api('/devices').then(setDevices).catch(() => {}); });
    let clear = 0;
    events.addEventListener('press', e => { setPressed(JSON.parse(e.data).id); clearTimeout(clear); clear = setTimeout(() => setPressed(null), 260); });
    events.addEventListener('screens', () => { if (Date.now() - ownSave.current > 300) refreshSoon(); });
    const openPage = () => {
      const page = window.offhandPage;
      window.offhandPage = null;
      if (page === 'connect' || page === 'welcome') setDialog({ type: 'connect', welcome: page === 'welcome' });
      if (page === 'about') setDialog({ type: 'about' });
    };
    addEventListener('offhand-page', openPage);
    if (window.offhandPage) openPage();
    return () => events.close();
  }, []);

  const screen = screens.find(s => s.id === selectedId);
  const page = screen?.pages.find(p => p.id === pageId) ?? screen?.pages[0];
  const dialPage = screen?.dialPages.find(p => p.id === dialPageId) ?? screen?.dialPages[0];

  function choose(next) {
    if (!next) return setSelectedId(null);
    setSelectedId(next.id);
    setPageId(next.pages[0]?.id);
    setDialPageId(next.pages[0]?.dialPageId ?? next.dialPages[0]?.id ?? null);
    setPicked(null);
    setTab('actions');
    history.current = { past: [], future: [] };
    api('/preview', { method: 'POST', body: { id: next.id } }).catch(() => {});
  }

  function openPage(id) {
    setPageId(id);
    const linked = screen.pages.find(p => p.id === id)?.dialPageId;
    if (linked) setDialPageId(linked);
  }

  // Edits show at once and are saved a moment later.
  function save(next) {
    const version = ++changes.current;
    clearTimeout(pending.current.get(next.id)?.timer);
    const timer = setTimeout(() => {
      // One after the other, so an older save can never arrive last.
      saves.current = saves.current.then(async () => {
        if (pending.current.get(next.id)?.version !== version) return; // a newer edit replaces this one
        ownSave.current = Date.now();
        try { await api('/screens/' + next.id, { method: 'PUT', body: next }); }
        catch (e) { toast('Could not save: ' + e.message, true); }
        ownSave.current = Date.now();
        if (pending.current.get(next.id)?.version === version) pending.current.delete(next.id);
      });
    }, 260);
    pending.current.set(next.id, { timer, version });
  }
  /** Waits until everything is saved, for actions that work on the saved screen. */
  async function saved() {
    while (pending.current.size) await new Promise(done => setTimeout(done, 40));
  }
  function replace(next) { setScreens(list => list.map(s => s.id === next.id ? next : next.isDefault ? { ...s, isDefault: false } : s)); save(next); }
  function edit(change) {
    const next = clone(screen);
    change(next);
    if (JSON.stringify(next) === JSON.stringify(screen)) return;
    history.current.past.push(screen);
    if (history.current.past.length > 100) history.current.past.shift();
    history.current.future = [];
    replace(next);
  }
  function travel(from, to) {
    const next = history.current[from].pop();
    if (!next) return;
    history.current[to].push(screen);
    replace(next);
  }

  const slotOf = (s, at) => at.kind === 'button' ? s.pages.find(p => p.id === at.pageId)?.buttons : s.dialPages.find(p => p.id === at.pageId)?.dials;
  const current = picked && screen && ['button', 'dial'].includes(picked.kind) ? slotOf(screen, picked)?.[picked.index] : null;

  function pick(at) {
    setPicked(at);
    if (at.kind === 'button') setPageId(at.pageId);
    if (at.kind === 'dial') setDialPageId(at.pageId);
    setTab(at.kind.startsWith('p') || at.kind === 'dialPage' || slotOf(screen, at)?.[at.index] ? 'selected' : 'actions');
  }

  /** Says that a page of buttons is full, and offers to make room. */
  function noRoom(text, pageId, more) {
    const slots = Math.min(60, Math.ceil((screen.pages.find(p => p.id === pageId).slots + more) / 4) * 4);
    const add = slots - screen.pages.find(p => p.id === pageId).slots;
    toast(text, true, add < more ? null : { label: `Add ${add} slots`, run: () => edit(s => { const p = s.pages.find(x => x.id === pageId); p.slots += add; p.buttons.push(...Array(add).fill(null)); }) });
  }

  function place(item, kind, at) {
    let target = at;
    if (!target) {
      // Without a target: the picked empty slot, otherwise the first free one on the page.
      if (picked?.kind === kind && !current) target = picked;
      else {
        const owner = kind === 'button' ? page : dialPage;
        if (!owner || owner.dynamic) return toast(kind === 'dial' ? 'Add a page of dials first.' : 'This page fills itself. Choose another page.', true);
        const free = (kind === 'button' ? owner.buttons : owner.dials).indexOf(null);
        if (free < 0 && kind === 'button') return noRoom('This page is full. Drag onto a button to replace it, or make room.', owner.id, slotsOf(item));
        if (free < 0) return toast('This page is full. Drag onto a dial to replace it, or add a page.', true);
        target = { kind, pageId: owner.id, index: free };
      }
    }
    const { hint, bare, ...rest } = item;
    const control = { ...clone(rest), id: newId(), icon: rest.icon && !rest.icon.includes(':') ? 'lucide:' + rest.icon : rest.icon };
    if (bare) { delete control.icon; if (['cpu', 'ram', 'battery', 'clock', 'date', 'week', 'stopwatch'].includes(control.widget)) delete control.label; }
    if (kind === 'dial') control.speed ??= 1;
    if (control.options) control.options = control.options.map(o => ({ ...o, id: newId() }));
    if (kind === 'button') {
      // Big controls get smaller when the page has less room.
      const list = clone(slotOf(screen, target));
      const room = list.filter(b => !b).length + (list[target.index] ? slotsOf(list[target.index]) : 0);
      while (slotsOf(control) > room) { if ((control.tall ?? 1) > 1) control.tall--; else control.wide--; }
      if (control.wide === 1) delete control.wide;
      if (control.tall === 1) delete control.tall;
      target = { ...target, index: putButton(list, target.index, control) };
      edit(s => { s.pages.find(p => p.id === target.pageId).buttons = list; });
    } else edit(s => { slotOf(s, target)[target.index] = control; });
    setPicked(target);
    setTab('selected');
  }

  function move(from, to) {
    if (from.kind !== to.kind || (from.pageId === to.pageId && from.index === to.index)) return;
    const a = clone(slotOf(screen, from)), b = from.pageId === to.pageId ? a : clone(slotOf(screen, to));
    let index = to.index;
    if (a === b || from.kind === 'dial') [a[from.index], b[to.index]] = [b[to.index], a[from.index]];
    else {
      const moved = a[from.index], back = b[to.index];
      index = putButton(b, to.index, moved);
      if (index < 0 || putButton(a, from.index, back) < 0) return toast('There is not enough room for that on the page.', true);
    }
    edit(s => {
      const put = (at, list) => { if (at.kind === 'button') s.pages.find(p => p.id === at.pageId).buttons = list; else s.dialPages.find(p => p.id === at.pageId).dials = list; };
      put(from, a);
      put(to, b);
    });
    setPicked({ ...to, index });
    setTab('selected');
  }

  const changeControl = change => edit(s => change(slotOf(s, picked)[picked.index]));
  const clearControl = () => { edit(s => { if (picked.kind === 'button') putButton(slotOf(s, picked), picked.index, null); else slotOf(s, picked)[picked.index] = null; }); setTab('actions'); };
  function resizeControl(wide, tall) {
    const list = clone(slotOf(screen, picked));
    const next = { ...list[picked.index], wide: wide > 1 ? wide : undefined, tall: tall > 1 ? tall : undefined };
    const index = putButton(list, picked.index, next);
    if (index < 0) return noRoom('There is not enough room on this page.', picked.pageId, slotsOf(next) - slotsOf(current) - list.filter(b => !b).length);
    edit(s => { s.pages.find(p => p.id === picked.pageId).buttons = list; });
    setPicked({ ...picked, index });
  }

  // Always the handler of the latest redraw, so a fast key press acts on what is selected now.
  onKey.current = e => {
    if (!screen || dialog || e.target.closest('input, textarea, select, [data-recording]')) return;
    const ctrl = e.ctrlKey && !e.altKey;
    if (ctrl && e.key.toLowerCase() === 'z') { e.preventDefault(); e.shiftKey ? travel('future', 'past') : travel('past', 'future'); }
    else if (ctrl && e.key.toLowerCase() === 'y') { e.preventDefault(); travel('future', 'past'); }
    else if (current && (e.key === 'Delete' || e.key === 'Backspace')) { e.preventDefault(); clearControl(); }
    else if (current && ctrl && e.key.toLowerCase() === 'c') { clipboard.current = { kind: picked.kind, control: clone(current) }; toast('Copied'); }
    else if (picked && ctrl && e.key.toLowerCase() === 'v' && clipboard.current?.kind === picked.kind) place(clipboard.current.control, picked.kind, picked);
    else if (e.key === 'Escape') setPicked(null);
  };
  useEffect(() => {
    const listener = e => onKey.current(e);
    addEventListener('keydown', listener);
    return () => removeEventListener('keydown', listener);
  }, []);
  // Another editor window may have deleted the screen that is open here.
  useEffect(() => { if (data && !screen && screens.length) choose(screens[0]); });

  // Screens

  async function addRemote() {
    try { await addScreen(await api('/screens/template/remote', { method: 'POST' }), 'Remote added. Your devices have a button for it at the top.'); }
    catch (e) { toast(e.message, true); }
  }

  async function addScreen(next, message) {
    ownSave.current = Date.now();
    const added = await api('/screens', { method: 'POST', body: next });
    changes.current++;
    setScreens(list => [...list.filter(s => s.id !== added.id).map(s => added.isDefault ? { ...s, isDefault: false } : s), added]);
    choose(added);
    setDialog(null);
    if (message) toast(message);
  }
  async function duplicateScreen() {
    await saved();
    ownSave.current = Date.now();
    const copy = await api(`/screens/${screen.id}/duplicate`, { method: 'POST' });
    changes.current++;
    setScreens(list => [...list, copy]);
    choose(copy);
  }
  async function deleteScreen() {
    const gone = screen;
    clearTimeout(pending.current.get(gone.id)?.timer);
    pending.current.delete(gone.id);
    await saves.current;
    ownSave.current = Date.now();
    await api('/screens/' + gone.id, { method: 'DELETE' });
    changes.current++;
    const rest = screens.filter(s => s.id !== gone.id);
    setScreens(rest);
    choose(rest[0]);
    toast(`${gone.name} deleted`, false, { label: 'Undo', run: () => addScreen(gone) });
  }
  async function exportScreen() {
    try {
      await saved();
      const result = await api(`/screens/${screen.id}/export`, { method: 'POST' });
      if (result.saved) toast('Exported. Anyone with Offhand can import that file.');
    } catch (e) { toast(e.message, true); }
  }
  async function importFile(file) {
    try { setDialog({ type: 'import', ...await api('/import', { method: 'POST', text: await file.text() }) }); }
    catch (e) { toast(e.message, true); }
  }
  async function reorder(from, to) {
    const ids = screens.map(s => s.id);
    ids.splice(to, 0, ...ids.splice(from, 1));
    setScreens(ids.map(id => screens.find(s => s.id === id)));
    ownSave.current = Date.now();
    changes.current++;
    await api('/order', { method: 'PUT', body: ids });
  }

  function addPage(kind) {
    const id = newId();
    edit(s => {
      if (kind === 'button') s.pages.push({ id, name: `Page ${s.pages.length + 1}`, slots: 12, columns: 0, buttons: Array(12).fill(null) });
      else s.dialPages.push({ id, name: s.dialPages.length ? `Dials ${s.dialPages.length + 1}` : 'Dials', view: 'knobs', dials: Array(6).fill(null) });
    });
    kind === 'button' ? setPageId(id) : setDialPageId(id);
    setPicked({ kind: kind === 'button' ? 'page' : 'dialPage', pageId: id });
    setTab('selected');
  }

  if (!data) return html`<div class="loading"><img src="/logo.svg" alt="" width="64" /><${Toasts} /></div>`;

  const context = { screen, screens, devices, templates: data.templates, keys: data.keys, setDialog, edit };
  return html`
    <div class="app" onDragOver=${e => { if (e.dataTransfer.types.includes('Files')) e.preventDefault(); }}
      onDrop=${e => { if (e.dataTransfer.files[0]) { e.preventDefault(); importFile(e.dataTransfer.files[0]); } }}>
      <${Sidebar} ...${{ screens, selectedId, focus, connected, devices, choose, reorder, setDialog, importFile, update, addRemote, oldStart: data.settings.adminStartOld }} />
      <main class="work">
        ${screen ? html`
          <header class="top">
            <button class="screen-title" title="Screen settings" onClick=${() => { setPicked(null); setTab('selected'); }}>
              <${Icon} name=${screen.icon ?? 'layout-grid'} />
              <span><b>${screen.name}</b><small>${screen.isDefault ? 'When no other screen fits' : screen.apps.length ? screen.apps.map(a => a.replace(/\.exe$/, '')).join(', ') : screen.quick ? 'Opens from the top of your devices' : 'Not assigned to a program'}</small></span>
            </button>
            <div class="seg" role="group" aria-label="Preview">
              ${[['tall', 'smartphone', 'Phone'], ['flat', 'rectangle-horizontal', 'Sideways'], ['wall', 'monitor', 'Monitor']].map(([v, icon, label]) => html`
                <button aria-pressed=${view === v} onClick=${() => setView(v)}><${Icon} name=${icon} />${label}</button>`)}
            </div>
            <div class="top-actions">
              <button class="quiet" title="Undo (Ctrl+Z)" aria-label="Undo" onClick=${() => travel('past', 'future')}><${Icon} name="undo-2" /></button>
              <button class="quiet" title="Redo (Ctrl+Y)" aria-label="Redo" onClick=${() => travel('future', 'past')}><${Icon} name="redo-2" /></button>
              <button class="soft" onClick=${exportScreen}><${Icon} name="share" />Export</button>
            </div>
          </header>
          <${Stage} ...${{ screen, page, dialPage, view, picked, pressed, pick, place, move, openPage, setDialPageId, addPage }} />`
        : html`<div class="empty-state"><h2>No screens yet</h2><p>A screen is a set of buttons and dials for one program, or for everything.</p><button class="primary" onClick=${() => setDialog({ type: 'new' })}>Create a screen</button></div>`}
      </main>
      <aside class="side">
        ${screen && html`
          <div class="side-tabs" role="tablist">
            <button role="tab" aria-selected=${tab === 'actions'} onClick=${() => setTab('actions')}>Actions</button>
            <button role="tab" aria-selected=${tab === 'selected'} onClick=${() => setTab('selected')}>${current ? (picked.kind === 'dial' ? 'Dial' : { slider: 'Slider', stepper: 'Stepper', picker: 'Picker', color: 'Colour', pad: 'Trackpad', type: 'Keyboard' }[current.kind] ?? 'Button') : picked?.kind === 'page' || picked?.kind === 'dialPage' ? 'Page' : 'Screen'}</button>
          </div>
          <div class="side-body" key=${tab + selectedId}>
            ${tab === 'actions' ? html`<${Library} ...${{ ...context, wanted: picked?.kind === 'dial' ? 'dial' : picked?.kind === 'button' ? 'button' : null, place }} />`
            : current && picked.kind === 'button' ? html`<${ButtonInspector} key=${current.id} ...${{ ...context, button: current, change: changeControl, resize: resizeControl, remove: clearControl }} />`
            : current ? html`<${DialInspector} key=${current.id} ...${{ ...context, dial: current, change: changeControl, remove: clearControl }} />`
            : picked?.kind === 'page' || picked?.kind === 'dialPage' ? html`<${PageInspector} key=${picked.pageId} ...${{ ...context, at: picked, setPicked, openPage, setDialPageId }} />`
            : html`<${ScreenInspector} key=${screen.id} ...${{ ...context, duplicateScreen, deleteScreen, exportScreen }} />`}
          </div>`}
      </aside>
      ${dialog?.type === 'new' && html`<${NewScreenDialog} templates=${data.templates} screens=${screens} addScreen=${addScreen} close=${() => setDialog(null)} />`}
      ${dialog?.type === 'connect' && html`<${ConnectDialog} welcome=${dialog.welcome} screens=${screens} connected=${connected} devices=${devices} close=${() => setDialog(null)} />`}
      ${dialog?.type === 'import' && html`<${ImportDialog} screen=${dialog.screen} review=${dialog.review} addScreen=${addScreen} close=${() => setDialog(null)} />`}
      ${dialog?.type === 'settings' && html`<${SettingsDialog} settings=${data.settings} version=${data.version} changed=${settings => setData({ ...data, settings })} close=${() => setDialog(null)} />`}
      ${dialog?.type === 'about' && html`<${AboutDialog} version=${data.version} website=${data.website} repository=${data.repository} update=${update} setUpdate=${setUpdate} close=${() => setDialog(null)} />`}
      ${dialog?.type === 'custom' && dialog.render(() => setDialog(null))}
      <${Toasts} />
    </div>`;
}

function Sidebar({ screens, selectedId, focus, connected, devices, choose, reorder, setDialog, importFile, update, addRemote, oldStart }) {
  const [noRemote, setNoRemote] = useState(() => !!localStorage.getItem('offhand.noRemote'));
  const [over, setOver] = useState(-1);
  const dragged = useRef(-1);
  const file = useRef();
  const online = devices.filter(d => connected.includes(d.id));
  return html`
    <nav class="rail">
      <div class="brand"><img src="/logo.svg" alt="" width="30" height="30" /><b>Offhand</b>
        <button class="quiet" title="About Offhand" aria-label="About Offhand" onClick=${() => setDialog({ type: 'about' })}><${Icon} name="info" /></button>
        <button class="quiet" title="Settings" aria-label="Settings" onClick=${() => setDialog({ type: 'settings' })}><${Icon} name="settings" /></button></div>
      <div class="rail-head"><span>Screens</span><button class="quiet" title="New screen" aria-label="New screen" onClick=${() => setDialog({ type: 'new' })}><${Icon} name="plus" /></button></div>
      <ul class="screens">
        ${screens.map((s, i) => html`
          <li key=${s.id} draggable class=${cls(over === i && 'over')} onDragStart=${e => { dragged.current = i; e.dataTransfer.effectAllowed = 'move'; }}
            onDragOver=${e => { if (dragged.current >= 0) { e.preventDefault(); setOver(i); } }} onDragEnd=${() => { dragged.current = -1; setOver(-1); }}
            onDrop=${e => { if (dragged.current < 0) return; e.preventDefault(); e.stopPropagation(); reorder(dragged.current, i); dragged.current = -1; setOver(-1); }}>
            <button class=${cls('screen-row', !s.enabled && 'dim')} aria-current=${s.id === selectedId} onClick=${() => choose(s)}>
              <${Icon} name=${s.icon ?? 'layout-grid'} style=${{ color: s.color }} /><span>${s.name}</span>
              ${focus?.screenId === s.id && html`<em title="The program in front uses this screen">In front</em>`}
            </button>
          </li>`)}
      </ul>
      <div class="rail-foot">
        ${update?.newer && html`<button class="line fresh" onClick=${() => setDialog({ type: 'about' })}><${Icon} name="circle-arrow-up" />Version ${update.latest} is available</button>`}
        ${oldStart && html`<button class="line fresh" onClick=${() => setDialog({ type: 'settings' })}><${Icon} name="shield" />Windows starts another version</button>`}
        ${!noRemote && !screens.some(s => s.quick) && html`<div class="offer"><button class="line fresh" onClick=${addRemote}><${Icon} name="sofa" /><span>Add mouse and keyboard</span></button>
          <button class="quiet" title="Not now" aria-label="Do not offer a mouse and keyboard" onClick=${() => { localStorage.setItem('offhand.noRemote', '1'); setNoRemote(true); }}><${Icon} name="x" /></button></div>`}
        <button class="line" onClick=${() => file.current.click()}><${Icon} name="download" />Import a screen</button>
        <input ref=${file} type="file" accept=".offhand,application/json" hidden onChange=${e => { if (e.target.files[0]) importFile(e.target.files[0]); e.target.value = ''; }} />
        <button class="connect" onClick=${() => setDialog({ type: 'connect' })}>
          <${Icon} name="smartphone" />
          <span><b>${online.length ? `${online.length} ${online.length === 1 ? 'device' : 'devices'} connected` : 'Connect a device'}</b>
          <small>${online.length ? online.map(d => d.name).join(', ') : 'Phone, tablet or another monitor'}</small></span>
        </button>
      </div>
    </nav>`;
}

setKey();
render(html`<${App} />`, document.getElementById('app'));
