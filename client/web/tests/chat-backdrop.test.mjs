import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

// The dark panel behind the chat lines belongs to the chat frame: without the frame only the lines are drawn.
for (const theme of ['legacy', 'classic', 'modern']) {
  test(`the ${theme} chat background is drawn only with the chat frame`, () => {
    const css = readFileSync(new URL(`../../src/bin/Data/Interface/RmlUi/themes/${theme}/chat_log.rcss`, import.meta.url), 'utf8');
    assert.match(css, /\n#chat_backdrop \{[^}]*display: none;/);
    assert.match(css, /\n#panel\.framed #chat_backdrop \{[^}]*display: block;/);
  });
}
