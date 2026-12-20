// Riftway's preload runtime. Runs in the isolated world "riftway" before any page script, so nothing
// defined here is reachable from the page; the app's own preload runs after it in the same world.
(() => {
  // A DevTools binding exposed to this world only; deleted so even the app preload cannot bypass ipcRenderer.
  const post = globalThis.__riftwayIpc;
  delete globalThis.__riftwayIpc;

  const syncSecret = Array.from(crypto.getRandomValues(new Uint8Array(16)), (b) => b.toString(16).padStart(2, '0')).join('');
  post(JSON.stringify({ t: 'sync-hello', ch: '', args: [syncSecret] }));

  // Declared by the script around this runtime, so its preload wrappers can report failures as Electron's init does.
  reportPreloadError = (path, error) => post(JSON.stringify({
    t: 'preload-error', ch: '',
    args: [path, { name: String(error?.name ?? 'Error'), message: String(error?.message ?? error), stack: String(error?.stack ?? '') }],
  }));

  // A click into the page puts an Alt-shown menu bar away (Electron's). Captured, so the page cannot stop it.
  globalThis.addEventListener('mousedown', () => post(JSON.stringify({ t: 'mousedown', ch: '', args: [] })), true);

  // The frame that last took focus is webContents.focusedFrame. Captured: an element's focus does not bubble.
  globalThis.addEventListener('focus', () => post(JSON.stringify({ t: 'focus', ch: '', args: [] })), true);
  // webFrameMain.visibilityState: Chromium keeps it in the browser process; here the document reports each change.
  const reportVisibility = () => post(JSON.stringify({ t: 'vis', ch: '', args: [document.visibilityState] }));
  reportVisibility();
  document.addEventListener('visibilitychange', reportVisibility, true);
  // Chromium's MediaStartedPlaying and MediaStoppedPlaying, per player; captured, as media events do not bubble.
  globalThis.addEventListener('playing', () => post(JSON.stringify({ t: 'media', ch: '', args: [true] })), true);
  // Chromium turns a Ctrl+wheel the page leaves unhandled into ContentsZoomChange, one per whole wheel tick, except on
  // macOS; Electron only reports it, so the page is not zoomed here either.
  // A touchpad pinch reaches the page as a Ctrl+wheel, and cancelling it cancels the pinch. On Windows and Linux the
  // listener below cancels every Ctrl+wheel, pinches too (drift C37).
  if (/^Mac/.test(navigator.platform)) {
    globalThis.addEventListener('wheel', (e) => {
      if (e.ctrlKey && !pinchAllowed) e.preventDefault();
    }, { passive: false });
  } else {
    let ticks = 0;
    globalThis.addEventListener('wheel', (e) => {
      if (!e.ctrlKey || e.defaultPrevented) return;
      e.preventDefault();
      ticks += e.wheelDeltaY / 120;
      const whole = Math.round(ticks);
      ticks -= whole;
      if (whole !== 0) post(JSON.stringify({ t: 'zoom', ch: '', args: [whole > 0] }));
    }, { passive: false });
  }

  // Blink's theme color: the first meta[name=theme-color] in tree order whose media matches and whose content is a color.
  // The main process reports a change, as Chromium does.
  if (globalThis === globalThis.top) {
    const canvas = new OffscreenCanvas(1, 1).getContext('2d');
    const themeColor = () => {
      for (const meta of document.documentElement?.querySelectorAll('meta') ?? []) {
        if ((meta.getAttribute('name') ?? '').toLowerCase() !== 'theme-color') continue;
        const media = (meta.getAttribute('media') ?? '').trim();
        if (media && !matchMedia(media).matches) continue;
        const content = (meta.getAttribute('content') ?? '').trim();
        if (!CSS.supports('color', content)) continue;
        canvas.fillStyle = '#000';
        canvas.fillStyle = content;
        canvas.fillRect(0, 0, 1, 1);
        const [red, green, blue] = canvas.getImageData(0, 0, 1, 1, { colorSpace: 'srgb' }).data;
        canvas.clearRect(0, 0, 1, 1);
        return '#' + [red, green, blue].map((v) => v.toString(16).padStart(2, '0').toUpperCase()).join('');
      }
      return null;
    };
    const watched = new Set();
    const report = () => {
      for (const meta of document.querySelectorAll('meta[media]')) {
        const media = meta.getAttribute('media').trim();
        if (media && !watched.has(media)) { watched.add(media); matchMedia(media).addEventListener('change', report); }
      }
      post(JSON.stringify({ t: 'theme', ch: '', args: [themeColor()] }));
    };
    document.addEventListener('DOMContentLoaded', () => {
      report();
      new MutationObserver(report).observe(document.documentElement, { subtree: true, childList: true, attributes: true, attributeFilter: ['name', 'content', 'media'] });
    });
  }

  // Electron's input-event for the pointer: Chromium reports what it sends the main frame's widget, so only the main
  // frame reports, and only while the main process listens. Captured, and registered before any page script.
  let inputReporting = false;
  if (globalThis === globalThis.top) {
    const pressed = ['left', 'middle', 'right', 'back', 'forward'];
    const held = (buttons) => (buttons & 1 ? 'left' : buttons & 4 ? 'middle' : buttons & 2 ? 'right'
      : buttons & 8 ? 'back' : buttons & 16 ? 'forward' : 'none');
    const pointer = (type, e, button, clickCount) => {
      if (!inputReporting) return;
      post(JSON.stringify({ t: 'input', ch: '', args: [type, e.clientX, e.clientY, e.screenX, e.screenY, e.movementX, e.movementY, button, clickCount] }));
    };
    globalThis.addEventListener('mousedown', (e) => pointer('mouseDown', e, pressed[e.button] ?? 'none', e.detail), true);
    globalThis.addEventListener('mouseup', (e) => pointer('mouseUp', e, pressed[e.button] ?? 'none', e.detail), true);
    globalThis.addEventListener('mousemove', (e) => pointer('mouseMove', e, held(e.buttons), 0), true);
    // Leaving the view, not moving between elements or into an iframe.
    globalThis.addEventListener('mouseout', (e) => { if (!e.relatedTarget) pointer('mouseLeave', e, held(e.buttons), 0); }, true);
    // A wheel event is not one of Blink's mouse event types, so Electron reports only its type and modifiers.
    globalThis.addEventListener('wheel', (e) => {
      if (!inputReporting) return;
      const modifiers = [
        e.altKey && 'alt', e.getModifierState('CapsLock') && 'capslock', e.ctrlKey && 'control', (e.buttons & 1) && 'leftbuttondown',
        e.metaKey && 'meta', (e.buttons & 4) && 'middlebuttondown', e.getModifierState('NumLock') && 'numlock',
        (e.buttons & 2) && 'rightbuttondown', e.shiftKey && 'shift',
      ].filter(Boolean);
      post(JSON.stringify({ t: 'input', ch: '', args: ['mouseWheel', modifiers] }));
    }, { capture: true, passive: true });
  }

  // Chromium's preferred size (WebViewImpl::ContentsPreferredMinimumSize): the root's min-content width with its margins,
  // and the root element's scroll height. Measured after anything that can change layout; the main process decides
  // when to report it.
  if (riftwayOptions.preferredSizeMode && globalThis === globalThis.top) {
    // An adopted sheet leaves no DOM mutation for the page to observe, and is gone before the next rendering.
    const minContent = new CSSStyleSheet();
    minContent.replaceSync('html { width: min-content !important; }');
    let queued = false;
    const measure = () => {
      queued = false;
      const root = document.documentElement;
      if (!root) return;
      const style = getComputedStyle(root);
      const margins = (a, b) => parseFloat(style[a]) + parseFloat(style[b]);
      const viewport = document.scrollingElement ?? root;
      // The viewport's scroll height is never less than the viewport; the root's own is, when the page is short.
      const height = viewport.scrollHeight > viewport.clientHeight
        ? viewport.scrollHeight - margins('marginTop', 'marginBottom')
        : root.getBoundingClientRect().height;
      const sheets = document.adoptedStyleSheets;
      sheets.push(minContent);
      let width;
      try {
        width = root.getBoundingClientRect().width + margins('marginLeft', 'marginRight');
      } finally {
        const at = sheets.lastIndexOf(minContent);
        if (at >= 0) sheets.splice(at, 1);
      }
      post(JSON.stringify({ t: 'psize', ch: '', args: [width, height, devicePixelRatio] }));
    };
    const queue = () => {
      if (queued) return;
      queued = true;
      setTimeout(measure, 0);
    };
    const resized = new ResizeObserver(queue);
    const watchRoot = () => { if (document.documentElement) resized.observe(document.documentElement); };
    new MutationObserver(queue).observe(document, { subtree: true, childList: true, characterData: true, attributes: true });
    watchRoot();
    document.addEventListener('DOMContentLoaded', () => { watchRoot(); queue(); });
    // Captured: images and other subresources change layout as they load, and their load events do not bubble.
    globalThis.addEventListener('load', queue, true);
    globalThis.addEventListener('resize', queue);
    document.fonts?.addEventListener('loadingdone', queue);
    queue();
  }

  // A player that reaches its end fires pause before ended, so pause alone is each stop once.
  globalThis.addEventListener('pause', () => post(JSON.stringify({ t: 'media', ch: '', args: [false] })), true);

  // Ports bridged to the main process: this world holds one end of each under an id, and relays it.
  const bridged = new Map();
  const hold = (id, port) => {
    bridged.set(id, port);
    port.onmessage = (event) =>
      post(JSON.stringify({ t: 'port-msg', id, ch: '', args: [], data: event.data, ports: event.ports.map(adopt) }));
    port.addEventListener('close', () => {
      if (bridged.delete(id)) post(JSON.stringify({ t: 'port-close', id, ch: '', args: [] }));
    });
  };
  // A port this page made, moving to the main process.
  const adopt = (port) => {
    const id = crypto.randomUUID();
    hold(id, port);
    return id;
  };
  // A port arriving from the main process: the page gets one end of a new channel; this world keeps the other.
  const bridge = (id) => {
    const channel = new MessageChannel();
    hold(id, channel.port2);
    return channel.port1;
  };

  // What webFrame answers at once: the main process reports both, and Riftway's own zoom changes.
  let frameToken = '';
  let zoomLevel = 0;
  // Electron sets every page's page scale limits to 1, so a pinch zooms nothing until the app widens them.
  let pinchAllowed = false;

  let nextInvokeId = 1;
  const pendingInvokes = new Map();
  const channelListeners = new Map();

  // C# calls this through Runtime.evaluate in this world's context.
  Object.defineProperty(globalThis, '__riftwayDeliver', {
    value: (message) => {
      if (message.t === 'reply') {
        const pending = pendingInvokes.get(message.id);
        if (!pending) return;
        pendingInvokes.delete(message.id);
        if (message.ok) pending.resolve(message.value);
        else pending.reject(new Error(message.error));
      } else if (message.t === 'frame') {
        frameToken = message.token;
        zoomLevel = message.zoomLevel;
        pinchAllowed = message.pinch;
      } else if (message.t === 'input') {
        inputReporting = message.on;
      } else if (message.t === 'zoom') {
        zoomLevel = message.level;
      } else if (message.t === 'pinch') {
        pinchAllowed = message.allowed;
      } else if (message.t === 'port-msg') {
        bridged.get(message.id)?.postMessage(message.data, (message.ports ?? []).map(bridge));
      } else if (message.t === 'port-close') {
        const port = bridged.get(message.id);
        bridged.delete(message.id);
        port?.close();
      } else if (message.t === 'msg') {
        const event = { sender: ipcRenderer, ports: (message.ports ?? []).map(bridge) };
        for (const listener of [...(channelListeners.get(message.ch) ?? [])]) listener(event, ...message.args);
      }
    },
  });

  const ipcRenderer = Object.freeze({
    invoke(channel, ...args) {
      const id = nextInvokeId++;
      return new Promise((resolve, reject) => {
        pendingInvokes.set(id, { resolve, reject });
        post(JSON.stringify({ t: 'invoke', id, ch: String(channel), args }));
      });
    },
    // Electron's sendSync: a synchronous XHR to Riftway's private scheme, which answers once a listener sets returnValue.
    // The secret, registered when this world started, is what tells the main process which document is asking.
    sendSync(channel, ...args) {
      const xhr = new XMLHttpRequest();
      xhr.open('POST', 'riftway-ipc://sync/', false);
      xhr.setRequestHeader('Content-Type', 'text/plain');
      xhr.send(JSON.stringify({ secret: syncSecret, ch: String(channel), args }));
      const reply = JSON.parse(xhr.responseText);
      return 'error' in reply ? reply : reply.value;
    },
    send(channel, ...args) {
      post(JSON.stringify({ t: 'send', ch: String(channel), args }));
    },
    postMessage(channel, message, transfer = []) {
      post(JSON.stringify({ t: 'post', ch: String(channel), args: [message], ports: transfer.map(adopt) }));
    },
    on(channel, listener) {
      if (!channelListeners.has(channel)) channelListeners.set(channel, new Set());
      channelListeners.get(channel).add(listener);
      return ipcRenderer;
    },
    // A once wrapper remembers its listener, so removeListener(channel, listener) also removes it.
    once(channel, listener) {
      const wrapper = (...args) => {
        ipcRenderer.removeListener(channel, wrapper);
        listener(...args);
      };
      wrapper.listener = listener;
      return ipcRenderer.on(channel, wrapper);
    },
    removeListener(channel, listener) {
      const listeners = channelListeners.get(channel);
      if (!listeners) return ipcRenderer;
      for (const registered of [...listeners]) {
        if (registered === listener || registered.listener === listener) {
          listeners.delete(registered);
          break;
        }
      }
      return ipcRenderer;
    },
    off(channel, listener) {
      return ipcRenderer.removeListener(channel, listener);
    },
    removeAllListeners(channel) {
      if (channel === undefined) channelListeners.clear();
      else channelListeners.delete(channel);
      return ipcRenderer;
    },
  });

/*@bridge*/
  const contextLink = bridgeEnd('riftway-bridge-to-isolated', 'riftway-bridge-to-main', {});
  const roundTrip = (message) => {
    const callId = Math.random();
    contextLink.send({ ...message, callId });
    const result = contextLink.results.get(callId);
    contextLink.results.delete(callId);
    if (!result) throw new Error('The main world did not answer the context bridge');
    if (!result.ok) throw result.value;
    return result.value;
  };

  // Electron's contextBridge: functions anywhere in the API are proxied and return synchronously; other values are
  // copied and frozen.
  const contextBridge = Object.freeze({
    exposeInMainWorld(key, api) {
      if (typeof key !== 'string') throw new TypeError('Error processing argument at index 0, conversion failure from ' + key);
      roundTrip({ op: 'expose', key, value: api });
    },
    executeInMainWorld({ func, args = [] } = {}) {
      if (typeof func !== 'function') throw new TypeError('Error processing argument at index 0, conversion failure from ' + func);
      return roundTrip({ op: 'exec', source: String(func), args });
    },
  });

  // CEF gives a page's V8 no path on a File, so it is uploaded to Riftway's scheme, where the main process reads the
  // file element Chromium sends for an OS-backed File; the secret is a form field to keep it out of console errors.
  // A refusal (403) means this document's registration never arrived, so later calls skip the 2 s the host waits for it.
  let filePathRefused = false;
  const webUtils = Object.freeze({
    getPathForFile(file) {
      if (Object.prototype.toString.call(file) !== '[object File]') throw new TypeError('getPathForFile expected to receive a File object but one was not provided');
      if (filePathRefused) return '';
      const form = new FormData();
      form.append('secret', syncSecret);
      form.append('file', file);
      const xhr = new XMLHttpRequest();
      xhr.open('POST', 'riftway-ipc://sync/file-path', false);
      try { xhr.send(form); } catch { return ''; }
      if (xhr.status === 403) filePathRefused = true;
      return xhr.status === 200 ? JSON.parse(xhr.responseText).path : '';
    },
  });

  const webFrameCall = (op, data) => new Promise((resolve, reject) => {
    const id = nextInvokeId++;
    pendingInvokes.set(id, { resolve, reject });
    post(JSON.stringify({ t: 'wf', id, op, ch: '', args: [], ...data }));
  });
  let nextCssKey = 0;
  const cssKeys = new Map();
  // Electron's renderer webFrame, for this frame; the work happens in the main process over DevTools.
  const webFrame = Object.freeze({
    setZoomFactor(factor) {
      if (!(factor > 0)) throw new Error('factor must be greater than 0.0');
      webFrame.setZoomLevel(Math.log(factor) / Math.log(1.2));
    },
    getZoomFactor: () => Math.pow(1.2, zoomLevel),
    setZoomLevel(level) {
      zoomLevel = Number(level);
      webFrameCall('zoomLevel', { value: zoomLevel });
    },
    getZoomLevel: () => zoomLevel,
    setVisualZoomLevelLimits(minimumLevel, maximumLevel) {
      webFrameCall('visualZoom', { min: Number(minimumLevel), max: Number(maximumLevel) }).catch(() => {});
    },
    insertCSS(css, options = {}) {
      const key = String(++nextCssKey);
      const created = webFrameCall('insertCSS', { css: String(css), origin: options.cssOrigin ?? 'author' });
      created.catch(() => {});
      cssKeys.set(key, created);
      return key;
    },
    removeInsertedCSS(key) {
      const created = cssKeys.get(key);
      if (!created) return;
      cssKeys.delete(key);
      created.then((sheet) => webFrameCall('removeCSS', { key: sheet }), () => {});
    },
    insertText(text) {
      webFrameCall('insertText', { text: String(text) });
    },
    executeJavaScript(code, userGesture = false, callback) {
      const result = webFrameCall('exec', { code: String(code), userGesture: !!userGesture });
      if (typeof callback === 'function') result.then((value) => callback(value, null), (error) => callback(null, error));
      return result;
    },
    executeJavaScriptInIsolatedWorld(worldId, scripts, userGesture = false, callback) {
      const result = webFrameCall('execIsolated', {
        worldId: Number(worldId), userGesture: !!userGesture,
        scripts: scripts.map((s) => ({ code: String(s.code), url: s.url === undefined ? undefined : String(s.url) })),
      });
      if (typeof callback === 'function') result.then((value) => callback(value, null), (error) => callback(null, error));
      return result;
    },
    get frameToken() { return frameToken; },
  });

  Object.defineProperty(globalThis, 'riftway', { value: Object.freeze({ ipcRenderer, contextBridge, webFrame, webUtils }) });
})();
