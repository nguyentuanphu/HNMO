import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, '..', '..', '..');
const rmlDir = path.join(repoRoot, 'client', 'src', 'bin', 'Data', 'Interface', 'RmlUi');

test('i527: legacy main_frame fills the disabled Cash Shop slot with the game empty-slot art without moving buttons', () => {
  const mainFrameRml = fs.readFileSync(path.join(rmlDir, 'main_frame.rml'), 'utf8');
  const legacyRcss = fs.readFileSync(path.join(rmlDir, 'themes', 'legacy', 'main_frame.rcss'), 'utf8');
  const modernRcss = fs.readFileSync(path.join(rmlDir, 'themes', 'modern', 'main_frame.rcss'), 'utf8');
  const s9FramesRcss = fs.readFileSync(path.join(rmlDir, 'themes', 's9', 's9_frames.rcss'), 'utf8');

  // main_frame.rml has #frame_cshop_empty inside #hud_strip as .frame-art with no click handler or tooltip.
  const emptyTagMatch = mainFrameRml.match(/<div\s+id="frame_cshop_empty"[^>]*>/);
  assert.ok(emptyTagMatch, '#frame_cshop_empty must exist in main_frame.rml');
  assert.match(emptyTagMatch[0], /class="[^"]*\bframe-art\b/);
  assert.doesNotMatch(emptyTagMatch[0], /data-event-click|data-attr-data-hint/);

  // Modern and S9 hide .frame-art so only Legacy (S6/Arena) renders the empty slot art.
  assert.match(modernRcss, /\.frame-art\b[^}]*display:\s*none/);
  assert.match(s9FramesRcss, /\.s9-frame\s+\.frame-art\b[^}]*display:\s*none/);

  // Legacy RCSS extends #hud_strip to 519dp and places #frame_cshop_empty at 489..519dp using Interface/newui_menu03.jpg (105,0,30,41).
  assert.match(legacyRcss, /#hud_strip\s*\{[^}]*width:\s*519dp;/);
  assert.match(legacyRcss, /#frame_cshop_empty\s*\{[^}]*left:\s*489dp;[^}]*width:\s*30dp;[^}]*decorator:\s*image\(mainframe-frame-cshop-empty\);/);
  assert.match(legacyRcss, /@spritesheet\s+mainframe-menu03-empty-sheet\s*\{\s*src:\s*"\.\.\/\.\.\/\.\.\/newui_menu03\.jpg";\s*mainframe-frame-cshop-empty:\s*105px\s+0px\s+30px\s+41px;\s*\}/);

  // Neighboring buttons keep fixed absolute offsets regardless of Cash Shop state.
  assert.match(legacyRcss, /#btn_cshop\s*\{\s*left:\s*1dp;/);
  assert.match(legacyRcss, /#btn_chainfo\s*\{\s*left:\s*31dp;/);
  assert.match(legacyRcss, /#btn_myinven\s*\{\s*left:\s*61dp;/);
  assert.match(legacyRcss, /#btn_friend\s*\{\s*left:\s*91dp;/);
  assert.match(legacyRcss, /#btn_window\s*\{\s*left:\s*121dp;/);
});
