// Web game style guard:
// Every player-visible window, frame, button, bar, or resize/scrollbar chrome in the web game must
// come from game artwork (Data/Interface/** via gameArt.ts / touchArt.ts / RML themes), not
// custom flat boxes or CSS gradients.
//
// Short documented allowlist (each with its reason):
//  1. Pre-texture initial fallback (overridden with `background: transparent`/`none` once gameArt / touchArt loads)
//  2. Plain-text readability, tooltip, overhead label, selection highlight, and debug backdrops
//  3. Modal / screen dimming overlays and keyboard `:focus-visible` accessibility rings
//  4. Game life, build-progress, EXP, cooldown, and zone status bars
//  5. Website/account portal UI outside in-world game artwork (website-*.css, account-*.css, home.css, login/guide/PWA/escrow)
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const WEB_ROOT = path.resolve(__dirname, '..');
const PUBLIC_DIR = path.join(WEB_ROOT, 'public');
const UI_SRC_DIR = path.join(WEB_ROOT, 'src/ui');
const DATA_INTERFACE_DIR = path.resolve(WEB_ROOT, '../src/bin/Data/Interface');
const DATA_DIR = path.resolve(WEB_ROOT, '../src/bin/Data');

// Reason: Website/account/guide portal pages live outside in-world game HUD/windows.
const ALLOWED_PUBLIC_PORTAL_CSS = new Set([
  'account-dashboard.css',
  'account-profile-preview.css',
  'home.css',
  'website-build-planner.css',
  'website-event-guide.css',
  'website-fonts.css',
  'website-information.css',
  'website-item-guide.css',
  'website-server-guide.css',
  'website-shell.css',
  'website-themes.css',
  'website-tracker.css',
]);

// Reason: Each entry has a single documented purpose (never flat window/button chrome).
const ALLOWED_UI_FLAT_STYLE_FILES = new Map([
  ['gameArt.ts', 'pre-texture LAYOUT fallback overridden with transparent + game art in LOOK; backdrop dim; focus ring'],
  ['rcssUnits.ts', 'RCSS-to-CSS compiler helper parsing background: declarations'],
  ['rml.ts', 'RML/RCSS runtime style compiler emitting background: none/url() declarations'],
  ['touchArt.ts', 'game-art LOOK overrides for touch HUD + light-to-alpha masks'],
  ['seasonNineFallback.ts', 'Season 9 PNG frame, title and button pictures for windows without a layout of their own'],
  ['seasonNineLook.ts', 'Season 9 PNG sprite background/border-image rules emitted via at(...) helper'],
  ['mobileHud.ts', 'pre-texture initial paint overridden by touchArt.ts LOOK + toast/hint text readability + life/cooldown fills'],
  ['touchControls.ts', 'pre-texture initial paint overridden by touchArt.ts LOOK'],
  ['combatOverlay.ts', 'native RGB monster health bars and overhead name label'],
  ['powerSaverOverlay.ts', 'screen dimming overlay for phone AutoPlay power saver (rule 3) with bag-full warning banner'],
  ['fieldEventWindows.ts', 'overhead Kalima gate text label and .hnmo-build-bar native progress indicator'],
  ['itemTooltipView.ts', 'native RenderTipTextList black tooltip box and item highlight line bands'],
  ['instanceEventWindows.ts', 'plain text hover tooltip (.hnmo-temple-tooltip) in Illusion Temple'],
  ['gensWindow.ts', 'plain overhead text badge for Gens status'],
  ['screenshot.ts', 'modal dimming backdrop (#hnmoShare) and JPG caption plate; dialog chrome uses .hnmo-panel/.hnmo-btn'],
  ['escrowWindow.ts', 'external P2P VietQR payment/order portal modal outside game artwork'],
  ['pwaInstall.ts', 'browser PWA install banner outside game artwork'],
  ['miniMap.ts', 'mini-map legend inherits hnmo-frame tiled-box via gameArtStyle; only marker arrow colors remain'],
  ['friendWindows.ts', 'resize grip uses win_resize.tga via gameArtStyle; transparent button/drag strips only'],
  ['realmStatusBar.ts', 'realm status bar uses hnmo-frame tiled-box and #realmRetry uses gameButtonLook via gameArtStyle'],
  ['autoPlayHnmoTabs.ts', 'owner-approved own drawing: the Auto Play window is the one exception to game artwork'],
  ['personalShop.ts', 'transparent layout buttons/inputs inside RML/gameArt shell'],
  ['pentagramWindow.ts', 'transparent button wrapper around pentagram item slot artwork'],
  ['cashShop.ts', 'tooltip lines data model (no flat window chrome)'],
  ['characterWindow.ts', 'tooltip lines data model (no flat window chrome)'],
  ['masterLevelWindow.ts', 'tooltip lines data model (no flat window chrome)'],
  ['buffStrip.ts', 'tooltip lines data model (no flat window chrome)'],
  ['itemCompareTooltip.ts', 'tooltip lines data model (no flat window chrome)'],
  ['onboardingWindow.ts', 'guide button uses the game button art via gameArtStyle; only the side widths of that picture are set'],
  ['liveWatch.ts', 'black #000 iframe canvas backdrop for account-page live spectator view (live-watch.html)'],
  ['windowLook.ts', 'owner-approved SVG frame/header, dark bevelled panel, stat boxes, and + button styling for web windows'],
]);

