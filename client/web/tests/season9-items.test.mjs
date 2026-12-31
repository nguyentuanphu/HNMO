// Unit tests verifying Part (a) Season 9 Data/Items additions, Season9Overrides.json, and season-gated loadItemCatalog().
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const web = path.resolve(__dirname, '..');
const dataItemsDir = path.resolve(web, '../src/bin/Data/Items');
const modelsDir = path.join(dataItemsDir, 'Models');
const s9OverridesPath = path.join(web, 'public/data/Items/Season9Overrides.json');
const readJson = (file) => JSON.parse(fs.readFileSync(file, 'utf8'));

const GROUP_FILES = [
  'Group00_Sword', 'Group01_Axe', 'Group02_Mace', 'Group03_Spear',
  'Group04_Bow', 'Group05_Staff', 'Group06_Shield', 'Group07_Helm',
  'Group08_Armor', 'Group09_Pants', 'Group10_Gloves', 'Group11_Boots',
  'Group12_Wing', 'Group13_Helper', 'Group14_Potion', 'Group15_Etc',
];

test('all 16 item and model group files have unique numbers and cover Season 9-only items', () => {
  let totalItems = 0;
  const byKey = new Map();
  for (let g = 0; g < GROUP_FILES.length; g++) {
    const stem = GROUP_FILES[g];
    const itemsFile = readJson(path.join(dataItemsDir, `${stem}.json`));
    assert.equal(itemsFile.group, g);
    const seenItems = new Set();
    for (const item of itemsFile.items) {
      assert.ok(!seenItems.has(item.number), `Duplicate item ${g}:${item.number}`);
      seenItems.add(item.number);
      byKey.set(`${g}:${item.number}`, item);
    }
    totalItems += itemsFile.items.length;

    const modelsFile = readJson(path.join(modelsDir, `${stem}.json`));
    assert.equal(modelsFile.group, g);
    const seenModels = new Set();
    for (const m of modelsFile.models) {
      assert.ok(!seenModels.has(m.number), `Duplicate model ${g}:${m.number}`);
      seenModels.add(m.number);
    }
  }
  assert.ok(totalItems >= 1200, `Expected >=1200 items after S9 import, got ${totalItems}`);
  // Spot check representative S9-only items across groups and 4-language names
  const sonicBlade = byKey.get('0:29');
  assert.ok(sonicBlade, '0:29 Sonic Blade present');
  assert.equal(sonicBlade.name.en, 'Sonic Blade');
  assert.ok(sonicBlade.name.vi && sonicBlade.name.de && sonicBlade.name['zh-CN'], 'Sonic Blade has 4 languages');
  // The Chaos Machine makes this one from a Soul Combination Note.
  const spiritStick = byKey.get('5:32');
  assert.equal(spiritStick?.name?.en, 'Summon Spirit Stick');
  assert.equal(spiritStick.magicDurability, 130);
  assert.ok(byKey.get('8:54'), '8:54 Lazy Wind Armor present');
  assert.ok(byKey.get('12:267'), '12:267 Wings of Angel and Devil present');
  assert.ok(byKey.get('13:239'), '13:239 Muun Energy Converter present');
  assert.ok(byKey.get('14:191'), '14:191 Sonic Combination Note present');
});

test('Season9Overrides.json contains all 210 shared S9 item overrides and applyItemOverrides merges cleanly', async () => {
  const doc = readJson(s9OverridesPath);
  assert.equal(doc.season, 's9');
  assert.equal(doc.items.length, 210);
  const seen = new Set();
  for (const ov of doc.items) {
    const key = `${ov.group}:${ov.number}`;
    assert.ok(!seen.has(key), `Duplicate override ${key}`);
    seen.add(key);
  }
  const { applyItemOverrides } = await import(pathToFileURL(path.join(web, 'public/js/game/items.js')).href);
  const fakeCatalog = {
    models: new Map([['14:225', { dir: 'Item', fileName: 'Scroll.bmd', textureDir: ['Item'], look: {}, glow: {}, inventory: null, ground: null }]]),
    names: new Map([['14:225', 'Scroll Master of Defense'], ['14:0', 'Apple']]),
    definitions: new Map([
      ['14:225', { number: 225, name: { en: 'Scroll Master of Defense' }, width: 1, height: 1, level: 25 }],
      ['14:0', { number: 0, name: { en: 'Apple' }, width: 1, height: 1, level: 1, durability: 3 }],
      ['5:32', { number: 32 }],
      ['7:53', { number: 53 }],
      ['8:53', { number: 53 }],
      ['9:53', { number: 53 }],
      ['10:53', { number: 53 }],
      ['11:53', { number: 53 }],
      ['13:30', { number: 30, name: { en: 'Cape of Lord' }, width: 2, height: 3, level: 180, defense: 15, requirements: { level: 180 } }],
    ]),
  };
  applyItemOverrides(fakeCatalog, doc.items);
  assert.equal(fakeCatalog.definitions.get('14:225').width, 2);
  assert.equal(fakeCatalog.definitions.get('14:225').height, 2);
  assert.equal(fakeCatalog.definitions.get('14:0').durability, 255);
  const stick = fakeCatalog.definitions.get('5:32');
  assert.equal(stick.slot, 'mainHand');
  assert.equal(stick.weaponKind, 'staff');
  assert.equal(stick.statProfile, 'weapon');
  assert.equal(stick.width, 1);
  assert.equal(stick.height, 4);
  assert.equal(stick.level, 149);
  assert.equal(stick.damageMin, 59);
  assert.equal(stick.damageMax, 61);
  assert.equal(stick.attackSpeed, 30);
  assert.equal(stick.magicPower, 110);
  assert.equal(stick.requirements.level, 400);
  const succubusGloves = fakeCatalog.definitions.get('10:53');
  assert.equal(succubusGloves.slot, 'gloves');
  assert.equal(succubusGloves.statProfile, 'armor');
  assert.equal(succubusGloves.width, 2);
  assert.equal(succubusGloves.height, 2);
  assert.equal(succubusGloves.attackSpeed, 6);
  assert.equal(succubusGloves.requirements.dexterity, 19);
  const cape = fakeCatalog.definitions.get('13:30');
  assert.equal(cape.level, 150);
  assert.equal(cape.defense, 15);
  assert.equal(cape.requirements.level, 150);
});

