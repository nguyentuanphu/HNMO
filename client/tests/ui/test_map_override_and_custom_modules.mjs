// Wave 5 schema & bounds validators for map-override.json and 5 Custom Module JSON configs.

import assert from "node:assert/strict";
import test from "node:test";

const MAX_MAP_OVERRIDE_BYTES = 32 * 1024;
const ALLOWED_OBJECT_IDS = new Set([1, 2, 5, 10, 12, 20, 25, 30, 42, 100, 101, 102]);
const CLASSIC_FORBIDDEN_OBJECT_IDS = new Set([100, 101, 102]); // S6/S9-only objects

function validateMapOverride(rawJson) {
  if (Buffer.byteLength(rawJson, "utf8") >= MAX_MAP_OVERRIDE_BYTES) {
    return { ok: false, error: "map-override.json exceeds 32 KB limit" };
  }
  const data = JSON.parse(rawJson);
  if (typeof data.mapId !== "number" || data.mapId < 0 || data.mapId > 255) {
    return { ok: false, error: "Invalid mapId" };
  }
  const isClassic = data.season === "classic";
  for (const tile of data.tiles ?? []) {
    if (!Number.isInteger(tile.x) || tile.x < 0 || tile.x > 255
      || !Number.isInteger(tile.y) || tile.y < 0 || tile.y > 255) {
      return { ok: false, error: `Tile out of 256x256 bounds: (${tile.x}, ${tile.y})` };
    }
  }
  for (const obj of data.objects ?? []) {
    if (!Number.isInteger(obj.x) || obj.x < 0 || obj.x > 255
      || !Number.isInteger(obj.y) || obj.y < 0 || obj.y > 255) {
      return { ok: false, error: `Object out of 256x256 bounds: (${obj.x}, ${obj.y})` };
    }
    if (!ALLOWED_OBJECT_IDS.has(obj.id)) {
      return { ok: false, error: `Object ID not in allowlist: ${obj.id}` };
    }
    if (isClassic && CLASSIC_FORBIDDEN_OBJECT_IDS.has(obj.id)) {
      return { ok: false, error: `Classic 0.97d purity violation for object ID: ${obj.id}` };
    }
  }
  return { ok: true };
}

function validateCustomModuleConfig(kind, cfg) {
  if (!cfg || typeof cfg !== "object" || typeof cfg.enabled !== "boolean") {
    return { ok: false, error: `${kind}: missing boolean enabled` };
  }
  switch (kind) {
    case "drop_guide":
      if (!Array.isArray(cfg.entries) || cfg.entries.length === 0) {
        return { ok: false, error: "drop_guide: entries required" };
      }
      for (const e of cfg.entries) {
        if (e.minLevel < 0 || e.maxLevel > 400 || e.minLevel > e.maxLevel) {
          return { ok: false, error: "drop_guide: invalid monster level range" };
        }
        if (e.rateBps < 0 || e.rateBps > 10000) {
          return { ok: false, error: "drop_guide: rateBps must be 0..10000" };
        }
      }
      return { ok: true };
    case "transmog":
      if (!Array.isArray(cfg.allowedSlots) || cfg.allowedSlots.length === 0) {
        return { ok: false, error: "transmog: allowedSlots required" };
      }
      if (typeof cfg.zenCost !== "number" || cfg.zenCost < 0) {
        return { ok: false, error: "transmog: zenCost must be >= 0" };
      }
      return { ok: true };
    case "boss_timer":
      if (!Array.isArray(cfg.bosses) || cfg.bosses.length === 0) {
        return { ok: false, error: "boss_timer: bosses required" };
      }
      for (const b of cfg.bosses) {
        if (b.respawnMinutes < 1 || b.respawnMinutes > 10080) {
          return { ok: false, error: "boss_timer: respawnMinutes must be 1..10080" };
        }
      }
      return { ok: true };
    case "vip_tiers":
      if (!Array.isArray(cfg.tiers) || cfg.tiers.length === 0) {
        return { ok: false, error: "vip_tiers: tiers required" };
      }
      for (const t of cfg.tiers) {
        if (t.expMultiplier < 1.0 || t.expMultiplier > 10.0) {
          return { ok: false, error: "vip_tiers: expMultiplier must be 1.0..10.0" };
        }
        if (!Number.isInteger(t.vaultPages) || t.vaultPages < 1 || t.vaultPages > 5) {
          return { ok: false, error: "vip_tiers: vaultPages must be 1..5" };
        }
      }
      return { ok: true };
    case "custom_npcs":
      if (!Array.isArray(cfg.npcs)) {
        return { ok: false, error: "custom_npcs: npcs array required" };
      }
      for (const n of cfg.npcs) {
        if (n.x < 0 || n.x > 255 || n.y < 0 || n.y > 255) {
          return { ok: false, error: "custom_npcs: tile out of 256x256 bounds" };
        }
        if (!n.nameEn?.trim() || !n.nameVi?.trim()) {
          return { ok: false, error: "custom_npcs: EN and VI names required" };
        }
      }
      return { ok: true };
    default:
      return { ok: false, error: `Unknown custom module: ${kind}` };
  }
}

