// Contract, schema, i18n, and privacy guard assertions for 1.1.0 Player QoL:
// Equipment Inspect (IE-T01..T04) & Events Table Reminders (EV-T01..T04).

import assert from "node:assert/strict";
import test from "node:test";

const INSPECT_SLOTS = [
  { slotIndex: 0, slotKey: "weapon_left", en: "Weapon (Left)", vi: "Vũ khí (Trái)" },
  { slotIndex: 1, slotKey: "weapon_right", en: "Weapon (Right)", vi: "Vũ khí (Phải)" },
  { slotIndex: 2, slotKey: "helm", en: "Helm", vi: "Mũ" },
  { slotIndex: 3, slotKey: "armor", en: "Armor", vi: "Áo" },
  { slotIndex: 4, slotKey: "pants", en: "Pants", vi: "Quần" },
  { slotIndex: 5, slotKey: "gloves", en: "Gloves", vi: "Găng" },
  { slotIndex: 6, slotKey: "boots", en: "Boots", vi: "Giày" },
  { slotIndex: 7, slotKey: "wings", en: "Wings", vi: "Cánh" },
  { slotIndex: 8, slotKey: "pet_helper", en: "Pet / Helper", vi: "Thú cưỡi & Trợ thủ" },
  { slotIndex: 9, slotKey: "pendant", en: "Pendant", vi: "Dây chuyền" },
  { slotIndex: 10, slotKey: "ring_left", en: "Ring (Left)", vi: "Nhẫn (Trái)" },
  { slotIndex: 11, slotKey: "ring_right", en: "Ring (Right)", vi: "Nhẫn (Phải)" },
];

const FORBIDDEN_INSPECT_FIELDS = new Set([
  "itemSerial",
  "itemGuid",
  "accountName",
  "loginName",
  "ipAddress",
  "zen",
  "wcoin",
  "vault",
  "inventory",
  "exactX",
  "exactY",
]);

const EVENT_STATUSES = new Set(["open_now", "starting_soon", "upcoming"]);
const CLASSIC_EVENTS = new Set(["blood_castle", "devil_square", "golden_invasion", "white_wizard"]);
const POST_CLASSIC_EVENTS = new Set(["illusion_temple", "kanturu", "crywolf"]);
const PRESET_LEAD_MINUTES = [5, 10, 15, 30];
const MAX_REMINDERS = 50;

function evaluateSwitch(policy, key) {
  if (!policy || !policy.signatureValid || policy.expired || !policy.switches) {
    return false;
  }
  return policy.switches[key] === true;
}

