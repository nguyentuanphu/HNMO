import test from 'node:test';
import assert from 'node:assert/strict';
import { classDisplayName } from '../public/js/net/session.js';
import { setSeason } from '../public/js/dataRoot.js';
import { loadSkillData } from '../public/js/game/skills.js';

test('classDisplayName returns exact EN and VI names for all 1st, 2nd, and 3rd classes', () => {
  // Muse Elf (class byte 10 = (2 << 2) | 2)
  assert.equal(classDisplayName(10, 2, 'en'), 'Muse Elf');
  assert.equal(classDisplayName(10, 2, 'vi'), 'Thánh Nữ');
  assert.equal(classDisplayName(8, 2, 'en'), 'Fairy Elf');
  assert.equal(classDisplayName(11, 2, 'en'), 'High Elf');

  // DW / DK / MG / DL / SUM / RF
  assert.equal(classDisplayName(0, 0, 'en'), 'Dark Wizard');
  assert.equal(classDisplayName(2, 0, 'en'), 'Soul Master');
  assert.equal(classDisplayName(3, 0, 'en'), 'Grand Master');
  assert.equal(classDisplayName(4, 1, 'en'), 'Dark Knight');
  assert.equal(classDisplayName(6, 1, 'en'), 'Blade Knight');
  assert.equal(classDisplayName(7, 1, 'en'), 'Blade Master');
  assert.equal(classDisplayName(12, 3, 'en'), 'Magic Gladiator');
  assert.equal(classDisplayName(13, 3, 'en'), 'Duel Master');
  assert.equal(classDisplayName(16, 4, 'en'), 'Dark Lord');
  assert.equal(classDisplayName(17, 4, 'en'), 'Lord Emperor');
  assert.equal(classDisplayName(20, 5, 'en'), 'Summoner');
  assert.equal(classDisplayName(22, 5, 'en'), 'Bloody Summoner');
  assert.equal(classDisplayName(23, 5, 'en'), 'Dimension Master');
  assert.equal(classDisplayName(24, 6, 'en'), 'Rage Fighter');
  assert.equal(classDisplayName(25, 6, 'en'), 'Fist Master');

  // VI spot checks
  assert.equal(classDisplayName(2, 0, 'vi'), 'Đại Pháp Sư');
  assert.equal(classDisplayName(6, 1, 'vi'), 'Kỵ Sĩ');
  assert.equal(classDisplayName(22, 5, 'vi'), 'Huyết Thuật Sĩ');
  assert.equal(classDisplayName(25, 6, 'vi'), 'Quyền Vương');
});

test('loadSkillData uses shared /data/Local/Eng/skill_eng.bmd on classic and arena (no season 404)', async () => {
  const prevFetch = globalThis.fetch;
  const requested = [];
  globalThis.fetch = async (url) => {
    requested.push(String(url));
    return new Response(new Uint8Array(104), { status: 200 });
  };
  try {
    setSeason('classic');
    await loadSkillData();
    assert.equal(requested.includes('/data/Local/Eng/skill_eng.bmd'), true);
    assert.equal(requested.some((u) => u.includes('/classic/Local/Eng/skill_eng.bmd')), false);

    requested.length = 0;
    setSeason('arena');
    await loadSkillData();
    assert.equal(requested.includes('/data/Local/Eng/skill_eng.bmd'), true);
    assert.equal(requested.some((u) => u.includes('/arena/Local/Eng/skill_eng.bmd')), false);
  } finally {
    setSeason('s6');
    globalThis.fetch = prevFetch;
  }
});
