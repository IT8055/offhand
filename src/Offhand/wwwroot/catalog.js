// The general actions in the library. Program shortcuts come from the templates.

const system = (label, icon, op) => ({ label, icon, press: { type: 'system', op } });
const volume = (label, icon, target, step = 2) => ({ label, icon, turn: { type: 'volume', target, step }, press: { type: 'volume', target, op: 'mute' } });
const keys = k => ({ type: 'keys', keys: k });

export const buttonGroups = [
  { name: 'Make your own', items: [
    { label: 'Shortcut', icon: 'keyboard', hint: 'Press any keys', press: keys('') },
    { label: 'Type text', icon: 'type', hint: 'Signatures, replies, snippets', press: { type: 'text', text: '' } },
    { label: 'Open', icon: 'app-window', hint: 'A program, file, folder or web page', press: { type: 'open', target: '' } },
    { label: 'Switch to program', icon: 'arrow-right-left', hint: 'Starts it if it is closed', press: { type: 'focusApp', target: '' } },
    { label: 'Macro', icon: 'list-ordered', hint: 'Several steps in a row', press: { type: 'macro', steps: [] } },
    { label: 'On and off', icon: 'toggle-left', hint: 'Two actions that take turns', press: { type: 'toggle', a: keys(''), b: keys('') } },
    { label: 'Mouse', icon: 'mouse-pointer-click', hint: 'Click, double click, scroll', press: { type: 'mouse', op: 'left' } },
    { label: 'Command', icon: 'square-terminal', hint: 'Run a command line', press: { type: 'command', text: '' } },
  ] },
  { name: 'Sliders and pickers', items: [
    { kind: 'slider', label: 'Volume', icon: 'volume-2', hint: 'Slider for the speakers', wide: 3, turn: { type: 'volume', target: 'master', step: 2 } },
    { kind: 'slider', label: 'Brightness', icon: 'sun', hint: 'Slider for the screen', wide: 3, turn: { type: 'brightness', step: 5 } },
    { kind: 'slider', label: 'Slider', icon: 'sliders-horizontal', hint: 'Any number, for a command or text', wide: 3, turn: { type: 'value', min: 0, max: 100, step: 1, a: { type: 'command', text: '' } } },
    { kind: 'slider', label: 'Shortcut slider', icon: 'move-horizontal', hint: 'One shortcut for each direction', wide: 3, turn: { type: 'pair', left: keys(''), right: keys('') } },
    { kind: 'stepper', label: 'Stepper', icon: 'plus', hint: 'Minus and plus, with the value between', wide: 2, turn: { type: 'volume', target: 'master', step: 2 } },
    { kind: 'picker', label: 'Picker', icon: 'list-checks', hint: 'Choose one from a list', wide: 2, options: [{ label: 'First', press: keys('') }, { label: 'Second', press: keys('') }, { label: 'Third', press: keys('') }] },
    { kind: 'picker', label: 'Choices', icon: 'columns-3', hint: 'Choose one, side by side', wide: 3, view: 'row', options: [{ label: 'First', press: keys('') }, { label: 'Second', press: keys('') }, { label: 'Third', press: keys('') }] },
    { kind: 'color', label: 'Colour', icon: 'palette', hint: 'Pick a colour and type its code', press: { type: 'text', text: '{value}' } },
    { kind: 'pad', label: 'Trackpad', icon: 'mouse-pointer-2', hint: 'Move the mouse, tap and scroll', wide: 3, tall: 2 },
    { kind: 'type', label: 'Keyboard', icon: 'keyboard', hint: 'Type with the keyboard of your phone' },
    { kind: 'picker', source: 'output', label: 'Sound', icon: 'volume-2', hint: 'Choose the speakers or headphones', wide: 2 },
    { kind: 'picker', source: 'input', label: 'Microphone', icon: 'mic', hint: 'Choose the microphone', wide: 2 },
    { kind: 'picker', source: 'display', label: 'Screen', icon: 'monitor', hint: 'Choose the monitor or TV to use', wide: 2 },
  ] },
  { name: 'Sound and media', items: [
    { label: 'Play or pause', icon: 'play', press: { type: 'media', op: 'playPause' } },
    { label: 'Next track', icon: 'skip-forward', press: { type: 'media', op: 'next' } },
    { label: 'Previous track', icon: 'skip-back', press: { type: 'media', op: 'prev' } },
    { label: 'Mute sound', icon: 'volume-x', press: { type: 'volume', target: 'master', op: 'mute' } },
    { label: 'Mute mic', icon: 'mic-off', color: '#F2606B', press: { type: 'volume', target: 'mic', op: 'mute' } },
    { label: 'Volume up', icon: 'volume-2', repeat: true, press: { type: 'volume', target: 'master', op: 'up', step: 4 } },
    { label: 'Volume down', icon: 'volume-1', repeat: true, press: { type: 'volume', target: 'master', op: 'down', step: 4 } },
    { label: 'Mute this program', icon: 'bell-off', press: { type: 'volume', target: 'focused', op: 'mute' } },
  ] },
  { name: 'Live information', items: [
    { label: 'Clock', icon: 'clock', widget: 'clock', bare: true }, { label: 'Date', icon: 'calendar-days', widget: 'date', bare: true },
    { label: 'Week number', icon: 'calendar', widget: 'week', bare: true }, { label: 'Stopwatch', icon: 'timer', widget: 'stopwatch', bare: true },
    { label: 'Processor', icon: 'cpu', widget: 'cpu', bare: true }, { label: 'Memory', icon: 'memory-stick', widget: 'ram', bare: true }, { label: 'Battery', icon: 'battery-full', widget: 'battery', bare: true },
  ] },
  { name: 'Pages on the deck', items: [
    { label: 'Go to page', icon: 'layout-grid', press: { type: 'nav', op: 'page' } },
    { label: 'Show dials', icon: 'gauge', press: { type: 'nav', op: 'dials' } },
    { label: 'Next page', icon: 'chevron-right', press: { type: 'nav', op: 'nextPage' } },
    { label: 'Previous page', icon: 'chevron-left', press: { type: 'nav', op: 'prevPage' } },
    { label: 'Next dials', icon: 'refresh-cw', press: { type: 'nav', op: 'nextDials' } },
    { label: 'Back', icon: 'arrow-left', press: { type: 'nav', op: 'back' } },
    { label: 'Show another screen', icon: 'monitor-smartphone', press: { type: 'nav', op: 'screen' } },
    { label: 'Follow the program', icon: 'crosshair', press: { type: 'nav', op: 'follow' } },
  ] },
  { name: 'Windows', items: [
    system('Lock', 'lock', 'lock'), system('Screenshot', 'scan', 'screenshot'), system('Clipboard history', 'clipboard-list', 'clipboard'), system('Emoji', 'face-grinning', 'emoji'),
    system('Show desktop', 'monitor', 'desktop'), system('Task view', 'layers', 'taskView'), system('Switch program', 'arrow-right-left', 'switchApp'), system('Search', 'search', 'search'),
    system('Snap left', 'panel-left', 'snapLeft'), system('Snap right', 'panel-right', 'snapRight'), system('Snap layouts', 'layout-dashboard', 'snapLayouts'), system('Maximise', 'maximize', 'maximize'),
    system('Minimise', 'minus', 'minimize'), system('Close window', 'x', 'close'), system('Stay on top', 'pin', 'onTop'), system('Next monitor', 'monitor-up', 'nextMonitor'),
    system('Next desktop', 'arrow-right', 'nextDesktop'), system('Previous desktop', 'arrow-left', 'prevDesktop'), system('New desktop', 'plus', 'newDesktop'), system('Close desktop', 'monitor-x', 'closeDesktop'),
    system('File Explorer', 'folder', 'explorer'), system('Settings', 'settings', 'settings'), system('Quick settings', 'sliders-horizontal', 'quickSettings'), system('Notifications', 'bell', 'notifications'),
    system('Run', 'square-chevron-right', 'run'), system('Task Manager', 'activity', 'taskManager'), system('Dictation', 'mic', 'dictation'), system('Second screen', 'monitor-smartphone', 'project'),
    system('Screens off', 'monitor-off', 'displayOff'), system('Sleep', 'moon', 'sleep'),
  ] },
  { name: 'Editing', items: [
    ['Undo', 'undo-2', 'Ctrl+Z'], ['Redo', 'redo-2', 'Ctrl+Y'], ['Copy', 'copy', 'Ctrl+C'], ['Cut', 'scissors', 'Ctrl+X'], ['Paste', 'clipboard-paste', 'Ctrl+V'], ['Paste as text', 'clipboard-type', 'Ctrl+Shift+V'],
    ['Select all', 'square-dashed', 'Ctrl+A'], ['Save', 'save', 'Ctrl+S'], ['Find', 'search', 'Ctrl+F'], ['Print', 'printer', 'Ctrl+P'], ['Enter', 'corner-down-left', 'Enter'], ['Escape', 'x', 'Esc'], ['Delete', 'trash', 'Delete'],
  ].map(([label, icon, k]) => ({ label, icon, press: keys(k) })) },
];

