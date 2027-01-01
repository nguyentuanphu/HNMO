import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import esbuild from 'esbuild';
import * as THREE from 'three';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(__dirname, '..');
const srcRoot = path.join(webRoot, 'src');
const dataRoots = [
  path.resolve(webRoot, 'public/data'),
  path.resolve(webRoot, '../../client/src/bin/Data'),
];
const threeModuleUrl = pathToFileURL(path.join(webRoot, 'node_modules/three/build/three.module.js')).href;

const tempDir = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-web-cov286-'));
let compileNonce = 0;

test.after(() => {
  fs.rmSync(tempDir, { recursive: true, force: true });
});

function findDataFile(root, relative) {
  let current = root;
  for (const part of relative.split('/').filter(Boolean)) {
    if (!fs.existsSync(current)) return null;
    const match = fs.readdirSync(current).find((entry) => entry.toLowerCase() === part.toLowerCase());
    if (!match) return null;
    current = path.join(current, match);
  }
  return current;
}

function makeDataFetch() {
  return async (input) => {
    const rawUrl = typeof input === 'string' ? input : input.url;
    const { pathname } = new URL(rawUrl, 'http://localhost');
    if (pathname.startsWith('/data/')) {
      const file = dataRoots.map((root) => findDataFile(root, pathname.slice('/data/'.length))).find(Boolean);
      if (file) return new Response(fs.readFileSync(file));
    }
    return new Response('Not found', { status: 404 });
  };
}

/**
 * Compiles a real TypeScript module under client/web/src in memory with esbuild,
 * optionally transforming its source or overriding imported modules in memory.
 */
async function compileSrcModule(relPath, { transform, overrides } = {}) {
  const absEntry = path.resolve(srcRoot, relPath);
  const rawSource = fs.readFileSync(absEntry, 'utf8');
  const contents = transform ? transform(rawSource) : rawSource;

  const tsResolverPlugin = {
    name: 'hnmo-src-resolver',
    setup(build) {
      build.onResolve({ filter: /^three$/ }, () => ({
        path: threeModuleUrl,
        external: true,
      }));
      build.onResolve({ filter: /\.js$/ }, (args) => {
        if (!args.path.startsWith('.')) return null;
        const baseDir = args.importer && !args.importer.startsWith('<')
          ? path.dirname(args.importer)
          : path.dirname(absEntry);
        const candidateTs = path.resolve(baseDir, args.path.replace(/\.js$/, '.ts'));
        if (overrides?.has(candidateTs)) {
          return { path: candidateTs, namespace: 'hnmo-virtual' };
        }
        if (fs.existsSync(candidateTs)) {
          return { path: candidateTs };
        }
        return null;
      });
      build.onLoad({ filter: /.*/, namespace: 'hnmo-virtual' }, (args) => ({
        contents: overrides.get(args.path),
        loader: 'ts',
        resolveDir: path.dirname(args.path),
      }));
    },
  };

  const result = await esbuild.build({
    stdin: {
      contents,
      resolveDir: path.dirname(absEntry),
      loader: 'ts',
    },
    bundle: true,
    format: 'esm',
    platform: 'node',
    target: 'es2022',
    write: false,
    plugins: [tsResolverPlugin],
    logLevel: 'silent',
  });

  const outPath = path.join(tempDir, `mod-${++compileNonce}.mjs`);
  fs.writeFileSync(outPath, result.outputFiles[0].text, 'utf8');
  return import(`${pathToFileURL(outPath).href}?n=${compileNonce}`);
}

