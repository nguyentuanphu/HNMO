// What level, strength, agility, energy and leadership give each class is written three times: in the server's class
// definitions, in the desktop client and on the web. The character windows must show what the server calculates with.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

const read = (path) => readFileSync(new URL('../../../' + path, import.meta.url), 'utf8');
const { calculateAll } = await import('../public/js/game/characterCalc.js');

const CLASSES = [
  { index: 0, server: 'DarkWizard', desktop: 'CLASS_WIZARD' }, { index: 1, server: 'DarkKnight', desktop: 'CLASS_KNIGHT' },
  { index: 2, server: 'FairyElf', desktop: 'CLASS_ELF' }, { index: 3, server: 'MagicGladiator', desktop: 'CLASS_DARK' },
  { index: 4, server: 'DarkLord', desktop: 'CLASS_DARK_LORD' }, { index: 5, server: 'Summoner', desktop: 'CLASS_SUMMONER' },
  { index: 6, server: 'RageFighter', desktop: 'CLASS_RAGEFIGHTER' },
];
const HEROES = [
  { level: 1, masterLevel: 0, strength: 20, agility: 20, vitality: 20, energy: 20, leadership: 0 },
  { level: 400, masterLevel: 200, strength: 3210, agility: 4321, vitality: 1234, energy: 2345, leadership: 987 },
  // Rates above 65,535 don't start again at 0.
  { level: 400, masterLevel: 200, strength: 32000, agility: 32000, vitality: 32000, energy: 32000, leadership: 32000 },
  // Nor do damage and defense, which are smaller than the stats.
  ...[65535, 65536, 300000, 1000000].map((stat) => ({ level: 400, masterLevel: 200, strength: stat, agility: stat, vitality: stat, energy: stat, leadership: stat })),
];
const inputs = (hero) => ({
  TotalLevel: hero.level + hero.masterLevel, TotalStrength: hero.strength, TotalAgility: hero.agility,
  TotalVitality: hero.vitality, TotalEnergy: hero.energy, TotalLeadership: hero.leadership,
  TotalStrengthAndAgility: hero.strength + hero.agility,
});

/** The sum of the server's relationships which add to one attribute. */
function serverValue(name, attribute, hero) {
  const text = read(`server/src/Persistence/Initialization/CharacterClasses/Class${name}.cs`);
  const from = attribute === 'DefenseBase' && name === 'Summoner' ? 'statsDefense' : `Stats\\.${attribute}`;
  const rows = [...text.matchAll(new RegExp(`CreateAttributeRelationship\\(${from}, ([\\d.]+)f?(?: / ([\\d.]+))?, Stats\\.(\\w+)\\)`, 'g'))];
  assert.ok(rows.length > 0, `${name}: no ${attribute}`);
  return rows.reduce((sum, [, factor, divisor, input]) => {
    assert.ok(input in inputs(hero), `${name}: ${attribute} from ${input}`);
    return sum + Number(factor) / Number(divisor ?? 1) * inputs(hero)[input];
  }, 0);
}

// Each part is cut to a whole number in the clients, the server adds first.
const close = (actual, expected, text) => assert.ok(Math.abs(actual - expected) < 4, `${text}: ${actual} instead of ${expected}`);

const header = read('client/src/source/GameLogic/Combat/ClassCombatRates.h');
/** The return of a class in one of the header's functions. */
function desktopReturn(fn, desktopClass) {
  const body = header.slice(header.indexOf(fn), header.indexOf('\n}', header.indexOf(fn)));
  const labels = body.indexOf(`case ${desktopClass}:`);
  return body.slice(labels < 0 ? body.indexOf('default:') : labels).match(/return ([^;]+);/)[1];
}
const evaluate = (expression, values) => expression.split(' + ')
  .reduce((sum, term) => sum + Math.trunc(new Function(...Object.keys(values), `return ${term};`)(...Object.values(values))), 0);

const information = read('client/src/source/Engine/Object/ZzzInfomation.cpp').replaceAll('\r\n', '\n');
/** The level's and agility's factor of a class in one of the desktop's player against player rates. */
function desktopPvp(fn, desktopClass) {
  const start = information.indexOf(`void CHARACTER_MACHINE::${fn}()`);
  assert.ok(start > 0, fn);
  const body = information.slice(start, information.indexOf('\n}', start));
  const rows = [...body.matchAll(/((?:case CLASS_\w+:\s*)+)tmpf = totalLevel \* ([\d.]+)f? \+ \(float\)Dexterity \* ([\d.]+)f/g)];
  const row = rows.find(([, classes]) => classes.includes(`${desktopClass}:`));
  assert.ok(row, `${fn}: ${desktopClass}`);
  return { level: Number(row[2]), agility: Number(row[3]) };
}

