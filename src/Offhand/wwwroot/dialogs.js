import { html, useEffect, useMemo, useRef, useState } from '/vendor/preact-htm.js';
import { api, cls, Field, Icon, Modal, Segment, Select, Switch, TextBox, toast } from '/ui.js';

let icons = null;
const loadIcons = async () => icons ??= Object.entries(await (await fetch('/icons.json')).json()).map(([name, [, tags]]) => ({ name, text: (name.replaceAll('-', ' ') + ' ' + tags).toLowerCase() }));
const favourites = 'play pause square skip-back skip-forward volume-2 mic mic-off video camera image film brush eraser pipette palette crop scissors layers move rotate-cw zoom-in zoom-out search save copy undo-2 redo-2 trash plus minus x check star heart flag bookmark tag folder file-text globe mail message-square phone calendar clock timer lock key-round settings house sun moon monitor keyboard mouse terminal code-xml bug git-branch box gamepad-2 list-music headphones printer download upload share cloud wifi bell zap rocket'.split(' ');

export function IconDialog({ value, picture, choose, close }) {
  const [all, setAll] = useState([]);
  const [query, setQuery] = useState('');
  const file = useRef();
  useEffect(() => { loadIcons().then(setAll); }, []);
  const words = query.toLowerCase().split(/\s+/).filter(Boolean);
  const list = words.length ? all.filter(i => words.every(w => i.text.includes(w))).sort((a, b) => b.name.startsWith(words[0]) - a.name.startsWith(words[0])).slice(0, 240)
    : favourites.map(name => all.find(i => i.name === name)).filter(Boolean);
  async function upload(e) {
    const chosen = e.target.files[0];
    if (!chosen) return;
    try { choose((await api('/images', { method: 'POST', data: chosen })).icon); } catch (error) { toast(error.message, true); }
  }
  const fromProgram = async () => {
    const { path } = await api('/browse/program', { method: 'POST' });
    if (!path) return;
    const { icon } = await api('/app-icon', { method: 'POST', body: { id: path } });
    icon ? choose(icon) : toast('That program has no icon.', true);
  };
  return html`
    <${Modal} title="Choose an icon" close=${close} wide footer=${html`
        <button class="soft" onClick=${() => file.current.click()}><${Icon} name="image-plus" />Use a picture</button><input ref=${file} type="file" accept="image/png,image/jpeg,image/gif,image/webp,image/svg+xml" hidden onChange=${upload} />
        <button class="soft" onClick=${fromProgram}><${Icon} name="app-window" />From a program</button><span class="push"></span>
        ${value && html`<button class="link" onClick=${() => choose(undefined)}>No icon</button>`}`}>
      <div class="search"><${Icon} name="search" /><input type="search" autofocus placeholder=${`Search ${all.length ? all.length.toLocaleString() : ''} icons`} value=${query} onInput=${e => setQuery(e.target.value)} /></div>
      <div class="icon-grid">${list.map(i => html`<button key=${i.name} title=${i.name.replaceAll('-', ' ')} aria-label=${i.name.replaceAll('-', ' ')} aria-pressed=${value === 'lucide:' + i.name} onClick=${() => choose('lucide:' + i.name)}><${Icon} name=${i.name} /></button>`)}</div>
      ${words.length > 0 && !list.length && all.length > 0 && html`<p class="tip">No icon matches "${query}".</p>`}
    <//>`;
}

function ProgramList({ choose, chosen }) {
  const [apps, setApps] = useState(null);
  const [query, setQuery] = useState('');
  useEffect(() => { api('/apps').then(setApps).catch(e => toast(e.message, true)); }, []);
  const match = a => (a.name + ' ' + a.exe).toLowerCase().includes(query.toLowerCase());
  const row = a => html`<li key=${a.path}><button type="button" aria-pressed=${chosen?.path === a.path} onClick=${() => choose(a)}><b>${a.name}</b><small>${a.exe}</small></button></li>`;
  const running = apps?.running.filter(match) ?? [], installed = apps?.installed.filter(match) ?? [];
  return html`
    <div class="search"><${Icon} name="search" /><input type="search" autofocus placeholder="Find a program" value=${query} onInput=${e => setQuery(e.target.value)} /></div>
    <div class="program-list">
      ${!apps && html`<p class="tip">Looking for programs</p>`}
      ${running.length > 0 && html`<h3>Open now</h3><ul>${running.map(row)}</ul>`}
      ${installed.length > 0 && html`<h3>On this PC</h3><ul>${installed.map(row)}</ul>`}
      ${apps && !running.length && !installed.length && html`<p class="tip">No program matches. Use Browse to pick its file.</p>`}
    </div>`;
}

