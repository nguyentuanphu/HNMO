import test from 'node:test';
import assert from 'node:assert/strict';

function makeElement(tag) {
  const el = {
    tagName: tag.toUpperCase(),
    id: '',
    className: '',
    textContent: '',
    value: '',
    type: '',
    placeholder: '',
    disabled: false,
    hidden: false,
    tabIndex: 0,
    dataset: {},
    children: [],
    options: [],
    style: {},
    classList: {
      toggle: () => {},
      add: () => {},
      remove: () => {},
    },
    setAttribute: () => {},
    addEventListener: () => {},
    append: (...nodes) => { el.children.push(...nodes); },
    appendChild: (node) => { el.children.push(node); if (node?.tagName === 'OPTION') el.options.push(node); return node; },
    replaceChildren: (...nodes) => { el.children = [...nodes]; },
  };
  return el;
}

const origDoc = globalThis.document;
const origWin = globalThis.window;
globalThis.document = {
  createElement: (tag) => makeElement(tag),
  createTextNode: (text) => ({ textContent: String(text) }),
  querySelector: () => null,
  addEventListener: () => {},
  removeEventListener: () => {},
};
globalThis.window = {
  location: { search: '' },
  innerWidth: 1280,
  addEventListener: () => {},
  removeEventListener: () => {},
  localStorage: { getItem: () => null, setItem: () => {} },
};

const { PublicItemTrailController } = await import('../public/js/websitePublicItemTrail.js');

test.after(() => {
  globalThis.document = origDoc;
  globalThis.window = origWin;
});

for (const trackerEnabled of [true, false]) {
  for (const trailEnabled of [true, false]) {
    test(`PublicItemTrailController follows its own switch only (tracker=${trackerEnabled}, trail=${trailEnabled})`, async () => {
      const requestedUrls = [];
      const section = makeElement('section');
      const controller = new PublicItemTrailController({
        section,
        fetcher: async (url) => {
          requestedUrls.push(String(url));
          if (String(url).includes('/website/tracker/status')) {
            return new Response(
              JSON.stringify({ enabled: trackerEnabled, publicItemTrail: { s6: trailEnabled } }),
              { status: 200 },
            );
          }
          return new Response(
            JSON.stringify(
              trailEnabled
                ? { enabled: true, maskedNames: false, items: [] }
                : { enabled: false, items: [] },
            ),
            { status: 200 },
          );
        },
      });

      const ok = await controller.refresh();
      assert.equal(ok, trailEnabled);
      assert.equal(section.hidden, !trailEnabled);
      assert.equal(requestedUrls.some((u) => u.includes('/website/tracker/status')), true);
      assert.equal(requestedUrls.some((u) => u.startsWith('/website/public/item-trail?')), trailEnabled);
    });
  }
}