// Reason: Only owner-approved window look palettes may use CSS gradients outside game artwork.
const ALLOWED_UI_GRADIENT_FILES = new Map([
  ['windowLook.ts', 'owner-approved dark bevelled panel, EXP fill, stat-line fade, and + button gradients'],
  ['autoPlayHnmoTabs.ts', 'owner-approved own drawing of the Auto Play window: metal frame, header, active tab, buttons'],
]);

// index.html selectors explicitly allowlisted (website/login portal, dimming overlays, plain text labels, scrollbars, helper panels).
const ALLOWED_INDEX_STYLE_FRAGMENTS = [
  ':root', 'html, body', 'html.hnmo-store-mode', '.chip', 'select, input', '#loading', '#track', '#bar',
  '#login', '.saved-account', '.panel', 'fieldset', '.row', '.split', 'details', '.buttons', 'button',
  'a.website-login', '.choices', '.choice', ':root body.stage-world', 'body:not(.stage-world)',
  '#stageServers', 'body.stage-failed', '#stageError', 'body:not(.character-stage)', '* {', '*::-webkit-scrollbar', ':root body.stage-world .website-back-home',
  'body[data-website-page="game"]', 'body.hnmo-offline', '#stageLabels', '#stageBrand', '.stage-label',
  'body:not(.dev-login)', 'body.ticket-entry', 'body.stage-pending', 'body.loading-bar', '@media',
  '#stagePlates', 'body.stage-dialog', '.season-badge', '#loginError', '.hint',
  '#labels', '.label', '.community', '.login-news', '.language-picker',
  '.hud', '.hnmo-guide-button',
  '@keyframes hnmo-guide-flash', 'body.hnmo-modern-hud', '#guide', '#hnmoCommunityCorner', '.map-picker',
  '.hnmo-vault-pages', '.hnmo-stacks-',
];