export const dialGroups = [
  { name: 'Make your own', items: [
    { label: 'Two shortcuts', icon: 'keyboard', hint: 'One for each direction', turn: { type: 'pair', left: keys(''), right: keys('') } },
  ] },
  { name: 'Sound and screen', items: [
    volume('Volume', 'volume-2', 'master'), volume('This program', 'app-window', 'focused', 4), volume('Microphone', 'mic', 'mic', 4), volume('Windows sounds', 'bell', 'system', 4),
    { ...volume('One program', 'audio-lines', '', 4), hint: 'Always the same program' },
    { label: 'Brightness', icon: 'sun', turn: { type: 'brightness', step: 5 }, press: { type: 'brightness', op: 'set', value: 50 } },
  ] },
  { name: 'Mouse wheel', items: [
    { label: 'Scroll', icon: 'mouse', turn: { type: 'scroll', step: 1 } },
    { label: 'Scroll sideways', icon: 'move-horizontal', turn: { type: 'scroll', step: 1, op: 'horizontal' } },
    { label: 'Zoom', icon: 'zoom-in', turn: { type: 'scroll', step: 1, mods: 'Ctrl', invert: true }, press: keys('Ctrl+0') },
  ] },
  { name: 'Keys', items: [
    ['Left and right', 'move-horizontal', 'Left', 'Right'], ['Up and down', 'move-vertical', 'Up', 'Down'], ['Undo and redo', 'rotate-ccw-clock', 'Ctrl+Z', 'Ctrl+Y'], ['Page up and down', 'chevrons-up-down', 'PageUp', 'PageDown'],
    ['Tabs', 'files', 'Ctrl+Shift+Tab', 'Ctrl+Tab'], ['Track', 'skip-forward', 'MediaPrev', 'MediaNext'],
  ].map(([label, icon, l, r]) => ({ label, icon, turn: { type: 'pair', left: keys(l), right: keys(r) } })) },
];

