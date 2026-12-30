// Shows the sign-in panel over the deck when Windows is locked or asks for approval, on devices that may use it.
// The panel is a page of the sign-in service, from another port. All this page knows is whether it works.
import { iconElement } from '/controls.js';

export function createSignIn({ $, make, send, feedback, me, look, changed }) {
  const box = $('signin');
  let port = null, screen = '', frame = null, ready = false, key = null, delivering = 0;
  let automatic = false; // opened by itself, so it closes by itself
  let dismissed = null; // the user closed it while Windows showed this
  let standIn = false, known = true;

  const origin = () => `http://${location.hostname}:${port}`;
  const needed = () => standIn || screen === 'signin' || screen === 'approval';

  function load() {
    if (frame) return;
    ready = false;
    frame = make('iframe');
    frame.title = 'Sign in to Windows';
    frame.src = origin() + '/';
    box.append(frame);
  }

  function open(byItself = false) {
    if (!port) return;
    automatic = byItself || needed();
    dismissed = null;
    load();
    box.hidden = false;
    box.classList.remove('working');
    fit();
    changed();
  }

  function close() {
    box.hidden = true;
    if (delivering) return; // it still has to say whether its new key works
    frame?.remove();
    frame = null;
    changed();
  }

  function finish(works) {
    if (!delivering) return;
    clearTimeout(delivering);
    delivering = 0;
    send({ t: 'signin', o: works ? 'works' : 'failed' });
    if (box.hidden) close();
  }

  function dismiss() {
    dismissed = standIn ? 'standin' : screen;
    close();
  }

  /** Opens or closes the panel, whichever fits what Windows shows now. */
  function follow() {
    if (needed()) {
      if (box.hidden && dismissed !== (standIn ? 'standin' : screen)) open(true);
    } else {
      dismissed = null;
      if (!box.hidden && automatic) close();
    }
    changed();
  }

  // The panel gets the part of the page that the phone's own keyboard leaves free.
  const view = window.visualViewport;
  function fit() {
    if (box.hidden || !view) return;
    box.style.height = view.height + 'px';
    box.style.top = view.offsetTop + 'px';
  }
  for (const type of ['resize', 'scroll']) view?.addEventListener(type, fit);

  addEventListener('message', e => {
    if (!frame || e.source !== frame.contentWindow || e.origin !== origin()) return;
    switch (e.data?.offhand) {
      case 'ready':
        ready = true;
        frame.contentWindow.postMessage({ offhand: 'init', id: me().id, key, ...look() }, origin());
        key = null;
        break;
      case 'works': known = true; box.classList.add('working'); finish(true); break;
      case 'nokey': case 'denied':
        known = false;
        finish(false);
        if (needed()) dismissed = standIn ? 'standin' : screen;
        close();
        break;
      case 'close': feedback(); dismiss(); break;
    }
  });
  box.querySelector('button').onclick = () => { feedback(); dismiss(); };

  return {
    open: () => open(),
    /** The deck is connected, so this is not the service standing in for it. */
    connected() { standIn = false; }, // what to show follows in a message of its own
    /** Nobody runs Offhand on the PC. Only the sign-in service answers. */
    standIn(at) { port = at; standIn = true; follow(); },
    update(m) {
      if (port !== (m.port ?? null) && frame) { frame.remove(); frame = null; box.hidden = true; }
      port = m.port ?? null;
      screen = port ? m.screen ?? '' : '';
      if (m.key) {
        known = true;
        key = m.key;
        frame?.remove();
        frame = null;
        clearTimeout(delivering);
        delivering = setTimeout(() => finish(false), 12000);
        load();
      }
      follow();
    },
    /** What a button in the header should offer now, or null. */
    get offer() {
      if (!port || !box.hidden || (standIn && !known)) return null;
      if (standIn || screen === 'signin') return { icon: 'lock', label: 'Sign in to Windows' };
      if (screen === 'approval') return { icon: 'shield', label: 'Answer Windows' };
      return screen === 'admin' ? { icon: 'shield', label: 'Control this administrator program' } : null;
    },
    get mayNot() { return !known; },
  };
}