const browseProgram = async choose => { const { path } = await api('/browse/program', { method: 'POST' }); if (path) { const exe = path.split('\\').pop().toLowerCase(); choose({ name: exe.replace(/\.exe$/, ''), exe, path }); } };

export const ProgramDialog = ({ choose, close }) => html`
  <${Modal} title="Choose a program" close=${close} footer=${html`<button class="soft" onClick=${() => browseProgram(choose)}><${Icon} name="folder-open" />Browse</button>`}><${ProgramList} choose=${choose} /><//>`;

const blank = (name, apps, icon) => ({ name, apps, icon, color: '#FF8F4A', pages: [{ name: 'Page 1', slots: 12, buttons: [] }], dialPages: [{ name: 'Dials', view: 'knobs', dials: [] }] });

export function NewScreenDialog({ templates, screens, addScreen, close }) {
  const [app, setApp] = useState(null);
  const [busy, setBusy] = useState(false);
  const template = app && templates.find(t => t.apps.includes(app.exe));
  const ready = templates.filter(t => !t.apps.length && !t.isDefault);
  async function addReady(t) {
    setBusy(true);
    try { await addScreen(await api('/screens/template/' + t.id, { method: 'POST' }), `${t.name} added. Your devices have a button for it at the top.`); }
    catch (e) { toast(e.message, true); setBusy(false); }
  }
  async function create(kind) {
    setBusy(true);
    try {
      const icon = app?.path ? (await api('/app-icon', { method: 'POST', body: { id: app.path } })).icon : undefined;
      if (kind === 'template') {
        const screen = await api('/screens/template/' + template.id, { method: 'POST' });
        await addScreen({ ...screen, icon: icon ?? screen.icon });
      } else await addScreen(blank(app?.name ?? 'My screen', app ? [app.exe] : [], icon ?? 'lucide:layout-grid'));
    } catch (e) { toast(e.message, true); setBusy(false); }
  }
  const taken = app && screens.find(s => s.apps.includes(app.exe));
  return html`
    <${Modal} title="New screen" close=${close} footer=${html`
      <button class="soft" onClick=${() => browseProgram(setApp)}><${Icon} name="folder-open" />Browse</button><span class="push"></span>
      ${app ? html`${template && html`<button class="soft" disabled=${busy} onClick=${() => create('blank')}>Start empty</button>`}
        <button class="primary" disabled=${busy} onClick=${() => create(template ? 'template' : 'blank')}>${template ? `Use the ${template.name} set` : `Create for ${app.name}`}</button>`
      : html`<button class="primary" disabled=${busy} onClick=${() => create('blank')}>Create without a program</button>`}`}>
      ${ready.map(t => html`<button type="button" class="ready" key=${t.id} disabled=${busy} onClick=${() => addReady(t)}><${Icon} name=${t.icon} style=${{ color: t.color }} /><span><b>${t.name}</b><small>${t.hint}</small></span><${Icon} name="plus" /></button>`)}
      <p class="lead">Which program is it for? The screen appears on your devices whenever that program is in front.</p>
      <${ProgramList} choose=${setApp} chosen=${app} />
      ${taken && html`<p class="tip">"${taken.name}" already opens with ${app.exe}. With two screens for one program, use the window title or devices to tell them apart.</p>`}
    <//>`;
}