export const actionTypes = [
  ['keys', 'Shortcut'], ['text', 'Type text'], ['open', 'Open'], ['focusApp', 'Switch to program'], ['media', 'Media'], ['volume', 'Volume'], ['brightness', 'Brightness'],
  ['system', 'Windows'], ['mouse', 'Mouse'], ['nav', 'Pages on the deck'], ['command', 'Command'], ['macro', 'Macro'], ['toggle', 'On and off'],
];

export const systemOps = buttonGroups.find(g => g.name === 'Windows').items.map(i => [i.press.op, i.label]).concat([['screenshotFull', 'Screenshot of everything'], ['prevMonitor', 'Previous monitor'], ['magnifier', 'Magnifier']]);

export const starterActions = {
  keys: { type: 'keys', keys: '' }, text: { type: 'text', text: '' }, open: { type: 'open', target: '' }, focusApp: { type: 'focusApp', target: '' }, media: { type: 'media', op: 'playPause' },
  volume: { type: 'volume', target: 'master', op: 'mute' }, brightness: { type: 'brightness', op: 'up', step: 10 }, system: { type: 'system', op: 'screenshot' }, mouse: { type: 'mouse', op: 'left' },
  nav: { type: 'nav', op: 'page' }, command: { type: 'command', text: '' }, macro: { type: 'macro', steps: [] }, toggle: { type: 'toggle', a: { type: 'keys', keys: '' }, b: { type: 'keys', keys: '' } }, delay: { type: 'delay', ms: 200 },
};

