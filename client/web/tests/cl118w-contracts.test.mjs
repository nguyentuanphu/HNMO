import assert from 'node:assert/strict';
import test from 'node:test';
import {
  DEFAULT_ENDGAME_FLAGS,
  getEndgameTabLabel,
  getVisibleEndgameTabs,
  resolveEndgameFlags,
} from '../src/ui/endgameAndArmoryGate.ts';

test('Endgame and Armory stay hidden by default, locked OFF on Classic, and render EN/VI on S6/S9', () => {
  assert.deepEqual(DEFAULT_ENDGAME_FLAGS, {
    runes: false,
    talents: false,
    crowns: false,
    rebirth: false,
    armory: false,
  });
  assert.deepEqual(getVisibleEndgameTabs('s6'), []);
  assert.deepEqual(getVisibleEndgameTabs('s9'), []);

  // Even when every flag is forced true, Classic 0.97d locks all Endgame & Armory tabs OFF.
  const allOn = { runes: true, talents: true, crowns: true, rebirth: true, armory: true };
  assert.deepEqual(resolveEndgameFlags('classic', allOn), DEFAULT_ENDGAME_FLAGS);
  assert.deepEqual(getVisibleEndgameTabs('classic', allOn), []);

  // S6.3 & S9 render enabled tabs cleanly in EN and VI.
  const s6Tabs = getVisibleEndgameTabs('s6', { runes: true, armory: true });
  assert.deepEqual(s6Tabs.map((t) => t.id), ['runes', 'armory']);
  assert.deepEqual(s6Tabs.map((t) => getEndgameTabLabel(t, 'en')), ['Runes', 'Armory']);
  assert.deepEqual(s6Tabs.map((t) => getEndgameTabLabel(t, 'vi')), ['Cổ ngữ', 'Kho trang bị']);

  const s9Tabs = getVisibleEndgameTabs('s9', allOn);
  assert.equal(s9Tabs.length, 5);
  assert.deepEqual(s9Tabs.map((t) => getEndgameTabLabel(t, 'vi')), [
    'Cổ ngữ',
    'Thiên phú',
    'Vương miện',
    'Trùng sinh',
    'Kho trang bị',
  ]);
});