/** Which devices may use the Windows sign-in screen. Adding one goes through a Windows approval prompt. */
function SignIn({ first, reload }) {
  const [now, setNow] = useState(first);
  const [busy, setBusy] = useState(null);
  useEffect(() => setNow(first), [first]);
  if (!now?.possible) return null;
  async function run(what, path, method, done) {
    setBusy(what);
    try {
      const reply = await api(path, { method });
      setNow(reply.signIn ?? reply);
      if (reply.problem) toast(reply.problem, true); else if (done) toast(done);
    } catch (e) { toast(e.message, true); }
    setBusy(null);
    reload();
  }
  const change = (d, on) => on ? run(d.id, '/signin/' + d.id, 'POST', `${d.name} can sign in to Windows now. Lock the PC to try it.`) : run(d.id, '/signin/' + d.id, 'DELETE');
  const some = now.devices.some(d => d.allowed);
  return html`
    <div class="device-head"><h3>Sign in to Windows</h3></div>
    <p class="tip">Unlock this PC, sign in after a restart and answer Windows' approval prompts from the devices you choose. ${now.installed ? '' : 'This adds a small Windows service. '}Windows asks for your approval for each device.</p>
    ${now.devices.length ? html`<div class="signin-list">${now.devices.map(d => html`
      <label class="switch-row" key=${d.id}><span>${d.name}<small>${busy === d.id ? 'Waiting for Windows and the device' : d.allowed ? 'Can sign in and approve' : 'Cannot sign in'}</small></span>
        <input type="checkbox" class="switch" aria-label=${`${d.name} can sign in to Windows`} checked=${d.allowed} disabled=${!!busy} onChange=${e => { const on = e.target.checked; e.target.checked = d.allowed; change(d, on); }} /></label>`)}</div>`
    : html`<p class="tip">Connect a phone or tablet first. It then appears here.</p>`}
    ${now.old && html`<div class="warn"><${Icon} name="shield" /><p>The sign-in service is from another version of Offhand, or uses another port.</p><button class="primary small" disabled=${!!busy} onClick=${() => run('update', '/signin/update', 'POST', 'The sign-in service is up to date')}>Update</button></div>`}
    ${now.installed && !now.on && !busy && html`<div class="warn"><${Icon} name="shield" /><p>The sign-in service does not answer.</p><button class="primary small" onClick=${() => run('update', '/signin/update', 'POST', 'The sign-in service works again')}>Repair</button></div>`}
    ${some && html`<p class="tip">Anyone who holds one of these devices unlocked can use this PC.${now.autostart ? '' : ' Turn on Start with Windows in Settings, so your screens come back after you sign in.'}</p>`}
    ${now.installed && html`<button class="link" disabled=${!!busy} onClick=${() => run('remove', '/signin', 'DELETE', 'The sign-in service is removed')}>Remove the sign-in service</button>`}`;
}

export function ConnectDialog({ welcome, screens, connected, devices, close }) {
  const [info, setInfo] = useState(null);
  const [index, setIndex] = useState(0);
  const [busy, setBusy] = useState(false);
  const refresh = () => api('/connect').then(setInfo).catch(e => toast(e.message, true));
  useEffect(() => { refresh(); }, [connected.join()]);
  const link = info?.links[index];
  async function allow() {
    setBusy(true);
    const { done } = await api('/connect/firewall', { method: 'POST' });
    setBusy(false);
    toast(done ? 'Devices on your network can connect now' : 'Windows did not change the firewall. Approve the prompt to allow it.', !done);
    refresh();
  }
  const change = (d, body) => api('/devices/' + d.id, { method: 'PUT', body }).catch(e => toast(e.message, true));
  return html`
    <${Modal} title=${welcome ? 'Welcome to Offhand' : 'Devices'} close=${close} wide>
      <div class="connect-grid">
        <div class="qr-side">
          ${link ? html`<div class="qr" role="img" aria-label="QR code to connect a device" dangerouslySetInnerHTML=${{ __html: link.qr }}></div>` : html`<div class="qr"></div>`}
          ${info?.links.length > 1 && html`<${Select} aria-label="Network" value=${String(index)} options=${info.links.map((l, i) => [String(i), l.address])} onChange=${v => setIndex(+v)} />`}
        </div>
        <div class="connect-text">
          <ol><li>Put your phone or tablet on the same network as this PC.</li><li>Point its camera at the code and open the link.</li><li>That is it. There is nothing to install.</li></ol>
          <div class="by-hand"><p>Or open <b>${link?.address ?? ''}</b> in any browser and enter</p><code>${info?.code ?? ''}</code></div>
          <p class="lock"><${Icon} name="lock" />Encrypted. The QR code holds the key, so only scan it with your own devices.</p>
          ${info?.firewall === 'PublicNetwork' && html`<div class="warn"><${Icon} name="shield" /><p>Windows treats this network as public, so devices cannot connect. If it is your own network, set it to Private in the network's properties.</p><button class="primary small" onClick=${() => api('/connect/network-settings', { method: 'POST' })}>Open settings</button></div>`}
          ${info?.firewall === 'Blocked' && html`<div class="warn"><${Icon} name="shield" /><p>Windows Firewall may stop devices from connecting. Allow Offhand on private and work networks. Windows will ask for approval.</p><button class="primary small" disabled=${busy} onClick=${allow}>Allow</button></div>`}
          ${info?.localOnly && html`<p class="tip">Offhand is running for this PC only, so other devices cannot connect.</p>`}
        </div>
      </div>
      <div class="device-head"><h3>Your devices</h3><button class="soft" onClick=${() => api('/deck-window', { method: 'POST' })}><${Icon} name="monitor-up" />New dashboard on this PC</button></div>
      ${devices.length ? html`<ul class="devices">${devices.map(d => html`
        <li key=${d.id}><i class=${cls('dot', connected.includes(d.id) && 'on')} title=${connected.includes(d.id) ? 'Connected' : 'Not connected'}></i>
          <input type="text" value=${d.name} aria-label="Device name" onChange=${e => change(d, { name: e.target.value })} />
          <${Select} aria-label=${`What ${d.name} shows`} value=${d.show ?? ''} options=${[['', 'Follows the program'], ...screens.map(s => [s.id, 'Always ' + s.name])]} onChange=${v => change(d, { show: v })} />
          <button class="quiet" title="Remove this device" aria-label=${`Remove ${d.name}`} onClick=${() => api('/devices/' + d.id, { method: 'DELETE' }).then(refresh)}><${Icon} name="trash" /></button></li>`)}</ul>`
      : html`<p class="tip">Connect as many as you like. Each one can follow the program you are using, or always show one screen.</p>`}
      ${info?.signIn && html`<${SignIn} first=${info.signIn} reload=${refresh} />`}
      ${info && html`<button class="link" onClick=${async () => { await api('/connect/new-code', { method: 'POST' }); refresh(); toast('New code made. Connected devices keep working.'); }}>Make a new code</button>`}
    <//>`;
}

