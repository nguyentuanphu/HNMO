import assert from 'node:assert/strict';
import test from 'node:test';
import {
  computePercent,
  formatGuildRoster,
  formatPartyRoster,
  truncateCodePoints,
} from '../src/ui/socialRosterFormatter.ts';

test('computes clamped HP/MP percentages and truncates UTF-8 code points safely', () => {
  assert.equal(computePercent(50, 100), 50);
  assert.equal(computePercent(150, 100), 100);
  assert.equal(computePercent(-10, 100), 0);
  assert.equal(computePercent(10, 0), 0);

  // Surrogate pair emoji and Vietnamese diacritics must not split mid-code-point.
  const truncated = truncateCodePoints('Nguyễn🔥HoàngNam', 9);
  assert.equal(Array.from(truncated).length, 9);
  assert.equal(truncated.endsWith('…'), true);
  assert.equal(truncated.includes('🔥'), true);
});

test('formats Party roster with leader badge, coords, HP/MP %, and offline state in EN and VI', () => {
  const members = [
    {
      name: 'KnightLeader',
      hp: 800,
      maxHp: 1000,
      mp: 250,
      maxMp: 500,
      mapName: 'Lorencia',
      x: 125.9,
      y: 130.2,
      isLeader: true,
      online: true,
    },
    {
      name: 'ElfAway',
      hp: 400,
      maxHp: 400,
      mp: 100,
      maxMp: 100,
      mapName: 'Noria',
      x: 170,
      y: 110,
      online: false,
    },
  ];

  const en = formatPartyRoster(members, 'en');
  assert.equal(en[0].badge, '[Leader]');
  assert.equal(en[0].hpPercent, 80);
  assert.equal(en[0].mpPercent, 50);
  assert.equal(en[0].locationText, 'Lorencia (125, 130)');
  assert.equal(en[0].statusText, 'HP 80% · MP 50% · Lorencia (125, 130)');
  assert.equal(en[1].statusText, 'Offline');
  assert.equal(en[1].hpPercent, 0);

  const vi = formatPartyRoster(members, 'vi');
  assert.equal(vi[0].badge, '[Đội trưởng]');
  assert.equal(vi[1].statusText, 'Ngoại tuyến');
});

test('formats Guild roster with localized ranks, deterministic ordering, and online count', () => {
  const members = [
    { name: 'ZedMember', rank: 'member', online: true, level: 320, mapName: 'Devias' },
    { name: 'OffMaster', rank: 'master', online: false, level: 400 },
    { name: 'AlphaBM', rank: 'battleMaster', online: true, level: 380, mapName: 'Arena' },
    { name: 'BetaAssist', rank: 'assistant', online: true, level: 390, mapName: 'Lorencia' },
  ];

  const en = formatGuildRoster(members, 'en');
  assert.equal(en.onlineCount, 3);
  assert.equal(en.totalCount, 4);
  assert.equal(en.summaryText, 'Online: 3/4');
  assert.deepEqual(en.members.map((m) => m.rank), ['assistant', 'battleMaster', 'member', 'master']);
  assert.equal(en.members[0].rankLabel, 'Assistant');
  assert.equal(en.members[1].rankLabel, 'Battle Master');
  assert.equal(en.members[2].rankLabel, 'Member');
  assert.equal(en.members[3].rankLabel, 'Guild Master');
  assert.equal(en.members[3].statusText, 'Offline');

  const vi = formatGuildRoster(members, 'vi');
  assert.equal(vi.summaryText, 'Trực tuyến: 3/4');
  assert.equal(vi.members[0].rankLabel, 'Phó Hội');
  assert.equal(vi.members[1].rankLabel, 'Lãnh Đạo Trận');
  assert.equal(vi.members[2].rankLabel, 'Thành Viên');
  assert.equal(vi.members[3].rankLabel, 'Chủ Hội');
});
