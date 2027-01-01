import test from 'node:test';
import assert from 'node:assert/strict';
import { hasSeasonNineFrame, SEASON_NINE_LOOK_DOCUMENTS } from '../public/js/ui/seasonNineLayout.js';

test('server_select is included in Season 9 DOCUMENTS', () => {
  assert.equal(hasSeasonNineFrame('server_select'), true);
});

test('SEASON_NINE_LOOK_DOCUMENTS covers all approved windows without S9 files and skips scoreboards/Auto Play', () => {
  const expected = [
    'generic_menu_dialog',
    'window_menu',
    'message_box_view',
    'chat_command',
    'npc_quest',
    'lucky_item',
    'in_game_shop',
    'devil_square_enter',
    'kanturu_enter',
    'cursed_temple_enter',
    'hnmo_community',
    'hnmo_gift_codes',
    'hnmo_guild_levels',
    'hnmo_missions',
    'hnmo_onboarding',
    'hnmo_perf_report',
    'hnmo_top_races',
    'hnmo_world_bosses',
  ];
  for (const name of expected) {
    assert.equal(SEASON_NINE_LOOK_DOCUMENTS.has(name), true, `missing ${name}`);
    assert.equal(hasSeasonNineFrame(name), false, `${name} should use syncSeasonNineLook fallback, not DOCUMENTS`);
  }

  const excluded = [
    'crywolf',
    'siege_warfare',
    'battle_soccer_score',
    'duel_watch_frame',
    'duel_watch_spectators',
    'doppelganger_frame',
    'empire_guardian_timer',
    'cursed_temple_result',
    'cursed_temple_system',
    'mu_helper_detail',
  ];
  for (const name of excluded) {
    assert.equal(SEASON_NINE_LOOK_DOCUMENTS.has(name), false, `${name} must stay excluded`);
  }
});