/** Lightweight DOM & browser global sandbox for unit testing real UI/page modules. */
function createDomSandbox({ autoCreateIds = false, search = '', hash = '', pathname = '/index.html' } = {}) {
  const byId = new Map();
  const storageMap = new Map();
  const sessionMap = new Map();

  class FakeClassList {
    constructor(el) { this.el = el; this.set = new Set(); }
    _syncFromString(str) {
      this.set = new Set(String(str || '').split(/\s+/).filter(Boolean));
    }
    _syncToString() {
      this.el._className = [...this.set].join(' ');
      if (this.el._className) this.el._attrs.set('class', this.el._className);
      else this.el._attrs.delete('class');
    }
    add(...names) { for (const n of names) if (n) this.set.add(n); this._syncToString(); }
    remove(...names) { for (const n of names) this.set.delete(n); this._syncToString(); }
    toggle(name, force) {
      const has = this.set.has(name);
      const next = force !== undefined ? Boolean(force) : !has;
      if (next) this.set.add(name);
      else this.set.delete(name);
      this._syncToString();
      return next;
    }
    contains(name) { return this.set.has(name); }
  }

  function matchSimpleSelector(el, sel) {
    const trimmed = sel.trim();
    if (!trimmed) return false;
    let rest = trimmed;
    const tagMatch = /^([a-zA-Z0-9_-]+)/.exec(rest);
    if (tagMatch) {
      if (el.tagName !== tagMatch[1].toUpperCase()) return false;
      rest = rest.slice(tagMatch[0].length);
    }
    while (rest.length > 0) {
      if (rest[0] === '#') {
        const m = /^#([a-zA-Z0-9_-]+)/.exec(rest);
        if (!m || el.id !== m[1]) return false;
        rest = rest.slice(m[0].length);
      } else if (rest[0] === '.') {
        const m = /^\.([a-zA-Z0-9_-]+)/.exec(rest);
        if (!m || !el.classList.contains(m[1])) return false;
        rest = rest.slice(m[0].length);
      } else if (rest[0] === '[') {
        const m = /^\[([a-zA-Z0-9_-]+)(?:([$^*]?=)(?:"([^"]*)"|'([^']*)'|([^\]]*)))?\]/.exec(rest);
        if (!m) return false;
        const attrName = m[1];
        const op = m[2];
        const expected = m[3] ?? m[4] ?? m[5];
        const actual = el.getAttribute(attrName);
        if (actual === null) return false;
        if (op === '=' && actual !== expected) return false;
        if (op === '$=' && !actual.endsWith(expected)) return false;
        if (op === '^=' && !actual.startsWith(expected)) return false;
        if (op === '*=' && !actual.includes(expected)) return false;
        rest = rest.slice(m[0].length);
      } else if (rest.startsWith(':has(')) {
        const m = /^:has\(([^)]+)\)/.exec(rest);
        if (!m || !el.querySelector(m[1])) return false;
        rest = rest.slice(m[0].length);
      } else if (rest.startsWith(':not(')) {
        const m = /^:not\(([^)]+)\)/.exec(rest);
        if (!m || matchSimpleSelector(el, m[1])) return false;
        rest = rest.slice(m[0].length);
      } else if (rest.startsWith(':only-child')) {
        if (!el.parentElement || el.parentElement.children.length !== 1) return false;
        rest = rest.slice(':only-child'.length);
      } else {
        return false;
      }
    }
    return true;
  }

  function matchSelector(el, selector) {
    return selector.split(',').some((part) => {
      const tokens = part.trim().replace(/\s*>\s*/g, ' > ').split(/\s+/).filter(Boolean);
      if (tokens.length === 0) return false;
      if (!matchSimpleSelector(el, tokens[tokens.length - 1])) return false;
      let cur = el.parentElement;
      for (let i = tokens.length - 2; i >= 0; i--) {
        if (tokens[i] === '>') {
          const parentSel = tokens[--i];
          if (!cur || !matchSimpleSelector(cur, parentSel)) return false;
          cur = cur.parentElement;
        } else {
          while (cur && !matchSimpleSelector(cur, tokens[i])) cur = cur.parentElement;
          if (!cur) return false;
          cur = cur.parentElement;
        }
      }
      return true;
    });
  }

  class FakeElement {
    constructor(tagName) {
      this.tagName = String(tagName).toUpperCase();
      this.nodeType = 1;
      this._id = '';
      this._className = '';
      this.classList = new FakeClassList(this);
      this._attrs = new Map();
      this.dataset = new Proxy({}, {
        get: (_, prop) => {
          const attr = `data-${String(prop).replace(/[A-Z]/g, (c) => `-${c.toLowerCase()}`)}`;
          return this._attrs.get(attr);
        },
        set: (_, prop, value) => {
          const attr = `data-${String(prop).replace(/[A-Z]/g, (c) => `-${c.toLowerCase()}`)}`;
          this._attrs.set(attr, String(value));
          return true;
        },
        deleteProperty: (_, prop) => {
          const attr = `data-${String(prop).replace(/[A-Z]/g, (c) => `-${c.toLowerCase()}`)}`;
          this._attrs.delete(attr);
          return true;
        },
      });
      const styleProps = new Map();
      this.style = new Proxy({
        _props: styleProps,
        setProperty: (k, v) => { styleProps.set(k, String(v)); },
        removeProperty: (k) => { styleProps.delete(k); },
        getPropertyValue: (k) => styleProps.get(k) ?? '',
        get cssText() { return [...styleProps.entries()].map(([k, v]) => `${k}:${v}`).join(';'); },
        set cssText(val) {
          styleProps.clear();
          for (const entry of String(val ?? '').split(';')) {
            const idx = entry.indexOf(':');
            if (idx > 0) styleProps.set(entry.slice(0, idx).trim(), entry.slice(idx + 1).trim());
          }
        },
      }, {
        get(target, prop) {
          if (prop in target) return target[prop];
          const cssKey = String(prop).replace(/[A-Z]/g, (c) => `-${c.toLowerCase()}`);
          return styleProps.get(cssKey) ?? styleProps.get(String(prop)) ?? '';
        },
        set(target, prop, value) {
          if (prop === 'cssText') { target.cssText = value; return true; }
          const cssKey = String(prop).replace(/[A-Z]/g, (c) => `-${c.toLowerCase()}`);
          styleProps.set(cssKey, String(value));
          styleProps.set(String(prop), String(value));
          return true;
        },
      });
      this.children = [];
      this.childNodes = this.children;
      this.parentElement = null;
      this.parentNode = null;
      this.listeners = new Map();
      this._text = '';
      this._innerHTML = '';
      this.value = '';
      this.type = '';
      this.name = '';
      this.placeholder = '';
      this.title = '';
      this.href = '';
      this.src = '';
      this.alt = '';
      this.min = '';
      this.max = '';
      this.width = 0;
      this.height = 0;
      this.maxLength = 524288;
      this.checked = false;
      this.disabled = false;
      this.readOnly = false;
      this.hidden = false;
      this.selected = false;
      this.focused = false;
      this.scrollTop = 0;
      this.scrollLeft = 0;
      this.clientWidth = 1280;
      this.clientHeight = 720;
      this.offsetWidth = 1280;
      this.offsetHeight = 720;
      this.elements = {
        namedItem: (name) => this.querySelector(`[name="${name}"]`) ?? this.querySelector(`#${name}`) ?? null,
      };
    }

    get attributes() {
      return [...this._attrs.entries()].map(([name, value]) => ({ name, value }));
    }

    get id() { return this._id; }
    set id(val) {
      if (this._id && byId.get(this._id) === this) byId.delete(this._id);
      this._id = String(val);
      this._attrs.set('id', this._id);
      if (this._id) byId.set(this._id, this);
    }

    get className() { return this._className; }
    set className(val) {
      this._className = String(val ?? '');
      this.classList._syncFromString(this._className);
      if (this._className) this._attrs.set('class', this._className);
      else this._attrs.delete('class');
    }

    get childElementCount() { return this.children.length; }
    get firstChild() { return this.children[0] ?? null; }
    get firstElementChild() { return this.children.find((c) => c.nodeType === 1) ?? null; }
    get nextElementSibling() {
      if (!this.parentElement) return null;
      const idx = this.parentElement.children.indexOf(this);
      if (idx < 0) return null;
      for (let i = idx + 1; i < this.parentElement.children.length; i++) {
        if (this.parentElement.children[i].nodeType === 1) return this.parentElement.children[i];
      }
      return null;
    }
    get options() { return this.querySelectorAll('option'); }

    get textContent() {
      if (this.children.length === 0) return this._text;
      return this._text + this.children.map((c) => c.textContent).join('');
    }
    set textContent(v) {
      this.children.length = 0;
      this._text = String(v ?? '');
    }

    get innerHTML() { return this._innerHTML; }
    set innerHTML(v) {
      this._innerHTML = String(v ?? '');
      this.children.length = 0;
      this._text = '';
    }

    setAttribute(name, value) {
      const k = String(name);
      const v = String(value);
      this._attrs.set(k, v);
      if (k === 'id') this.id = v;
      else if (k === 'class') this.className = v;
      else if (k === 'type') this.type = v;
      else if (k === 'name') this.name = v;
      else if (k === 'href') this.href = v;
      else if (k === 'src') this.src = v;
      else if (k === 'value') this.value = v;
      else if (k === 'min') this.min = v;
      else if (k === 'max') this.max = v;
      else if (k === 'disabled') this.disabled = true;
      else if (k === 'hidden') this.hidden = true;
      else if (k === 'checked') this.checked = true;
    }
    getAttribute(name) {
      const k = String(name);
      if (k === 'id' && this._id) return this._id;
      if (k === 'class' && this._className) return this._className;
      if (k === 'type' && this.type) return this.type;
      if (k === 'name' && this.name) return this.name;
      return this._attrs.has(k) ? this._attrs.get(k) : null;
    }
    hasAttribute(name) { return this.getAttribute(name) !== null; }
    removeAttribute(name) {
      const k = String(name);
      this._attrs.delete(k);
      if (k === 'src') this.src = '';
      if (k === 'disabled') this.disabled = false;
      if (k === 'hidden') this.hidden = false;
      if (k === 'checked') this.checked = false;
    }

    createTHead() {
      let thead = this.children.find((c) => c.tagName === 'THEAD');
      if (!thead) {
        thead = new FakeElement('thead');
        this.append(thead);
      }
      return thead;
    }
    createTBody() {
      let tbody = this.children.find((c) => c.tagName === 'TBODY');
      if (!tbody) {
        tbody = new FakeElement('tbody');
        this.append(tbody);
      }
      return tbody;
    }
    insertRow() {
      const tr = new FakeElement('tr');
      this.append(tr);
      return tr;
    }
    insertCell() {
      const td = new FakeElement('td');
      this.append(td);
      return td;
    }

    append(...nodes) {
      for (const n of nodes) {
        if (typeof n === 'string') {
          this._text += n;
        } else if (n) {
          n.parentElement = this;
          n.parentNode = this;
          this.children.push(n);
        }
      }
    }
    appendChild(node) { this.append(node); return node; }
    prepend(...nodes) {
      for (let i = nodes.length - 1; i >= 0; i--) {
        const n = nodes[i];
        if (typeof n === 'string') {
          this._text = n + this._text;
        } else if (n) {
          n.parentElement = this;
          n.parentNode = this;
          this.children.unshift(n);
        }
      }
    }
    replaceChildren(...nodes) {
      this.children.length = 0;
      this._text = '';
      this.append(...nodes);
    }
    replaceWith(...nodes) {
      if (!this.parentElement) return;
      const siblings = this.parentElement.children;
      const idx = siblings.indexOf(this);
      if (idx < 0) return;
      const wrapped = nodes.filter(Boolean).map((n) => {
        if (typeof n === 'string') return { nodeType: 3, textContent: n, children: [], parentElement: this.parentElement };
        n.parentElement = this.parentElement;
        n.parentNode = this.parentElement;
        return n;
      });
      siblings.splice(idx, 1, ...wrapped);
      this.parentElement = null;
      this.parentNode = null;
    }
    remove() {
      if (!this.parentElement) return;
      const idx = this.parentElement.children.indexOf(this);
      if (idx >= 0) this.parentElement.children.splice(idx, 1);
      this.parentElement = null;
      this.parentNode = null;
    }
    cloneNode(deep = false) {
      const copy = new FakeElement(this.tagName);
      for (const [k, v] of this._attrs.entries()) copy.setAttribute(k, v);
      copy._text = this._text;
      if (deep) {
        for (const child of this.children) {
          copy.append(child.cloneNode ? child.cloneNode(true) : { ...child });
        }
      }
      return copy;
    }
    contains(other) {
      if (other === this) return true;
      return this.children.some((c) => c.contains?.(other));
    }
    closest(selector) {
      let cur = this;
      while (cur) {
        if (matchSelector(cur, selector)) return cur;
        cur = cur.parentElement;
      }
      return null;
    }
    querySelectorAll(selector) {
      const out = [];
      const walk = (node) => {
        for (const child of node.children ?? []) {
          if (child.nodeType === 1 && matchSelector(child, selector)) out.push(child);
          walk(child);
        }
      };
      walk(this);
      return out;
    }
    querySelector(selector) { return this.querySelectorAll(selector)[0] ?? null; }
    addEventListener(type, fn) {
      const list = this.listeners.get(type) ?? [];
      list.push(fn);
      this.listeners.set(type, list);
    }
    removeEventListener(type, fn) {
      const list = this.listeners.get(type);
      if (!list) return;
      this.listeners.set(type, list.filter((f) => f !== fn));
    }
    dispatchEvent(event) {
      const ev = { target: this, currentTarget: this, preventDefault() {}, stopPropagation() {}, ...event };
      for (const fn of [...(this.listeners.get(ev.type) ?? [])]) fn(ev);
      if (ev.type === 'click' && typeof this.onclick === 'function') this.onclick(ev);
      return true;
    }
    click() { this.dispatchEvent({ type: 'click' }); }
    focus() { this.focused = true; doc.activeElement = this; }
    blur() { this.focused = false; if (doc.activeElement === this) doc.activeElement = doc.body; }
    getBoundingClientRect() { return { left: 0, top: 0, right: this.clientWidth, bottom: this.clientHeight, width: this.clientWidth, height: this.clientHeight }; }
    toBlob(cb) { cb(new Blob(['png'], { type: 'image/png' })); }
    toDataURL() { return 'data:image/png;base64,'; }
    getContext(kind) {
      if (kind === '2d') {
        return {
          clearRect() {}, fillRect() {}, strokeRect() {}, beginPath() {}, closePath() {},
          arc() {}, moveTo() {}, lineTo() {}, fill() {}, stroke() {}, save() {}, restore() {},
          translate() {}, rotate() {}, scale() {}, drawImage() {}, fillText() {}, putImageData() {},
          measureText: (t) => ({ width: String(t).length * 6 }),
          createLinearGradient: () => ({ addColorStop() {} }),
          fillStyle: '', strokeStyle: '', lineWidth: 1, font: '', textAlign: '', textBaseline: '', globalAlpha: 1,
        };
      }
      return null;
    }
  }

  function parseHtmlToFakeDoc(markup) {
    const root = new FakeElement('html');
    const head = new FakeElement('head');
    const body = new FakeElement('body');
    root.append(head, body);
    const localIds = new Map();

    const registerIds = (el) => {
      if (el.id) localIds.set(el.id, el);
      for (const c of el.children) if (c.nodeType === 1) registerIds(c);
    };

    const parseAttributes = (attrStr, el) => {
      const re = /([a-zA-Z0-9_:-]+)(?:\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s"'>]+)))?/g;
      let m;
      while ((m = re.exec(attrStr))) {
        const val = m[2] ?? m[3] ?? m[4] ?? '';
        el.setAttribute(m[1], val);
      }
    };

    const parseFragment = (html, parent) => {
      const voidTags = new Set(['link', 'img', 'br', 'hr', 'input', 'meta']);
      let i = 0;
      while (i < html.length) {
        const lt = html.indexOf('<', i);
        if (lt < 0) {
          const text = html.slice(i);
          if (text) parent.append({ nodeType: 3, textContent: text, children: [], parentElement: parent });
          break;
        }
        if (lt > i) {
          const text = html.slice(i, lt);
          parent.append({ nodeType: 3, textContent: text, children: [], parentElement: parent });
        }
        if (html.startsWith('<!--', lt)) {
          const end = html.indexOf('-->', lt + 4);
          i = end < 0 ? html.length : end + 3;
          continue;
        }
        if (html.startsWith('</', lt)) {
          const end = html.indexOf('>', lt + 2);
          return end < 0 ? html.length : end + 1;
        }
        const gt = html.indexOf('>', lt + 1);
        if (gt < 0) break;
        const rawTag = html.slice(lt + 1, gt).trim();
        const selfClosing = rawTag.endsWith('/');
        const cleanTag = selfClosing ? rawTag.slice(0, -1).trim() : rawTag;
        const spaceIdx = cleanTag.search(/\s/);
        const tag = (spaceIdx < 0 ? cleanTag : cleanTag.slice(0, spaceIdx)).toLowerCase();
        const attrStr = spaceIdx < 0 ? '' : cleanTag.slice(spaceIdx + 1);
        const el = new FakeElement(tag);
        parseAttributes(attrStr, el);
        parent.append(el);
        i = gt + 1;
        if (!selfClosing && !voidTags.has(tag)) {
          if (tag === 'style' || tag === 'script') {
            const closeIdx = html.toLowerCase().indexOf(`</${tag}>`, i);
            if (closeIdx >= 0) {
              el.textContent = html.slice(i, closeIdx);
              i = closeIdx + `</${tag}>`.length;
            }
          } else {
            i += parseFragment(html.slice(i), el);
          }
        }
      }
      return html.length;
    };

    const bodyMatch = /<body([^>]*)>([\s\S]*?)<\/body>/i.exec(markup);
    const headMatch = /<head([^>]*)>([\s\S]*?)<\/head>/i.exec(markup);
    if (headMatch) {
      parseAttributes(headMatch[1], head);
      parseFragment(headMatch[2], head);
    }
    if (bodyMatch) {
      parseAttributes(bodyMatch[1], body);
      parseFragment(bodyMatch[2], body);
    } else {
      parseFragment(markup, body);
    }
    registerIds(root);

    return {
      head,
      body,
      documentElement: root,
      createElement: (t) => new FakeElement(t),
      getElementById: (id) => localIds.get(id) ?? root.querySelector(`#${id}`),
      querySelector: (sel) => root.querySelector(sel),
      querySelectorAll: (sel) => root.querySelectorAll(sel),
      importNode: (node, deep) => {
        if (node.nodeType === 3) return { ...node, parentElement: null };
        const cloned = node.cloneNode(deep);
        registerIds(cloned);
        return cloned;
      },
    };
  }

  const docListeners = new Map();
  const doc = {
    hidden: false,
    readyState: 'complete',
    title: '',
    body: new FakeElement('body'),
    head: new FakeElement('head'),
    documentElement: new FakeElement('html'),
    activeElement: null,
    fonts: { load: async () => [] },
    createElement: (tag) => new FakeElement(tag),
    createTextNode: (text) => ({ nodeType: 3, textContent: String(text), children: [], parentElement: null }),
    createComment: (text) => ({ nodeType: 8, textContent: String(text), children: [], parentElement: null }),
    createTreeWalker: () => ({ nextNode: () => null }),
    importNode: (node, deep) => (node.nodeType === 3 ? { ...node } : node.cloneNode(deep)),
    getElementById: (id) => {
      if (byId.has(id)) return byId.get(id);
      if (autoCreateIds) {
        const el = new FakeElement(id === 'view' || id.toLowerCase().includes('canvas') ? 'canvas' : id.toLowerCase().includes('form') ? 'form' : 'div');
        el.id = id;
        doc.body.append(el);
        return el;
      }
      return null;
    },
    querySelector: (sel) => doc.body.querySelector(sel),
    querySelectorAll: (sel) => doc.body.querySelectorAll(sel),
    addEventListener: (type, fn) => {
      const list = docListeners.get(type) ?? [];
      list.push(fn);
      docListeners.set(type, list);
    },
    removeEventListener: (type, fn) => {
      const list = docListeners.get(type);
      if (list) docListeners.set(type, list.filter((f) => f !== fn));
    },
    dispatchEvent: (ev) => {
      for (const fn of [...(docListeners.get(ev.type) ?? [])]) fn(ev);
      return true;
    },
  };
  doc.documentElement.lang = 'en';
  doc.activeElement = doc.body;

  const makeStorage = (backing) => ({
    getItem: (k) => (backing.has(k) ? backing.get(k) : null),
    setItem: (k, v) => { backing.set(k, String(v)); },
    removeItem: (k) => { backing.delete(k); },
    clear: () => { backing.clear(); },
  });

  const winListeners = new Map();
  const localStorage = makeStorage(storageMap);
  const sessionStorage = makeStorage(sessionMap);
  const loc = {
    protocol: 'https:',
    host: 'game.example.test',
    hostname: 'game.example.test',
    port: '',
    origin: 'https://game.example.test',
    pathname,
    href: `https://game.example.test${pathname}${search}${hash}`,
    search,
    hash,
    replace(next) {
      const u = new URL(String(next), this.href);
      this.pathname = u.pathname;
      this.search = u.search;
      this.hash = u.hash;
      this.href = u.href;
    },
    reload() {},
  };
  const win = {
    innerWidth: 1280,
    innerHeight: 720,
    devicePixelRatio: 1,
    location: loc,
    localStorage,
    sessionStorage,
    document: doc,
    matchMedia: () => ({ matches: false, addEventListener() {}, removeEventListener() {} }),
    addEventListener: (type, fn) => {
      const list = winListeners.get(type) ?? [];
      list.push(fn);
      winListeners.set(type, list);
    },
    removeEventListener: (type, fn) => {
      const list = winListeners.get(type);
      if (list) winListeners.set(type, list.filter((f) => f !== fn));
    },
    dispatchEvent: (ev) => {
      for (const fn of [...(winListeners.get(ev.type) ?? [])]) fn(ev);
      return true;
    },
  };

  return { doc, win, localStorage, sessionStorage, loc, FakeElement, byId, parseHtmlToFakeDoc };
}