for (const { index, server, desktop } of CLASSES) {
  test(`${server}: the character windows show the server's rates`, () => {
    for (const hero of HEROES) {
      const web = calculateAll({ ...hero, classIndex: index, classLevel: 3 }, Array(12).fill(null));
      const level = hero.level + hero.masterLevel;

      const attack = serverValue(server, 'AttackRatePvm', hero);
      close(web.attackRating, attack, 'attack rate, web');
      close(evaluate(desktopReturn('BaseAttackRate', desktop), { level, ...hero, level }), attack, 'attack rate, desktop');

      for (const [attribute, shown, fn] of [['AttackRatePvp', web.attackRatingPK, 'CalculateAttackRatingPK'],
        ['DefenseRatePvp', web.successfulBlockingPK, 'CalculateSuccessfulBlockingPK']]) {
        const expected = serverValue(server, attribute, hero);
        const factors = desktopPvp(fn, desktop);
        close(shown, expected, `${attribute}, web`);
        close(level * factors.level + hero.agility * factors.agility, expected, `${attribute}, desktop`);
      }

      const defense = serverValue(server, 'DefenseBase', hero);
      close(web.defense, defense, 'defense, web');
      close(hero.agility / Number(desktopReturn('DefenseAgilityDivisor', desktop)), defense, 'defense, desktop');

      // The elf's damage without a weapon has attributes of its own.
      const elf = server === 'FairyElf';
      for (const [attribute, right, left] of [[elf ? 'MeleeMinDmg' : 'MinimumPhysBaseDmg', web.attackDamageMinRight, web.attackDamageMinLeft],
        [elf ? 'MeleeMaxDmg' : 'MaximumPhysBaseDmg', web.attackDamageMaxRight, web.attackDamageMaxLeft]]) {
        const expected = serverValue(server, attribute, hero);
        close(right, expected, `${attribute}, web, right hand`);
        close(left, expected, `${attribute}, web, left hand`);
      }
    }
  });
}

test('items raise values above 65,535 and never lower them', () => {
  const classes = Array(7).fill(1);
  const nothing = { strength: 0, dexterity: 0, energy: 0, vitality: 0, leadership: 0, level: 0 };
  const item = (weaponKind, values, options) => ({ level: 0, durability: 100, excellent: 0, ancient: 0, values: {
    type: 6 * 512, weaponKind, tags: [], classes, require: nothing, harmony: nothing, baseDurability: 100, damageMin: 0, damageMax: 0,
    defense: 0, blockRate: 0, ...values, options: options.map(([effect, value]) => ({ effect, value })) } });
  const hero = { level: 400, masterLevel: 0, classIndex: 1, classLevel: 3, strength: 300000, agility: 300000, vitality: 0, energy: 0, leadership: 0 };
  const worn = Array(12).fill(null);
  worn[0] = item('sword', { type: 0, damageMin: 100, damageMax: 200 }, [['improveDamage', 28], ['improveDamagePercent', 2]]);
  worn[1] = item(null, { defense: 50, blockRate: 40 }, [['improveDefense', 10], ['improveBlocking', 5], ['improveBlockingPercent', 10]]);
  const web = calculateAll(hero, worn);
  assert.equal(web.attackDamageMinRight, Math.trunc((50000 + 128) * 1.02));
  assert.equal(web.attackDamageMaxRight, Math.trunc((75000 + 228) * 1.02));
  assert.equal(web.defense, 100000 + 60);
  assert.equal(web.successfulBlocking, Math.trunc((100000 + 45) * 1.1));
});

test('Magic Gladiator: energy gives the same physical damage on the server and in both clients', () => {
  const hero = HEROES[1];
  const web = calculateAll({ ...hero, classIndex: 3, classLevel: 3 }, Array(12).fill(null));
  for (const [attribute, shown, constant] of [['MinimumPhysBaseDmg', web.attackDamageMinRight, 'kGladiatorMinDamageEnergyDivisor'],
    ['MaximumPhysBaseDmg', web.attackDamageMaxRight, 'kGladiatorMaxDamageEnergyDivisor']]) {
    const expected = serverValue('MagicGladiator', attribute, hero);
    close(shown, expected, `${attribute}, web`);
    const divisor = Number(header.match(new RegExp(`${constant} = (\\d+);`))[1]);
    close(hero.strength / (attribute.startsWith('Min') ? 6 : 4) + hero.energy / divisor, expected, `${attribute}, desktop`);
  }
});

test('fruit chance: the character windows show what the server rolls', async () => {
  const { fruitChance } = await import('../public/js/ui/characterWindow.js');
  const rule = read('server/src/GameLogic/PlayerActions/ItemConsumeActions/FruitConsumeHandlerPlugIn.cs');
  const steps = [...rule.matchAll(/\(currentUseCount - 10\) < \(maximumUseCount \* ([\d.]+)\)\)\s*\{\s*return (\d+);/g)].map(([, share, chance]) => [Number(share), Number(chance)]);
  assert.deepEqual(steps, [[0.1, 90], [0.3, 80], [0.5, 70], [0.8, 60]]);
  for (const maximum of [2, 27, 127, 1000]) {
    for (let used = 0; used <= maximum; used++) {
      const expected = used <= 10 ? 100 : steps.find(([share]) => used - 10 < maximum * share)?.[1] ?? 50;
      assert.equal(fruitChance(used, maximum), expected, `${used} of ${maximum}`);
    }
  }
});

test('texts with a number of the server: zen of the excellent option, members of a guild', () => {
  const options = JSON.parse(read('client/src/bin/Data/Items/Options/Excellent.json'));
  const zen = JSON.stringify(options).match(/"attribute":"moneyAmountRate","percent":\{"values":(\d+)\}/)[1];
  const server = read('server/src/Persistence/Initialization/Items/ExcellentOptions.cs').match(/MoneyAmountRate, 1\.(\d)f/)[1];
  assert.equal(zen, `${server}0`);
  assert.ok(read('client/src/source/Engine/Object/ZzzInventory.cpp').includes(`AfterHuntingMonsters${server}0`));
  const members = read('server/src/GameLogic/PlugIns/GameplayRules/GuildLimitsPlugIn.cs').match(/MaximumMembers \{ get; set; \} = (\d+)/)[1];
  assert.ok(read('client/web/src/ui/guildWindows.ts').includes(`MAXIMUM_GUILD_MEMBERS = ${members};`));
  assert.ok(read('client/src/source/Guild/GuildConstants.h').includes(`kMaximumMembers = ${members};`));
});
