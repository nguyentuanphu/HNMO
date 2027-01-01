import test from 'node:test';
import assert from 'node:assert/strict';
import { applyApprovedWindowLook } from '../public/js/ui/windowLook.js';

function makeMockDoc() {
  const classes = new Set();
  const styles = [];
  const inserted = [];
  const panel = {
    classList: {
      add: (c) => classes.add(c),
      contains: (c) => classes.has(c),
    },
    hasAttribute: () => false,
    style: { backgroundImage: '' },
    querySelector: (sel) => (sel === '.hnmo-approved-frame' ? inserted.find((s) => s.includes('hnmo-approved-frame')) ?? null : null),
    insertAdjacentHTML: (_pos, html) => { inserted.push(html); },
  };
  const shadowRoot = {
    querySelectorAll: () => styles.map((textContent) => ({ textContent })),
    appendChild: (node) => { styles.push(node.textContent ?? ''); return node; },
    append: (...nodes) => { for (const n of nodes) styles.push(n.textContent ?? ''); },
  };
  const doc = {
    seasonNine: null,
    host: { shadowRoot },
    root: shadowRoot,
    $: (sel) => (sel === '#panel' ? panel : null),
  };
  return { doc, panel, classes, styles, inserted };
}

test('Classic applyApprovedWindowLook leaves exactly one approved frame and hides inner frame chrome on message_box_view and dialogs', () => {
  const prevDoc = globalThis.document;
  globalThis.document = {
    createElement: () => ({
      textContent: '',
      setAttribute() {},
    }),
  };
  try {
    for (const label of ['message_box_view', 'dialog']) {
      const { doc, classes, styles, inserted } = makeMockDoc();
      applyApprovedWindowLook(doc, 'menu', 'classic');
      assert.equal(classes.has('hnmo-approved-panel'), true, `${label}: panel should be tagged hnmo-approved-panel`);
      const frameCount = inserted.join('\n').match(/hnmo-approved-frame/g)?.length ?? 0;
      assert.equal(frameCount, 1, `${label}: expected exactly 1 approved frame`);
      const css = styles.join('\n');
      assert.match(css, /#panel\.hnmo-approved-panel > #back/, `${label}: must hide #back`);
      assert.match(css, /#panel\.hnmo-approved-panel > #frame > #box_top/, `${label}: must hide #box_top`);
      assert.match(css, /#panel\.hnmo-approved-panel > #frame > #box_bottom/, `${label}: must hide #box_bottom`);
      assert.match(css, /#panel\.hnmo-approved-panel > #frame > \.box-strip/, `${label}: must hide .box-strip`);
      assert.match(css, /visibility:\s*hidden\s*!important/, `${label}: must keep #frame flow height with visibility:hidden`);
      assert.match(css, /\.box-btn/, `${label}: Classic buttons must style .box-btn`);
      assert.match(css, /\.dialog-btn/, `${label}: Classic buttons must style .dialog-btn`);
      assert.match(css, /\.hnmo-btn/, `${label}: Classic buttons must style .hnmo-btn`);
      const counterNone = css.indexOf('#panel .counter-scaled');
      const menuCounterRestore = css.indexOf('#panel .menu-label.counter-scaled');
      assert.ok(menuCounterRestore > counterNone && counterNone >= 0, `${label}: menu-label counter-scale restore must come after #panel .counter-scaled`);
      assert.match(css, /scale\(calc\(1 \/ var\(--root-scale, 1\)\)\)\s*!important/, `${label}: must restore 1/--root-scale transform`);
    }

    // Season 9 must return immediately even when doc.seasonNine is null (e.g. sys_menu).
    const s9 = makeMockDoc();
    applyApprovedWindowLook(s9.doc, 'menu', 's9');
    assert.equal(s9.classes.has('hnmo-approved-panel'), false, 's9 must not receive hnmo-approved-panel');
    assert.equal(s9.inserted.length, 0, 's9 must not insert approved frame img');
    assert.equal(s9.styles.length, 0, 's9 must not inject approved styles');
  } finally {
    globalThis.document = prevDoc;
  }
});
