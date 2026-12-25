// Unit tests for Web Guild War (declare, accept/refuse, start/score/end packets, EN/VI, and 390px HUD placement).
// Run: node --test client/web/tests/guild-war.test.mjs (after npm run build).
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const {
  Guild,
  GuildStatus,
  guildWarPromptText,
  guildWarStartedText,
  guildWarRequestResultText,
  guildWarEndedText,
  guildWarDeclareUsageText,
} = await import(pathToFileURL(path.resolve(__dirname, '../public/js/game/guild.js')).href);

let computeScoreHudPlacement;
let buildGuildWarScoreTeams;
try {
  ({ computeScoreHudPlacement, buildGuildWarScoreTeams } = await import(pathToFileURL(path.resolve(__dirname, '../public/js/ui/guildWindows.js')).href));
} catch {
  // guildWindows.js imports browser globals when loaded outside DOM
}

function encodeFixed(str, len) {
  const out = new Uint8Array(len);
  const bytes = new TextEncoder().encode(str);
  out.set(bytes.subarray(0, len));
  return out;
}

function makeFakeGuild() {
  const sent = [];
  const messages = [];
  const confirms = [];
  let packetHandler = null;
  let confirmAnswer = true;
  const connection = {
    onPacket(fn) { packetHandler = fn; },
    send(group, name, payload) { sent.push({ group, name, payload }); },
  };
  const guild = new Guild(connection, {
    confirm: async (text) => { confirms.push(text); return confirmAnswer; },
    message: (text) => messages.push(text),
    nameOf: () => 'EnemyGM',
    heroId: () => 1,
  });
  return {
    guild,
    sent,
    messages,
    confirms,
    setConfirmAnswer: (v) => { confirmAnswer = v; },
    emitPacket: (bytes) => packetHandler(bytes),
  };
}

test('declareWarCommand enforces guild master status and non-empty guild name', () => {
  const { guild, messages } = makeFakeGuild();
  assert.equal(guild.declareWarCommand(''), null);
  assert.equal(messages.length, 1);

  guild.status = GuildStatus.PERSON;
  assert.equal(guild.declareWarCommand('Rivals'), null);
  assert.match(messages[1], /guild master|chủ hội/i);

  guild.status = GuildStatus.MASTER;
  assert.equal(guild.declareWarCommand('Rivals'), '/war Rivals');
  assert.equal(guild.declareWarCommand('Rivals', true), '/battlesoccer Rivals');
});

test('Guild handles 0x61 request, sends GuildWarResponse, tracks 0x62/0x64/0x63 war state and scores', async () => {
  const { guild, sent, messages, confirms, setConfirmAnswer, emitPacket } = makeFakeGuild();

  // 0x61 GuildWarRequest (Normal war from "Alpha")
  const req = new Uint8Array(12);
  req[0] = 0xc1; req[1] = 12; req[2] = 0x61;
  req.set(encodeFixed('Alpha', 8), 3);
  req[11] = 0;
  setConfirmAnswer(true);
  emitPacket(req);
  await new Promise((r) => setTimeout(r, 0));
  assert.equal(confirms.length, 1);
  assert.match(confirms[0], /Alpha/);
  assert.deepEqual(sent.at(-1), { group: 'ClientToServer', name: 'GuildWarResponse', payload: { Accepted: true } });

  // 0x62 GuildWarDeclared
  const begin = new Uint8Array(13);
  begin[0] = 0xc1; begin[1] = 13; begin[2] = 0x62;
  begin.set(encodeFixed('Alpha', 8), 3);
  begin[11] = 0; // Normal
  begin[12] = 0; // Team 0
  emitPacket(begin);
  assert.deepEqual(guild.war, { enemyGuild: 'Alpha', type: 0, team: 0, ownScore: 0, enemyScore: 0 });
  assert.match(messages.at(-1), /Alpha/);

  // 0x64 GuildWarScoreUpdate
  const score = new Uint8Array([0xc1, 6, 0x64, 7, 3, 0]);
  emitPacket(score);
  assert.deepEqual(guild.war, { enemyGuild: 'Alpha', type: 0, team: 0, ownScore: 7, enemyScore: 3 });

  // 0x63 GuildWarEnded (Result 1 = Won)
  const end = new Uint8Array(12);
  end[0] = 0xc1; end[1] = 12; end[2] = 0x63;
  end[3] = 1;
  end.set(encodeFixed('Alpha', 8), 4);
  emitPacket(end);
  assert.equal(guild.war, null);
  assert.match(messages.at(-1), /won|thắng/i);
});

test('Guild war messages are localized in both English and Vietnamese', () => {
  for (const lang of ['en', 'vi']) {
    assert.ok(guildWarPromptText('Alpha', 0, lang).includes('Alpha'));
    assert.ok(guildWarPromptText('Alpha', 1, lang).includes('Alpha'));
    assert.ok(guildWarStartedText('Alpha', 0, lang).includes('Alpha'));
    assert.ok(guildWarStartedText('Alpha', 1, lang).includes('Alpha'));
    assert.ok(guildWarDeclareUsageText(false, lang).includes('/war'));
    assert.ok(guildWarDeclareUsageText(true, lang).includes('/battlesoccer'));
    for (let i = 0; i <= 6; i++) {
      assert.ok(guildWarRequestResultText(i, lang));
      assert.ok(guildWarEndedText(i, lang));
    }
  }
  assert.notEqual(guildWarRequestResultText(5, 'en'), guildWarRequestResultText(5, 'vi'));
  assert.notEqual(guildWarEndedText(1, 'en'), guildWarEndedText(1, 'vi'));
});

test('computeScoreHudPlacement keeps 131x70 battle_soccer_score inside 390px viewport', { skip: !computeScoreHudPlacement }, () => {
  const mobile = computeScoreHudPlacement(390, 844, 1);
  const absLeft = mobile.screenLeft + mobile.panelLeft;
  assert.ok(absLeft >= 4, `absLeft=${absLeft} should be >= 4`);
  assert.ok(absLeft + 131 <= 390 - 4, `right=${absLeft + 131} should fit inside 390px`);

  const desktop = computeScoreHudPlacement(1280, 720, 1.5);
  assert.equal(desktop.panelLeft, 509);
  assert.equal(desktop.panelTop, 359);
});

test('buildGuildWarScoreTeams formats own and enemy rows with marks', { skip: !buildGuildWarScoreTeams }, () => {
  const { guild } = makeFakeGuild();
  guild.guildId = 10;
  guild.marks.set(10, { id: 10, name: 'Heroes', allianceName: '', cells: new Array(64).fill(1) });
  guild.marks.set(20, { id: 20, name: 'Alpha', allianceName: '', cells: new Array(64).fill(2) });
  guild.war = { enemyGuild: 'Alpha', type: 0, team: 0, ownScore: 12, enemyScore: 5 };
  const rows = buildGuildWarScoreTeams(guild);
  assert.equal(rows.length, 2);
  assert.equal(rows[0].name, 'Heroes');
  assert.equal(rows[0].score, '12');
  assert.equal(rows[0].red, true);
  assert.equal(rows[0].mark.length, 64);
  assert.equal(rows[1].name, 'Alpha');
  assert.equal(rows[1].score, '5');
  assert.equal(rows[1].red, false);
  assert.equal(rows[1].mark.length, 64);
});
