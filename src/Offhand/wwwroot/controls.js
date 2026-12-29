// Drawing of buttons and dials, shared by the deck and the editor preview.

// The deck gets the icons of its controls through the encrypted connection. See DeckSession.SendNewIcons.
const received = new Map();
export function receiveIcons(items) {
  for (const [icon, data] of Object.entries(items)) {
    if (icon.startsWith('lucide:')) { received.set(icon, { mask: `url("data:image/svg+xml,${encodeURIComponent(data)}")` }); continue; }
    const [type, base64] = data.split(';base64,');
    const bytes = Uint8Array.from(atob(base64), c => c.charCodeAt(0));
    received.set(icon, { image: URL.createObjectURL(new Blob([bytes], { type })) });
  }
}

export function iconSource(icon) {
  if (!icon) return null;
  if (received.has(icon)) return received.get(icon);
  if (icon.startsWith('img:')) return { image: '/img/' + icon.slice(4) };
  const name = icon.startsWith('lucide:') ? icon.slice(7) : icon;
  return { mask: `url("/icon/${encodeURIComponent(name)}.svg")` };
}

export function iconElement(icon) {
  const source = iconSource(icon);
  if (!source) return null;
  if (source.image) {
    const img = document.createElement('img');
    img.className = 'ico';
    img.src = source.image;
    img.alt = '';
    img.draggable = false;
    return img;
  }
  const i = document.createElement('i');
  i.className = 'ico';
  i.style.setProperty('--src', source.mask);
  return i;
}

/** Slots a control takes on its page. */
export const slotsOf = b => (b?.wide ?? 1) * (b?.tall ?? 1);

/** Puts controls into a number of columns, in order. Small ones fill the gaps that big ones leave. */
function pack(items, columns) {
  const taken = new Set(), places = [];
  let first = 0, rows = 0;
  for (const item of items) {
    const wide = Math.min(item?.wide ?? 1, columns), tall = item?.tall ?? 1;
    while (taken.has(first)) first++;
    for (let at = first; ; at++) {
      const x = at % columns, y = Math.floor(at / columns);
      if (x + wide > columns) continue;
      const cells = [];
      for (let r = 0; r < tall; r++) for (let c = 0; c < wide; c++) cells.push((y + r) * columns + x + c);
      if (cells.some(c => taken.has(c))) continue;
      cells.forEach(c => taken.add(c));
      places.push({ gridColumn: `${x + 1} / span ${wide}`, gridRow: `${y + 1} / span ${tall}` });
      rows = Math.max(rows, y + tall);
      break;
    }
  }
  return { columns, rows, places };
}

/** Columns, rows and places that give the controls the most room in a w by h area. */
export function fitGrid(items, w, h, fixedColumns = 0) {
  if (fixedColumns > 0) return pack(items, fixedColumns);
  const slots = items.reduce((n, b) => n + slotsOf(b), 0);
  const widest = items.reduce((n, b) => Math.max(n, b?.wide ?? 1), 1);
  let best = null;
  for (let columns = widest; columns <= Math.max(slots, widest); columns++) {
    const grid = pack(items, columns);
    const size = Math.min(w / columns, (h / grid.rows) * 1.12);
    const spare = columns * grid.rows - slots;
    if (!best || size > best.size + 0.5 || (Math.abs(size - best.size) <= 0.5 && spare < best.spare)) best = { ...grid, size, spare };
  }
  return best ?? { columns: 1, rows: 1, places: [] };
}

/** Black or white, whichever is easier to read on a colour. */
export function readableOn(hex) {
  const n = parseInt((hex || '#ff8f4a').slice(1), 16);
  const [r, g, b] = [n >> 16, (n >> 8) & 255, n & 255].map(v => { v /= 255; return v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4; });
  return 0.2126 * r + 0.7152 * g + 0.0722 * b > 0.3 ? '#14110d' : '#ffffff';
}

const point = (angle, r) => { const a = (angle - 90) * Math.PI / 180; return `${(50 + r * Math.cos(a)).toFixed(2)} ${(50 + r * Math.sin(a)).toFixed(2)}`; };
const arc = (from, to, r) => `M${point(from, r)}A${r} ${r} 0 ${to - from > 180 ? 1 : 0} 1 ${point(to, r)}`;