async function withBrowserGlobals(opts, fn) {
  const env = createDomSandbox(opts);
  const keys = [
    'document', 'window', 'localStorage', 'sessionStorage', 'location',
    'navigator', 'HTMLElement', 'HTMLInputElement', 'HTMLSelectElement',
    'HTMLButtonElement', 'HTMLCanvasElement', 'HTMLAnchorElement', 'Element', 'Document',
    'DocumentFragment', 'Text', 'Node', 'NodeFilter', 'MutationObserver',
    'BroadcastChannel', 'Option', 'CustomEvent', 'Event', 'DOMParser',
    'requestAnimationFrame', 'cancelAnimationFrame', 'setInterval', 'clearInterval',
    'setTimeout', 'fetch', 'FormData', 'Image', 'AbortSignal', 'createImageBitmap', 'screen',
  ];
  const prev = new Map();
  for (const k of keys) prev.set(k, Object.getOwnPropertyDescriptor(globalThis, k));
  const rawSetTimeout = globalThis.setTimeout;
  const rawSetInterval = globalThis.setInterval;
  const rawClearInterval = globalThis.clearInterval;

  const fetchFn = opts?.fetch ?? (async () => new Response('Not found', { status: 404 }));
  const nav = { language: 'en-US', languages: ['en-US'], maxTouchPoints: 0, userAgent: 'Mozilla/5.0 (NodeTest)' };
  env.win.navigator = nav;
  env.win.fetch = fetchFn;
  env.win.open = () => null;
  const setGlobal = (k, value) => Object.defineProperty(globalThis, k, { configurable: true, writable: true, value });
  setGlobal('document', env.doc);
  setGlobal('window', env.win);
  setGlobal('localStorage', env.localStorage);
  setGlobal('sessionStorage', env.sessionStorage);
  setGlobal('location', env.loc);
  setGlobal('navigator', nav);
  setGlobal('HTMLElement', env.FakeElement);
  setGlobal('HTMLInputElement', env.FakeElement);
  setGlobal('HTMLSelectElement', env.FakeElement);
  setGlobal('HTMLButtonElement', env.FakeElement);
  setGlobal('HTMLCanvasElement', env.FakeElement);
  setGlobal('HTMLAnchorElement', env.FakeElement);
  setGlobal('Element', env.FakeElement);
  setGlobal('Document', class FakeDocument {});
  setGlobal('DocumentFragment', class FakeDocumentFragment {});
  setGlobal('Text', class FakeText {});
  setGlobal('Node', { TEXT_NODE: 3, ELEMENT_NODE: 1 });
  setGlobal('NodeFilter', { SHOW_TEXT: 4, SHOW_ELEMENT: 1 });
  setGlobal('MutationObserver', class FakeMutationObserver { observe() {} disconnect() {} });
  setGlobal('BroadcastChannel', class FakeBroadcastChannel {
    constructor(name) { this.name = name; }
    postMessage() {}
    close() {}
    addEventListener() {}
    removeEventListener() {}
  });
  setGlobal('Option', class FakeOption extends env.FakeElement {
    constructor(text = '', value = '') { super('option'); this.textContent = text; this.value = value; }
  });
  setGlobal('CustomEvent', class FakeCustomEvent {
    constructor(type, init = {}) { this.type = type; this.detail = init.detail; }
  });
  setGlobal('Event', class FakeEvent {
    constructor(type) { this.type = type; }
  });
  setGlobal('DOMParser', class FakeDOMParser {
    parseFromString(str) { return env.parseHtmlToFakeDoc(str); }
  });
  setGlobal('createImageBitmap', opts?.createImageBitmap ?? (async () => ({ width: 16, height: 16 })));
  setGlobal('screen', opts?.screen ?? { orientation: { lock: async () => {}, unlock: () => {} } });
  setGlobal('requestAnimationFrame', () => 0);
  setGlobal('cancelAnimationFrame', () => {});
  setGlobal('setInterval', () => 0);
  setGlobal('clearInterval', () => {});
  setGlobal('setTimeout', (...args) => {
    const t = rawSetTimeout(...args);
    t?.unref?.();
    return t;
  });
  setGlobal('fetch', fetchFn);
  setGlobal('FormData', class FakeFormData {
    constructor(form) { this.form = form; }
    get(name) { return this.form?.elements?.namedItem?.(name)?.value ?? ''; }
  });
  setGlobal('Image', class FakeImage {
    set src(_) {}
    decode() { return Promise.resolve(); }
  });
  setGlobal('AbortSignal', { timeout: () => new AbortController().signal });

  const keepAlive = rawSetInterval(() => {}, 60_000);
  try {
    return await fn(env);
  } finally {
    rawClearInterval(keepAlive);
    for (const [k, desc] of prev.entries()) {
      if (desc) Object.defineProperty(globalThis, k, desc);
      else delete globalThis[k];
    }
  }
}