test("map-override.json validator enforces <32KB, 256x256 bounds, allowlist, and Classic 0.97d purity", () => {
  const valid = JSON.stringify({
    mapId: 0,
    season: "classic",
    tiles: [{ x: 125, y: 125, attr: 0 }],
    objects: [{ id: 10, x: 130, y: 128 }],
  });
  assert.equal(validateMapOverride(valid).ok, true);

  const oversized = JSON.stringify({
    mapId: 0,
    season: "s6",
    tiles: Array.from({ length: 2000 }, (_, i) => ({ x: i % 256, y: 0, attr: 0 })),
  });
  assert.equal(validateMapOverride(oversized).ok, false);

  const badTile = JSON.stringify({ mapId: 0, season: "s6", tiles: [{ x: 256, y: 10, attr: 0 }] });
  assert.equal(validateMapOverride(badTile).ok, false);

  const badObj = JSON.stringify({ mapId: 0, season: "s6", objects: [{ id: 9999, x: 10, y: 10 }] });
  assert.equal(validateMapOverride(badObj).ok, false);

  const impureClassic = JSON.stringify({ mapId: 0, season: "classic", objects: [{ id: 101, x: 10, y: 10 }] });
  assert.equal(validateMapOverride(impureClassic).ok, false);
});

test("all 5 Custom Module JSON configs validate valid and reject malformed payloads", () => {
  assert.equal(validateCustomModuleConfig("drop_guide", {
    enabled: true,
    entries: [{ itemId: 12, minLevel: 50, maxLevel: 150, rateBps: 250 }],
  }).ok, true);
  assert.equal(validateCustomModuleConfig("drop_guide", {
    enabled: true,
    entries: [{ itemId: 12, minLevel: 200, maxLevel: 100, rateBps: 250 }],
  }).ok, false);

  assert.equal(validateCustomModuleConfig("transmog", {
    enabled: true,
    allowedSlots: [0, 1, 2],
    zenCost: 1000000,
  }).ok, true);
  assert.equal(validateCustomModuleConfig("transmog", {
    enabled: true,
    allowedSlots: [],
    zenCost: -1,
  }).ok, false);

  assert.equal(validateCustomModuleConfig("boss_timer", {
    enabled: true,
    bosses: [{ id: "kundun", respawnMinutes: 720 }],
  }).ok, true);
  assert.equal(validateCustomModuleConfig("boss_timer", {
    enabled: true,
    bosses: [{ id: "kundun", respawnMinutes: 0 }],
  }).ok, false);

  assert.equal(validateCustomModuleConfig("vip_tiers", {
    enabled: true,
    tiers: [{ id: "gold", expMultiplier: 2.0, vaultPages: 3 }],
  }).ok, true);
  assert.equal(validateCustomModuleConfig("vip_tiers", {
    enabled: true,
    tiers: [{ id: "gold", expMultiplier: 25.0, vaultPages: 9 }],
  }).ok, false);

  assert.equal(validateCustomModuleConfig("custom_npcs", {
    enabled: true,
    npcs: [{ id: 240, mapId: 0, x: 140, y: 125, nameEn: "Event Guide", nameVi: "Hướng dẫn Sự kiện" }],
  }).ok, true);
  assert.equal(validateCustomModuleConfig("custom_npcs", {
    enabled: true,
    npcs: [{ id: 240, mapId: 0, x: 300, y: 125, nameEn: "Event Guide", nameVi: "" }],
  }).ok, false);
});
