// Guard test for CL-123c: ensures RCSS dropdown/popup/tooltip overlay rules across all themes
// have explicit opaque backgrounds and z-index >= 2 so underlying controls never bleed through.

import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import test from "node:test";

function walkRcss(dir) {
  const results = [];
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) {
      results.push(...walkRcss(full));
    } else if (entry.name.endsWith(".rcss")) {
      results.push(full);
    }
  }
  return results;
}

test("CL123c all theme dropdown-list and row-tip overlay rules have opaque background and z-index >= 2", () => {
  const themesDir = path.resolve("client/src/bin/Data/Interface/RmlUi/themes");
  const files = walkRcss(themesDir);
  assert.ok(files.length > 0, "Expected RCSS theme files under themes/");

  let checkedRules = 0;
  for (const file of files) {
    const stripped = fs.readFileSync(file, "utf8").replace(/\/\*[\s\S]*?\*\//g, "");
    const ruleRegex = /([^{}]+)\{([^{}]+)\}/g;
    let match;
    while ((match = ruleRegex.exec(stripped)) !== null) {
      const selector = match[1].trim().replace(/\s+/g, " ");
      const body = match[2];

      const isDropdownList = /(^|\s|\.)option-dropdown-list$/.test(selector)
        && !selector.includes(".option-opens-up")
        && !selector.includes(",");
      const isRowTip = /(^|\s|\.)opt-row-tip$/.test(selector) && !selector.includes(":hover");
      if (!isDropdownList && !isRowTip) {
        continue;
      }

      checkedRules++;
      const rel = path.relative(themesDir, file);
      const hasOpaqueDecorator = /decorator\s*:\s*(ninepatch|tiled-box|image)\s*\(/i.test(body);
      if (!hasOpaqueDecorator) {
        assert.equal(
          /background-color\s*:\s*transparent/i.test(body),
          false,
          `${rel} (${selector}) must not use background-color: transparent`
        );
        assert.ok(
          /background-color\s*:/i.test(body),
          `${rel} (${selector}) must declare an explicit opaque background-color`
        );
      }

      const zMatch = body.match(/z-index\s*:\s*(-?\d+)/i);
      assert.ok(zMatch, `${rel} (${selector}) must declare z-index`);
      assert.ok(Number(zMatch[1]) >= 2, `${rel} (${selector}) z-index must be >= 2 (got ${zMatch[1]})`);
    }
  }

  assert.ok(checkedRules >= 6, `Expected >= 6 dropdown/tooltip overlay rules, checked ${checkedRules}`);
});
