import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const webRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const repoRoot = path.resolve(webRoot, '../..');

function loadServerCommands() {
  const dir = path.join(repoRoot, 'server/src/GameLogic/PlugIns/ChatCommands');
  const commands = new Set();
  for (const file of fs.readdirSync(dir)) {
    if (!file.endsWith('.cs')) continue;
    const text = fs.readFileSync(path.join(dir, file), 'utf8');
    for (const match of text.matchAll(/Command\s*=\s*"(\/[a-z0-9]+)"/gi)) {
      commands.add(match[1].toLowerCase());
    }
  }
  return commands;
}

function unescapeXml(s) {
  return s.replaceAll('&lt;', '<').replaceAll('&gt;', '>').replaceAll('&amp;', '&');
}

function loadResx(file) {
  const xml = fs.readFileSync(path.join(repoRoot, 'client/src/Localization', file), 'utf8');
  return new Map(
    [...xml.matchAll(/<data name="([^"]+)"[^>]*>\s*<value>([\s\S]*?)<\/value>/g)]
      .map(([, k, v]) => [unescapeXml(k), unescapeXml(v)]),
  );
}

test('help texts do not advertise /warp (server only handles /move) while command tokens stay intact', () => {
  const enResx = loadResx('Game.en.resx');
  const viResx = loadResx('Game.vi.resx');
  const viJson = JSON.parse(fs.readFileSync(path.join(webRoot, 'public/data/lang/vi.json'), 'utf8')).texts;
  const ovJson = JSON.parse(fs.readFileSync(path.join(webRoot, 'tools/lang/vi-overrides.json'), 'utf8'));

  // Command token compared against typed input in ChatInputBox.cpp:443 MUST stay '/warp'.
  assert.equal(enResx.get('/warp'), '/warp');
  // Help lines tell players '/move' because the server command is '/move'.
  assert.equal(enResx.get('/warp <world>: Warp to another world'), '/move <world>: Warp to another world');
  assert.equal(viResx.get('/warp <world>: Warp to another world'), '/move <bản đồ>: Đi đến bản đồ khác');
  // /exchange is the trade command.
  assert.equal(viJson['/exchange'], '/trade');
  assert.equal(ovJson['/exchange'], '/trade');

  for (const [k, v] of Object.entries(viJson)) {
    assert.equal(/(^|\s)\/warp(\s|$)/i.test(v), false, `vi.json value for "${k}" still mentions /warp: ${v}`);
  }
  for (const [k, v] of Object.entries(ovJson)) {
    assert.equal(/(^|\s)\/warp(\s|$)/i.test(v), false, `vi-overrides.json value for "${k}" still mentions /warp: ${v}`);
  }

  // No standalone command key ('/foo') in Game.vi.resx should alter the English command token.
  for (const [k, enVal] of enResx) {
    if (!/^\/[a-z0-9]+$/i.test(enVal)) continue;
    const viVal = viResx.get(k);
    if (viVal && viVal.startsWith('/') && viVal.toLowerCase() !== enVal.toLowerCase()) {
      assert.fail(`Game.vi.resx changed command token "${k}": EN="${enVal}" VI="${viVal}"`);
    }
  }
});

test('every slash command listed in HelpPages.cpp chat help exists on the server or is a known client command', () => {
  const serverCommands = loadServerCommands();
  assert.ok(serverCommands.has('/move'), 'server should expose /move');
  assert.ok(serverCommands.has('/war'), 'server should expose /war');
  assert.equal(serverCommands.has('/warp'), false, 'server does not expose /warp');

  // Client-side slash commands handled directly in the client UI, not ChatCommands plugins.
  const clientCommands = new Set(['/trade', '/party', '/guild', '/filter']);

  const enResx = loadResx('Game.en.resx');
  const chatHelpKeys = [
    '/trade(pointing player): trade',
    '/party(pointing player): form a party',
    '/guild(pointing player): form a guild',
    '/war <guild name>: Declare Guild War',
    '/warp <world>: Warp to another world',
    '/filter word1 word2: View Chats with word',
  ];

  for (const key of chatHelpKeys) {
    const value = enResx.get(key);
    assert.ok(value, `missing English help key: ${key}`);
    const match = value.match(/^(\/[a-z0-9]+)/i);
    assert.ok(match, `expected leading slash command in: ${value}`);
    const cmd = match[1].toLowerCase();
    assert.ok(
      serverCommands.has(cmd) || clientCommands.has(cmd),
      `help command "${cmd}" (from "${value}") does not exist on server or client allowlist`,
    );
  }
});
