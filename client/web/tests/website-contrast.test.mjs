import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { applyWebsiteBrand, readableBrandText } from '../public/js/websiteBrand.js';

const webRoot = path.resolve(import.meta.dirname, '..');

function hexToRgb(hex) {
  const n = Number.parseInt(hex.slice(1), 16);
  return [(n >> 16) & 255, (n >> 8) & 255, n & 255];
}
function luminance([r, g, b]) {
  const [rs, gs, bs] = [r, g, b].map(c => {
    const s = c / 255;
    return s <= 0.03928 ? s / 12.92 : Math.pow((s + 0.055) / 1.055, 2.4);
  });
  return 0.2126 * rs + 0.7152 * gs + 0.0722 * bs;
}
function ratio(fg, bg) {
  const l1 = luminance(hexToRgb(fg));
  const l2 = luminance(hexToRgb(bg));
  const [hi, lo] = l1 >= l2 ? [l1, l2] : [l2, l1];
  return (hi + 0.05) / (lo + 0.05);
}

test('all 6 player website themes meet >= 4.5:1 text contrast and >= 3:1 control-line edge contrast', () => {
  const css = fs.readFileSync(path.join(webRoot, 'public', 'website-themes.css'), 'utf8');
  for (const theme of ['classic', 'azure', 'ember', 'jade', 'violet', 'parchment']) {
    const m = css.match(new RegExp(`:root\\[data-website-theme="${theme}"\\]\\s*\\{([^}]+)\\}`));
    assert.ok(m, `missing theme ${theme}`);
    const vars = Object.fromEntries([...m[1].matchAll(/--(bg|panel|gold|text|muted|line|control-line)\s*:\s*(#[0-9a-fA-F]{6})/g)].map(x => [x[1], x[2]]));
    assert.ok(ratio(vars.text, vars.bg) >= 4.5, `${theme} text on bg`);
    assert.ok(ratio(vars.text, vars.panel) >= 4.5, `${theme} text on panel`);
    assert.ok(ratio(vars.muted, vars.bg) >= 4.5, `${theme} muted on bg`);
    assert.ok(ratio(vars.muted, vars.panel) >= 4.5, `${theme} muted on panel`);
    assert.ok(ratio(vars.gold, vars.bg) >= 4.5, `${theme} gold on bg`);
    assert.ok(ratio(vars.gold, vars.panel) >= 4.5, `${theme} gold on panel`);
    assert.ok(ratio(vars['control-line'], vars.bg) >= 3.0, `${theme} control-line on bg (${ratio(vars['control-line'], vars.bg).toFixed(2)})`);
    assert.ok(ratio(vars['control-line'], vars.panel) >= 3.0, `${theme} control-line on panel (${ratio(vars['control-line'], vars.panel).toFixed(2)})`);
  }
});

test('applyWebsiteBrand keeps host textColor as chosen and sets --gold-ink for button text', () => {
  assert.equal(readableBrandText('#222222', '#10120f'), '#ffffff');
  assert.equal(readableBrandText('#eeeeee', '#f5f0e0'), '#000000');

  const props = new Map();
  const prevDoc = globalThis.document;
  globalThis.document = {
    documentElement: {
      style: {
        setProperty: (k, v) => props.set(k, v),
        removeProperty: (k) => props.delete(k),
      },
    },
    querySelectorAll: () => [],
  };
  try {
    applyWebsiteBrand({ accentColor: '#ffeb3b', backgroundColor: '#10120f', textColor: '#333333' });
    assert.equal(props.get('--text'), '#333333');
    assert.equal(props.get('--gold-ink'), '#000000');
  } finally {
    globalThis.document = prevDoc;
  }
});