async function compileMainModule({ overrides } = {}) {
  const mod = await compileSrcModule('main.ts', {
    overrides,
    transform: (src) => {
      const markerRe = /\r?\nrequestAnimationFrame\(frame\);\r?\n}/;
      assert.match(src, markerRe, 'main.ts end-of-startGame marker found');
      const injected = `
(globalThis as Record<string, unknown>).__covMainTemp = {
  withQuickPlay,
  getQuickPlayCharacter: () => quickPlayCharacter,
  setQuickPlayCharacter: (val: string | null) => { quickPlayCharacter = val; },
  state,
  ui,
  root,
  FOG,
  setLanguage,
};
requestAnimationFrame(frame);
}`;
      return `${src.replace(markerRe, `\n${injected}`)}\nexport { startGame };`;
    },
  });
  const fakeRenderer = {
    outputColorSpace: '',
    domElement: globalThis.document.createElement('canvas'),
    extensions: { has: () => false },
    capabilities: { isWebGL2: true, maxTextures: 16 },
    shadowMap: { enabled: false },
    info: { render: { calls: 0, triangles: 0 }, memory: { geometries: 0, textures: 0 } },
    getPixelRatio: () => 1,
    setPixelRatio() {},
    setSize() {},
    render() {},
    getContext: () => ({}),
    dispose() {},
  };
  mod.startGame(fakeRenderer);
  const __cov = globalThis.__covMainTemp;
  delete globalThis.__covMainTemp;
  return { ...mod, __cov };
}

// ---------------------------------------------------------------------------
// 286. client/web/src/websiteGuide.ts :: drawWindowKeys
// ---------------------------------------------------------------------------
test('286. websiteGuide.ts :: drawWindowKeys localizes EN/VI, omits desktop-only rows, and hides classic/disabled rows', async () => {
  for (const season of ['s6', 's9', 'arena', 'classic']) {
    await withBrowserGlobals({ search: `?season=${season}`, fetch: makeDataFetch() }, async (env) => {
      const section = env.doc.createElement('section');
      section.id = 'window-keys';
      env.doc.body.append(section);

      const mod = await compileSrcModule('websiteGuide.ts', {
        transform: (src) => `${src}\nexport { drawWindowKeys };\nexport { setLanguage } from './i18n.js';`,
      });
      await new Promise((r) => setTimeout(r, 15));

      await mod.setLanguage('en');
      mod.drawWindowKeys();
      assert.equal(section.querySelector('h3').textContent, 'Window keys');
      const rowsEn = section.querySelectorAll('tbody tr');
      assert.ok(rowsEn.length > 10, `${season} renders window rows`);
      const headersEn = section.querySelectorAll('thead th').map((th) => th.textContent);
      assert.deepEqual(headersEn, ['Key', 'Window']);

      const marketRow = rowsEn.find((r) => r.dataset.window === 'market');
      const muunRow = rowsEn.find((r) => r.dataset.window === 'muun');
      const communityRow = rowsEn.find((r) => r.dataset.window === 'community');
      assert.ok(marketRow && muunRow && communityRow);
      assert.equal(marketRow.dataset.noClassic, '1');
      assert.equal(marketRow.hidden, season === 'classic', `${season} market hidden state`);
      assert.match(muunRow.querySelectorAll('td')[1].textContent, /Season 9 only/);
      assert.match(communityRow.querySelectorAll('td')[1].textContent, /with the inventory closed/);
      assert.equal(communityRow.querySelector('kbd').textContent, 'K');

      // Disabled feature hides its mapped row.
      mod.applyGuideFeatureVisibility({ missions: false });
      mod.drawWindowKeys();
      const missionsRow = section.querySelectorAll('tbody tr').find((r) => r.dataset.window === 'missions');
      assert.equal(missionsRow.hidden, true);

      // Vietnamese localization.
      await mod.setLanguage('vi');
      mod.drawWindowKeys();
      assert.equal(section.querySelector('h3').textContent, 'Phím mở cửa sổ');
      assert.deepEqual(section.querySelectorAll('thead th').map((th) => th.textContent), ['Phím', 'Cửa sổ']);
      const muunVi = section.querySelectorAll('tbody tr').find((r) => r.dataset.window === 'muun');
      const communityVi = section.querySelectorAll('tbody tr').find((r) => r.dataset.window === 'community');
      assert.match(muunVi.querySelectorAll('td')[1].textContent, /chỉ Season 9/);
      assert.match(communityVi.querySelectorAll('td')[1].textContent, /khi túi đồ đóng/);
    });
  }

  // Missing #window-keys container is a safe no-op.
  await withBrowserGlobals({}, async () => {
    const mod = await compileSrcModule('websiteGuide.ts', {
      transform: (src) => `${src}\nexport { drawWindowKeys };`,
    });
    assert.doesNotThrow(() => mod.drawWindowKeys());
  });
});

// ---------------------------------------------------------------------------
// 287. client/web/src/game/combatEffects.ts :: addArmorPiece
// ---------------------------------------------------------------------------
test('287. combatEffects.ts :: addArmorPiece spawns bone-anchored armor piece that spins, bounces at ground+20, and fades out', async () => {
  await withBrowserGlobals({}, async () => {
    const bmdOverride = `
import * as THREE from 'three';
export async function loadModel() { return { meshes: [{ textureName: 'armor.tga', texture: 0 }] }; }
export function computeBoneMatrices() { return [new THREE.Matrix4()]; }
export function buildGeometries() {
  const mat = new THREE.MeshBasicMaterial();
  const mesh = new THREE.Mesh(new THREE.BufferGeometry(), mat);
  return [{ meshIndex: 0, mesh, geometry: mesh.geometry }];
}
export async function createMaterial() { return new THREE.MeshBasicMaterial(); }
export async function loadTexture() { return null; }
export class AnimatedModel {
  constructor(model, parts, materials) {
    this.group = new THREE.Group();
    this.parts = parts;
    for (const p of parts) this.group.add(p.mesh);
  }
  pose() {}
}
`;
    const overrides = new Map([[path.join(srcRoot, 'bmd.ts'), bmdOverride]]);
    const { DeathEffects } = await compileSrcModule('game/combatEffects.ts', { overrides });

    const root = new THREE.Group();
    const fx = new DeathEffects(root, { heightAt: () => 50 });

    const charGroup = new THREE.Group();
    charGroup.position.set(100, 200, 50);
    const boneMat = new THREE.Matrix4().makeTranslation(10, 20, 30);
    const character = {
      group: charGroup,
      position: new THREE.Vector2(100, 200),
      model: { matrices: [boneMat] },
    };
    const part = { file: 'Data/Monster/armor01.bmd', textureFolders: ['Monster'] };

    // Missing bone matrix is a safe no-op.
    fx.addArmorPiece(character, 99, part, 1.2);
    assert.equal(fx.pieces.size, 0);

    // Valid bone adds piece and attaches scaled model to root.
    fx.addArmorPiece(character, 0, part, 1.25);
    assert.equal(fx.pieces.size, 1);
    await new Promise((r) => setTimeout(r, 15));
    assert.equal(root.children.length, 1);
    const pieceGroup = root.children[0];
    assert.equal(pieceGroup.scale.x, 1.25);

    // Airborne step spins rotation and moves upward initially (velocity.z starts at 15, gravity 3.5).
    fx.update(1 / 25);
    assert.ok(pieceGroup.position.z > 80, 'starts at bone world z (80) and rises');
    assert.ok(pieceGroup.rotation.x !== 0 && pieceGroup.rotation.y !== 0, 'airborne piece tumbles');

    // Step until it hits heightAt + 20 (= 70) and fades alpha < 1.
    for (let i = 0; i < 15 && fx.pieces.size > 0; i++) {
      fx.update(1 / 25);
    }
    assert.ok(pieceGroup.position.z >= 70 - 1e-6, 'clamped to at least ground + 20 on bounce');
    const mat = pieceGroup.children[0].material;
    assert.ok(mat.transparent === true && mat.opacity < 1, 'bouncing on ground fades material opacity');

    // Step until lifetime expires and piece is disposed & removed.
    for (let i = 0; i < 120 && fx.pieces.size > 0; i++) {
      fx.update(1 / 25);
    }
    assert.equal(fx.pieces.size, 0);
    assert.equal(root.children.length, 0);
  });
});

// ---------------------------------------------------------------------------
// 288. client/web/src/main.ts :: withQuickPlay
// ---------------------------------------------------------------------------
test('288. main.ts :: withQuickPlay manages #quickPlay button across seasons, EN/VI, and quickPlayCharacter handoff', async () => {
  await withBrowserGlobals({ autoCreateIds: true, fetch: makeDataFetch() }, async (env) => {
    const mainMod = await compileMainModule();
    const { withQuickPlay, getQuickPlayCharacter, setQuickPlayCharacter, setLanguage } = mainMod.__cov;

    const makeSource = (initialServers) => {
      let list = [...initialServers];
      const subs = new Set();
      let resolvePick;
      const choice = new Promise((res) => { resolvePick = res; });
      return {
        servers: () => list,
        subscribe: (fn) => { subs.add(fn); return () => subs.delete(fn); },
        pick: (srv) => resolvePick(srv),
        pushServers: (next) => { list = next; for (const fn of subs) fn(); },
        choice,
      };
    };

    // Null quick play passes choice straight through without creating a button.
    const container = env.doc.createElement('div');
    const nullSrc = makeSource([]);
    const dummySrv = { id: 0, load: 10, season: 's6', column: 's6', connect: { host: '127.0.0.1', port: 55901 }, meta: {} };
    const nullPromise = withQuickPlay(container, nullSrc, nullSrc.choice, null);
    assert.equal(container.querySelector('#quickPlay'), null);
    nullSrc.pick(dummySrv);
    assert.equal(await nullPromise, dummySrv);

    // Appears when matching server arrives, updates in EN/VI, sets quickPlayCharacter when clicked.
    for (const season of ['s6', 's9', 'arena', 'classic']) {
      setQuickPlayCharacter(null);
      const srv = {
        id: 2,
        load: 45,
        season,
        column: season,
        connect: { host: '127.0.0.1', port: 55903 },
        meta: { worldLabel: 'Atlas', vipOnly: true, pvpEnabled: false },
      };
      const otherSrv = { id: 3, load: 10, season, column: season, connect: { host: '127.0.0.1', port: 55904 }, meta: {} };
      const src = makeSource([otherSrv]);

      await setLanguage('en');
      const pEn = withQuickPlay(container, src, src.choice, { username: 'u', column: season, serverId: 2, character: 'HeroQuick' });
      assert.equal(container.querySelector('#quickPlay'), null, 'hidden before server appears');

      src.pushServers([otherSrv, srv]);
      const btn = container.querySelector('#quickPlay');
      assert.ok(btn, `${season} quickPlay button appears`);
      assert.match(btn.innerHTML, /Play now/);
      assert.match(btn.innerHTML, /HeroQuick/);
      assert.match(btn.innerHTML, /Atlas-3/);

      btn.click();
      assert.equal(await pEn, srv);
      assert.equal(getQuickPlayCharacter(), 'HeroQuick');
      assert.equal(container.querySelector('#quickPlay'), null, 'cleaned up after resolve');

      // Vietnamese + choosing a different server does NOT set quickPlayCharacter.
      setQuickPlayCharacter(null);
      await setLanguage('vi');
      const srcVi = makeSource([srv, otherSrv]);
      const pVi = withQuickPlay(container, srcVi, srcVi.choice, { username: 'u', column: season, serverId: 2, character: 'HeroQuick' });
      const btnVi = container.querySelector('#quickPlay');
      assert.match(btnVi.innerHTML, /Chơi ngay/);
      srcVi.pushServers([otherSrv]);
      assert.equal(container.querySelector('#quickPlay'), null, 'removed when server disappears');
      srcVi.pick(otherSrv);
      assert.equal(await pVi, otherSrv);
      assert.equal(getQuickPlayCharacter(), null);
    }
  });
});

