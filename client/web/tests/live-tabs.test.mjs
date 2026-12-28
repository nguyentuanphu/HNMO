import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const liveTabsModule = await import(
  pathToFileURL(path.resolve(__dirname, '../public/js/ui/liveTabs.js')).href
);
const { createLiveTabs } = liveTabsModule;

function installFakeDom() {
  const previousDocument = globalThis.document;
  let activeElement = null;

  class FakeClassList {
    constructor() {
      this.items = new Set();
    }
    add(...names) {
      for (const name of names) this.items.add(name);
    }
    contains(name) {
      return this.items.has(name);
    }
  }

  class FakeElement {
    constructor(tagName) {
      this.tagName = tagName.toUpperCase();
      this.id = '';
      this.type = '';
      this.className = '';
      this.classList = new FakeClassList();
      this.hidden = false;
      this.tabIndex = 0;
      this.textContent = '';
      this.offsetLeft = 0;
      this.offsetWidth = 40;
      this.scrollLeft = 0;
      this.clientWidth = 200;
      this.children = [];
      this.attributes = new Map();
      this.listeners = new Map();
      this.focusCalls = 0;
    }
    append(...nodes) {
      this.children.push(...nodes);
    }
    setAttribute(name, value) {
      this.attributes.set(name, String(value));
    }
    getAttribute(name) {
      return this.attributes.get(name) ?? null;
    }
    addEventListener(type, fn) {
      if (!this.listeners.has(type)) this.listeners.set(type, []);
      this.listeners.get(type).push(fn);
    }
    dispatchEvent(event) {
      const list = this.listeners.get(event.type) ?? [];
      for (const fn of list) fn(event);
    }
    click() {
      this.dispatchEvent({ type: 'click', preventDefault() {} });
    }
    focus() {
      this.focusCalls += 1;
      activeElement = this;
    }
  }

  const fakeDocument = {
    createElement(tag) {
      return new FakeElement(tag);
    },
    get activeElement() {
      return activeElement;
    },
    set activeElement(value) {
      activeElement = value;
    },
  };

  globalThis.document = fakeDocument;
  return {
    FakeElement,
    fakeDocument,
    restore() {
      if (previousDocument === undefined) delete globalThis.document;
      else globalThis.document = previousDocument;
    },
  };
}

function makeTabs(FakeElement) {
  return [
    { id: 'stats', en: 'Stats', vi: 'Chỉ số', panel: new FakeElement('div') },
    { id: 'bag', en: 'Inventory', vi: 'Túi đồ', panel: new FakeElement('div') },
    { id: 'skills', en: 'Skills', vi: 'Kỹ năng', panel: new FakeElement('div') },
  ];
}

test('createLiveTabs handles initial selection, fallback, wanted restoration, and click vs select', () => {
  const dom = installFakeDom();
  try {
    let lang = 'en';
    const chosen = [];
    const tabs = makeTabs(dom.FakeElement);
    const live = createLiveTabs({
      tabs,
      getLanguage: () => lang,
      initial: 'bag',
      onChosen: id => chosen.push(id),
    });

    // Starts with nothing available -> hidden and empty selected()
    assert.equal(live.selected(), '');
    assert.equal(live.root.hidden, true);
    assert.deepEqual(chosen, []);

    // Making only 'stats' and 'skills' available picks first available ('stats'), while remembering wanted='bag'
    live.setAvailable(['stats', 'skills']);
    assert.equal(live.selected(), 'stats');
    assert.equal(live.root.hidden, false);
    assert.equal(tabs[0].panel.hidden, false);
    assert.equal(tabs[1].panel.hidden, true);
    assert.equal(tabs[2].panel.hidden, true);

    // Calling setAvailable with the same ids is a no-op
    live.setAvailable(['stats', 'skills']);
    assert.equal(live.selected(), 'stats');

    // When 'bag' becomes available again, wanted='bag' is restored automatically
    live.setAvailable(['stats', 'bag', 'skills']);
    assert.equal(live.selected(), 'bag');
    assert.equal(tabs[1].panel.hidden, false);
    assert.equal(chosen.length, 0);

    // Programmatic select() switches tab without calling onChosen; unknown id falls back to tabs[0]
    live.select('skills');
    assert.equal(live.selected(), 'skills');
    assert.equal(chosen.length, 0);
    live.select('does-not-exist');
    assert.equal(live.selected(), 'stats');
    assert.equal(chosen.length, 0);

    // Clicking a tab button updates selection AND fires onChosen
    const list = live.root.children[0];
    const skillsBtn = list.children[2];
    skillsBtn.click();
    assert.equal(live.selected(), 'skills');
    assert.deepEqual(chosen, ['skills']);
    assert.equal(skillsBtn.getAttribute('aria-selected'), 'true');
    assert.equal(list.children[0].getAttribute('aria-selected'), 'false');

    // Emptying available hides root again
    live.setAvailable([]);
    assert.equal(live.selected(), '');
    assert.equal(live.root.hidden, true);
  } finally {
    dom.restore();
  }
});