/** SVG of a knob. A level knob has an arc that fills. A free knob has a ring of ticks and turns for ever. */
export function knobSvg({ level = false, value = 0, ticks = 30 } = {}) {
  const length = 2 * Math.PI * 45;
  const dash = length / ticks;
  const ring = level
    ? `<path class="track" d="${arc(-135, 135, 45)}"/><path class="value" pathLength="100" stroke-dasharray="100 200" stroke-dashoffset="${100 - value * 100}" d="${arc(-135, 135, 45)}"${value <= 0 ? ' style="opacity:0"' : ''}/>`
    : `<circle class="ticks" cx="50" cy="50" r="45" stroke-dasharray="${(dash * 0.16).toFixed(3)} ${(dash * 0.84).toFixed(3)}" transform="rotate(${(-90 - 0.08 * 360 / ticks).toFixed(2)} 50 50)"/>`;
  const angle = level ? -135 + value * 270 : 0;
  return `<svg viewBox="0 0 100 100" aria-hidden="true">${ring}<circle class="cap" cx="50" cy="50" r="35"/>` +
    `<g class="turn" style="transform:rotate(${angle}deg)">${level ? '' : `<path class="trail" d="${arc(-10.5, 10.5, 45)}"/>`}<line class="mark" x1="50" y1="21" x2="50" y2="27"/></g></svg>`;
}

const formats = {
  time: new Intl.DateTimeFormat([], { hour: '2-digit', minute: '2-digit' }),
  day: new Intl.DateTimeFormat([], { weekday: 'long' }),
  short: new Intl.DateTimeFormat([], { weekday: 'short', day: 'numeric', month: 'short' }),
  month: new Intl.DateTimeFormat([], { day: 'numeric', month: 'short' }),
};

function weekNumber(date) {
  const d = new Date(Date.UTC(date.getFullYear(), date.getMonth(), date.getDate()));
  d.setUTCDate(d.getUTCDate() + 4 - (d.getUTCDay() || 7));
  return Math.ceil(((d - Date.UTC(d.getUTCFullYear(), 0, 1)) / 864e5 + 1) / 7);
}

/** Text of a live button: { big, label, meter }. */
export function widgetText(button, value, watch) {
  const now = new Date();
  switch (button.widget) {
    case 'clock': return { big: formats.time.format(now), label: button.label || formats.short.format(now) };
    case 'date': return { big: formats.month.format(now), label: button.label || formats.day.format(now) };
    case 'week': return { big: String(weekNumber(now)), label: button.label || 'Week' };
    case 'stopwatch': {
      const ms = watch ? watch.total + (watch.since ? Date.now() - watch.since : 0) : 0;
      const s = Math.floor(ms / 1000);
      const pad = n => String(n).padStart(2, '0');
      return { big: s >= 3600 ? `${Math.floor(s / 3600)}:${pad(Math.floor(s / 60) % 60)}:${pad(s % 60)}` : `${pad(Math.floor(s / 60))}:${pad(s % 60)}`, label: button.label || 'Stopwatch' };
    }
    case 'cpu': return { big: value?.s ?? '--', label: button.label || 'Processor', meter: value?.v ?? 0 };
    case 'ram': return { big: value?.s ?? '--', label: button.label || 'Memory', meter: value?.v ?? 0 };
    case 'battery': return { big: value?.s ?? '--', label: button.label || 'Battery', meter: value?.v ?? 1 };
  }
  return null;
}

/** "#RRGGBB" for a hue from 0 to 360 and a saturation and brightness from 0 to 1. */
export function hsvToHex(h, s, v) {
  const part = n => { const k = (n + h / 60) % 6; return Math.round((v - v * s * Math.max(0, Math.min(k, 4 - k, 1))) * 255); };
  return '#' + [5, 3, 1].map(n => part(n).toString(16).padStart(2, '0')).join('').toUpperCase();
}

export function hexToHsv(hex) {
  const n = parseInt(hex.slice(1), 16), [r, g, b] = [n >> 16, (n >> 8) & 255, n & 255].map(x => x / 255);
  const max = Math.max(r, g, b), d = max - Math.min(r, g, b);
  const h = !d ? 0 : max === r ? ((g - b) / d + 6) % 6 : max === g ? (b - r) / d + 2 : (r - g) / d + 4;
  return { h: h * 60, s: max ? d / max : 0, v: max };
}

export const swatches = ['#FFFFFF', '#B9C2D3', '#59637A', '#111318', '#F2606B', '#FF8F4A', '#FFC75A', '#8BD17C', '#4CC79A', '#4FC3D9', '#5AA9FF', '#8F9BFF', '#C58BFF', '#FF86B8'];
