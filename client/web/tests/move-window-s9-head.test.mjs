import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(__dirname, '..');

test('MoveWindow bounds #head .col widths from --fit-w so S9 Battle Zone never overlaps Map', () => {
  const src = fs.readFileSync(path.join(webRoot, 'src/ui/moveWindow.ts'), 'utf8');
  assert.match(src, /#panel\s+#head\s+\.col\s*\{\s*width:\s*var\(--fit-w,\s*auto\);\s*overflow:\s*hidden;\s*\}/);
  assert.match(src, /#panel\s+#head\s+\.col\s+\.text-fit\s*\{\s*display:\s*block;\s*width:\s*100%;\s*white-space:\s*nowrap;\s*\}/);
  assert.match(src, /#panel\.s9-frame\s+#head\s+\.col-strife\s*\{\s*--fit-w:[\s]*44px;\s*\}/);
  assert.match(src, /#panel\.s9-frame\s+#head\s+\.col-map\s*\{\s*--fit-w:[\s]*58px;\s*\}/);
});