function stripCssComments(css) {
  return css.replace(/\/\*[\s\S]*?\*\//g, '');
}

test('public/*.css contains only allowlisted website/portal stylesheets (no new flat game CSS)', () => {
  const cssFiles = fs.readdirSync(PUBLIC_DIR).filter((f) => f.endsWith('.css')).sort();
  const unexpected = cssFiles.filter((f) => !ALLOWED_PUBLIC_PORTAL_CSS.has(f));
  assert.deepEqual(unexpected, [], `Unexpected CSS file(s) in client/web/public/: ${unexpected.join(', ')}`);
});

test('game UI modules under src/ui do not introduce CSS gradients or un-allowlisted flat boxes', () => {
  const tsFiles = fs.readdirSync(UI_SRC_DIR).filter((f) => f.endsWith('.ts') && !f.endsWith('.d.ts')).sort();
  for (const file of tsFiles) {
    const src = fs.readFileSync(path.join(UI_SRC_DIR, file), 'utf8');
    // Rule: no linear-gradient or radial-gradient in any web game UI module (unless explicitly allowlisted).
    if (!ALLOWED_UI_GRADIENT_FILES.has(file)) {
      assert.equal(
        /(?:linear|radial)-gradient\s*\(/i.test(src),
        false,
        `${file} uses a CSS gradient instead of game artwork`,
      );
    }

    const hasFlatStyle = /(?:background(?:-color)?\s*:(?!\s*(?:none\b|transparent\b|inherit\b|url\())['"]?[^;\n}]+|border(?:-(?:width|color|style|radius))?\s*:(?!\s*(?:0\b|none\b|transparent\b))['"]?[^;\n}]+)/i.test(
      src,
    );
    if (hasFlatStyle) {
      assert.ok(
        ALLOWED_UI_FLAT_STYLE_FILES.has(file),
        `${file} introduces non-transparent background/border styling outside the documented web UI allowlist`,
      );
    }
  }
});

test('web friend window resize grip and mini-map legend use game artwork instead of gradients or flat rounded boxes', () => {
  const friendSrc = fs.readFileSync(path.join(UI_SRC_DIR, 'friendWindows.ts'), 'utf8');
  assert.equal(/linear-gradient/i.test(friendSrc), false, 'friendWindows.ts must not use a CSS gradient for resize grip');
  assert.match(friendSrc, /gameArtStyle\([^)]*hnmo-shell-resize[^)]*hnmo-resize-grip/, 'friendWindows.ts must attach win_resize.tga decorator via gameArtStyle');

  const miniMapSrc = fs.readFileSync(path.join(UI_SRC_DIR, 'miniMap.ts'), 'utf8');
  assert.equal(/background:rgba\(12,15,24,0\.82\)/i.test(miniMapSrc), false, 'miniMap.ts legend must not use a flat slate box');
  assert.match(miniMapSrc, /gameArtStyle\([^)]*hnmo-minimap-legend[^)]*hnmo-frame-tl/, 'miniMap.ts legend must use hnmo-frame game artwork');

  const realmBarSrc = fs.readFileSync(path.join(UI_SRC_DIR, 'realmStatusBar.ts'), 'utf8');
  assert.equal(/borderRadius:\s*'8px'|rgba\(10,\s*13,\s*20/i.test(realmBarSrc), false, 'realmStatusBar.ts must not use a flat rounded slate box');
  assert.match(realmBarSrc, /gameArtStyle\([^)]*hnmo-realm-status[^)]*hnmo-frame-tl/, 'realmStatusBar.ts must use hnmo-frame game artwork');

  const gameArtSrc = fs.readFileSync(path.join(UI_SRC_DIR, 'gameArt.ts'), 'utf8');
  assert.match(gameArtSrc, /win_resize\.tga/, 'gameArt.ts must declare win_resize.tga in MORE_PICTURES');
  assert.match(gameArtSrc, /input:is\(\[type="checkbox"\],\s*\[type="radio"\]\)\s*\{[^}]*width:\s*16px;\s*height:\s*16px;/, 'gameArt.ts checkbox size must match op2_ch.tga (16x16)');
  assert.match(gameArtSrc, /\.hnmo-panel,\s*\.hnmo-modal\s*\{[^}]*background:\s*transparent;/, 'gameArt.ts LOOK must clear panel fallback background');
  assert.match(gameArtSrc, /\.hnmo-btn\s*\{[^}]*background:\s*transparent;/, 'gameArt.ts LOOK must clear button fallback background');

  const touchArtSrc = fs.readFileSync(path.join(UI_SRC_DIR, 'touchArt.ts'), 'utf8');
  assert.match(touchArtSrc, /html:root:root\s+:is\(\.mh-bar,\s*\.mh-targetbar-track\)\s*\{\s*background:\s*none;/, 'touchArt.ts must replace touch HUD fallback bar background');
  assert.match(touchArtSrc, /html:root:root\s+\.mh-avatar\s*\{\s*background:\s*none;/, 'touchArt.ts must replace mobile avatar fallback background');
});

test('all game texture files referenced in web gameArt.ts and touchArt.ts exist in Data', () => {
  const referenced = [];
  for (const file of ['gameArt.ts', 'touchArt.ts']) {
    const src = fs.readFileSync(path.join(UI_SRC_DIR, file), 'utf8');
    for (const m of src.matchAll(/\.\.\/\.\.\/\.\.\/([^"'\s)]+\.(?:tga|jpg|png))/gi)) {
      referenced.push({ file, asset: path.join(DATA_INTERFACE_DIR, m[1].replace(/\.(tga|jpg)$/i, (ext) => ext.toLowerCase() === '.tga' ? '.OZT' : '.OZJ')) });
    }
    for (const m of src.matchAll(/\/data\/Effect\/([^"'\s`]+\.(?:jpg|tga|png))/gi)) {
      referenced.push({ file, asset: path.join(DATA_DIR, 'Effect', m[1].replace(/\.jpg$/i, '.OZJ').replace(/\.tga$/i, '.OZT')) });
    }
  }
  assert.ok(referenced.length >= 8);
  for (const { file, asset } of referenced) {
    assert.ok(fs.existsSync(asset), `${file} references missing game texture ${asset}`);
  }
});

test('index.html inline <style> has no un-allowlisted flat gradient or decorative rules', () => {
  const html = fs.readFileSync(path.join(PUBLIC_DIR, 'index.html'), 'utf8');
  const styleMatch = html.match(/<style>([\s\S]*?)<\/style>/i);
  assert.ok(styleMatch, 'index.html inline <style> block expected');
  const css = stripCssComments(styleMatch[1]).replace(/@keyframes\s+hnmo-guide-flash\s*\{[\s\S]*?\}\s*\}/g, '');

  // Every selector block containing background/border/gradient must belong to the short documented portal/label/overlay allowlist.
  const blockRegex = /([^{}]+)\{([^{}]*)\}/g;
  for (const m of css.matchAll(blockRegex)) {
    const selector = m[1].trim();
    const body = m[2];
    if (!/(?:background(?:-color)?|border(?:-radius)?|gradient)/i.test(body)) continue;
    const allowlisted = ALLOWED_INDEX_STYLE_FRAGMENTS.some((frag) => selector.includes(frag));
    assert.ok(allowlisted, `index.html <style> rule "${selector}" sets background/border/gradient outside documented allowlist`);
  }
});
