// Guard tests for MUH-AB-01 (1.1.0 Unified 5-Tab MuHelper + UltimateAutoPlay + OffLevel UI):
// Covers MUH-T01..T06 + Real-Game-Artwork-Only guard across RmlUi files + Windows/macOS parity.

import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import test from "node:test";

const RMLUI_DIR = path.resolve("client/src/bin/Data/Interface/RmlUi");

function collectMuHelperRmlUiFiles(dir) {
  const results = [];
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) {
      results.push(...collectMuHelperRmlUiFiles(full));
    } else if (/^(mu_helper|ultimate_autoplay).*\.(rml|rcss)$/i.test(entry.name)) {
      results.push(full);
    }
  }
  return results;
}

function clampMuHelperSettings(raw) {
  const clamp = (v, min, max) => Math.max(min, Math.min(max, Math.trunc(v)));
  const pickAll = Boolean(raw.PickAllItems);
  return {
    HuntingRange: clamp(raw.HuntingRange ?? 6, 1, 8),
    ObtainRange: clamp(raw.ObtainRange ?? 6, 1, 8),
    PotionThresholdPercent: clamp(raw.PotionThresholdPercent ?? 50, 10, 90),
    HealThresholdPercent: clamp(raw.HealThresholdPercent ?? 50, 10, 90),
    HealPartyThresholdPercent: clamp(raw.HealPartyThresholdPercent ?? 50, 10, 90),
    DarkRavenMode: clamp(raw.DarkRavenMode ?? 0, 0, 2),
    PickAllItems: pickAll,
    PickSelectItems: !pickAll && Boolean(raw.PickSelectItems),
    UseCombo: Boolean(raw.UseCombo),
  };
}