export const palette = ['#FF8F4A', '#FFC75A', '#8BD17C', '#4CC79A', '#4FC3D9', '#5AA9FF', '#8F9BFF', '#C58BFF', '#FF86B8', '#F2606B', '#B9C2D3'];

/** One line that says what an action does. */
export function describe(a, screen, screens) {
  if (!a) return 'Nothing yet';
  const page = id => screen?.pages.find(p => p.id === id)?.name ?? screen?.dialPages.find(p => p.id === id)?.name;
  const targets = { master: 'speakers', mic: 'microphone', focused: 'this program', system: 'Windows sounds' };
  const who = targets[a.target ?? 'master'] ?? (a.target || 'a program');
  switch (a.type) {
    case 'keys': return a.keys ? (({ hold: `Hold ${a.keys}`, down: `Keep ${a.keys} down`, up: `Let go of ${a.keys}` })[a.mode] ?? a.keys) : 'No keys set';
    case 'value': return `${a.min ?? 0} to ${a.max ?? 100}: ${describe(a.a, screen, screens)}`;
    case 'text': return a.text ? `${a.mode === 'copy' ? 'Copy' : 'Type'} "${a.text.slice(0, 40)}${a.text.length > 40 ? '...' : ''}"` : 'No text set';
    case 'open': return a.target ? `Open ${a.target.split(/[\\/]/).filter(Boolean).pop()}` : 'Nothing chosen to open';
    case 'focusApp': return a.target ? `Switch to ${a.target}` : 'No program chosen';
    case 'media': return { playPause: 'Play or pause', next: 'Next track', prev: 'Previous track', stop: 'Stop' }[a.op] ?? 'Media';
    case 'volume': return a.op === 'mute' ? `Mute ${who}` : a.op === 'set' ? `Set ${who} to ${a.value ?? 50}%` : a.op === 'up' ? `Turn up ${who}` : a.op === 'down' ? `Turn down ${who}` : `Volume of ${who}`;
    case 'brightness': return a.op === 'set' ? `Brightness ${a.value ?? 50}%` : 'Screen brightness';
    case 'scroll': return `${a.mods ? a.mods + ' + ' : ''}Scroll${a.op === 'horizontal' ? ' sideways' : ''}`;
    case 'system': return systemOps.find(([op]) => op === a.op)?.[1] ?? 'Windows';
    case 'mouse': return (a.mode === 'down' ? 'Keep down: ' : a.mode === 'up' ? 'Let go: ' : '') + ({ left: 'Click', right: 'Right click', middle: 'Middle click', double: 'Double click', back: 'Mouse back', forward: 'Mouse forward', wheelUp: 'Scroll up', wheelDown: 'Scroll down', wheelLeft: 'Scroll left', wheelRight: 'Scroll right' }[a.op] ?? 'Mouse');
    case 'nav': return { page: `Go to ${page(a.target) ?? 'a page'}`, dials: `Show ${page(a.target) ?? 'dials'}`, nextPage: 'Next page', prevPage: 'Previous page', nextDials: 'Next dials', prevDials: 'Previous dials', back: 'Back', screen: `Show ${screens?.find(s => s.id === a.target)?.name ?? 'another screen'}`, follow: 'Follow the program' }[a.op];
    case 'command': return a.text ? `Run ${a.text.slice(0, 40)}` : 'No command set';
    case 'delay': return `Wait ${a.ms ?? 100} ms`;
    case 'macro': return a.steps?.length ? `${a.steps.length} ${a.steps.length === 1 ? 'step' : 'steps'}` : 'No steps yet';
    case 'toggle': return `${describe(a.a, screen, screens)}, then ${describe(a.b, screen, screens)}`;
    case 'pair': return `${describe(a.left, screen, screens)} / ${describe(a.right, screen, screens)}`;
  }
  return a.type;
}
