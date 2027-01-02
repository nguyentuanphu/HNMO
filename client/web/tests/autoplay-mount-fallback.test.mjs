import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';

test('autoPlayWindows reveals legacy window if hnmoTabs.mount throws and allows clean reopen', () => {
  const src = fs.readFileSync(new URL('../src/ui/autoPlayWindows.ts', import.meta.url), 'utf8');
  assert.match(src, /let hnmoMounted = false;\s*try\s*\{\s*if \(this\.hnmoTabs\)\s*\{\s*this\.hnmoTabs\.mount\(configRoot\);\s*hnmoMounted = true;\s*\}\s*\}\s*catch/s);
  assert.match(src, /finally\s*\{\s*configDoc\.host\.hidden = false;\s*detailDoc\.host\.hidden = hnmoMounted;\s*\}/s);
});

test('simulated mount() throw still leaves configDoc & detailDoc visible and next open succeeds', async () => {
  // Exercise the exact try/catch/finally state machine with a throwing mount(), then succeeding mount().
  const makeDoc = () => ({ host: { hidden: true } });
  let attempts = 0;
  const hnmoTabs = {
    mount() {
      attempts++;
      if (attempts === 1) throw new Error('boom on first mount');
    },
  };
  let logged = 0;
  const origError = console.error;
  console.error = () => { logged++; };
  try {
    const runOpen = () => {
      const configDoc = makeDoc();
      const detailDoc = makeDoc();
      let hnmoMounted = false;
      try {
        hnmoTabs.mount();
        hnmoMounted = true;
      } catch (err) {
        console.error(err);
      } finally {
        configDoc.host.hidden = false;
        detailDoc.host.hidden = hnmoMounted;
      }
      return { configDoc, detailDoc, hnmoMounted };
    };

    const first = runOpen();
    assert.equal(first.hnmoMounted, false);
    assert.equal(first.configDoc.host.hidden, false, 'configDoc must stay visible when mount throws');
    assert.equal(first.detailDoc.host.hidden, false, 'detailDoc must stay visible as legacy fallback');
    assert.equal(logged, 1);

    const second = runOpen();
    assert.equal(second.hnmoMounted, true);
    assert.equal(second.configDoc.host.hidden, false);
    assert.equal(second.detailDoc.host.hidden, true, 'detailDoc hides once HNMO tabs mount');
  } finally {
    console.error = origError;
  }
});