test('every item the Season 9 server adds has a name and a model in the game data', () => {
  const updates = path.resolve(web, '../../server/src/Persistence/Initialization/Updates/SeasonNine');
  const catalog = fs.readFileSync(path.join(updates, 'SeasonNineOnlyItemsCatalog.cs'), 'utf8');
  const serverItems = [];
  // Each table of the catalog; the rows of shields and wings leave their group out.
  for (const [, table, rows] of catalog.matchAll(/static readonly \w+Spec\[\] (\w+) =([\s\S]*?)\n {4}\];/g)) {
    const group = { Shields: 6, Wings: 12 }[table];
    for (const [, first, second] of rows.matchAll(/^\s*new\((\d+), (\d+),/gm)) {
      serverItems.push(group === undefined ? [Number(first), Number(second)] : [group, Number(first)]);
    }
  }
  const systems = fs.readFileSync(path.join(updates, 'SeasonNineSystemsUpdatePlugIn.cs'), 'utf8');
  const scrolls = [...systems.matchAll(/^\s*\(SkillNumber\.\w+, (\d+), "/gm)].map((row) => [15, Number(row[1])]);
  assert.equal(scrolls.length, 4);
  serverItems.push(...scrolls);
  assert.ok(serverItems.length > 200, `only ${serverItems.length} server items read`);

  // The gloves of the Bloody Dragon set: a Rage Fighter wears none, and the server's row has no values.
  const withoutLook = new Set(['10:77']);
  const missing = [];
  for (const [group, number] of serverItems) {
    if (withoutLook.has(`${group}:${number}`)) continue;
    const item = readJson(path.join(dataItemsDir, `${GROUP_FILES[group]}.json`)).items.find((i) => i.number === number);
    const model = readJson(path.join(modelsDir, `${GROUP_FILES[group]}.json`)).models.find((m) => m.number === number);
    if (!item?.name?.en) missing.push(`${group}:${number} name`);
    if (!model?.file && !model?.model) missing.push(`${group}:${number} model`);
  }
  assert.deepEqual(missing, []);
});

test('spheres 12/73 and 12/74 have localized names and prices across Season 6 and Season 9', async () => {
  const { applyItemOverrides, localizedItemName } = await import(pathToFileURL(path.join(web, 'public/js/game/items.js')).href);
  const wingData = readJson(path.join(dataItemsDir, 'Group12_Wing.json'));
  const wingModels = readJson(path.join(modelsDir, 'Group12_Wing.json'));
  const s9Doc = readJson(s9OverridesPath);

  for (const [number, expectedName, expectedPrice] of [
    [73, 'Sphere (4)', 250000],
    [74, 'Sphere (5)', 300000],
  ]) {
    const def = wingData.items.find((item) => item.number === number);
    assert.ok(def, `Group12_Wing.json missing 12:${number}`);
    assert.equal(localizedItemName(def, 'en'), expectedName);
    assert.equal(localizedItemName(def, 'vi'), expectedName);
    assert.equal(def.buyPrice, expectedPrice);
    const model = wingModels.models.find((m) => m.number === number);
    assert.ok(model?.file, `Models/Group12_Wing.json missing 12:${number}`);
  }

  const fakeCatalog = {
    models: new Map(),
    names: new Map([['12:73', 'Sphere (4)'], ['12:74', 'Sphere (5)']]),
    definitions: new Map([
      ['12:73', { ...wingData.items.find((item) => item.number === 73) }],
      ['12:74', { ...wingData.items.find((item) => item.number === 74) }],
    ]),
  };
  assert.equal(fakeCatalog.definitions.get('12:73').level ?? 0, 0);
  applyItemOverrides(fakeCatalog, s9Doc.items);
  assert.equal(fakeCatalog.definitions.get('12:73').level, 132);
  assert.equal(localizedItemName(fakeCatalog.definitions.get('12:73'), 'vi'), 'Sphere (4)');
  assert.equal(localizedItemName(fakeCatalog.definitions.get('12:74'), 'vi'), 'Sphere (5)');
});
