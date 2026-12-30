import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import {
  DEFAULT_MAX_CHAT_LENGTH,
  DEFAULT_MAX_NAME_LENGTH,
  escapeHtmlText,
  formatSafeChatLine,
  sanitizeChatText,
  sanitizeEntityName,
  sanitizeServerNotice,
  stripControlAndBidi,
} from '../src/ui/chatSanitizer.ts';

const HERE = path.dirname(fileURLToPath(import.meta.url));

test('escapeHtmlText neutralizes <script> and <img onerror=...> payloads', () => {
  const script = '<script>alert("xss")</script>';
  assert.equal(escapeHtmlText(script), '&lt;script&gt;alert(&quot;xss&quot;)&lt;/script&gt;');

  const img = `<img src=x onerror='alert(1)'>`;
  assert.equal(escapeHtmlText(img), '&lt;img src=x onerror=&#39;alert(1)&#39;&gt;');
});

test('stripControlAndBidi removes C0/C1 control chars and Unicode bidi overrides', () => {
  const spoofed = 'Admin\u202E\u0007\u2066\u200F\u061Ctxt.exe\u0000\u001B[31m';
  assert.equal(stripControlAndBidi(spoofed), 'Admintxt.exe[31m');
});

test('sanitizeChatText, sanitizeEntityName, and sanitizeServerNotice clamp oversized payloads safely', () => {
  const huge = 'a'.repeat(500);
  assert.equal(sanitizeChatText(huge).length, DEFAULT_MAX_CHAT_LENGTH);
  assert.equal(sanitizeEntityName(huge).length, DEFAULT_MAX_NAME_LENGTH);
  assert.equal(sanitizeServerNotice('n'.repeat(800)).length, 512);

  // Never split a trailing surrogate pair on truncation.
  const withEmoji = `${'x'.repeat(255)}⚔`;
  const clamped = sanitizeChatText(withEmoji, 256);
  assert.ok(clamped.length <= 256);

  // Non-string inputs fail closed to empty string.
  assert.equal(sanitizeChatText(null), '');
  assert.equal(sanitizeEntityName(undefined), '');
  assert.equal(formatSafeChatLine('Hero\u202E', 'hello\n<script>'), 'Hero: hello <script>');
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