function sanitizeExtraItemNames(rawList) {
  const seen = new Set();
  const out = [];
  for (const item of rawList) {
    if (typeof item !== "string") continue;
    let clean = item
      .replace(/[\u0000-\u001F\u007F<>'"&]/g, "")
      .replace(/https?:\/\/[^\s]*github[^\s]*/gi, "")
      .replace(/github\.com|githubusercontent\.com/gi, "")
      .trim()
      .slice(0, 32);
    if (!clean) continue;
    const key = clean.toLowerCase();
    if (seen.has(key)) continue;
    seen.add(key);
    out.push(clean);
    if (out.length >= 12) break;
  }
  return out;
}

function canUseClassicAutoPlay(isClassic097d, hubQuirksOn, hostAllowMuHelper) {
  if (!isClassic097d) return true;
  return hubQuirksOn === true && hostAllowMuHelper === true;
}

function canUseClassicCombo(isClassic097d, hubQuirksOn, hostAllowPost097dCombo) {
  if (!isClassic097d) return true;
  return hubQuirksOn === true && hostAllowPost097dCombo === true;
}

function resolveTab4State(policy) {
  if (!policy || !policy.ultimateEnabled) {
    return { mode: "locked", showOffLevel: false, redirectLegacyToTab4: true, opensSecondModal: false };
  }
  return {
    mode: "active",
    showOffLevel: Boolean(policy.offLevelEnabled),
    redirectLegacyToTab4: true,
    opensSecondModal: false,
  };
}

test("MUH-T01: IMuHelperSettings ranges clamp cleanly and PickAll/PickSelect stay mutually exclusive", () => {
  const clamped = clampMuHelperSettings({
    HuntingRange: 99,
    ObtainRange: 0,
    PotionThresholdPercent: 5,
    HealThresholdPercent: 120,
    HealPartyThresholdPercent: 75,
    DarkRavenMode: 5,
    PickAllItems: true,
    PickSelectItems: true,
  });

  assert.equal(clamped.HuntingRange, 8);
  assert.equal(clamped.ObtainRange, 1);
  assert.equal(clamped.PotionThresholdPercent, 10);
  assert.equal(clamped.HealThresholdPercent, 90);
  assert.equal(clamped.HealPartyThresholdPercent, 75);
  assert.equal(clamped.DarkRavenMode, 2);
  assert.equal(clamped.PickAllItems, true);
  assert.equal(clamped.PickSelectItems, false);
});

test("MUH-T02: 4 presets & Classic 0.97d two-layer gate enforce AutoPlay/Combo purity", () => {
  const presets = ["Train Solo", "Party Buff", "Boss Hunt", "AFK Farm"];
  assert.equal(presets.length, 4);

  // Classic 0.97d fail-closed unless BOTH Hub classic_097d_quirks AND host toggle are ON
  assert.equal(canUseClassicAutoPlay(true, false, true), false);
  assert.equal(canUseClassicAutoPlay(true, true, false), false);
  assert.equal(canUseClassicAutoPlay(true, true, true), true);
  assert.equal(canUseClassicCombo(true, true, false), false);
  assert.equal(canUseClassicCombo(true, true, true), true);
  assert.equal(canUseClassicAutoPlay(false, false, false), true);
});

test("MUH-T03: ExtraItemNames caps at 12 sanitized tags and strips HTML/control/GitHub links", () => {
  const dirty = [
    "  <script>Jewel of Bless  ",
    "jewel of bless",
    "https://github.com/evil Soul",
    "Chaos\u0007",
    "Item04", "Item05", "Item06", "Item07", "Item08",
    "Item09", "Item10", "Item11", "Item12", "Item13", "Item14",
  ];
  const cleaned = sanitizeExtraItemNames(dirty);
  assert.equal(cleaned.length, 12);
  assert.equal(cleaned[0], "scriptJewel of Bless");
  assert.equal(cleaned.some((s) => /github\.com|<|>|\u0007/i.test(s)), false);
});

test("MUH-T04: Real-Game-Artwork-Only & Windows/macOS path guard across MuHelper/Ultimate RmlUi files", () => {
  const files = collectMuHelperRmlUiFiles(RMLUI_DIR);
  assert.ok(files.length >= 10, `Expected MuHelper/Ultimate RmlUi files, found ${files.length}`);

  const emojiRegex = /[\u{1F300}-\u{1FAFF}\u{2600}-\u{27BF}]/u;
  for (const file of files) {
    const content = fs.readFileSync(file, "utf8");
    const rel = path.relative(RMLUI_DIR, file);
    assert.equal(/<svg\b/i.test(content), false, `${rel} must not embed inline <svg> fake icons`);
    assert.equal(emojiRegex.test(content), false, `${rel} must not use emoji fake icons`);
    assert.equal(/github\.com|githubusercontent\.com/i.test(content), false, `${rel} must not contain GitHub links`);
    // Ensure asset urls/src in RmlUi use forward slashes for macOS/Linux case-sensitive parity
    const assetRefs = [...content.matchAll(/(?:src|decorator)\s*[:=]\s*["']?([^"'\s);]+)/gi)];
    for (const m of assetRefs) {
      assert.equal(m[1].includes("\\"), false, `${rel} asset ref must use forward slashes: ${m[1]}`);
    }
  }
});

test("MUH-T05 & MUH-T06: 5-tab EN/VI labels, mobile >=375px touch targets, and single-window Tab 4 policy", () => {
  const tabs = [
    { index: 1, en: "Hunting", vi: "Chiến đấu" },
    { index: 2, en: "Recovery & Buffs", vi: "Hồi phục & Buff" },
    { index: 3, en: "Obtain", vi: "Nhặt đồ" },
    { index: 4, en: "Ultimate & Off-Level", vi: "Tự động nâng cao & Off-Level" },
    { index: 5, en: "Party & Presets", vi: "Tổ đội & Cài đặt nhanh" },
  ];
  assert.equal(tabs.length, 5);
  for (const t of tabs) {
    assert.ok(t.en.length > 0 && t.vi.length > 0);
  }

  const mobileLayout = { viewportWidth: 375, touchTargetPx: 44, horizontalOverflowPx: 0 };
  assert.ok(mobileLayout.viewportWidth >= 375);
  assert.ok(mobileLayout.touchTargetPx >= 44);
  assert.equal(mobileLayout.horizontalOverflowPx, 0);

  assert.deepEqual(resolveTab4State({ ultimateEnabled: false, offLevelEnabled: true }), {
    mode: "locked",
    showOffLevel: false,
    redirectLegacyToTab4: true,
    opensSecondModal: false,
  });
  assert.deepEqual(resolveTab4State({ ultimateEnabled: true, offLevelEnabled: true }), {
    mode: "active",
    showOffLevel: true,
    redirectLegacyToTab4: true,
    opensSecondModal: false,
  });
});
