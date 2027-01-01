import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { escapeHtml } from '../src/ui/escapeHtml.ts';
import { sanitizeChatText } from '../public/js/game/chat.js';

const HERE = path.dirname(fileURLToPath(import.meta.url));

test('escapeHtml neutralizes <script> and <img onerror=...> payloads', () => {
  assert.equal(escapeHtml('<script>alert("xss")</script>'), '&#60;script&#62;alert(&#34;xss&#34;)&#60;/script&#62;');
  assert.equal(escapeHtml(`<img src=x onerror='alert(1)'>`), '&#60;img src=x onerror=&#39;alert(1)&#39;&#62;');
});

test('sanitizeChatText strips C0/C1 control chars, Unicode bidi overrides, newlines, and preserves surrogate pairs', () => {
  const spoofed = 'Admin\u202E\u0007\u2066txt.exe\u0000\u001B[31m\nnext';
  assert.equal(sanitizeChatText(spoofed), 'Admintxt.exe[31m next');

  const withEmoji = `${'x'.repeat(9)}⚔`;
  assert.equal(sanitizeChatText(withEmoji, 10), withEmoji);
  assert.equal(Array.from(sanitizeChatText(`${withEmoji}y`, 10)).length, 10);
});

test('chat/party/guild/notice UI modules contain no unescaped innerHTML user-string sinks', () => {
  const uiDir = path.join(HERE, '..', 'src', 'ui');
  for (const file of fs.readdirSync(uiDir)) {
    if (!/(chat|whisper|guild|party|notice|friend|mail)/i.test(file) || !file.endsWith('.ts')) continue;
    const src = fs.readFileSync(path.join(uiDir, file), 'utf8');
    for (const line of src.split(/\r?\n/)) {
      if (!/\.innerHTML\s*=/.test(line)) continue;
      const isClearing = /\.innerHTML\s*=\s*['"]{2}/.test(line);
      const isEscaped = /escapeHtml\(/.test(line);
      assert.ok(isClearing || isEscaped, `Potentially unsafe innerHTML in ${file}: ${line.trim()}`);
    }
  }
});
