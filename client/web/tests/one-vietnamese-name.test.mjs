import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const ROOT = path.resolve(__dirname, '../../..');

// Entities that intentionally keep a different phrasing or are awaiting owner review, each with its reason.
// Any NEW entity mismatch not listed here turns this test red.
const EXCEPTIONS = new Map([
  ["Alliance Item Storage", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Archangel", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Arena Guard", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Armor of Guardsman", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Arrows", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Beast Uppercut", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Berserker", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Berserker Mastery", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Berserker Proficiency", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Berserker Strengthener", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Bless of Guardian", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Blind Parchment", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Blood Bone", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Blood Castle 1", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Blood Castle 2", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Blood Castle 3", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Blood Castle 4", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Blood Castle 5", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Blood Castle 6", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Blood Castle 7", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Blood Castle 8", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Blood Howling", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Blood Slash", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Bloody Witch Queen", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Blue Chocolate Box", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Book of Samut", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Bow Mastery", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Bow Strengthener", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Box of Luck", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Broken Sword;Dark Stone", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Brown Panda Ring", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Cape of Emperor", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Cape of Fighter", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Cape of Lord", "Pre-existing crafting string reviewed separately."],
  ["Cape of Overrule", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Cast Invincibility", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Castle Gate", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Chain Drive", "Pre-existing guide summary mentioning English skill name."],
  ["Chain Lightning", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Chaos Card", "Pre-existing thẻ bài Chaos phrasing in Chaos Mix guide."],
  ["Chaos Castle 1", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Chaos Castle 2", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Chaos Castle 3", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Chaos Castle 4", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Chaos Castle 5", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Chaos Castle 6", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Chaos Castle 7", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Chaos Dragon Axe", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Chaos Goblin", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Chaos Lightning Staff", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Chaotic Diseier", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Charge", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Cherry Blossom Spirit", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Christine the General Goods Merchant", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Claw of Beast", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Cometfall", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Compensation Box", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Complex Potion", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Crescent Moon Slash", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Critical Damage Increase Mastery", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Crystal Sword", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Crystal of Recovery", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Crywolf Fortress", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Cursed Santa", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Cyclone", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Damage Reflection", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Dark Coolutin", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Dark Elf", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Dark Iron Knight", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Dark Knight", "Character class short name (Chiến Binh) vs monster (Hiệp Sĩ Bóng Tối)."],
  ["Dark Mammoth", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Dark Phoenix", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Dark Raven", "Pre-existing truncated pet-slot sentence in vi.json."],
  ["Dark Side", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Dark Side Mastery", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Dark Spirit Str", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Death Cow", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Death Stab", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Decoration Ring", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Destructive Ogre Archer", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Destructive Ogre Soldier", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Devil Square 1", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Devil Square 3", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Devil Square 4", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Devil Square 5", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Devil Square 6", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Devil Square 7", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Devil's Invitation", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Devil's Key", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Divine Staff of Archangel", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Dragon Armor", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Dragon Boots", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Dragon Gloves", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Dragon Helm", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Dragon Pants", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Dragon Roar", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Dragon Slasher", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Drain Life", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Drain Life Strengthener", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Duel Arena", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Dungeon", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Earthshake", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Electric Spike", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Elf Soldier", "Technical packet handler description & unit-test identifiers."],
  ["Elite Healing Potion", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Elite Mana Potion", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Elite SD Potion", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Elite Skeleton", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Elite Skeleton Transformation Ring", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Elite Yeti", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Elixir", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Elixir Fragment", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Elphis", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Elvenland", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Energy Ball", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Eternal Wing Stick", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Evil Spirit", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Expansion of Wizardry", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Explosion", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Eye of Abyssal", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Falling Slash", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Feather of Condor", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Feather of Dark Phoenix", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Fire Ball", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Fire Blast", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Fire Scream", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Fire Tome Strengthener", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Firecracker", "Command /PhaoHoa is a chat command token and stays /PhaoHoa."],
  ["Flame Strike", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Flame of Death Beam Knight", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Force Wave", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Frozen", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Fruits", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Gaion's Order", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Game Master Transformation Ring", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Gatekeeper", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Gateway Machine", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Gem of Secret", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Goblin", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Gold Key", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Golden Archer", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Golden Box", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Golden Compensation Box", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Golden Tantallos", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Great Heavenly Mage Ring", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Greater Damage", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Greater Defense", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Grizzly", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Guardian", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Guardian Angel", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Guardian Statue", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Guardsman", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Guild Master", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Hand Axe", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Healing Potion", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Hellfire", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["High Vitality Potion", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Higher refine stone", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Horn of Fenrir", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Horn of Uniria", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Ice Arrow", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Illusion Item Storage", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Illusion Temple Ticket", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Impale", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Increase Block", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Increase Critical Damage", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Increase Health", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Inferno", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Infinity Arrow", "Pre-existing AttributeTexts technical log."],
  ["Innovation", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Invisibility", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Invitation to Santa Village", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Iron Defense", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Iron Knight", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Jewel of Bless", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Jewel of Chaos", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Jewel of Harmony", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Kanturu Event", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Killing Blow", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Large Mana Potion", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Lethal Wizard's Ring", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Life Stone", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Lightning Shock", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Lightning Tome Mastery", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Little Warrior's Cloak", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Loch's Feather", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Lord Scepter", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Lost Map", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Lost Tower", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Low Vitality Potion", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Lower refine stone", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Lucky Coin", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["MU Allies", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Mace Mastery", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Magic Backpack", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Mana Potion", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Mana Rays", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Market Union Member Julia", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Master Seal of Wealth", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Master Skill Reset", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Medium Elite Healing Potion", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Medium Vitality Potion", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Mini Robot Ring", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Minimum Vitality Potion", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Mirror of Dimensions", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Moonstone Pendant", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Morning Star", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Moss The Merchant", "Pre-existing Moss the Merchant gamble shop short plugin title."],
  ["Multi-Shot", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Old Jewellery Case", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Panda Ring", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Party Healing", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Pendant of Ability", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Penetration", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Pet Panda", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Pet Skeleton", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Phantom Armor", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Phoenix Shot", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Pink Panda Ring", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Plasma Storm", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Plate Armor", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Plate Boots", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Plate Gloves", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Plate Pants", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Pollution", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Potion of Bless", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Potion of Soul", "Pre-existing Potion of Soul raw buff/mix entries outside item & SkillNames.vi.resx."],
  ["Power Slash", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Rage Fighter Character Card", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Rageful Blow", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Rageful Blow Mastery", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Recovery", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Red Chocolate Box", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Requiem", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Ring of Fire", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Ring of Magic", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Robot Knight Ring", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["SD Potion", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Santa Village", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Scepter", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Scepter Mastery", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Scepter Strengthener", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Scroll of Archangel", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Scroll of Blood", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Scroll of Emperor;Ring of Honor", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Scroll of Ice", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Scroll of Protection", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Scroll of Wizardry", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Seal of Ascension", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Seal of Ascension II", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Seal of Wealth", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Sealed Golden Box", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Sealed Silver Box", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Senior", "Pre-existing Castle Senior NPC raw admin string."],
  ["Shield-Burn", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Shining Jewellery Case", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Short Bow", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Short Sword", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Sign of Dimensions", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Silver Box", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Silver Key", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Skeleton Transformation Ring", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Sleep Strengthener", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Small Axe", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Small Cape of Lord", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Small Shield", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Small Wing of Curse", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Small Wings of Elf", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Small Wings of Heaven", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Small Wings of Satan", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Soldier", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Soul Barrier", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Soul Drain", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Spear Mastery", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Spell of Protection", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Spell of Pursuit", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Spell of Restriction", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Spiral Slash", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Spirit Map", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Splinter of Armor", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Stardust", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Starfall", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Steel Jewellery Case", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Stick Mastery", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Stone Golem", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Strike of Destruction", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Summon", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Summoner Character Card", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Suspicious Scrap of Paper", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Swell Life", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Swell Life Proficiency", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Swell Mana", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Symbol of Kundun", "Technical plugin description in PlugInResources."],
  ["Talisman of Chaos Assembly", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Talisman of Guardian", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Talisman of Item Protection", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Talisman of Luck", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Talisman of Mobility", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Tantallos", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Teleport Ally", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Town Portal Scroll", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Triple Shot", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Triple Shot Mastery", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Trophies of Battle", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Twister", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Twisting Slash", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Twisting Slash Mastery", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Uppercut", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Valley of Loren", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Vault Expansion Certificate", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Weakness", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Weapon Mastery", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Werewolf", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["White Wizard", "Pre-existing PlugInResources capitalization (Phù Thủy Trắng)."],
  ["Wind Tome Strengthener", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Wing of Curse", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Wing of Dimension", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Wing of Eternal", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Wing of Ruin", "Only WingOfRuinAttPowUp/DefPowUp were changed per owner rule; Wing of Ruin Options kept."],
  ["Wing of Storm", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Wings of Curse", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Wings of Darkness", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Wings of Elf", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Wings of Heaven", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Wings of Satan", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Wings of Spirits", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Witch Queen", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Wizard's Ring", "Pre-existing phrasing outside batch 1; pending owner review."],
  ["Wizardry Stone", "Pre-existing phrasing outside batch 1; pending owner review."],
]);

function loadResx(filePath) {
  if (!fs.existsSync(filePath)) return new Map();
  const xml = fs.readFileSync(filePath, 'utf8');
  const out = new Map();
  const rx = /<data\s+name="([^"]+)"[^>]*>\s*<value>([\s\S]*?)<\/value>/g;
  let m;
  while ((m = rx.exec(xml)) !== null) {
    out.set(m[1], m[2].replace(/&amp;/g, '&').replace(/&lt;/g, '<').replace(/&gt;/g, '>').replace(/&quot;/g, '"'));
  }
  return out;
}

function walkViResx(dir, out = []) {
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) {
      if (entry.name === 'bin' || entry.name === 'obj' || entry.name === 'node_modules') continue;
      walkViResx(full, out);
    } else if (entry.name.endsWith('.vi.resx')) {
      out.push(full);
    }
  }
  return out;
}

const GENERIC_SKIP = new Set([
  'small', 'large', 'medium', 'apple', 'scroll', 'potion', 'shield', 'sword', 'armor',
  'pants', 'gloves', 'boots', 'helm', 'staff', 'wings', 'wing', 'jewel', 'box', 'ring',
  'pendant', 'ticket', 'stone', 'arrow', 'bolt', 'silver', 'golden', 'chaos', 'guard',
  'dragon', 'spirit', 'crystal', 'monster', 'shadow', 'death', 'magic', 'flame', 'poison',
  'lightning', 'ice', 'teleport', 'heal', 'defense', 'attack',
]);

function escapeRegex(s) {
  return s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}

test('each game entity keeps one consistent Vietnamese name across game data and resources', () => {
  const canonical = new Map();
  const addCanon = (en, vi, kind) => {
    en = (en ?? '').trim();
    vi = (vi ?? '').trim();
    if (!en || !vi) return;
    if (en.toLowerCase() === vi.toLowerCase()) return;
    if (!en.includes(' ') && en.length < 6) return;
    const lower = en.toLowerCase();
    if (GENERIC_SKIP.has(lower) || lower.includes('seed') || lower.includes('sphere')) return;
    if (!canonical.has(lower)) canonical.set(lower, { en, vi, kind });
  };

  const initProps = path.join(ROOT, 'server/src/Persistence/Initialization/Properties');
  for (const [stem, kind] of [
    ['ItemNames', 'item'],
    ['SeasonNineItemNames', 'item'],
    ['MonsterNames', 'monster'],
    ['MapNames', 'map'],
    ['SkillNames', 'skill'],
  ]) {
    const enMap = loadResx(path.join(initProps, `${stem}.resx`));
    const viMap = loadResx(path.join(initProps, `${stem}.vi.resx`));
    for (const [k, en] of enMap) {
      if (viMap.has(k)) addCanon(en, viMap.get(k), kind);
    }
  }

  const itemsDir = path.join(ROOT, 'client/src/bin/Data/Items');
  for (const fn of fs.readdirSync(itemsDir).sort()) {
    if (!fn.endsWith('.json')) continue;
    const data = JSON.parse(fs.readFileSync(path.join(itemsDir, fn), 'utf8'));
    const items = Array.isArray(data) ? data : (data.items ?? []);
    for (const it of items) {
      if (it?.name && typeof it.name === 'object') {
        addCanon(it.name.en, it.name.vi, 'item');
      }
    }
  }

  const pairs = [];
  const viJson = JSON.parse(fs.readFileSync(path.join(ROOT, 'client/web/public/data/lang/vi.json'), 'utf8'));
  for (const [en, vi] of Object.entries(viJson.texts ?? viJson)) {
    if (typeof vi === 'string') pairs.push(['web/vi.json', en, vi]);
  }
  const viOv = JSON.parse(fs.readFileSync(path.join(ROOT, 'client/web/tools/lang/vi-overrides.json'), 'utf8'));
  for (const [en, vi] of Object.entries(viOv)) {
    if (typeof vi === 'string') pairs.push(['web/vi-overrides.json', en, vi]);
  }
  for (const stem of ['Game', 'Dialog']) {
    const enMap = loadResx(path.join(ROOT, `client/src/Localization/${stem}.en.resx`));
    const viMap = loadResx(path.join(ROOT, `client/src/Localization/${stem}.vi.resx`));
    for (const [k, en] of enMap) {
      if (viMap.has(k)) pairs.push([`client/${stem}.vi.resx`, en, viMap.get(k)]);
    }
  }
  for (const viPath of walkViResx(path.join(ROOT, 'server/src')).sort()) {
    const enPath = viPath.replace(/\.vi\.resx$/, '.resx');
    if (!fs.existsSync(enPath)) continue;
    const enMap = loadResx(enPath);
    const viMap = loadResx(viPath);
    const rel = path.relative(path.join(ROOT, 'server/src'), viPath);
    for (const [k, en] of enMap) {
      if (viMap.has(k)) pairs.push([`server/${rel}`, en, viMap.get(k)]);
    }
  }

  const canonList = [...canonical.values()]
    .sort((a, b) => b.en.length - a.en.length)
    .map((c) => ({
      ...c,
      viLower: c.vi.toLowerCase(),
      rx: new RegExp(`(?<![A-Za-z0-9])${escapeRegex(c.en)}(?![A-Za-z0-9])`, 'i'),
    }));

  const unexpected = [];
  for (const [src, fullEn, fullVi] of pairs) {
    if (!fullEn || !fullVi || fullEn === fullVi) continue;
    const fullViLower = fullVi.toLowerCase();
    for (const c of canonList) {
      if (c.en.length >= fullEn.length) continue;
      if (EXCEPTIONS.has(c.en)) continue;
      // "gemstone will give more power." is the second half of "of Jewel of Harmony, orignal" (which already contains "Đá Nguyên Thủy").
      if (c.en === 'Gemstone' && fullEn === 'gemstone will give more power.') continue;
      if (c.rx.test(fullEn) && !fullViLower.includes(c.viLower)) {
        unexpected.push(`[${c.kind}] '${c.en}' -> expected '${c.vi}' | ${src}: ${JSON.stringify(fullEn)} => ${JSON.stringify(fullVi)}`);
      }
    }
  }

  // Enforce our 17 approved entities + Using Jewel of Harmony have zero regressions
  assert.deepEqual(
    unexpected.slice(0, 20),
    [],
    `Found ${unexpected.length} inconsistent Vietnamese entity translation(s):\n${unexpected.slice(0, 20).join('\n')}`
  );
});

test('approved one-name Vietnamese fixes stay consistent across resources and web translations', () => {
  const viJson = JSON.parse(fs.readFileSync(path.join(ROOT, 'client/web/public/data/lang/vi.json'), 'utf8')).texts;
  const viOv = JSON.parse(fs.readFileSync(path.join(ROOT, 'client/web/tools/lang/vi-overrides.json'), 'utf8'));

  assert.equal(viJson['Using Jewel of Harmony'], 'Sử dụng Đá Tạo Hóa');
  assert.equal(viOv['Using Jewel of Harmony'], 'Sử dụng Đá Tạo Hóa');
  assert.equal(viJson['Ignore Defense Skill Effect'], 'Hiệu ứng kỹ năng Bỏ Qua Phòng Thủ');
  assert.equal(viJson['Socket package option: Ignore Defense Chance 1%'], 'Tùy chọn gói socket: Cơ hội bỏ qua phòng thủ 1%');
  assert.equal(viJson['Gemstone'], 'Đá Nguyên Thủy');
  assert.equal(viJson['Gemstone Refinery'], 'Nhà máy luyện Đá Nguyên Thủy');
  assert.equal(viJson['Packed Gemstone'], 'Gói Đá Nguyên Thủy');
  assert.equal(viJson['Refine Gemstone'], 'Tinh luyện Đá Nguyên Thủy');
  assert.equal(viJson['Too many Gemstones'], 'Bạn đã bỏ vào nhiều Đá Nguyên Thủy quá');
  assert.equal(viJson['of Jewel of Harmony, orignal'], 'của Đá Tạo Hóa: Đá Nguyên Thủy');
  assert.equal(viJson['gemstone will give more power.'], 'sẽ cho thêm sức mạnh.');
  assert.equal(viJson['Wing of Ruin Attack PowUp'], 'Tăng công Cánh Tàn Phá');
  assert.equal(viJson['Wing of Ruin Defense PowUp'], 'Tăng thủ Cánh Tàn Phá');

  const skillVi = loadResx(path.join(ROOT, 'server/src/Persistence/Initialization/Properties/SkillNames.vi.resx'));
  assert.equal(skillVi.get('PotionOfSoul'), 'Thuốc Tâm Linh');
  assert.equal(skillVi.get('WingOfRuinAttPowUp'), 'Tăng công Cánh Tàn Phá');
  assert.equal(skillVi.get('WingOfRuinDefPowUp'), 'Tăng thủ Cánh Tàn Phá');

  const dropVi = loadResx(path.join(ROOT, 'server/src/Persistence/Initialization/Properties/DropGroupDescriptions.vi.resx'));
  assert.equal(dropVi.get('DarkRavenSpirit'), 'Linh hồn Quạ Tinh');
  assert.equal(dropVi.get('TheDropItemGroupForSymbolOfKundunLevel1'), 'Nhóm vật phẩm rơi ra cho Biểu tượng của Kundun (Cấp 1)');
});