export function ImportDialog({ screen, review, addScreen, close }) {
  const count = (n, one) => `${n} ${n === 1 ? one : one + 's'}`;
  const buttons = screen.pages.reduce((n, p) => n + p.buttons.filter(Boolean).length, 0), dials = screen.dialPages.reduce((n, p) => n + p.dials.filter(Boolean).length, 0);
  return html`
    <${Modal} title="Add this screen?" close=${close} footer=${html`<span class="push"></span><button class="soft" onClick=${close}>Cancel</button><button class="primary" onClick=${() => addScreen(screen, `${screen.name} added`)}>Add screen</button>`}>
      <div class="import-head"><${Icon} name=${screen.icon ?? 'layout-grid'} style=${{ color: screen.color }} /><div><b>${screen.name}</b><small>${[screen.author && `By ${screen.author}`, count(buttons, 'button'), count(dials, 'dial'), screen.apps.join(', ')].filter(Boolean).join(' \u00b7 ')}</small></div></div>
      ${screen.description && html`<p>${screen.description}</p>`}
      ${review.length ? html`<div class="warn"><${Icon} name="shield" /><p>This screen can start programs or type text on your PC. Check these, and only add it if you trust where it came from.</p></div>
        <ul class="review">${review.map((r, i) => html`<li key=${i}><b>${r.kind}</b><code>${r.what}</code><small>${r.where}</small></li>`)}</ul>`
      : html`<p class="tip">It only uses shortcuts and Windows controls. It does not start programs or type text.</p>`}
    <//>`;
}

const visit = name => api('/open/' + name, { method: 'POST' }).catch(e => toast(e.message, true));

