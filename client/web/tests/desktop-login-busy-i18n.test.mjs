import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';

function toIdentifier(key) {
  return key
    .split(/[^A-Za-z0-9]+/)
    .filter(Boolean)
    .map(w => w[0].toUpperCase() + w.slice(1))
    .join('');
}

function readResxByIdentifier(xml, identifier) {
  for (const match of xml.matchAll(/<data\s+name="([^"]+)"[^>]*>\s*<value>([^<]*)<\/value>/g)) {
    if (toIdentifier(match[1]) === identifier) {
      return match[2];
    }
  }
  return null;
}

test('desktop ConnectionError (RECEIVE_LOG_IN_FAIL_CONNECT) displays localized server-busy EN/VI matching web client', () => {
  const wsClient = readFileSync(new URL('../../src/source/Network/Server/WSclient.cpp', import.meta.url), 'utf8');
  assert.match(
    wsClient,
    /case\s+0x07\s*:\s*[\s\S]{0,120}RECEIVE_LOG_IN_FAIL_CONNECT/,
    'Server LoginResult.ConnectionError (0x07) must route to RECEIVE_LOG_IN_FAIL_CONNECT in desktop client.',
  );

  const msgWin = readFileSync(new URL('../../src/source/UI/Windows/MsgWin.cpp', import.meta.url), 'utf8');
  const caseMatch = msgWin.match(/case\s+RECEIVE_LOG_IN_FAIL_CONNECT\s*:\s*([^;]+);/);
  assert.ok(caseMatch, 'MsgWin.cpp must handle RECEIVE_LOG_IN_FAIL_CONNECT');
  const keyMatch = caseMatch[1].match(/I18N::Game::([A-Za-z0-9_]+)/);
  assert.ok(keyMatch, 'MsgWin.cpp must use an I18N::Game accessor for RECEIVE_LOG_IN_FAIL_CONNECT');

  const enResx = readFileSync(new URL('../../src/Localization/Game.en.resx', import.meta.url), 'utf8');
  const viResx = readFileSync(new URL('../../src/Localization/Game.vi.resx', import.meta.url), 'utf8');

  const enValue = readResxByIdentifier(enResx, keyMatch[1]);
  const viValue = readResxByIdentifier(viResx, keyMatch[1]);
  assert.ok(enValue, `Game.en.resx must define key ${keyMatch[1]}`);
  assert.ok(viValue, `Game.vi.resx must define key ${keyMatch[1]}`);
  assert.match(enValue.toLowerCase(), /busy[\s\S]*try again later/);
  assert.match(viValue.toLowerCase(), /bận[\s\S]*thử lại sau/);

  const sessionTs = readFileSync(new URL('../src/net/session.ts', import.meta.url), 'utf8');
  assert.ok(sessionTs.includes(enValue), `session.ts must include exact EN text: ${enValue}`);
  assert.ok(sessionTs.includes(viValue), `session.ts must include exact VI text: ${viValue}`);

  const viOverrides = JSON.parse(readFileSync(new URL('../tools/lang/vi-overrides.json', import.meta.url), 'utf8'));
  const viJson = JSON.parse(readFileSync(new URL('../public/data/lang/vi.json', import.meta.url), 'utf8'));
  assert.equal(viOverrides[enValue], viValue);
  assert.equal(viJson.texts[enValue], viValue);
});

test('desktop InvalidPassword (RECEIVE_LOG_IN_FAIL_PASSWORD) displays localized account-or-password-incorrect EN/VI matching web client', () => {
  const wsClient = readFileSync(new URL('../../src/source/Network/Server/WSclient.cpp', import.meta.url), 'utf8');
  assert.match(
    wsClient,
    /case\s+0x00\s*:\s*[\s\S]{0,120}RECEIVE_LOG_IN_FAIL_PASSWORD/,
    'Server LoginResult.InvalidPassword (0x00) must route to RECEIVE_LOG_IN_FAIL_PASSWORD in desktop client.',
  );

  const msgWin = readFileSync(new URL('../../src/source/UI/Windows/MsgWin.cpp', import.meta.url), 'utf8');
  const caseMatch = msgWin.match(/case\s+RECEIVE_LOG_IN_FAIL_PASSWORD\s*:\s*([^;]+);/);
  assert.ok(caseMatch, 'MsgWin.cpp must handle RECEIVE_LOG_IN_FAIL_PASSWORD');
  const keyMatch = caseMatch[1].match(/I18N::Game::([A-Za-z0-9_]+)/);
  assert.ok(keyMatch, 'MsgWin.cpp must use an I18N::Game accessor for RECEIVE_LOG_IN_FAIL_PASSWORD');

  const enResx = readFileSync(new URL('../../src/Localization/Game.en.resx', import.meta.url), 'utf8');
  const viResx = readFileSync(new URL('../../src/Localization/Game.vi.resx', import.meta.url), 'utf8');

  const enValue = readResxByIdentifier(enResx, keyMatch[1]);
  const viValue = readResxByIdentifier(viResx, keyMatch[1]);
  assert.ok(enValue, `Game.en.resx must define key ${keyMatch[1]}`);
  assert.ok(viValue, `Game.vi.resx must define key ${keyMatch[1]}`);
  assert.match(enValue.toLowerCase(), /account or password is incorrect/);
  assert.match(viValue, /Sai tài khoản hoặc mật khẩu/);

  const controlProtocol = readFileSync(new URL('../../src/source/App/Control/ControlProtocol.cpp', import.meta.url), 'utf8');
  assert.match(controlProtocol, /RECEIVE_LOG_IN_FAIL_PASSWORD\s*,\s*"account or password is incorrect"/);

  const sessionTs = readFileSync(new URL('../src/net/session.ts', import.meta.url), 'utf8');
  assert.ok(sessionTs.includes(enValue), `session.ts must include exact EN text: ${enValue}`);
  assert.ok(sessionTs.includes(viValue), `session.ts must include exact VI text: ${viValue}`);

  const viOverrides = JSON.parse(readFileSync(new URL('../tools/lang/vi-overrides.json', import.meta.url), 'utf8'));
  const viJson = JSON.parse(readFileSync(new URL('../public/data/lang/vi.json', import.meta.url), 'utf8'));
  assert.equal(viOverrides[enValue], viValue);
  assert.equal(viJson.texts[enValue], viValue);
});
