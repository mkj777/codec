// The part of the browser DOM that a Preact or React style renderer needs, on top of the native document.
(() => {
  "use strict";
  const host = globalThis.__host;
  delete globalThis.__host;
  const SVG = "http://www.w3.org/2000/svg";
  const HTML = "http://www.w3.org/1999/xhtml";
  const nodes = new Map();
  let detached = new Set();
  let sweeping = false;

  class EventTarget {
    addEventListener(type, listener, options) {
      if (!listener) return;
      const capture = typeof options === "object" ? !!options?.capture : !!options;
      const once = typeof options === "object" && !!options?.once;
      const all = (this.$listeners ??= new Map());
      const list = all.get(type) ?? [];
      if (list.some((l) => l.listener === listener && l.capture === capture)) return;
      all.set(type, [...list, { listener, capture, once }]);
      host.listen(type, 1);
    }
    removeEventListener(type, listener, options) {
      const capture = typeof options === "object" ? !!options?.capture : !!options;
      const list = this.$listeners?.get(type);
      const kept = list?.filter((l) => l.listener !== listener || l.capture !== capture);
      if (!list || kept.length === list.length) return;
      this.$listeners.set(type, kept);
      host.listen(type, -1);
    }
    dispatchEvent(event) {
      return deliver(this, event);
    }
  }

  function run(target, event, phase) {
    const list = target.$listeners?.get(event.type);
    if (!list) return;
    event.currentTarget = target;
    for (const entry of list) {
      if (phase !== 2 && entry.capture !== (phase === 1)) continue;
      if (entry.once) target.removeEventListener(event.type, entry.listener, entry.capture);
      try {
        if (typeof entry.listener === "function") entry.listener.call(target, event);
        else entry.listener.handleEvent(event);
      } catch (error) {
        console.error(error);
      }
      if (event.$halted) return;
    }
  }

  function deliver(target, event) {
    event.target ??= target;
    const path = [];
    for (let n = target.parentNode; n; n = n.parentNode) path.push(n);
    if (target !== document && target !== globalThis) path.push(document);
    if (target !== globalThis) path.push(globalThis);
    for (let i = path.length - 1; i >= 0 && !event.$stopped; i--) run(path[i], event, 1);
    if (!event.$stopped) run(target, event, 2);
    if (event.bubbles) for (let i = 0; i < path.length && !event.$stopped; i++) run(path[i], event, 3);
    event.currentTarget = null;
    return !event.defaultPrevented;
  }

  class Event {
    constructor(type, init) {
      this.type = type;
      this.bubbles = false;
      this.cancelable = false;
      this.defaultPrevented = false;
      this.timeStamp = host.now();
      if (init) Object.assign(this, init);
    }
    preventDefault() {
      if (this.cancelable) this.defaultPrevented = true;
    }
    stopPropagation() {
      this.$stopped = true;
    }
    stopImmediatePropagation() {
      this.$stopped = this.$halted = true;
    }
  }
  class CustomEvent extends Event {}

  // Native nodes are freed once nothing has put them back by the end of the turn.
  function sweep() {
    sweeping = false;
    const gone = detached;
    detached = new Set();
    for (const node of gone) {
      if (node.parentNode) continue;
      forget(node);
      host.drop(node.$);
    }
  }
  function forget(node) {
    nodes.delete(node.$);
    if (node.$listeners) for (const [type, list] of node.$listeners) if (list.length) host.listen(type, -list.length);
    node.$listeners = undefined;
    for (let c = node.firstChild; c; c = c.nextSibling) forget(c);
  }

  class Node extends EventTarget {
    constructor(id, nodeType) {
      super();
      this.$ = id;
      this.nodeType = nodeType;
      this.parentNode = this.firstChild = this.lastChild = this.nextSibling = this.previousSibling = null;
      nodes.set(id, this);
    }
    get ownerDocument() {
      return document;
    }
    get parentElement() {
      return this.parentNode;
    }
    get childNodes() {
      const list = [];
      for (let c = this.firstChild; c; c = c.nextSibling) list.push(c);
      return list;
    }
    get isConnected() {
      let n = this;
      while (n.parentNode) n = n.parentNode;
      return n === document.documentElement;
    }
    contains(other) {
      for (let n = other; n; n = n.parentNode) if (n === this) return true;
      return false;
    }
    $unlink() {
      const parent = this.parentNode;
      if (!parent) return;
      if (this.previousSibling) this.previousSibling.nextSibling = this.nextSibling;
      else parent.firstChild = this.nextSibling;
      if (this.nextSibling) this.nextSibling.previousSibling = this.previousSibling;
      else parent.lastChild = this.previousSibling;
      this.parentNode = this.nextSibling = this.previousSibling = null;
    }
    insertBefore(child, before) {
      if (child === before) return child;
      child.$unlink();
      child.parentNode = this;
      child.nextSibling = before ?? null;
      child.previousSibling = before ? before.previousSibling : this.lastChild;
      if (child.previousSibling) child.previousSibling.nextSibling = child;
      else this.firstChild = child;
      if (before) before.previousSibling = child;
      else this.lastChild = child;
      host.insert(this.$, child.$, before ? before.$ : 0);
      return child;
    }
    appendChild(child) {
      return this.insertBefore(child, null);
    }
    append(...children) {
      for (const c of children) this.appendChild(typeof c === "object" ? c : document.createTextNode(c));
    }
    removeChild(child) {
      child.$unlink();
      host.remove(child.$);
      detached.add(child);
      if (!sweeping) {
        sweeping = true;
        queueMicrotask(sweep);
      }
      return child;
    }
    remove() {
      this.parentNode?.removeChild(this);
    }
    replaceChildren(...children) {
      while (this.firstChild) this.removeChild(this.firstChild);
      this.append(...children);
    }
    get textContent() {
      let text = "";
      for (let c = this.firstChild; c; c = c.nextSibling) text += c.textContent;
      return text;
    }
    set textContent(value) {
      this.replaceChildren(...(value == null || value === "" ? [] : [document.createTextNode(value)]));
    }
  }

  class Text extends Node {
    constructor(value) {
      super(host.text(value), 3);
      this.$data = value;
    }
    get data() {
      return this.$data;
    }
    set data(value) {
      this.$data = String(value);
      host.setText(this.$, this.$data);
    }
    get nodeValue() {
      return this.$data;
    }
    get textContent() {
      return this.$data;
    }
    set textContent(value) {
      this.data = value;
    }
  }

  const kebab = (name) => (name.startsWith("--") ? name : name.replace(/[A-Z]/g, (c) => "-" + c.toLowerCase()));
  const styleOf = (element) =>
    new Proxy(
      {
        setProperty(name, value) {
          if (value == null || value === "") host.dropStyle(element.$, name);
          else host.setStyle(element.$, name, String(value));
        },
        removeProperty(name) {
          host.dropStyle(element.$, name);
        },
      },
      {
        set(target, name, value) {
          if (name === "cssText") element.setAttribute("style", value);
          else target.setProperty(name === "cssFloat" ? "float" : kebab(name), value);
          return true;
        },
      },
    );

  class Element extends Node {
    constructor(id, name, namespace) {
      super(id, 1);
      this.localName = name;
      this.namespaceURI = namespace;
      this.$attributes = new Map();
    }
    get tagName() {
      return this.namespaceURI === HTML ? this.localName.toUpperCase() : this.localName;
    }
    get nodeName() {
      return this.tagName;
    }
    get attributes() {
      return [...this.$attributes].map(([name, value]) => ({ name, value }));
    }
    get children() {
      return this.childNodes.filter((n) => n.nodeType === 1);
    }
    get firstElementChild() {
      return this.children[0] ?? null;
    }
    getAttribute(name) {
      return this.$attributes.get(name) ?? null;
    }
    hasAttribute(name) {
      return this.$attributes.has(name);
    }
    setAttribute(name, value) {
      value = value === true ? "" : String(value);
      if (this.$attributes.get(name) === value) return;
      this.$attributes.set(name, value);
      host.setAttribute(this.$, name, value);
    }
    removeAttribute(name) {
      if (this.$attributes.delete(name)) host.dropAttribute(this.$, name);
    }
    toggleAttribute(name, on = !this.hasAttribute(name)) {
      if (on) this.setAttribute(name, "");
      else this.removeAttribute(name);
      return on;
    }
    get id() {
      return this.getAttribute("id") ?? "";
    }
    set id(value) {
      this.setAttribute("id", value);
    }
    get className() {
      return this.getAttribute("class") ?? "";
    }
    set className(value) {
      this.setAttribute("class", value);
    }
    get classList() {
      const read = () => this.className.split(/\s+/).filter(Boolean);
      const write = (list) => (this.className = list.join(" "));
      return {
        contains: (name) => read().includes(name),
        add: (...names) => write([...new Set([...read(), ...names])]),
        remove: (...names) => write(read().filter((n) => !names.includes(n))),
        toggle: (name, on = !read().includes(name)) => {
          write(on ? [...new Set([...read(), name])] : read().filter((n) => n !== name));
          return on;
        },
      };
    }
    get style() {
      return (this.$style ??= styleOf(this));
    }
    set style(value) {
      this.setAttribute("style", value);
    }
    get dataset() {
      const element = this;
      return (this.$dataset ??= new Proxy(
        {},
        {
          get: (_, name) => element.$attributes.get("data-" + kebab(name)),
          set: (_, name, value) => (element.setAttribute("data-" + kebab(name), value), true),
          deleteProperty: (_, name) => (element.removeAttribute("data-" + kebab(name)), true),
        },
      ));
    }
    set innerHTML(html) {
      this.replaceChildren();
      host.setHtml(this.$, String(html));
    }
    closest(selector) {
      for (let n = this; n; n = n.parentNode) if (matches(n, selector)) return n;
      return null;
    }
    getBoundingClientRect() {
      const [x, y, width, height] = host.rect(this.$);
      return { x, y, width, height, left: x, top: y, right: x + width, bottom: y + height };
    }
    get offsetWidth() {
      return Math.round(host.rect(this.$)[2]);
    }
    get offsetHeight() {
      return Math.round(host.rect(this.$)[3]);
    }
    get clientWidth() {
      return host.scroller(this.$)[4];
    }
    get clientHeight() {
      return host.scroller(this.$)[5];
    }
    get scrollLeft() {
      return host.scroller(this.$)[0];
    }
    set scrollLeft(value) {
      host.scrollTo(this.$, value, this.scrollTop, false);
    }
    get scrollTop() {
      return host.scroller(this.$)[1];
    }
    set scrollTop(value) {
      host.scrollTo(this.$, this.scrollLeft, value, false);
    }
    get scrollWidth() {
      return host.scroller(this.$)[2];
    }
    get scrollHeight() {
      return host.scroller(this.$)[3];
    }
    scrollTo(x, y) {
      const o = typeof x === "object" ? x : { left: x, top: y };
      host.scrollTo(this.$, o.left ?? this.scrollLeft, o.top ?? this.scrollTop, o.behavior === "smooth");
    }
    scrollBy(x, y) {
      const o = typeof x === "object" ? x : { left: x, top: y };
      this.scrollTo({ ...o, left: this.scrollLeft + (o.left ?? 0), top: this.scrollTop + (o.top ?? 0) });
    }
    focus() {
      host.focus(this.$);
    }
    click() {
      this.dispatchEvent(Object.assign(new Event("click"), { bubbles: true, cancelable: true, button: 0 }));
    }
    blur() {
      if (document.activeElement === this) host.focus(0);
    }
  }

  class SVGElement extends Element {}
  class HTMLElement extends Element {
    setAttribute(name, value) {
      super.setAttribute(name.toLowerCase(), value);
    }
    removeAttribute(name) {
      super.removeAttribute(name.toLowerCase());
    }
  }
  class HTMLInputElement extends HTMLElement {
    get value() {
      return this.$value ?? this.getAttribute("value") ?? "";
    }
    set value(value) {
      value = value == null ? "" : String(value);
      if (value === this.value) return;
      this.$value = value;
      host.setAttribute(this.$, "value", value);
    }
    get checked() {
      return this.hasAttribute("checked");
    }
    set checked(on) {
      this.toggleAttribute("checked", !!on);
    }
  }
  // Pictures and videos are decoded off the main thread and only live on the graphics card.
  class HTMLSourceElement extends HTMLElement {
    setAttribute(name, value) {
      super.setAttribute(name === "src" ? "data-src" : name, value);
    }
    removeAttribute(name) {
      super.removeAttribute(name === "src" ? "data-src" : name);
    }
  }
  class HTMLVideoElement extends HTMLSourceElement {
    play() {
      host.video(this.$, "play", 0);
      return Promise.resolve();
    }
    pause() {
      host.video(this.$, "pause", 0);
    }
    get paused() {
      return !host.video(this.$, "playing", 0);
    }
    get duration() {
      return host.video(this.$, "length", 0);
    }
    get currentTime() {
      return host.video(this.$, "time", 0);
    }
    set currentTime(seconds) {
      host.video(this.$, "seek", seconds);
    }
  }

  // One compound selector at most: tag, #id, .class and [attribute="value"].
  function matches(element, selector) {
    return selector.split(",").some((part) =>
      (part.trim().match(/[#.]?[\w-]+|\[[^\]]+\]/g) ?? []).every((token) => {
        if (token[0] === "#") return element.id === token.slice(1);
        if (token[0] === ".") return element.classList.contains(token.slice(1));
        if (token[0] !== "[") return element.localName === token;
        const [, name, value] = token.match(/^\[([\w-]+)(?:=["']?([^"']*)["']?)?\]$/) ?? [];
        return value === undefined ? element.hasAttribute(name) : element.getAttribute(name) === value;
      }),
    );
  }
  function* descend(root) {
    for (let c = root.firstChild; c; c = c.nextSibling) {
      if (c.nodeType !== 1) continue;
      yield c;
      yield* descend(c);
    }
  }
  const queryAll = (root, selector) => [...descend(root)].filter((e) => matches(e, selector));
  Element.prototype.matches = function (selector) {
    return matches(this, selector);
  };
  Element.prototype.querySelectorAll = function (selector) {
    return queryAll(this, selector);
  };
  Element.prototype.querySelector = function (selector) {
    return queryAll(this, selector)[0] ?? null;
  };

  const kinds = { input: HTMLInputElement, textarea: HTMLInputElement, img: HTMLSourceElement, video: HTMLVideoElement };
  const listenable = EventTarget.prototype;
  const document = Object.assign(new EventTarget(), {
    nodeType: 9,
    readyState: "complete",
    visibilityState: "visible",
    hidden: false,
    createElement: (name) => new (kinds[name] ?? HTMLElement)(host.element(name, false), name, HTML),
    createElementNS: (ns, name) =>
      ns === SVG ? new SVGElement(host.element(name, true), name, SVG) : document.createElement(name),
    createTextNode: (value) => new Text(String(value)),
    getElementById: (id) => [...descend(document.documentElement)].find((e) => e.id === id) ?? null,
    querySelector: (selector) => queryAll(document, selector)[0] ?? null,
    querySelectorAll: (selector) => queryAll(document, selector),
  });
  Object.defineProperties(document, {
    activeElement: {
      get: () => {
        const focused = nodes.get(host.focused());
        return !focused || focused === document.documentElement ? document.body : focused;
      },
    },
    title: { set: (value) => host.setTitle(String(value)) },
  });

  const timers = new Map();
  let nextTimer = 1;
  const timer = (callback, delay, args, repeat) => {
    const id = nextTimer++;
    delay = Math.max(0, +delay || 0);
    timers.set(id, { callback, args, repeat: repeat ? Math.max(1, delay) : 0 });
    host.timer(id, delay);
    return id;
  };
  let frames = new Map();
  let nextFrame = 1;

  const observers = new Map();
  class ResizeObserver {
    constructor(callback) {
      this.$callback = callback;
      this.$targets = new Set();
    }
    observe(target) {
      this.$targets.add(target);
      const watching = observers.get(target.$) ?? new Set();
      watching.add(this);
      observers.set(target.$, watching);
      host.observeResize(target.$, true);
      host.listen("resize", 1);
    }
    unobserve(target) {
      this.$targets.delete(target);
      const watching = observers.get(target.$);
      if (!watching?.delete(this)) return;
      host.listen("resize", -1);
      if (watching.size === 0) {
        observers.delete(target.$);
        if (nodes.has(target.$)) host.observeResize(target.$, false);
      }
    }
    disconnect() {
      for (const target of [...this.$targets]) this.unobserve(target);
    }
  }

  const print = (level) => (...parts) =>
    host.log(
      level,
      parts
        .map((p) => (p instanceof Error ? `${p}\n${p.stack}` : typeof p === "string" ? p : (JSON.stringify(p) ?? String(p))))
        .join(" "),
    );

  Object.assign(globalThis, {
    window: globalThis,
    self: globalThis,
    document,
    Node,
    Element,
    HTMLElement,
    SVGElement,
    HTMLInputElement,
    Event,
    CustomEvent,
    EventTarget,
    ResizeObserver,
    console: { log: print(0), info: print(0), debug: print(0), warn: print(1), error: print(2) },
    performance: { now: () => host.now() },
    navigator: { userAgent: "codec-shell", platform: "Win32" },
    addEventListener: (...args) => listenable.addEventListener.apply(globalThis, args),
    removeEventListener: (...args) => listenable.removeEventListener.apply(globalThis, args),
    dispatchEvent: (event) => deliver(globalThis, event),
    setTimeout: (callback, delay, ...args) => timer(callback, delay, args, false),
    setInterval: (callback, delay, ...args) => timer(callback, delay, args, true),
    clearTimeout: (id) => void timers.delete(id),
    clearInterval: (id) => void timers.delete(id),
    requestAnimationFrame: (callback) => {
      const id = nextFrame++;
      frames.set(id, callback);
      host.requestFrame();
      return id;
    },
    cancelAnimationFrame: (id) => void frames.delete(id),
    queueMicrotask: (callback) => void Promise.resolve().then(callback),
    native: { invoke: (name, value) => host.invoke(name, value === undefined ? "" : JSON.stringify(value)) },
  });
  Object.defineProperties(globalThis, {
    innerWidth: { get: () => host.viewport()[0] },
    innerHeight: { get: () => host.viewport()[1] },
    devicePixelRatio: { get: () => host.viewport()[2] },
  });

  const attempt = (callback, ...args) => {
    try {
      callback(...args);
    } catch (error) {
      console.error(error);
    }
  };

  return {
    adopt(html, head, body, root) {
      document.documentElement = new HTMLElement(html, "html", HTML);
      document.head = new HTMLElement(head, "head", HTML);
      document.body = new HTMLElement(body, "body", HTML);
      const app = new HTMLElement(root, "div", HTML);
      app.$attributes.set("id", "root");
      const link = (parent, child) => {
        child.parentNode = parent;
        child.previousSibling = parent.lastChild;
        if (parent.lastChild) parent.lastChild.nextSibling = child;
        else parent.firstChild = child;
        parent.lastChild = child;
      };
      link(document.documentElement, document.head);
      link(document.documentElement, document.body);
      link(document.body, app);
      document.firstChild = document.documentElement;
    },
    dispatch(type, id, bubbles, cancelable, data) {
      if (type === "resize" && observers.has(id)) {
        const target = nodes.get(id);
        const entry = { target, contentRect: { width: data.width, height: data.height } };
        for (const observer of [...observers.get(id)]) attempt(observer.$callback, [entry], observer);
        return true;
      }
      const target = id === 0 ? globalThis : nodes.get(id);
      if (!target) return true;
      if (type === "input" || type === "change") target.$value = data.value;
      return deliver(target, Object.assign(new Event(type), { bubbles, cancelable }, data));
    },
    timer(id) {
      const entry = timers.get(id);
      if (!entry) return;
      if (entry.repeat) host.timer(id, entry.repeat);
      else timers.delete(id);
      attempt(entry.callback, ...entry.args);
    },
    frame(now) {
      const due = frames;
      frames = new Map();
      for (const callback of due.values()) attempt(callback, now);
    },
  };
})();