test('createLiveTabs supports keyboard navigation without firing onChosen and relabels EN/VI', () => {
  const dom = installFakeDom();
  try {
    let lang = 'vi';
    const chosen = [];
    const tabs = makeTabs(dom.FakeElement);
    const live = createLiveTabs({
      tabs,
      getLanguage: () => lang,
      onChosen: id => chosen.push(id),
    });

    const list = live.root.children[0];
    assert.equal(list.getAttribute('aria-label'), 'Các phần của nhân vật');
    assert.equal(list.children[0].textContent, 'Chỉ số');
    assert.equal(list.children[1].textContent, 'Túi đồ');

    lang = 'en';
    live.relabel();
    assert.equal(list.getAttribute('aria-label'), 'Parts of the character');
    assert.equal(list.children[0].textContent, 'Stats');
    assert.equal(list.children[1].textContent, 'Inventory');

    live.setAvailable(['stats', 'skills']); // 'bag' hidden
    const statsBtn = list.children[0];
    const skillsBtn = list.children[2];
    statsBtn.focus();

    let prevented = false;
    list.dispatchEvent({
      type: 'keydown',
      key: 'ArrowRight',
      preventDefault() { prevented = true; },
    });
    assert.equal(prevented, true);
    assert.equal(dom.fakeDocument.activeElement, skillsBtn);
    assert.equal(skillsBtn.tabIndex, 0);
    assert.equal(statsBtn.tabIndex, -1);
    assert.equal(live.selected(), 'stats', 'ArrowRight moves focus only, does not switch tab');
    assert.deepEqual(chosen, []);

    // ArrowLeft wraps back to statsBtn
    list.dispatchEvent({ type: 'keydown', key: 'ArrowLeft', preventDefault() {} });
    assert.equal(dom.fakeDocument.activeElement, statsBtn);

    // End jumps to last available (skillsBtn), Home jumps to first (statsBtn)
    list.dispatchEvent({ type: 'keydown', key: 'End', preventDefault() {} });
    assert.equal(dom.fakeDocument.activeElement, skillsBtn);
    list.dispatchEvent({ type: 'keydown', key: 'Home', preventDefault() {} });
    assert.equal(dom.fakeDocument.activeElement, statsBtn);

    // focusout outside tablist restores tabIndex=0 on the currently shown tab ('stats')
    list.dispatchEvent({ type: 'keydown', key: 'End', preventDefault() {} });
    assert.equal(skillsBtn.tabIndex, 0);
    list.dispatchEvent({ type: 'focusout', relatedTarget: null });
    assert.equal(statsBtn.tabIndex, 0);
    assert.equal(skillsBtn.tabIndex, -1);
  } finally {
    dom.restore();
  }
});