export function AboutDialog({ version, website, repository, update, setUpdate, close }) {
  const [busy, setBusy] = useState(false);
  async function check() {
    setBusy(true);
    try { setUpdate(await api('/update?now=true')); } catch (e) { toast(e.message, true); }
    setBusy(false);
  }
  useEffect(() => { if (!update || update.problem) check(); }, []);
  const status = busy || !update ? 'Looking for a new version' : update.problem ?? (update.newer ? `Version ${update.latest} is available` : 'You have the latest version');
  return html`
    <${Modal} title="About" close=${close}>
      <div class="about-head"><img src="/icon.svg" alt="" width="76" height="76" /><div><b>Offhand</b><p>The controls for your other hand.</p></div></div>
      <div class="about-version">
        <${Icon} name=${update?.newer ? 'circle-arrow-up' : update?.problem ? 'info' : 'circle-check'} class=${update?.newer ? 'new' : ''} />
        <div><b>Version ${version}</b><small role="status">${status}</small></div>
        ${update?.newer ? html`<button class="primary small" onClick=${() => visit('download')}>Download</button>` : html`<button class="soft" disabled=${busy} onClick=${check}><${Icon} name="refresh-cw" />Check</button>`}
      </div>
      <button class="about-site" onClick=${() => visit('website')}>
        <${Icon} name="tv" /><span><b>One App A Week</b><small>Offhand is made by Gary Walker-Jones, who ships one small app every week. See them all at <u>${website}</u></small></span><${Icon} name="external-link" /></button>
      <div class="about-links">
        <button class="line" onClick=${() => visit('repository')}><${Icon} name="code-xml" /><span>Source code</span><small>${repository}</small></button>
        <button class="line" onClick=${() => visit('issues')}><${Icon} name="bug" /><span>Report a problem</span></button>
        <button class="line" onClick=${() => visit('licenses')}><${Icon} name="file-text" /><span>Open source licences</span></button>
      </div>
    <//>`;
}

export function SettingsDialog({ settings, version, changed, close }) {
  const set = async body => { try { changed(await api('/settings', { method: 'PUT', body })); } catch (e) { toast(e.message, true); } };
  const [asking, setAsking] = useState(false);
  useEffect(() => { api('/settings').then(changed).catch(() => {}); }, []); // it can also be changed next to the clock
  async function start(on, admin) {
    setAsking(true);
    try {
      const reply = await api('/autostart', { method: 'POST', body: { on, admin } });
      changed(reply.settings);
      if (reply.problem) toast(reply.problem, true); else if (reply.restart) toast('Offhand starts again as administrator now');
    } catch (e) { toast(e.message, true); }
    setAsking(false);
  }
  return html`
    <${Modal} title="Settings" close=${close}>
      <${Switch} label="Start with Windows" note="Runs in the background, next to the clock" checked=${settings.autostart} disabled=${asking} onChange=${v => start(v, false)} />
      ${settings.canAdminStart && settings.autostart && html`<${Switch} label="As administrator" note=${asking ? 'Waiting for Windows' : 'To control programs that run as administrator. Windows asks once, then Offhand starts again'} checked=${settings.adminStart} disabled=${asking} onChange=${v => start(true, v)} />`}
      ${settings.adminStart && html`<p class="tip">Every device you connected can control those programs too, and buttons with a command run it as administrator. What a button opens still starts normally.</p>`}
      ${settings.adminStartOld && html`<div class="warn"><${Icon} name="shield" /><p>Windows starts another version of Offhand than this one.</p><button class="primary small" disabled=${asking} onClick=${() => start(true, true)}>Update</button></div>`}
      <${Switch} label="Show edits on devices" note="While this window is in front, devices show the screen you are editing" checked=${settings.followEditor} onChange=${v => set({ followEditor: v })} />
      <${Switch} label="Look for new versions" note="Asks GitHub for the latest version number when this window opens" checked=${settings.checkUpdates} onChange=${v => set({ checkUpdates: v })} />
      <div class="field"><span>Look</span><${Segment} label="Look" value=${settings.theme ?? 'dark'} options=${[['dark', 'Dark'], ['light', 'Light']]} onChange=${v => { document.documentElement.dataset.theme = v; set({ theme: v }); }} /></div>
      <${Field} label="Port" note=${`In use now: ${settings.activePort}. A change takes effect after a restart, and devices then need to scan the code again.`}><input type="number" min="1025" max="65535" value=${settings.port} onChange=${e => set({ port: +e.target.value })} /><//>
      ${!settings.admin && !settings.adminStart && html`<p class="tip">Windows does not let Offhand control programs that run as administrator. If you need that, ${settings.canAdminStart ? 'turn on Start with Windows, then As administrator. To do it just this time, ' : ''}right-click the Offhand icon next to the clock and choose Restart as administrator.</p>`}
      <p class="tip">Version ${version}. Your screens are in ${settings.dataFolder}</p>
    <//>`;
}
