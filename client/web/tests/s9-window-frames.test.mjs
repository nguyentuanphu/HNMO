import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import { hasSeasonNineFrame, SEASON_NINE_LOOK_DOCUMENTS } from '../public/js/ui/seasonNineLayout.js';
import { applySeasonNineArtStyle, S9_FALLBACK_WINDOW_CSS } from '../public/js/ui/seasonNineFallback.js';
import { setSeason } from '../public/js/dataRoot.js';

const __dirname = path.dirname(fileURLToPath(import.meta.url));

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
    'reconnect_dialog',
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

test('openDocument injects S9 art style directly into shadow root (not document.head) on s9 only', () => {
  const rmlSrc = readFileSync(path.join(__dirname, '../src/ui/rml.ts'), 'utf8');
  assert.match(rmlSrc, /applySeasonNineArtStyle\(shadow, S9_FALLBACK_WINDOW_CSS\)/);
  assert.doesNotMatch(rmlSrc, /syncSeasonNineLook\(/);

  const appended = [];
  const fakeShadow = {
    querySelector: (sel) => (sel === 'style[data-s9-art]' ? appended.find((n) => n.attrs['data-s9-art'] !== undefined) ?? null : null),
    appendChild: (node) => { appended.push(node); return node; },
  };
  const prevDoc = globalThis.document;
  globalThis.document = {
    createElement: () => ({
      attrs: {},
      textContent: '',
      setAttribute(k, v) { this.attrs[k] = v; },
    }),
  };
  try {
    setSeason('s6');
    applySeasonNineArtStyle(fakeShadow, S9_FALLBACK_WINDOW_CSS);
    assert.equal(appended.length, 0);

    setSeason('s9');
    applySeasonNineArtStyle(fakeShadow, S9_FALLBACK_WINDOW_CSS);
    assert.equal(appended.length, 1);
    assert.match(appended[0].textContent, /\/data\/Interface\/RmlUi\/themes\/s9\/art\/panel_scrim_s9\.png/);
    assert.match(appended[0].textContent, /\/data\/Interface\/RmlUi\/themes\/s9\/art\/btn_plate_s9\.png/);
    assert.match(appended[0].textContent, /\/data\/Interface\/RmlUi\/themes\/s9\/art\/header_plate_s9\.png/);
    assert.match(appended[0].textContent, /#panel > #back/);
    assert.match(appended[0].textContent, /#panel > \.hnmo-title-banner/);
    assert.match(appended[0].textContent, /height:\s*28px\s*!important/);
    assert.match(appended[0].textContent, /#c8c0b0/);
    assert.match(appended[0].textContent, /@media \(max-height:\s*480px\)/);
    assert.match(appended[0].textContent, /max-height:\s*calc\(100dvh - 12px\)\s*!important/);
    assert.match(appended[0].textContent, /#panel\[data-model="chat_command"\] > \.frame-piece/);
    assert.doesNotMatch(appended[0].textContent, /^#panel > \.frame-piece/m);
    assert.doesNotMatch(appended[0].textContent, /#btn_exit \{\s*display: none/);
    assert.match(appended[0].textContent, /#panel #cc_empty/);
    assert.doesNotMatch(appended[0].textContent, /box\.png|btn_s01\.png|btn_close01\.png/);
    assert.doesNotMatch(appended[0].textContent, /border-width:\s*0\s+8px|border:\s*12px/);
    assert.match(appended[0].textContent, /\.hnmo-btn/);
    assert.match(appended[0].textContent, /\.kanturu-btn/);
    assert.match(appended[0].textContent, /\.temple-btn/);
    assert.match(appended[0].textContent, /\.igs-btn/);
    assert.match(appended[0].textContent, /\.hnmo-close/);
    assert.match(appended[0].textContent, /#frame_corner_close/);
    assert.match(appended[0].textContent, /#igs_close/);
    assert.match(appended[0].textContent, /:not\(\.hnmo-tab\)/);
    assert.match(appended[0].textContent, /:not\(\.igs-page-btn\)/);
    assert.match(appended[0].textContent, /:not\(\.igs-icon-btn\)/);
    assert.match(appended[0].textContent, /:not\(\.modern-icon-btn-px\)/);
    assert.doesNotMatch(appended[0].textContent, /__S9_ART__/);
  } finally {
    setSeason('s6');
    globalThis.document = prevDoc;
  }
});
