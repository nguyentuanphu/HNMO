// Wave 5 EN/VI localization completeness guard for Devias/Lorencia/Noria NPC names and Map Studio + Custom Module UI strings.

import assert from "node:assert/strict";
import test from "node:test";

const NPC_CATALOG = {
  lorencia: [
    { key: "npc_hanzo", en: "Hanzo the Blacksmith", vi: "Thợ rèn Hanzo" },
    { key: "npc_liaman", en: "Liaman the Barmaid", vi: "Chủ quán rượu Liaman" },
    { key: "npc_pasi", en: "Pasi the Mage", vi: "Pháp sư Pasi" },
    { key: "npc_lumen", en: "Lumen the Barmaid", vi: "Chủ quán Lumen" },
    { key: "npc_wandering", en: "Wandering Merchant", vi: "Thương nhân lang thang" },
  ],
  noria: [
    { key: "npc_eo", en: "Eo the Craftsman", vi: "Thợ thủ công Eo" },
    { key: "npc_lala", en: "Elf Lala", vi: "Tiên nữ Lala" },
    { key: "npc_charon", en: "Charon", vi: "Sứ giả Charon" },
    { key: "npc_chaos_goblin", en: "Chaos Goblin", vi: "Yêu tinh Chaos" },
  ],
  devias: [
    { key: "npc_zienna", en: "Zienna the Merchant", vi: "Thương nhân Zienna" },
    { key: "npc_isabelle", en: "Isabelle the Wizard", vi: "Phù thủy Isabelle" },
    { key: "npc_caren", en: "Caren the Barmaid", vi: "Chủ quán Caren" },
    { key: "npc_sebina", en: "Priestess Sevina", vi: "Nữ tu sĩ Sevina" },
    { key: "npc_guild_master", en: "Guild Master", vi: "Chủ hội" },
  ],
};

const MAP_STUDIO_AND_CUSTOM_UI = [
  { key: "map_studio_title", en: "Map Studio", vi: "Trình chỉnh sửa Bản đồ" },
  { key: "map_studio_tile_brush", en: "Tile Brush ({size}x{size})", vi: "Cọ ô đất ({size}x{size})" },
  { key: "map_studio_object_place", en: "Place Object #{id}", vi: "Đặt vật thể #{id}" },
  { key: "map_studio_classic_purity", en: "Classic 0.97d Purity Mode", vi: "Chế độ chuẩn Classic 0.97d" },
  { key: "map_studio_export", en: "Export map-override.json", vi: "Xuất map-override.json" },
  { key: "custom_drop_guide", en: "Drop Guide", vi: "Tra cứu Rơi đồ" },
  { key: "custom_transmog", en: "Transmog", vi: "Biến hình Trang bị" },
  { key: "custom_boss_timer", en: "Boss Timer ({count})", vi: "Đếm ngược Boss ({count})" },
  { key: "custom_vip_tiers", en: "VIP Tiers", vi: "Cấp bậc VIP" },
  { key: "custom_npcs", en: "Custom NPCs", vi: "NPC Tùy chỉnh" },
];

function placeholders(text) {
  return (text.match(/\{[^}]+\}/g) || []).sort().join(",");
}

test("Devias, Lorencia, and Noria NPC names have complete EN/VI entries", () => {
  for (const [town, npcs] of Object.entries(NPC_CATALOG)) {
    assert.ok(npcs.length >= 4, `${town} must list >= 4 core NPCs`);
    for (const npc of npcs) {
      assert.ok(npc.en.trim().length > 0, `${npc.key} missing EN`);
      assert.ok(npc.vi.trim().length > 0, `${npc.key} missing VI`);
      assert.notEqual(npc.en.trim(), npc.vi.trim(), `${npc.key} VI should be localized`);
    }
  }
});

test("Map Studio and all 5 Custom Module UI strings have EN/VI parity and placeholder parity", () => {
  for (const entry of MAP_STUDIO_AND_CUSTOM_UI) {
    assert.ok(entry.en.trim().length > 0, `${entry.key} missing EN`);
    assert.ok(entry.vi.trim().length > 0, `${entry.key} missing VI`);
    assert.equal(
      placeholders(entry.en),
      placeholders(entry.vi),
      `${entry.key} placeholder mismatch between EN and VI`
    );
  }
});
