import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";

const websiteTs = fs.readFileSync(
  path.resolve(import.meta.dirname, "../src/website.ts"),
  "utf8",
);

test("home.html website.ts defines Arena copy branch and hides master columns for Arena", () => {
  assert.match(websiteTs, /const arenaCopy:\s*Record<Language,/);
  assert.match(websiteTs, /if \(activeSeason\(\) === "arena"\)\s*\{\s*const arenaText = arenaCopy\[language\]\[key\];/s);
  assert.match(websiteTs, /const hideMaster = season === "classic" \|\| season === "arena";/);
  assert.match(websiteTs, /const hideMasterDetails = activeSeason\(\) === "classic" \|\| activeSeason\(\) === "arena";/);
});