// ---------------------------------------------------------------------------
// 289. client/web/src/ui/arenaWindow.ts :: renderRanked
// ---------------------------------------------------------------------------
test('289. arenaWindow.ts :: renderRanked renders EN/VI rating, queue button states, packet sends, and top-10 lists', async () => {
  await withBrowserGlobals({ fetch: makeDataFetch() }, async (env) => {
    const mod = await compileSrcModule('ui/arenaWindow.ts', {
      transform: (src) => `${src}\nexport { setLanguage } from '../i18n.js';`,
    });
    const { ArenaWindow, setLanguage } = mod;
    const sent = [];
    const win = new ArenaWindow({
      send: (name, fields) => sent.push({ name, fields }),
      message: () => {},
      realm: { confirm: async () => 'open' },
    });

    const rows = Array.from({ length: 12 }, (_, i) => ({
      name: `Fighter${i + 1}`,
      className: 'Knight',
      rating: 1600 - i * 10,
      wins: 20 - i,
      losses: i,
      weekWins: 5,
      weekLosses: 1,
    }));

    await setLanguage('en');
    const bodyEn = env.doc.createElement('div');
    win.renderRanked(bodyEn, {
      rating: 1520,
      wins: 10,
      losses: 4,
      weekWins: 3,
      weekLosses: 1,
      queued: false,
      inDuel: false,
      week: rows,
      top: [],
    });
    assert.equal(bodyEn.querySelector('h3.hnmo-arena-head').textContent, 'Ranked 1v1 (best of 3)');
    assert.equal(bodyEn.querySelector('#arena-rating').textContent, 'Rating 1520 · 10 wins, 4 losses · this week 3 / 1');
    const joinBtn = bodyEn.querySelector('#arena-join-queue');
    assert.ok(joinBtn && joinBtn.disabled === false);
    joinBtn.click();
    assert.deepEqual(sent[0], { name: 'HnmoArenaTravelRequest', fields: { Action: 2, Index: 0 } });
    const listsEn = bodyEn.querySelectorAll('ol.hnmo-arena-top');
    assert.equal(listsEn.length, 1, 'empty top list omits <ol>');
    assert.equal(listsEn[0].querySelectorAll('li').length, 10, 'caps at 10 rows');
    assert.equal(listsEn[0].querySelector('li').textContent, 'Fighter1 (Knight) · 1600 · 5/1');

    await setLanguage('vi');
    const bodyVi = env.doc.createElement('div');
    win.renderRanked(bodyVi, {
      rating: 1520,
      wins: 10,
      losses: 4,
      weekWins: 3,
      weekLosses: 1,
      queued: true,
      inDuel: true,
      week: [],
      top: rows.slice(0, 2),
    });
    assert.equal(bodyVi.querySelector('h3.hnmo-arena-head').textContent, 'Đấu xếp hạng 1v1 (thắng 2 trong 3)');
    assert.equal(bodyVi.querySelector('#arena-rating').textContent, 'Điểm 1520 · thắng 10, thua 4 · tuần này 3 / 1');
    const leaveBtn = bodyVi.querySelector('#arena-leave-queue');
    assert.ok(leaveBtn && leaveBtn.disabled === true);
    leaveBtn.disabled = false;
    leaveBtn.click();
    assert.deepEqual(sent[1], { name: 'HnmoArenaTravelRequest', fields: { Action: 3, Index: 0 } });
    assert.equal(bodyVi.querySelector('ol.hnmo-arena-top li').textContent, 'Fighter1 (Knight) · 1600 · 20/0');
  });
});

// ---------------------------------------------------------------------------
// 290. client/web/src/ui/mobileHud.ts :: enhanceTouchFight
// ---------------------------------------------------------------------------
test('290. mobileHud.ts :: enhanceTouchFight decorates 5 skills, 4 potions, and attack button idempotently', async () => {
  await withBrowserGlobals({ fetch: makeDataFetch() }, async (env) => {
    const { MobileHud } = await compileSrcModule('ui/mobileHud.ts');

    const hud = new MobileHud({
      chat: { onChange: () => () => {}, getMessages: () => [], entries: [] },
      stickMove() {}, walkToCell() {}, fight() {},
      cycleTarget: () => null, pickNearest: () => false, toggleAutoPlay() {},
      openAutoSettings() {}, openBag() {}, openCharacter() {}, openParty() {},
      openWarp() {}, openFullMap() {}, openRanking() {}, openGuide() {},
      openTimetable() {}, openCashShop() {}, openSettings() {}, sendCommand() {},
      triggerAutoBuff() {}, toggleHidePlayers: () => false, toggleBatterySaver: () => false,
      toggleWakeLock: () => false, sellJunk() {}, repairAll() {},
    });

    // Safe no-op if #touchFight is missing.
    assert.doesNotThrow(() => hud.enhanceTouchFight());

    const fightEl = env.doc.createElement('div');
    fightEl.id = 'touchFight';
    const buttons = Array.from({ length: 10 }, () => {
      const b = env.doc.createElement('button');
      fightEl.append(b);
      return b;
    });
    // Pre-populate one skill icon on button 0 to ensure it is not duplicated.
    const existingIcon = env.doc.createElement('span');
    existingIcon.className = 'mh-skill-icon';
    buttons[0].append(existingIcon);
    env.doc.body.append(fightEl);

    hud.enhanceTouchFight();
    assert.equal(fightEl.dataset.v2Enhanced, '1');
    for (let i = 0; i < 5; i++) {
      assert.equal(buttons[i].querySelectorAll('.mh-skill-icon').length, 1, `skill ${i} icon`);
      assert.equal(buttons[i].querySelectorAll('.mh-cd-wipe').length, 1, `skill ${i} wipe`);
      assert.equal(buttons[i].querySelectorAll('.mh-cd-sec').length, 1, `skill ${i} sec`);
    }
    for (let p = 5; p < 9; p++) {
      const canvas = buttons[p].querySelector('.mh-potion-canvas');
      assert.ok(canvas && canvas.tagName === 'CANVAS' && canvas.width === 30 && canvas.height === 30);
    }
    assert.ok(buttons[9].querySelector('.touch-icon'), 'attack button gets touchIcon');

    // Second call is a strict no-op (v2Enhanced === '1').
    hud.enhanceTouchFight();
    assert.equal(buttons[5].querySelectorAll('.mh-potion-canvas').length, 1);
    assert.equal(buttons[9].querySelectorAll('.touch-icon').length, 1);
    await new Promise((r) => setTimeout(r, 25));
  });
});

// ---------------------------------------------------------------------------
// 291. client/web/src/website.ts :: renderLuckyNumber
// ---------------------------------------------------------------------------
test('291. website.ts :: renderLuckyNumber formats EN/VI draw info, prizes, fees, and recent draws', async () => {
  await withBrowserGlobals({ autoCreateIds: true }, async (env) => {
    const mod = await compileSrcModule('website.ts', {
      transform: (src) => `${src}\nexport { renderLuckyNumber };\nexport const __setLucky = (v) => { luckyData = v; };\nexport const __setLang = (l) => { language = l; };`,
    });

    // Offline / null state.
    mod.__setLang('en');
    mod.__setLucky(null);
    mod.renderLuckyNumber();
    assert.equal(env.doc.getElementById('lucky-notice').textContent, 'Daily lucky number is currently turned off or unavailable.');
    assert.equal(env.doc.getElementById('lucky-summary').textContent, '');
    assert.equal(env.doc.getElementById('lucky-draw-time').textContent, '');

    // Enabled with fee + coins + jewels + recent draws.
    mod.__setLucky({
      enabled: true,
      roundKey: '2026-12-28',
      nextDrawAt: Date.UTC(2026, 11, 28, 10, 0),
      timeZone: 'Australia/Sydney',
      minNumber: 0,
      maxNumber: 99,
      entryCostZen: 5000,
      odds: { exactPercent: 1, lastDigitPercent: 10 },
      prizes: {
        exact: { coins: 100, coinType: 'WCoinC', jewelCount: 2, jewelName: 'Jewel of Bless' },
        lastDigit: { enabled: false, coins: 0, coinType: 'WCoinC', jewelCount: 0, jewelName: '' },
      },
      recentDraws: [
        { dateKey: '2026-12-27', winningNumber: 7, winners: [{ name: 'Alice', number: 7, tier: 'exact' }] },
        { dateKey: '2026-12-26', winningNumber: 42, winners: [] },
      ],
    });
    mod.renderLuckyNumber();
    assert.equal(env.doc.getElementById('lucky-notice').textContent, '');
    assert.match(env.doc.getElementById('lucky-draw-time').textContent, /^2026-12-28 · Sydney /);
    const sumEn = env.doc.getElementById('lucky-summary').textContent;
    assert.match(sumEn, /0–99/);
    assert.match(sumEn, /1% exact/);
    assert.match(sumEn, /Fee: 5,000 Zen/);
    assert.match(sumEn, /100 W Coin \(C\) \+ 2x Jewel of Bless/);
    const rows = env.doc.getElementById('lucky-draws').querySelectorAll('tr');
    assert.equal(rows.length, 3);
    assert.equal(rows[1].querySelectorAll('td')[1].textContent, '#07');
    assert.equal(rows[1].querySelectorAll('td')[2].textContent, 'Alice (#07)');
    assert.equal(rows[2].querySelectorAll('td')[2].textContent, '—');

    // Vietnamese with free entry and no coins (e.g. Classic season).
    mod.__setLang('vi');
    mod.__setLucky({
      enabled: true,
      roundKey: '2026-12-28',
      nextDrawAt: Date.UTC(2026, 11, 28, 10, 0),
      timeZone: 'Australia/Sydney',
      minNumber: 1,
      maxNumber: 50,
      entryCostZen: 0,
      odds: { exactPercent: 2, lastDigitPercent: 10 },
      prizes: {
        exact: { coins: 0, coinType: 'WCoinC', jewelCount: 3, jewelName: 'Jewel of Soul' },
        lastDigit: { enabled: false, coins: 0, coinType: 'WCoinC', jewelCount: 0, jewelName: '' },
      },
      recentDraws: [],
    });
    mod.renderLuckyNumber();
    const sumVi = env.doc.getElementById('lucky-summary').textContent;
    assert.match(sumVi, /1–50 · 2% đúng số · Miễn phí · 3x Jewel of Soul/);
    assert.equal(env.doc.getElementById('lucky-draws').textContent.includes('Chưa có kỳ quay nào.'), true);

    await new Promise((r) => setTimeout(r, 25));
  });
});

