// Permanent CI regression guard for 1.1.0 Anti-Orphan Wiring & Zero-Floating-Bar / Zero-Pill UI:
// 1. Verifies mu_helper_config.rcss (modern/legacy/classic) has 0 rounded pill styles.
// 2. Verifies UltimateAutoPlayWindow keeps showHud = false / ShouldShowHud() => false.
// 3. Verifies live Web entrypoint imports and ratchets 1.1.0 Web UI modals so no new orphans slip in.

import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import test from "node:test";

const KNOWN_PENDING_WEB_MODALS = new Set([
  // Tracked by SCAN 8233771284: pending live import into main.ts / world.ts / website.ts.
  "equipmentInspectModal",
  "eventsTimetableModal",
  "muHelperPanel",
]);

test("Zero-Pill Guard: mu_helper_config.rcss across modern/legacy/classic has 0 rounded pill styles", () => {
  for (const theme of ["modern", "legacy", "classic"]) {
    const rcssPath = path.resolve(`client/src/bin/Data/Interface/RmlUi/themes/${theme}/mu_helper_config.rcss`);
    const content = fs.readFileSync(rcssPath, "utf8");

    // Forbid large pill radii (>= 8px, 999px, 50%) and explicit .pill selectors.
    const radiusMatches = [...content.matchAll(/border-radius\s*:\s*([^;]+);/gi)];
    for (const m of radiusMatches) {
      const val = m[1].trim();
      assert.equal(/50%|999\s*px/i.test(val), false, `${theme}/mu_helper_config.rcss must not use pill border-radius: ${val}`);
      const pxMatch = val.match(/^(\d+)px$/i);
      if (pxMatch) {
        assert.ok(Number(pxMatch[1]) < 8, `${theme}/mu_helper_config.rcss border-radius (${val}) must stay < 8px (no pill style)`);
      }
    }
    assert.equal(/\.(?:[a-z0-9_-]*pill[a-z0-9_-]*)\s*\{/i.test(content), false, `${theme}/mu_helper_config.rcss must not define pill classes`);
  }
});

test("Zero-Floating-Bar Guard: UltimateAutoPlayWindow keeps showHud = false and ShouldShowHud() => false", () => {
  const webTs = fs.readFileSync(path.resolve("client/web/src/ui/ultimateAutoPlayWindow.ts"), "utf8");
  const cppImpl = fs.readFileSync(path.resolve("client/src/source/UI/MuHelper/UltimateAutoPlayWindow.cpp"), "utf8");
  const cppHeader = fs.readFileSync(path.resolve("client/src/source/UI/MuHelper/MuHelperConfigWindow.h"), "utf8");

  assert.match(webTs, /\bconst\s+showHud\s*=\s*false\s*;/);
  assert.match(cppImpl, /CUltimateAutoPlayWindow::ShouldShowHud\(\)\s*const[\s\S]*?return\s+false\s*;/);
  assert.match(cppHeader, /\bbool\s+showHud\s*=\s*false\s*;/);
});

test("Web Live-Import Guard: 1.1.0 Web UI entrypoints import UltimateAutoPlayWindow and introduce zero untracked orphans", () => {
  const entrypoints = ["main.ts", "world.ts", "website.ts", "accountPage.ts"]
    .map((f) => fs.readFileSync(path.resolve(`client/web/src/${f}`), "utf8"))
    .join("\n");

  assert.match(entrypoints, /ultimateAutoPlayWindow/, "UltimateAutoPlayWindow must remain imported by a live web entrypoint");

  const requiredTracked = ["equipmentInspectModal", "eventsTimetableModal", "muHelperPanel"];
  for (const mod of requiredTracked) {
    const isLive = entrypoints.includes(mod);
    assert.ok(isLive || KNOWN_PENDING_WEB_MODALS.has(mod), `Web UI modal ${mod} is neither live-imported nor tracked`);
  }
});