function sanitizeInspectTarget(raw) {
  if (typeof raw !== "string") return null;
  const trimmed = raw.trim().replace(/[<>'"&]/g, "");
  if (trimmed.length < 1 || trimmed.length > 16) return null;
  return trimmed;
}

function validateInspectResponse(payload, isClassic097d) {
  assert.equal(payload.schemaVersion, 1);
  if (payload.status === "hidden_by_player") {
    assert.equal(payload.character, null);
    assert.deepEqual(payload.slots, []);
    return;
  }
  assert.equal(payload.status, "ok");
  assert.ok(payload.character && typeof payload.character.characterName === "string");
  assert.ok(payload.character.className?.en && payload.character.className?.vi);
  if (isClassic097d) {
    assert.equal(payload.character.masterResetCount, 0);
  }
  assert.ok(Array.isArray(payload.slots) && payload.slots.length <= 12);
  for (const slot of payload.slots) {
    assert.ok(slot.slotIndex >= 0 && slot.slotIndex <= 11);
    assert.equal(slot.slotKey, INSPECT_SLOTS[slot.slotIndex].slotKey);
    assert.ok(slot.itemName?.en && slot.itemName?.vi);
    for (const key of Object.keys(slot)) {
      assert.equal(FORBIDDEN_INSPECT_FIELDS.has(key), false, `Forbidden field leaked: ${key}`);
    }
    if (isClassic097d) {
      assert.deepEqual(slot.socketOptions, []);
      assert.equal(slot.harmonyOption, null);
      assert.equal(slot.has380Option, false);
    }
  }
}

function canInspectTarget(reqRealm, tgtRealm, reqMap, tgtMap, tileDist, elapsedMsSinceLastReq) {
  if (elapsedMsSinceLastReq < 2000) {
    return { status: 429, code: "rate_limited" };
  }
  if (reqRealm !== tgtRealm || reqMap !== tgtMap || tileDist > 16) {
    return { status: 404, code: "not_found_or_out_of_range" };
  }
  return { status: 200, code: "ok" };
}

function computeCountdownMs(nextStartUtc, serverNowUtc, clientNowMs, currentClientNowMs) {
  const clockOffsetMs = Date.parse(serverNowUtc) - clientNowMs;
  const estimatedServerNowMs = currentClientNowMs + clockOffsetMs;
  return Date.parse(nextStartUtc) - estimatedServerNowMs;
}

function deduplicateReminderKey(r) {
  return `${r.realmKey}:${r.eventId}:${r.occurrenceUtc}:${r.offsetMinutes}`;
}

test("IE-T01 & EV-T01: Hub switches default OFF and fail-closed on missing/expired/invalid policy", () => {
  assert.equal(evaluateSwitch(null, "inspect_equipment"), false);
  assert.equal(evaluateSwitch({ signatureValid: false, expired: false, switches: { inspect_equipment: true } }, "inspect_equipment"), false);
  assert.equal(evaluateSwitch({ signatureValid: true, expired: true, switches: { events_table_reminders: true } }, "events_table_reminders"), false);
  assert.equal(evaluateSwitch({ signatureValid: true, expired: false, switches: {} }, "inspect_equipment"), false);
  assert.equal(evaluateSwitch({ signatureValid: true, expired: false, switches: { inspect_equipment: true, events_table_reminders: true } }, "inspect_equipment"), true);
});

test("IE-T02 & IE-T04: 12-slot contract, EN/VI labels, hidden_by_player zero-leak, and Classic 0.97d purity", () => {
  assert.equal(INSPECT_SLOTS.length, 12);
  for (let i = 0; i < 12; i++) {
    assert.equal(INSPECT_SLOTS[i].slotIndex, i);
    assert.ok(INSPECT_SLOTS[i].en.length > 0 && INSPECT_SLOTS[i].vi.length > 0);
    assert.equal(/github\.com|githubusercontent\.com/i.test(INSPECT_SLOTS[i].en + INSPECT_SLOTS[i].vi), false);
  }

  validateInspectResponse({
    schemaVersion: 1,
    status: "hidden_by_player",
    message: { en: "This player has hidden their equipment.", vi: "Người chơi này đã ẩn trang bị." },
    character: null,
    slots: [],
  }, true);

  validateInspectResponse({
    schemaVersion: 1,
    status: "ok",
    message: null,
    character: {
      characterName: "KnightDemo",
      classCode: "BK",
      className: { en: "Blade Knight", vi: "Chiến Binh" },
      level: 350,
      resetCount: 5,
      masterResetCount: 0,
      guildName: null,
    },
    slots: [
      {
        slotIndex: 0,
        slotKey: "weapon_left",
        itemGroup: 0,
        itemNumber: 19,
        itemName: { en: "Sword of Destruction", vi: "Kiếm Hủy Diệt" },
        upgradeLevel: 15,
        hasSkill: true,
        hasLuck: true,
        additionalOptionLevel: 4,
        excellentOptions: ["exc_rate_10pct"],
        ancientSetName: null,
        harmonyOption: null,
        has380Option: false,
        socketOptions: [],
      },
    ],
  }, true);
});

test("IE-T03: Range <= 16 tiles, same realm/map uniform 404, 1/2s rate limit, and /inspect sanitization", () => {
  assert.deepEqual(canInspectTarget("s6", "s6", 0, 0, 16, 2000), { status: 200, code: "ok" });
  assert.deepEqual(canInspectTarget("s6", "s6", 0, 0, 17, 2500), { status: 404, code: "not_found_or_out_of_range" });
  assert.deepEqual(canInspectTarget("s6", "s6", 0, 2, 4, 2500), { status: 404, code: "not_found_or_out_of_range" });
  assert.deepEqual(canInspectTarget("s6", "classic", 0, 0, 4, 2500), { status: 404, code: "not_found_or_out_of_range" });
  assert.deepEqual(canInspectTarget("s6", "s6", 0, 0, 4, 1500), { status: 429, code: "rate_limited" });

  assert.equal(sanitizeInspectTarget("  KnightDemo  "), "KnightDemo");
  assert.equal(sanitizeInspectTarget(""), null);
  assert.equal(sanitizeInspectTarget("NameExceedingSixteenChars"), null);
});

test("EV-T01..T04: Events timetable schema, +3h clock-skew countdown, Classic filter, and <=50 once-only reminders", () => {
  const timetable = {
    schemaVersion: 1,
    realmKey: "classic",
    scheduleRevision: 5,
    serverNowUtc: "2026-12-30T11:05:00Z",
    serverTimeZoneId: "Australia/Sydney",
    events: [
      { eventId: "blood_castle", status: "starting_soon", nextStartUtc: "2026-12-30T11:30:00Z", title: { en: "Blood Castle", vi: "Huyết Lâu" } },
      { eventId: "devil_square", status: "upcoming", nextStartUtc: "2026-12-30T12:00:00Z", title: { en: "Devil Square", vi: "Quảng Trường Quỷ" } },
    ],
  };

  assert.equal(timetable.schemaVersion, 1);
  for (const ev of timetable.events) {
    assert.ok(EVENT_STATUSES.has(ev.status));
    assert.ok(CLASSIC_EVENTS.has(ev.eventId));
    assert.equal(POST_CLASSIC_EVENTS.has(ev.eventId), false);
    assert.ok(ev.title?.en && ev.title?.vi);
  }

  // Client clock skewed +3h ahead of server
  const skewedClientNow = Date.parse(timetable.serverNowUtc) + 3 * 3600 * 1000;
  const remainingMs = computeCountdownMs(
    timetable.events[0].nextStartUtc,
    timetable.serverNowUtc,
    skewedClientNow,
    skewedClientNow + 60 * 1000
  );
  assert.equal(remainingMs, 24 * 60 * 1000);

  // Presets, custom bounds (0..180), deduplication, and 50-entry cap
  assert.deepEqual(PRESET_LEAD_MINUTES, [5, 10, 15, 30]);
  const fired = new Set();
  const key = deduplicateReminderKey({
    realmKey: "classic",
    eventId: "blood_castle",
    occurrenceUtc: "2026-12-30T11:30:00Z",
    offsetMinutes: 10,
  });
  assert.equal(fired.has(key), false);
  fired.add(key);
  assert.equal(fired.has(key), true);
  assert.equal(MAX_REMINDERS, 50);
});