// ---------------------------------------------------------------------------
// 292. client/web/src/game/skillCast.ts :: rageFighterPlan
// ---------------------------------------------------------------------------
test('292. skillCast.ts :: rageFighterPlan handles all Rage Fighter skill branches, equipment checks, and random buff actions', async () => {
  const mod = await compileSrcModule('game/skillCast.ts', {
    transform: (src) => `${src}\nexport { rageFighterPlan, gearOf };\nexport { CharacterClass, PlayerActions } from './combatLook.js';`,
  });
  const { SkillId: S, CharacterClass: C, PlayerActions: A, skillCastPlan } = mod;

  const baseCtx = (overrides = {}) => ({
    rightHand: { group: 0, number: 32 }, // Sacred Glove (swordform)
    leftHand: null,
    mount: 'none',
    flyingMap: false,
    ...overrides,
  });

  // Killing Blow & Occupy: targeted, instantMove, checks gloves & mount refusal.
  const kbOk = skillCastPlan(S.KILLING_BLOW, C.RAGE_FIGHTER, baseCtx());
  assert.equal(kbOk.packet, 'targeted');
  assert.equal(kbOk.instantMove, true);
  assert.equal(kbOk.equipmentOk, true);

  const cdNoGloves = skillCastPlan(S.CHAIN_DRIVE, C.RAGE_FIGHTER, baseCtx({ rightHand: { group: 0, number: 0 } }));
  assert.equal(cdNoGloves.equipmentOk, false);

  const kbMounted = skillCastPlan(S.OCCUPY, C.RAGE_FIGHTER, baseCtx({ mount: 'uniria' }));
  assert.equal(kbMounted.equipmentOk, false);

  // Beast Uppercut [3,7], Chain Drive [3,12], Dragon Kick [3,9999]
  assert.deepEqual(skillCastPlan(S.BEAST_UPPERCUT_STR, C.RAGE_FIGHTER, baseCtx()).hitFrames, [3, 7]);
  assert.deepEqual(skillCastPlan(S.CHAIN_DRIVE, C.RAGE_FIGHTER, baseCtx()).hitFrames, [3, 12]);
  assert.deepEqual(skillCastPlan(S.DRAGON_KICK, C.RAGE_FIGHTER, baseCtx()).hitFrames, [3, 9999]);

  // Dragon Roar & Phoenix Shot: area at self with rotationScale 255
  const dr = skillCastPlan(S.DRAGON_ROAR, C.RAGE_FIGHTER, baseCtx());
  assert.equal(dr.packet, 'area');
  assert.equal(dr.areaAt, 'self');
  assert.equal(dr.rotationScale, 255);
  const ps = skillCastPlan(S.PHOENIX_SHOT, C.RAGE_FIGHTER, baseCtx());
  assert.equal(ps.packet, 'area');
  assert.equal(ps.areaAt, 'self');
  assert.equal(ps.rotationScale, 255);

  // Dark Side: special darkSide, ignoresRange
  const ds = skillCastPlan(S.DARK_SIDE, C.RAGE_FIGHTER, baseCtx());
  assert.equal(ds.special, 'darkSide');
  assert.equal(ds.ignoresRange, true);
  assert.equal(ds.heroAction, A.SKILL_DARKSIDE_READY);

  // Rage buffs pick ATT_UP or HP_UP via ctx.rand
  const buff0 = skillCastPlan(S.ATT_UP_OURFORCES, C.RAGE_FIGHTER, baseCtx({ rand: () => 0.1 }));
  assert.equal(buff0.targetSelf, true);
  assert.equal(buff0.friendly, true);
  assert.equal(buff0.heroAction, A.SKILL_ATT_UP_OURFORCES);
  const buff1 = skillCastPlan(S.DEF_UP_OURFORCES, C.RAGE_FIGHTER, baseCtx({ rand: () => 0.9 }));
  assert.equal(buff1.heroAction, A.SKILL_HP_UP_OURFORCES);

  // Plasma Storm requires Fenrir
  assert.equal(skillCastPlan(S.PLASMA_STORM_FENRIR, C.RAGE_FIGHTER, baseCtx()).equipmentOk, false);
  assert.equal(skillCastPlan(S.PLASMA_STORM_FENRIR, C.RAGE_FIGHTER, baseCtx({ mount: 'fenrir' })).equipmentOk, true);

  // Unknown skill returns null
  assert.equal(skillCastPlan(9999, C.RAGE_FIGHTER, baseCtx()), null);
});

// ---------------------------------------------------------------------------
// 293. client/web/src/mobileBridge.ts :: enforceOrientationPolicy
// ---------------------------------------------------------------------------
test('293. mobileBridge.ts :: enforceOrientationPolicy locks phones to landscape and unlocks tablets across native/Capacitor/Web paths', async () => {
  // Non-native is a no-op.
  await withBrowserGlobals({}, async () => {
    const { MobileBridge } = await compileSrcModule('mobileBridge.ts');
    let called = false;
    globalThis.screen = { orientation: { lock: async () => { called = true; }, unlock: () => { called = true; } } };
    const webBridge = new MobileBridge();
    assert.equal(webBridge.isNative, false);
    webBridge.enforceOrientationPolicy();
    assert.equal(called, false);
  });

  // Native phone: HNMONative + Capacitor ScreenOrientation.lock('landscape').
  await withBrowserGlobals({}, async (env) => {
    const { MobileBridge } = await compileSrcModule('mobileBridge.ts');
    const calls = [];
    env.win.HNMONative = {
      platform: 'android',
      isTablet: false,
      setOrientationMode: (m) => calls.push(['native', m]),
    };
    env.win.Capacitor = {
      isNativePlatform: () => true,
      getPlatform: () => 'android',
      Plugins: {
        ScreenOrientation: {
          lock: async (opts) => calls.push(['capLock', opts.orientation]),
          unlock: async () => calls.push(['capUnlock']),
        },
      },
    };
    const phoneBridge = new MobileBridge();
    phoneBridge.enforceOrientationPolicy();
    assert.deepEqual(calls, [['native', 'phone-landscape'], ['capLock', 'landscape']]);
  });

  // Native tablet with no Capacitor falls back to screen.orientation.unlock().
  await withBrowserGlobals({}, async (env) => {
    const { MobileBridge } = await compileSrcModule('mobileBridge.ts');
    const calls = [];
    env.win.HNMONative = {
      platform: 'ios',
      isTablet: true,
      setOrientationMode: (m) => calls.push(['native', m]),
    };
    globalThis.screen = {
      orientation: {
        lock: async () => { calls.push(['webLock']); },
        unlock: () => { calls.push(['webUnlock']); },
      },
    };
    const tabletBridge = new MobileBridge();
    tabletBridge.enforceOrientationPolicy();
    assert.deepEqual(calls, [['native', 'tablet-free'], ['webUnlock']]);
  });
});

// ---------------------------------------------------------------------------
// 294. client/web/src/scenes/characterStage.ts :: placeLabels
// ---------------------------------------------------------------------------
test('294. characterStage.ts :: placeLabels projects head positions, hides behind-camera labels, clamps edges, and stacks overlaps', async () => {
  await withBrowserGlobals({}, async (env) => {
    const { CharacterStage } = await compileSrcModule('scenes/characterStage.ts');
    const canvas = env.doc.createElement('canvas');
    canvas.getBoundingClientRect = () => ({ left: 0, top: 0, width: 400, height: 300, right: 400, bottom: 300 });
    const labelParent = env.doc.createElement('div');
    labelParent.getBoundingClientRect = () => ({ left: 0, top: 0, width: 400, height: 300, right: 400, bottom: 300 });

    const camera = new THREE.PerspectiveCamera(45, 400 / 300, 1, 5000);
    camera.position.set(0, -500, 300);
    camera.up.set(0, 0, 1);
    camera.lookAt(0, 0, 150);
    camera.updateMatrixWorld();

    const stage = new CharacterStage({ root: new THREE.Group(), camera, canvas, labelParent });

    const makeEntry = (x, y, z, width = 100, height = 24) => {
      const group = new THREE.Group();
      group.position.set(x, y, z);
      group.updateWorldMatrix(true, false);
      const label = env.doc.createElement('div');
      label.offsetWidth = width;
      label.offsetHeight = height;
      return { slot: 0, name: 'Test', character: { group }, label };
    };

    // Two overlapping characters near center + one behind camera (y = -800).
    const e1 = makeEntry(-5, 0, 0, 120, 24);
    const e2 = makeEntry(5, 0, 0, 120, 24);
    const eEdge = makeEntry(-600, 0, 0, 100, 24);
    const eBehind = makeEntry(0, -800, 0, 100, 24);
    stage.entries.push(e1, e2, eEdge);
    stage.preview = eBehind;

    stage.placeLabels();
    assert.equal(eBehind.label.style.visibility, 'hidden', 'behind-camera label hidden');
    assert.equal(e1.label.style.visibility, 'visible');
    assert.equal(e2.label.style.visibility, 'visible');

    const parseTransform = (el) => {
      const m = /translate\((-?\d+)px,\s*(-?\d+)px\)/.exec(el.style.transform);
      assert.ok(m, `expected translate transform, got ${el.style.transform}`);
      return { x: Number(m[1]), y: Number(m[2]) };
    };
    const p1 = parseTransform(e1.label);
    const p2 = parseTransform(e2.label);
    const pEdge = parseTransform(eEdge.label);
    assert.ok(pEdge.x >= 52, `left edge clamped >= half+2 (52), got ${pEdge.x}`);
    assert.ok(Math.abs(p1.y - p2.y) >= 26, `overlapping labels stacked vertically (${p1.y} vs ${p2.y})`);
  });
});

