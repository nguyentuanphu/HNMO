import test from "node:test";
import assert from "node:assert/strict";
import { resolveWebsiteCopy, shouldHideMasterForSeason } from "../public/js/websiteSeasonCopy.js";

const sampleBase = {
  en: { eyebrow: "A world worth returning to", server: "Server" },
  vi: { eyebrow: "Một thế giới đáng để trở về", server: "Máy chủ" },
};

test("resolveWebsiteCopy uses Arena branch without calling it cross-server", () => {
  assert.equal(resolveWebsiteCopy(sampleBase, "en", "arena", "eyebrow"), "A separate arena on this server");
  assert.equal(resolveWebsiteCopy(sampleBase, "vi", "arena", "eyebrow"), "Một đấu trường riêng trên máy chủ này");
  assert.equal(resolveWebsiteCopy(sampleBase, "en", "s6", "eyebrow"), "A world worth returning to");
  assert.equal(resolveWebsiteCopy(sampleBase, "vi", "arena", "server"), "Máy chủ");
});

test("shouldHideMasterForSeason hides master columns for Classic and Arena", () => {
  assert.equal(shouldHideMasterForSeason("arena"), true);
  assert.equal(shouldHideMasterForSeason("classic"), true);
  assert.equal(shouldHideMasterForSeason("s6"), false);
  assert.equal(shouldHideMasterForSeason("s9"), false);
});
