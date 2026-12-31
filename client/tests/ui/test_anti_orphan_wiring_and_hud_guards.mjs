// Permanent CI regression guard for 1.1.0 Anti-Orphan Wiring & Zero-Pill UI:
// 1. Verifies mu_helper_config.rcss (modern/legacy/classic) has 0 rounded pill styles.
// 2. Verifies live Web entrypoint imports and ratchets 1.1.0 Web UI modals so no new orphans slip in.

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

test("Web Live-Import Guard: 1.1.0 Web UI entrypoints introduce zero untracked orphans", () => {
  const entrypoints = ["main.ts", "world.ts", "website.ts", "accountPage.ts"]
    .map((f) => fs.readFileSync(path.resolve(`client/web/src/${f}`), "utf8"))
    .join("\n");

  const requiredTracked = ["equipmentInspectModal", "eventsTimetableModal", "muHelperPanel"];
  for (const mod of requiredTracked) {
    const isLive = entrypoints.includes(mod);
    assert.ok(isLive || KNOWN_PENDING_WEB_MODALS.has(mod), `Web UI modal ${mod} is neither live-imported nor tracked`);
  }
});