// ---------------------------------------------------------------------------
// 295. client/web/src/ui/liveCharacterView.ts :: normalizeLiveApiItem
// ---------------------------------------------------------------------------
test('295. liveCharacterView.ts :: normalizeLiveApiItem normalizes optionLevel, rarity flags, fallbacks, and metadata', async () => {
  const { normalizeLiveApiItem } = await compileSrcModule('ui/liveCharacterView.ts');

  const exc = normalizeLiveApiItem({
    group: 0,
    index: 19,
    level: 13,
    optionLevel: 3,
    rarity: 'Excellent',
    hasSkill: true,
    hasLuck: true,
    options: ['Excellent Damage +10%'],
    socketOptions: ['Fire (Lvl 1)'],
    harmonyOption: 'Critical Damage +10',
  });
  assert.equal(exc.group, 0);
  assert.equal(exc.number, 19);
  assert.equal(exc.level, 13);
  assert.equal(exc.additionalLevel, 12, 'optionLevel <= 7 scales by 4');
  assert.equal(exc.isExcellent, true);
  assert.equal(exc.isAncient, false);
  assert.equal(exc.nameEn, 'Item 0:19');
  assert.deepEqual(exc.optionsEn, ['Excellent Damage +10%']);
  assert.deepEqual(exc.socketsEn, ['Fire (Lvl 1)']);
  assert.equal(exc.harmonyEn, 'Critical Damage +10');

  const anc = normalizeLiveApiItem({
    group: 7,
    number: 1,
    additionalLevel: 16,
    ancientSet: 5,
    nameEn: 'Hyon Dragon Helm',
    nameVi: 'Mũ Rồng Hyon',
    isStackable: true,
  });
  assert.equal(anc.number, 1);
  assert.equal(anc.additionalLevel, 16);
  assert.equal(anc.isAncient, true);
  assert.equal(anc.isExcellent, false);
  assert.equal(anc.nameEn, 'Hyon Dragon Helm');
  assert.equal(anc.nameVi, 'Mũ Rồng Hyon');
  assert.equal(anc.isStackable, true);
});

