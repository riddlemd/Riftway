// View anchors: elements marked riftway-view="<name>" that a native WebContentsView follows (BrowserWindow.AttachViewToElement).
// Runs before Riftway's runtime, which deletes the binding this keeps; idle until the main process names elements to follow.
(() => {
  const post = globalThis.__riftwayIpc;
  if (typeof post !== 'function' || globalThis !== globalThis.top) return;

  // Captured now, so nothing the host page does to the main world's prototypes can reach this script.
  const attachShadow = Element.prototype.attachShadow;
  const maxClips = 32;
  const eventTypes = ['transitionend', 'transitioncancel', 'animationend'];

  let active = false;
  let queued = false;
  let last = '';
  let timer = 0;
  let names = new Set();
  let resized;
  let intersected;
  let mutated;
  const observed = new Set();
  // The closed shadow root of each anchor that has had a picture: the only place one is drawn, and only this closure holds it.
  const roots = new WeakMap();
  // The elements showing a picture now, with the name it was drawn for: a rename or removal cannot hide them from the clearing.
  const shown = new Map();
  const round = (v) => Math.round(v * 100) / 100;
  const box = (left, top, width, height) => [round(left), round(top), round(width), round(height)];

  // Whether the element is the containing block of absolute and fixed descendants: translate, rotate and scale leave `transform`
  // at none, and content-visibility: auto applies paint containment; container-type is not one (no layout containment).
  const containsDescendants = (style) => style.transform !== 'none' || style.translate !== 'none' || style.rotate !== 'none'
    || style.scale !== 'none' || style.perspective !== 'none' || style.filter !== 'none' || style.backdropFilter !== 'none'
    || style.contentVisibility === 'auto' || /layout|paint|strict|content/.test(style.contain)
    || /transform|translate|rotate|scale|perspective|filter/.test(style.willChange);

  // The rectangle a clip-path: inset() leaves of the element's border box, or null for any other clip-path. The computed value
  // lists one to four offsets (top right bottom left), in px or %; `round` radii are ignored. A reference box other than
  // border-box would move the edges, which this does not resolve, so it counts as an unsupported clip-path.
  const insetOf = (element, style) => {
    const match = /^inset\(([^)]*?)(?:\s+round\s[^)]*)?\)(?:\s+border-box)?$/.exec(style.clipPath);
    if (!match) return null;
    const r = element.getBoundingClientRect();
    const values = match[1].trim().split(/\s+/);
    if (values.length > 4) return null;
    const [top, right = top, bottom = top, left = right] = values;
    const resolve = (value, whole) => {
      const m = /^(-?[\d.]+(?:e-?\d+)?)(px|%)?$/.exec(value);
      return m ? (m[2] === '%' ? whole * parseFloat(m[1]) / 100 : parseFloat(m[1])) : NaN;
    };
    const edges = [resolve(top, r.height), resolve(right, r.width), resolve(bottom, r.height), resolve(left, r.width)];
    if (edges.some(Number.isNaN)) return null;
    const x = r.left + edges[3];
    const y = r.top + edges[0];
    return box(x, y, Math.max(0, r.right - edges[1] - x), Math.max(0, r.bottom - edges[2] - y));
  };

  // The clip of each clipping ancestor, nearest first, at most maxClips: its client box for overflow and contain: paint, the
  // inset rectangle for clip-path: inset() (also on the element itself, and on ancestors outside its containing block, which
  // clip-path still reaches). Fixed and absolute elements escape the overflow of the ancestors outside their containing block;
  // display:contents has no box.
  const clipsOf = (element) => {
    const clips = [];
    const position = getComputedStyle(element).position;
    let escaping = position === 'fixed' || position === 'absolute' ? position : '';
    for (let a = element; a; a = a.parentElement) {
      const style = getComputedStyle(a);
      if (style.display === 'contents') continue;
      const inset = insetOf(a, style);
      if (inset) {
        clips.push(inset);
        if (clips.length >= maxClips) break;
      }
      if (a === element || a === document.body || a === document.documentElement) continue;
      if (escaping === 'fixed' && !containsDescendants(style)) continue;
      if (escaping === 'absolute' && style.position === 'static' && !containsDescendants(style)) continue;
      escaping = '';
      if (style.display !== 'inline' && (style.overflowX !== 'visible' || style.overflowY !== 'visible'
        || style.contentVisibility === 'auto' || /paint|strict|content/.test(style.contain))) {
        const r = a.getBoundingClientRect();
        clips.push(box(r.left + a.clientLeft, r.top + a.clientTop, a.clientWidth, a.clientHeight));
        if (clips.length >= maxClips) break;
      }
      if (style.position === 'fixed' || style.position === 'absolute') escaping = style.position;
    }
    return clips;
  };

  const freezeWanted = (element) => {
    const selector = element.getAttribute('riftway-view-freeze-when');
    if (!selector) return false;
    try { return document.querySelector(selector) !== null; } catch { return false; }
  };

  const anchors = () => [...document.querySelectorAll('[riftway-view]')].filter((e) => names.has(e.getAttribute('riftway-view')));

  // Once per frame: each followed anchor's border box, clips and the viewport, in CSS pixels; sent only when something changed.
  const measure = () => {
    queued = false;
    clearTimeout(timer);
    if (!active) return;
    const elements = anchors();
    for (const element of elements) {
      if (observed.has(element)) continue;
      observed.add(element);
      resized.observe(element);
      intersected.observe(element);
    }
    for (const [element, name] of [...shown]) {
      if (!element.isConnected || element.getAttribute('riftway-view') !== name || !names.has(name)) clear(element);
    }
    for (const element of observed) {
      if (element.isConnected && names.has(element.getAttribute('riftway-view'))) continue;
      observed.delete(element);
      resized.unobserve(element);
      intersected.unobserve(element);
    }
    const root = document.documentElement;
    const viewport = [root?.clientWidth ?? innerWidth, root?.clientHeight ?? innerHeight];
    // No prototype, so a name like 'constructor' or '__proto__' is an ordinary key.
    const state = Object.create(null);
    for (const element of elements) {
      const name = element.getAttribute('riftway-view');
      if (name in state) continue;
      const r = element.getBoundingClientRect();
      const shown = element.checkVisibility({ visibilityProperty: true, checkVisibilityCSS: true });
      state[name] = { r: box(r.left, r.top, r.width, r.height), c: shown ? clipsOf(element) : [], vp: viewport, v: shown, f: freezeWanted(element) };
    }
    const json = JSON.stringify(state);
    if (json === last) return;
    last = json;
    post(JSON.stringify({ t: 'anchors', ch: '', args: [state] }));
  };

  const queue = () => {
    if (!active || queued) return;
    queued = true;
    requestAnimationFrame(measure);
    // A hidden page (an occluded window) runs no animation frames; its anchors still follow, a little later.
    timer = setTimeout(() => { if (queued) measure(); }, 100);
  };

  const start = (followed) => {
    names = new Set(followed);
    // Again for a new attachment: report the current state even if unchanged.
    last = '';
    if (active) return queue();
    active = true;
    resized = new ResizeObserver(queue);
    intersected = new IntersectionObserver(queue, { threshold: [0, 0.25, 0.5, 0.75, 1] });
    mutated = new MutationObserver(queue);
    mutated.observe(document, { subtree: true, childList: true, attributes: true, characterData: true });
    document.addEventListener('scroll', queue, { capture: true, passive: true });
    globalThis.addEventListener('resize', queue);
    document.addEventListener('visibilitychange', queue);
    // A transition or animation moves an anchor without resizing it; its end position is what counts.
    for (const type of eventTypes) document.addEventListener(type, queue, true);
    queue();
  };

  const stop = () => {
    if (!active) return;
    active = false;
    queued = false;
    clearTimeout(timer);
    resized.disconnect();
    intersected.disconnect();
    mutated.disconnect();
    observed.clear();
    for (const element of [...shown.keys()]) clear(element);
    document.removeEventListener('scroll', queue, true);
    globalThis.removeEventListener('resize', queue);
    document.removeEventListener('visibilitychange', queue);
    for (const type of eventTypes) document.removeEventListener(type, queue, true);
  };

  // The picture is a canvas in the anchor's closed shadow root: no attribute, style or light DOM carries it, and no data URL
  // is in the DOM. Blink gives a custom element's shadow root (from any world) to its ElementInternals, so a hyphenated tag
  // or an `is` attribute gets no picture, and neither does an element with a shadow root of its own.
  const mayHost = (element) => !element.localName.includes('-') && !element.hasAttribute('is');

  const rootOf = (element) => {
    let root = roots.get(element);
    if (!root) {
      try { root = attachShadow.call(element, { mode: 'closed' }); } catch { return null; }
      roots.set(element, root);
    }
    return root;
  };

  const named = (name) => anchors().filter((e) => e.getAttribute('riftway-view') === name);

  // Clears an element's picture, whatever its attribute says by now.
  const clear = (element) => {
    shown.delete(element);
    roots.get(element)?.replaceChildren(document.createElement('slot'));
  };

  const show = async (message) => {
    // Decoded here, in an image that never enters the document.
    const image = new Image();
    image.src = message.url;
    const decoded = image.decode().then(() => true, () => false);
    const pending = [];
    for (const element of named(message.name)) {
      if (!mayHost(element)) continue;
      const root = rootOf(element);
      if (!root) continue;
      // Positioned against the padding box, which the picture's offsets (from the border box) are corrected to; the slot
      // keeps the element's children.
      const style = document.createElement('style');
      style.textContent = ':host { position: relative; }';
      const canvas = document.createElement('canvas');
      canvas.style.cssText = `position:absolute;left:${message.x - element.clientLeft}px;top:${message.y - element.clientTop}px;`
        + `width:${message.w}px;height:${message.h}px;max-width:none;pointer-events:none;user-select:none;`;
      // In the root before it is drawn, so an unfreeze that comes meanwhile finds it.
      root.replaceChildren(...(getComputedStyle(element).position === 'static' ? [style] : []), document.createElement('slot'), canvas);
      shown.set(element, message.name);
      pending.push(decoded.then((ok) => {
        if (!ok) return;
        canvas.width = image.naturalWidth;
        canvas.height = image.naturalHeight;
        canvas.getContext('2d').drawImage(image, 0, 0);
      }));
    }
    // The view hides once the picture is drawn, so the area never shows empty.
    await Promise.all(pending);
  };

  const hide = (message) => {
    for (const [element, name] of [...shown]) if (name === message.name) clear(element);
  };

  // C# calls this through Runtime.evaluate in this world's context.
  Object.defineProperty(globalThis, '__riftwayViewAnchors', {
    value: (message) => {
      if (message.t === 'on') start(message.names ?? []);
      else if (message.t === 'off') stop();
      else if (message.t === 'freeze') return show(message);
      else if (message.t === 'thaw') hide(message);
    },
  });
})();
