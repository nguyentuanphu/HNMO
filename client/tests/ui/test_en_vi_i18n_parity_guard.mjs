// Guard for EN/VI i18n key parity and placeholder parity across Desktop (.resx) and Web (vi-overrides.json).

import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import test from "node:test";

function parseResx(filePath) {
  const xml = fs.readFileSync(filePath, "utf8");
  const map = new Map();
  const rx = /<data\s+name="([^"]+)"[^>]*>\s*<value>([\s\S]*?)<\/value>/g;
  let match;
  while ((match = rx.exec(xml)) !== null) {
    map.set(match[1], match[2]);
  }
  return map;
}

function extractPlaceholders(text) {
  return (text.match(/\{\d+\}|\{\{[^}]+\}\}|%[sdifux]/g) || []).sort().join(",");
}

test("Desktop Game.en.resx and Game.vi.resx have zero empty VI values and 100% placeholder parity", () => {
  const en = parseResx(path.resolve("client/src/Localization/Game.en.resx"));
  const vi = parseResx(path.resolve("client/src/Localization/Game.vi.resx"));

  assert.ok(en.size > 1000, `Expected >1000 EN keys, got ${en.size}`);
  assert.ok(vi.size > 1000, `Expected >1000 VI keys, got ${vi.size}`);

  // All shared keys must have non-empty VI values and matching placeholders ({0}, %s, %d, etc.).
  const emptyInVi = [...vi.entries()].filter(([, v]) => v.trim().length === 0).map(([k]) => k);
  assert.deepEqual(emptyInVi.slice(0, 10), [], `Empty VI values in Game.vi.resx (${emptyInVi.length} total)`);

  const phMismatches = [...en.keys()].filter(
    (k) => vi.has(k) && extractPlaceholders(en.get(k)) !== extractPlaceholders(vi.get(k))
  );
  assert.deepEqual(
    phMismatches.slice(0, 10),
    [],
    `Placeholder mismatches between EN and VI (${phMismatches.length} total)`
  );
});

test("Web vi-overrides.json has non-empty Vietnamese strings and valid placeholder syntax", () => {
  const overridesPath = path.resolve("client/web/tools/lang/vi-overrides.json");
  const data = JSON.parse(fs.readFileSync(overridesPath, "utf8"));
  const entries = Object.entries(data).filter(([k]) => !k.startsWith("_"));
  assert.ok(entries.length > 50, `Expected >50 Web VI overrides, got ${entries.length}`);

  for (const [key, val] of entries) {
    assert.equal(typeof val, "string", `Web VI override ${key} must be a string`);
    assert.ok(val.trim().length > 0, `Web VI override ${key} must not be empty`);
    assert.equal(
      extractPlaceholders(key),
      extractPlaceholders(val),
      `Placeholder mismatch in Web vi-overrides.json for key: ${key}`
    );
  }
});