// ---------------------------------------------------------------------------
// 296. client/web/src/ui/rml.ts :: compileLook
// ---------------------------------------------------------------------------
test('296. rml.ts :: compileLook resolves templates, image tags, RCSS tokens, and Season 9 frames', async () => {
  const files = {
    '/data/Interface/RmlUi/themes/legacy/tokens.ini': 'panel-bg = #123456\n',
    '/data/Interface/RmlUi/themes/legacy/shell.rml': '<html><head><link href="shell.rcss" type="text/rcss"/></head><body template="shell" class="shell-cls"><div id="content"></div></body></html>',
    '/data/Interface/RmlUi/themes/legacy/shell.rcss': 'body { background-color: token(panel-bg); }',
    '/data/Interface/RmlUi/themes/legacy/bag.rml': '<html><body template="shell"><div class="sharp-text"><span class="text-fit fit-line">Gold</span></div><img src="../../../item.tga"/><img src="https://example.test/icon.png"/><style>p { font-size: 12dp; color: rgba(255, 0, 0, 255); }</style></body></html>',
    '/data/Interface/RmlUi/themes/s9/bag.rml': '<html><body><div id="panel"><span class="s9-canvas-text">Bag</span></div></body></html>',
    '/data/Interface/RmlUi/themes/s9/theme.ini': '[S9Documents]\nbag.rml = Frame:root panel\n',
    '/data/Interface/RmlUi/themes/s9/tokens.ini': 'panel-bg = #654321\n',
    '/data/Interface/RmlUi/themes/s9/s9_frames.rcss': '.s9w-bag { color: #fff; }',
    '/data/Interface/RmlUi/themes/s9/s9_windows.rcss': '#panel { padding: 4dp; }',
  };

  await withBrowserGlobals({
    fetch: async (url) => {
      const p = new URL(String(url), 'http://localhost').pathname;
      if (p in files) return new Response(files[p], { status: 200 });
      return new Response('missing', { status: 404 });
    },
  }, async () => {
    const s9Override = `
export const SEASON_NINE_LOOK_DOCUMENTS = new Set();
export function hasSeasonNineFrame(name) { return name === 'bag'; }
export function parseThemeIni(text) { return { raw: text }; }
export function rulesFor(rcss) { return rcss; }
export async function applySeasonNineFrame() {
  return { width: 300, height: 420, top: 20, canvasDp: true, css: '.s9-art { opacity: 1; }' };
}
export function fitSeasonNineTexts() {}
`;
    const s9FallbackOverride = `
export const S9_FALLBACK_WINDOW_CSS = '';
export function applySeasonNineArtStyle() {}
`;
    const overrides = new Map([
      [path.join(srcRoot, 'ui', 'seasonNineLayout.ts'), s9Override],
      [path.join(srcRoot, 'ui', 'seasonNineFallback.ts'), s9FallbackOverride],
    ]);
    const mod = await compileSrcModule('ui/rml.ts', {
      overrides,
      transform: (src) => `${src}\nexport { compileLook };`,
    });

    // Legacy look: template merged, fit-line unwrapped, game image moved to data-rml-src, inline <style> removed & converted.
    const legacy = await mod.compileLook('bag', 'legacy');
    assert.equal(legacy.complete, true);
    assert.equal(legacy.seasonNine, null);
    assert.equal(legacy.xml.querySelectorAll('style').length, 0, '<style> stripped from XML');
    assert.equal(legacy.xml.querySelectorAll('.fit-line').length, 0, 'only-child fit-line unwrapped');
    const imgs = legacy.xml.querySelectorAll('img');
    assert.equal(imgs[0].getAttribute('data-rml-src'), '../../../item.tga');
    assert.equal(imgs[0].getAttribute('src'), null);
    assert.equal(imgs[1].getAttribute('src'), 'https://example.test/icon.png');
    assert.match(legacy.css, /\.rml-body\s*\{[^}]*#123456/);
    assert.match(legacy.css, /font-size:\s*12px/);
    assert.match(legacy.css, /rgba\(255,\s*0,\s*0,\s*1\.000\)/);

    // Season 9 look: applies S9 frame, compiles s9_frames/s9_windows, returns seasonNine metadata.
    const s9 = await mod.compileLook('bag', 's9');
    assert.equal(s9.complete, true);
    assert.deepEqual(s9.seasonNine, { width: 300, height: 420, top: 20, canvasDp: true });
    assert.match(s9.css, /\.s9-art\s*\{\s*opacity:\s*1;\s*\}/);
    assert.match(s9.css, /#panel\s*\{\s*padding:\s*4px;\s*\}/);
  });
});

// ---------------------------------------------------------------------------
// 297. client/web/src/websiteThemePreviewEntry.ts :: initializeGamePreview
// ---------------------------------------------------------------------------
test('297. websiteThemePreviewEntry.ts :: initializeGamePreview populates sample character cards, EN/VI toggle, and sign-out', async () => {
  await withBrowserGlobals({ pathname: '/game.html', fetch: makeDataFetch() }, async (env) => {
    const login = env.doc.createElement('div');
    login.id = 'login';
    const form = env.doc.createElement('form');
    form.id = 'loginForm';
    const fieldset = env.doc.createElement('fieldset');
    const loginLang = env.doc.createElement('div');
    loginLang.id = 'loginLanguage';
    const enBtn = env.doc.createElement('button');
    enBtn.dataset.lang = 'en';
    const viBtn = env.doc.createElement('button');
    viBtn.dataset.lang = 'vi';
    loginLang.append(enBtn, viBtn);
    const guide = env.doc.createElement('a');
    guide.id = 'loginGuide';
    const websiteBtn = env.doc.createElement('button');
    websiteBtn.id = 'websiteLoginButton';
    const choices = env.doc.createElement('div');
    choices.id = 'characters';
    choices.hidden = true;
    form.append(fieldset, guide, websiteBtn, choices);
    login.append(loginLang, form);
    env.doc.body.append(login);

    env.localStorage.setItem('hnmo.preview.sample.session', 'sample');
    env.localStorage.setItem('hnmo.language', 'en');

    const mod = await compileSrcModule('websiteThemePreviewEntry.ts', {
      transform: (src) => `${src}\nexport { initializeGamePreview };`,
    });
    await mod.initializeGamePreview();

    assert.equal(fieldset.hidden, true);
    assert.equal(guide.href, '/guide.html');
    assert.equal(websiteBtn.hidden, true);
    assert.equal(choices.hidden, false);
    assert.equal(choices.querySelector('h2').textContent, 'Choose a character · sample records');

    const buttons = choices.querySelectorAll('button');
    // 2 character cards + 1 sign-out button
    assert.equal(buttons.length, 3);
    assert.match(buttons[0].textContent, /ExplorerKnight · Knight · Level 300/);
    buttons[0].click();
    assert.match(choices.querySelector('p').textContent, /ExplorerKnight: no live gameplay server is connected to this preview\./);

    // Switch to Vietnamese via [data-lang] button.
    viBtn.click();
    await new Promise((r) => setTimeout(r, 15));
    assert.equal(viBtn.getAttribute('aria-pressed'), 'true');
    assert.equal(enBtn.getAttribute('aria-pressed'), 'false');
    assert.equal(choices.querySelector('h2').textContent, 'Chọn nhân vật · dữ liệu mẫu');
    assert.match(buttons[0].textContent, /ExplorerKnight · Chiến binh · Cấp 300/);
    assert.match(choices.querySelector('p').textContent, /ExplorerKnight: bản xem chưa nối server game thật\./);
    assert.equal(buttons[2].textContent, 'Đăng xuất tài khoản mẫu');
  });
});

// ---------------------------------------------------------------------------
// 298. client/web/src/game/itemTooltip.ts :: optionSlots
// ---------------------------------------------------------------------------
test('298. itemTooltip.ts :: optionSlots handles wings, capes, Dinorant, Wizard rings, skill, luck, and excellent options across all 4 seasons', async () => {
  await withBrowserGlobals({ fetch: makeDataFetch() }, async () => {
    const mod = await compileSrcModule('game/itemTooltip.ts', {
      transform: (src) => `${src}\nexport { optionSlots, loadItemCatalog, itemDefinition };\nexport { setSeason } from '../dataRoot.js';`,
    });
    const { setSeason, loadItemCatalog, loadTooltipData, itemDefinition, optionSlots } = mod;

    const makeItem = (overrides = {}) => ({
      group: 0, number: 0, level: 0, durability: 40, luck: false, skill: false, guardian: false,
      optionLevel: 0, optionType: 0, excellent: 0, ancientSet: 0, ancientBonus: 0,
      harmony: 0, sockets: [], socketBonus: 0, length: 0, width: 1, height: 2,
      ...overrides,
    });

    for (const season of ['s6', 's9', 'arena', 'classic']) {
      setSeason(season);
      await Promise.all([loadItemCatalog(), loadTooltipData()]);

      // Katana (0, 3) with skill + luck + excellent bit 0.
      const swordDef = itemDefinition(0, 3);
      const swordSlots = optionSlots(
        makeItem({ group: 0, number: 3, skill: true, luck: true, excellent: 1 }),
        swordDef,
        { level: 100 },
      );
      assert.ok(swordSlots.some((s) => s.kind === 'skill'), `${season} includes skill slot`);
      assert.ok(swordSlots.some((s) => s.kind === 'data' && s.texts.length > 0), `${season} includes luck/excellent data slots`);

      // Dinorant (13, 3) code-only additional options.
      const dinoSlots = optionSlots(makeItem({ group: 13, number: 3, optionLevel: 7 }), itemDefinition(13, 3), null);
      assert.deepEqual(
        dinoSlots.filter((s) => s.kind === 'code').map((s) => [s.option, s.value]),
        [['damageAbsorb', 5], ['improveAgMax', 50], ['improveAttackSpeed', 5]],
      );

      // Ring of Wizard (13, 20) level 0 vs level 1.
      const ring0 = optionSlots(makeItem({ group: 13, number: 20, level: 0 }), null, null);
      assert.equal(ring0.filter((s) => s.kind === 'code').length, 3);
      const ring1 = optionSlots(makeItem({ group: 13, number: 20, level: 1 }), null, null);
      assert.equal(ring1.filter((s) => s.kind === 'code').length, 0);
    }

    // Second-tier wing vs Cape of Lord vs Cape of Fighter vs third-tier wing.
    const w2 = optionSlots(makeItem({ group: 12, number: 3, level: 4, excellent: 0b11111, optionLevel: 2, optionType: 0 }), { wingTier: 'second', tags: [] }, null);
    assert.deepEqual(
      w2.filter((s) => s.kind === 'code').map((s) => [s.option, s.value]),
      [['improveHpMax', 70], ['improveMpMax', 70], ['onePercentDamage', 3], ['improveAgMax', 50], ['improveAttackSpeed', 5], ['improveDamage', 8]],
    );

    const capeLord = optionSlots(makeItem({ group: 13, number: 30, level: 2, excellent: 0b1111 }), null, null);
    assert.ok(capeLord.some((s) => s.kind === 'code' && s.option === 'improveCharisma' && s.value === 20));

    const capeFighter = optionSlots(makeItem({ group: 12, number: 49, level: 2, excellent: 0b1111 }), null, null);
    assert.equal(capeFighter.some((s) => s.kind === 'code' && s.option === 'improveCharisma'), false);

    const w3 = optionSlots(makeItem({ group: 12, number: 36, excellent: 0b1111 }), { wingTier: 'third' }, null);
    assert.deepEqual(
      w3.filter((s) => s.kind === 'code').map((s) => s.option),
      ['onePercentDamage', 'damageReflection', 'recoverFullLife', 'recoverFullMana'],
    );
  });
});

// ---------------------------------------------------------------------------
// 299. client/web/src/mobileBridge.ts :: setupNetworkMonitoring
// ---------------------------------------------------------------------------
test('299. mobileBridge.ts :: setupNetworkMonitoring tracks offline/online classes, fires restore callbacks, and cleans up', async () => {
  await withBrowserGlobals({}, async (env) => {
    const { MobileBridge } = await compileSrcModule('mobileBridge.ts');
    env.win.HNMOMobileBridge?.uninstall();
    let restoredCalls = 0;
    let restoredEvents = 0;
    let capListener = null;

    env.win.Capacitor = {
      isNativePlatform: () => true,
      getPlatform: () => 'android',
      Plugins: {
        Network: {
          addListener: async (_ev, cb) => { capListener = cb; return { remove() {} }; },
        },
      },
    };
    env.win.addEventListener('hnmo-network-restored', () => { restoredEvents += 1; });

    const bridge = new MobileBridge({ onNetworkRestored: () => { restoredCalls += 1; } });
    bridge.setupNetworkMonitoring();

    // Online before ever going offline does NOT fire restore.
    env.win.dispatchEvent(new Event('online'));
    assert.equal(restoredCalls, 0);
    assert.equal(restoredEvents, 0);

    // Offline -> Online transitions class and fires both custom event and callback.
    env.win.dispatchEvent(new Event('offline'));
    assert.equal(env.doc.documentElement.classList.contains('hnmo-offline'), true);
    env.win.dispatchEvent(new Event('online'));
    assert.equal(env.doc.documentElement.classList.contains('hnmo-offline'), false);
    assert.equal(restoredCalls, 1);
    assert.equal(restoredEvents, 1);

    // Capacitor Network plugin path.
    assert.ok(capListener);
    capListener({ connected: false });
    assert.equal(env.doc.documentElement.classList.contains('hnmo-offline'), true);
    capListener({ connected: true });
    assert.equal(env.doc.documentElement.classList.contains('hnmo-offline'), false);
    assert.equal(restoredCalls, 2);
    assert.equal(restoredEvents, 2);

    // uninstall() removes window listeners.
    bridge.uninstall();
    env.win.dispatchEvent(new Event('offline'));
    assert.equal(env.doc.documentElement.classList.contains('hnmo-offline'), false);
  });
});

// ---------------------------------------------------------------------------
// 300. client/web/src/ui/arenaWindow.ts :: renderGuildWar
// ---------------------------------------------------------------------------
test('300. arenaWindow.ts :: renderGuildWar renders EN/VI rules, champion, pre-match/waiting/running statuses, and join/leave actions', async () => {
  await withBrowserGlobals({ fetch: makeDataFetch() }, async (env) => {
    const mod = await compileSrcModule('ui/arenaWindow.ts', {
      transform: (src) => `${src}\nexport { setLanguage } from '../i18n.js';`,
    });
    const { ArenaWindow, setLanguage } = mod;
    const sent = [];
    const win = new ArenaWindow({
      send: (name, fields) => sent.push({ name, fields }),
      message: () => {},
      realm: { confirm: async () => 'open' },
    });

    const baseWar = (overrides = {}) => ({
      days: 'Sat, Sun',
      times: '20:00',
      minMembers: 3,
      captureSeconds: 10,
      champion: 'Valkyrie',
      running: false,
      ended: false,
      signupOpen: true,
      signedUp: false,
      myGuild: null,
      secondsToStart: 125,
      nextSydney: 'Sat 20:00',
      waiting: 0,
      guilds: [{ name: 'Alpha', count: 4 }],
      guildA: 'Alpha',
      guildB: 'Beta',
      scoreA: 12,
      scoreB: 9,
      side: 1,
      winner: 0,
      secondsLeft: 605,
      flags: [{ x: 100, y: 120, owner: 1, taking: 2, seconds: 4 }],
      ...overrides,
    });

    await setLanguage('en');
    const bodyEn = env.doc.createElement('div');
    win.renderGuildWar(bodyEn, baseWar());
    assert.equal(bodyEn.querySelector('h3.hnmo-arena-head').textContent, 'Guild war');
    assert.equal(bodyEn.querySelector('#arena-guild-champion').textContent, 'Guild war champion of the week: Valkyrie');
    assert.match(bodyEn.querySelector('#arena-guild-status').textContent, /Next: Sat 20:00 server time \(in 2:05\)\. Signed up: Alpha \(4\)\./);
    const joinBtn = bodyEn.querySelector('#arena-guild-join');
    assert.equal(joinBtn.textContent, 'Fight for my guild');
    assert.equal(joinBtn.disabled, false);
    joinBtn.click();
    assert.deepEqual(sent[0], { name: 'HnmoArenaTravelRequest', fields: { Action: 9, Index: 0 } });

    // Vietnamese signed-up state + leave action.
    await setLanguage('vi');
    const bodyVi = env.doc.createElement('div');
    win.renderGuildWar(bodyVi, baseWar({ signedUp: true, myGuild: 'Alpha', signupOpen: false }));
    assert.equal(bodyVi.querySelector('h3.hnmo-arena-head').textContent, 'Bang chiến');
    assert.equal(bodyVi.querySelector('#arena-guild-champion').textContent, 'Vô địch bang chiến tuần này: Valkyrie');
    const leaveBtn = bodyVi.querySelector('#arena-guild-leave');
    assert.equal(leaveBtn.disabled, false, 'signed-up player can cancel even if signupOpen is false');
    assert.equal(leaveBtn.textContent, 'Huỷ (đang đăng ký cho Alpha)');
    leaveBtn.click();
    assert.deepEqual(sent[1], { name: 'HnmoArenaTravelRequest', fields: { Action: 10, Index: 0 } });

    // Running match shows score/flags and omits join/leave button.
    const bodyRun = env.doc.createElement('div');
    win.renderGuildWar(bodyRun, baseWar({ running: true, champion: '' }));
    assert.equal(bodyRun.querySelector('#arena-guild-champion'), null);
    assert.match(bodyRun.querySelector('#arena-guild-status').textContent, /Alpha 12 : 9 Beta · cờ \(100,120\) Alpha>Beta 4s · 10:05 · bạn: Alpha/);
    assert.equal(bodyRun.querySelector('button'), null);
  });
});
