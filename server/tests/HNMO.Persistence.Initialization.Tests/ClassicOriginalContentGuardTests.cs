// <copyright file="ClassicOriginalContentGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.InvasionEvents;
using HNMO.GameLogic.PlugIns.WanderingMerchants;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Guards the owner's decision that the Classic realm stays original 0.97d: its monsters, spawns and resistances don't change
/// by accident, updates of other realms don't reach it, and the content of the later seasons is blocked by <see cref="ClassicRules"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class ClassicOriginalContentGuardTests
{
    private const string SnapshotFileName = "Classic097dMonsters.snapshot";

    /// <summary>
    /// The shipped skills which work on Classic. A shipped skill which is not here has to be in <see cref="ClassicRules.LaterSkillNumbers"/>.
    /// </summary>
    private static readonly short[] SkillsOfClassic =
    [
        1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 17, // Dark Wizard: Poison .. Inferno, Energy Ball
        15, 16, // 0.95k: Teleport Ally, Soul Barrier
        18, 19, 20, 21, 22, 23, // Skills of shields and melee weapons: Defense, Falling Slash, Lunge, Uppercut, Cyclone, Slash
        24, 26, 27, 28, // Fairy Elf: Triple Shot, Heal, Greater Defense, Greater Damage
        30, 31, 32, 33, 34, 35, 36, // Summons of the Fairy Elf: Goblin .. Soldier
        38, 39, 40, 58, // 0.97p: Decay, Ice Storm, Nova and its start
        41, 42, 43, 47, 48, // Dark Knight: Twisting Slash, Rageful Blow, Death Stab, Impale, Swell Life
        49, // Fire Breath of the Dinorant
        51, 52, // Fairy Elf: Ice Arrow, Penetration
        55, // Magic Gladiator: Fire Slash
        56, // Power Slash: its first version is not known, but the 0.96y Rune Blade has it, so it stays on.
    ];

    /// <summary>The shipped skills which only monsters of the time of Classic use.</summary>
    private static readonly short[] MonsterSkillsOfClassic = [50, 150];

    /// <summary>
    /// The shipped quests which work on Classic. A shipped quest which is not here has to be in <see cref="ClassicRules.LaterQuests"/>.
    /// </summary>
    private static readonly (short Group, short Number)[] QuestsOfClassic =
    [
        (0, 0), (0, 1), // Sevina: Find the 'Scroll of Emperor', Treasures of MU
        (0, 2), (0, 3), // Marlon (0.97p): Gain Hero Status, Secret of the 'Dark Stone'
    ];

    /// <summary>Resets the realm override.</summary>
    [TearDown]
    public void TearDown() => ClassicRules.ActiveOverride = null;

    /// <summary>
    /// The monsters and spawns of a new Classic database are the ones of the checked-in list.
    /// If this fails, a change reached Classic: keep it away from Classic, or - only when the owner wants the change there -
    /// replace the list with the file which the test wrote.
    /// </summary>
    [Test]
    public async Task ClassicMonstersAndSpawnsAreUnchangedAsync()
    {
        var provider = await CreateClassicAsync().ConfigureAwait(false);
        await AssertMonstersAreUnchangedAsync(provider).ConfigureAwait(false);
    }

    /// <summary>
    /// The update service offers a Classic database only the updates of Classic - none of Season 6, which exist for the
    /// monsters - and applying all of them leaves the monsters as they are.
    /// </summary>
    [Test]
    public async Task UpdatesOfOtherRealmsDoNotRunOnClassicAsync()
    {
        var provider = await CreateClassicAsync().ConfigureAwait(false);
        var updates = typeof(UpdatePlugInBase).Assembly.GetTypes()
            .Where(type => type is { IsAbstract: false, IsClass: true } && type.IsAssignableTo(typeof(IConfigurationUpdatePlugIn)) && type.GetConstructor(Type.EmptyTypes) is not null
                && type.GetCustomAttributes(typeof(GuidAttribute), false).Length > 0)
            .Select(type => (IConfigurationUpdatePlugIn)Activator.CreateInstance(type)!)
            .ToList();
        Assert.That(updates.OfType<MonsterValuesUpdatePlugInBase>().Count(), Is.GreaterThan(3), "The Season 6 monster updates have to be part of this test.");
        Assert.That(
            updates.OfType<MonsterValuesUpdatePlugInBase>().Where(update => update.DataInitializationKey == Version097d.DataInitialization.Id).Select(update => update.Name),
            Is.Empty,
            "Monster values of the later seasons must not be given to Classic.");

        // As if the database was created before any of the updates.
        using (var context = provider.CreateNewContext())
        {
            foreach (var installed in (await context.GetAsync<ConfigurationUpdate>().ConfigureAwait(false)).ToList())
            {
                await context.DeleteAsync(installed).ConfigureAwait(false);
            }

            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var manager = new PlugInManager(null, new NullLoggerFactory(), null, null);
        updates.ForEach(manager.RegisterPlugInAtPlugInPoint<IConfigurationUpdatePlugIn>);
        var service = new DataUpdateService(provider, manager);
        var pending = (await service.DetermineAvailableUpdatesAsync().ConfigureAwait(false)).ToList();

        Assert.That(pending, Is.Not.Empty);
        Assert.That(pending.Select(update => update.DataInitializationKey).Distinct(), Is.EqualTo(new[] { Version097d.DataInitialization.Id }));

        await service.ApplyUpdatesAsync(pending, new Progress<(Guid CurrentUpdatingKey, bool IsCompleted)>()).ConfigureAwait(false);
        await AssertMonstersAreUnchangedAsync(provider).ConfigureAwait(false);
    }

    /// <summary>
    /// Every shipped skill - of the Classic, Season 6 and Season 9 data - either works on Classic or is known as a later one,
    /// so a new skill can't get into Classic without a decision here.
    /// </summary>
    [Test]
    public async Task EveryShippedLaterSkillIsBlockedAsync()
    {
        var skills = (await GetShippedConfigurationsAsync().ConfigureAwait(false)).SelectMany(configuration => configuration.Skills).ToList();
        var later = skills.Select(skill => skill.Number).Except(SkillsOfClassic).Except(MonsterSkillsOfClassic).Distinct().Order().ToList();
        ClassicRules.ActiveOverride = true;

        Assert.Multiple(() =>
        {
            Assert.That(later.Except(ClassicRules.LaterSkillNumbers), Is.Empty, "These shipped skills are not decided. All later ones: " + string.Join(", ", later));
            Assert.That(ClassicRules.LaterSkillNumbers.Except(later), Is.Empty, "These skills are not shipped as later ones.");
            Assert.That(SkillsOfClassic.Except(skills.Select(skill => skill.Number)), Is.Empty);
            Assert.That(SkillsOfClassic.All(ClassicRules.IsSkillAllowed), Is.True);
            Assert.That(later.Any(ClassicRules.IsSkillAllowed), Is.False);
            Assert.That(skills.Where(skill => skill.MasterDefinition is not null).Any(skill => ClassicRules.IsSkillAllowed(skill.Number)), Is.False);
        });
    }

    /// <summary>
    /// Every shipped quest - of the Classic, Season 6 and Season 9 data - either works on Classic or is known as a later one,
    /// so a new quest can't get into Classic without a decision here. The later ones are blocked for the identifier which they
    /// are shipped with, also when the host switches their NPC on.
    /// </summary>
    [Test]
    public async Task EveryShippedLaterQuestIsBlockedAsync()
    {
        var quests = (await GetShippedConfigurationsAsync().ConfigureAwait(false))
            .SelectMany(configuration => configuration.Monsters).SelectMany(npc => npc.Quests).ToList();
        var later = quests.Select(quest => (quest.Group, quest.Number)).Except(QuestsOfClassic).Distinct().Order().ToList();
        ClassicRules.ActiveOverride = true;

        Assert.Multiple(() =>
        {
            Assert.That(later.Except(ClassicRules.LaterQuests), Is.Empty, "These shipped quests are not decided. All later ones: " + string.Join(", ", later));
            Assert.That(ClassicRules.LaterQuests.Except(later), Is.Empty, "These quests are not shipped as later ones.");
            Assert.That(
                quests.Where(ClassicRules.IsQuestAllowed).Select(quest => (quest.Group, quest.Number)).Distinct(),
                Is.EquivalentTo(QuestsOfClassic));
            Assert.That(
                quests.Where(ClassicRules.IsQuestAllowed).Select(quest => quest.QualifiedCharacter?.Number ?? byte.MaxValue).Distinct(),
                Is.SubsetOf(ClassicRules.AllowedCharacterClassNumbers));
        });
    }

    /// <summary>
    /// On a new Classic database the quest givers of Classic are active and the ones of later quests are not,
    /// and no active item gives a later skill.
    /// </summary>
    [Test]
    public async Task ActiveContentOfClassicIsAllowedAsync()
    {
        var provider = await CreateClassicAsync().ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        ClassicRules.ActiveOverride = true;

        var questGivers = configuration.Monsters.Where(npc => npc.Quests.Count > 0).ToList();
        var itemSkills = configuration.Items.Where(item => item is { IsActive: true, Skill: not null }).Select(item => item.Skill!.Number).Distinct().ToList();

        Assert.Multiple(() =>
        {
            Assert.That(questGivers.Where(npc => npc.IsActive).Select(npc => npc.Number), Is.EquivalentTo(new short[] { 229, 235 }));
            Assert.That(questGivers.Where(npc => !npc.IsActive).SelectMany(npc => npc.Quests).Any(ClassicRules.IsQuestAllowed), Is.False);
            Assert.That(itemSkills, Is.SupersetOf(new short[] { 38, 39, 40, 56 }));
            Assert.That(itemSkills.Where(number => !ClassicRules.IsSkillAllowed(number)), Is.Empty);
        });
    }

    /// <summary>
    /// The content of 0.97p can be played, on a new Classic database and on an existing one which got the update: Marlon wanders
    /// between four towns, monsters of Classic drop his quest items, the crossbow and the scrolls, and the classes of Classic can use them.
    /// </summary>
    /// <param name="existing">If set to <c>true</c>, the database is an existing one.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ContentOf097pIsPlayableAsync(bool existing)
    {
        var provider = await CreateClassicAsync().ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        if (existing)
        {
            SetActiveOfUpdate(configuration, false);
            await new EnableClassic097pContentUpdatePlugIn().ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        }

        ClassicRules.ActiveOverride = true;
        var marlon = configuration.Monsters.Single(npc => npc.Number == 229);
        var spawns = configuration.Maps.Where(map => map.IsActive).SelectMany(map => map.MonsterSpawns).ToList();
        var monsters = spawns.Where(spawn => spawn is { SpawnTrigger: SpawnTrigger.Automatic, MonsterDefinition: { IsActive: true, ObjectKind: NpcObjectKind.Monster } })
            .Select(spawn => spawn.MonsterDefinition!).Distinct().ToList();
        var quests = marlon.Quests.Where(ClassicRules.IsQuestAllowed).ToList();
        var requirements = quests.SelectMany(quest => quest.RequiredItems).ToList();
        var wandering = configuration.PlugInConfigurations.Single(plugIn => plugIn.TypeId == typeof(WanderingMerchantsPlugIn).GUID);
        var bladeKnight = configuration.CharacterClasses.Single(characterClass => characterClass.Number == 6);
        var soulMaster = configuration.CharacterClasses.Single(characterClass => characterClass.Number == 2);
        var crossbow = configuration.Items.Single(item => item is { Group: 4, Number: 19 });

        Assert.Multiple(() =>
        {
            Assert.That(marlon.IsActive, Is.True);
            Assert.That(wandering.IsActive, Is.True);
            Assert.That(
                spawns.Where(spawn => spawn.MonsterDefinition == marlon).Select(spawn => (spawn.GameMap!.Number, spawn.SpawnTrigger)),
                Is.EquivalentTo(new[] { (0, SpawnTrigger.Wandering), (2, SpawnTrigger.Wandering), (3, SpawnTrigger.Wandering), (7, SpawnTrigger.Wandering) }));
            Assert.That(
                quests.Select(quest => (quest.Number, quest.QualifiedCharacter!.Number)),
                Is.EquivalentTo(new[] { (2, 2), (2, 6), (2, 10), (3, 6) }));
            Assert.That(quests.All(quest => quest.QualifiedCharacter!.IsActive && quest.MinimumCharacterLevel <= ClassicRules.MaximumLevel), Is.True);
            Assert.That(requirements, Has.Count.EqualTo(4));
            Assert.That(requirements.Select(requirement => (requirement.Item!.IsActive, requirement.DropItemGroup!.ItemLevel)).Distinct(), Is.EqualTo(new[] { (true, (byte?)1) }));
            Assert.That(requirements.All(requirement => requirement.DropItemGroup!.Chance > 0 && monsters.Count(monster => DefaultDropGenerator.IsGroupRelevant(monster, requirement.DropItemGroup)) > 10), Is.True);

            Assert.That(
                bladeKnight.ComboDefinition!.Steps.Where(step => ClassicRules.IsSkillAllowed(step.Skill!.Number) && step.Skill.QualifiedCharacters.Contains(bladeKnight)).Select(step => step.Order).Distinct(),
                Is.EquivalentTo(new[] { 1, 2, 3 }));
            Assert.That(bladeKnight.ComboDefinition.Steps.Where(step => step.Order == 3).All(step => step.IsFinalStep), Is.True);

            Assert.That(crossbow is { IsActive: true, DropsFromMonsters: true, DropLevel: 100 }, Is.True);
            Assert.That(crossbow.QualifiedCharacters.Where(characterClass => characterClass.IsActive).Select(characterClass => characterClass.Number), Is.EqualTo(new byte[] { 10 }));
            Assert.That(ClassicRules.IsSkillAllowed(crossbow.Skill!.Number), Is.True);
            Assert.That(
                monsters.Where(monster => crossbow.DropLevel <= monster[Stats.Level] && crossbow.DropLevel > monster[Stats.Level] - 12).Select(monster => monster.Number),
                Is.EquivalentTo(new short[] { 75, 77 }),
                "Great Drakan and Dark Phoenix in Icarus");

            foreach (var (scrollNumber, skillNumber) in new (short, short)[] { (16, 38), (17, 39), (18, 40) })
            {
                var scroll = configuration.Items.Single(item => item.Group == 15 && item.Number == scrollNumber);
                Assert.That(scroll is { IsActive: true, DropsFromMonsters: true }, Is.True, scroll.Name.ToString());
                Assert.That(scroll.Skill!.Number, Is.EqualTo(skillNumber));
                Assert.That(scroll.QualifiedCharacters, Does.Contain(soulMaster));
                Assert.That(scroll.Skill.QualifiedCharacters, Does.Contain(soulMaster));
                Assert.That(monsters.Select(monster => monster[Stats.Level]).Any(level => scroll.DropLevel <= level && scroll.DropLevel > level - 12), Is.True, scroll.Name.ToString());

                // 5 points per level: a Soul Master who only raises the energy has enough of it before level 220.
                Assert.That(scroll.Requirements.All(requirement => requirement.Attribute == Stats.TotalEnergyRequirementValue && requirement.MinimumValue < 219 * 5), Is.True);
            }
        });
    }

    /// <summary>
    /// Every shipped item, monster and map of 0.97p is on in Classic. If a new one is shipped, it has to be decided.
    /// </summary>
    [Test]
    public async Task NoContentOf097pIsOffAsync()
    {
        using var context = (await CreateClassicAsync().ConfigureAwait(false)).CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();

        Assert.That(
            configuration.Items.Where(item => item.IntroducedIn == GameVersion.Version097p).Select(item => (item.Group, item.Number, item.IsActive)),
            Is.EquivalentTo(new[] { ((byte)4, (short)19, true), ((byte)15, (short)16, true), ((byte)15, (short)17, true), ((byte)15, (short)18, true) }));
        Assert.That(
            configuration.Monsters.Where(monster => monster.IntroducedIn == GameVersion.Version097p).Select(monster => (monster.Number, monster.IsActive)),
            Is.EqualTo(new[] { ((short)229, true) }));
        Assert.That(configuration.Maps.Where(map => map.IntroducedIn == GameVersion.Version097p), Is.Empty);
    }

    /// <summary>
    /// The rings and pendants of an unknown version drop from monsters of Classic, for its classes, with the same kinds of options
    /// as the ones of 0.97d. The Wizard's Ring only comes from the White Wizard invasion of 0.97r, so it has no monster here.
    /// </summary>
    [Test]
    public async Task RingsAndPendantsOfUnknownVersionDropAsync()
    {
        using var context = (await CreateClassicAsync().ConfigureAwait(false)).CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var monsters = configuration.Maps.Where(map => map.IsActive).SelectMany(map => map.MonsterSpawns)
            .Where(spawn => spawn is { SpawnTrigger: SpawnTrigger.Automatic, MonsterDefinition: { IsActive: true, ObjectKind: NpcObjectKind.Monster } })
            .Select(spawn => spawn.MonsterDefinition!).Distinct().ToList();
        var jewelery = configuration.Items.Where(item => item is { Group: 13, Number: >= 20 and <= 28 }).ToList();
        var ringOfIce = configuration.Items.Single(item => item is { Group: 13, Number: 8 });

        Assert.Multiple(() =>
        {
            Assert.That(jewelery, Has.Count.EqualTo(9));
            foreach (var item in jewelery)
            {
                Assert.That(item is { IsActive: true, IntroducedIn: GameVersion.Unknown }, Is.True, item.Name.ToString());
                Assert.That(ClassicRules.AllowedCharacterClassNumbers.All(number => item.QualifiedCharacters.Any(characterClass => characterClass.Number == number)), Is.True, item.Name.ToString());
                Assert.That(
                    item.PossibleItemOptions.SelectMany(option => option.PossibleOptions).Select(option => option.OptionType!.Name.ToString()).Distinct(),
                    Is.SubsetOf(ringOfIce.PossibleItemOptions.SelectMany(option => option.PossibleOptions).Select(option => option.OptionType!.Name.ToString())),
                    item.Name.ToString());
                Assert.That(item.DropsFromMonsters, Is.EqualTo(item.Number != 20), item.Name.ToString());
                Assert.That(
                    !item.DropsFromMonsters || monsters.Any(monster => item.DropLevel <= monster[Stats.Level] && item.DropLevel > monster[Stats.Level] - 12),
                    Is.True,
                    item.Name.ToString());
            }

            // The ring and pendants are also part of ancient sets, like the Ring of Ice. Nothing on Classic drops ancient items.
            Assert.That(
                configuration.Monsters.Where(monster => monster.IsActive).SelectMany(monster => monster.DropItemGroups)
                    .Concat(configuration.Maps.Where(map => map.IsActive).SelectMany(map => map.DropItemGroups))
                    .Concat(configuration.Items.Where(item => item.IsActive).SelectMany(item => item.DropItems))
                    .Where(group => group.ItemType == SpecialItemType.Ancient).Select(group => group.Description.ToString()),
                Is.Empty);
            Assert.That(
                configuration.Monsters.Where(monster => monster.IsActive && monster.DropItemGroups.Any(group => group.PossibleItems.Any(item => item is { Group: 13, Number: 20 }))),
                Is.Empty);
            Assert.That(
                configuration.CashShopConfiguration!.Packages.Where(package => package.IsForSale || package.Products.Any(product => !product.ItemDefinition!.IsActive)),
                Is.Empty);
        });
    }

    /// <summary>
    /// Every Box of Kundun has a golden monster of the golden invasion on a map of Classic, and gives only content of Classic.
    /// </summary>
    [Test]
    public async Task BoxesOfKundunComeFromGoldenMonstersAsync()
    {
        using var context = (await CreateClassicAsync().ConfigureAwait(false)).CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var invasion = configuration.PlugInConfigurations.Single(plugIn => plugIn.TypeId == typeof(GoldenInvasionPlugIn).GUID);
        var spawns = InvasionConfigurationDefaults.Golden.Mobs
            .Where(spawn => spawn.MapIds.All(mapId => configuration.Maps.Any(map => map.Number == mapId && map.IsActive)))
            .Select(spawn => configuration.Monsters.Single(monster => monster.Number == spawn.MonsterId))
            .Where(monster => monster.IsActive)
            .ToList();
        var box = configuration.Items.Single(item => item is { Group: 14, Number: 11 });

        Assert.Multiple(() =>
        {
            Assert.That(invasion.IsActive, Is.True);
            Assert.That(spawns.Select(monster => monster.Number), Is.EquivalentTo(new short[] { 43, 53, 54, 78, 79, 80, 81, 82, 83 }));
            Assert.That(
                spawns.SelectMany(monster => monster.DropItemGroups.Where(group => group.ItemLevel is not null && group.PossibleItems.Contains(box)).Select(group => ((int)monster.Number, (int)group.ItemLevel!))),
                Is.EquivalentTo(new[] { (78, 8), (53, 9), (79, 10), (80, 11), (82, 12) }));
            foreach (var group in box.DropItems.Where(group => group.SourceItemLevel is >= 8 and <= 12 && group.PossibleItems.Count > 0))
            {
                var given = group.PossibleItems.Where(item => item.IsActive).ToList();
                Assert.That(given, Is.Not.Empty, group.Description.ToString());
                Assert.That(given.Where(item => !ClassicRules.BelongsToClassic(item)), Is.Empty, group.Description.ToString());
            }

            // All other items of the Box of Kundun +5 came with 0.99G+ and the seasons.
            Assert.That(
                box.DropItems.Where(group => group.SourceItemLevel == 12).SelectMany(group => group.PossibleItems).Where(item => item.IsActive).Select(item => (item.Group, item.Number)),
                Is.EqualTo(new[] { ((byte)0, (short)31) }),
                "Rune Blade");
        });
    }

    /// <summary>
    /// Alex stands in Lorencia. Thompson has no place in the shipped data of any realm, so he only appears when a host spawns him.
    /// Their shops sell content of Classic; the Armor of Guardsman of the castle siege, which the potion shops have, is off.
    /// </summary>
    [Test]
    public async Task ShopsOfAlexAndThompsonAsync()
    {
        using var context = (await CreateClassicAsync().ConfigureAwait(false)).CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var alex = configuration.Monsters.Single(npc => npc.Number == 230);
        var thompson = configuration.Monsters.Single(npc => npc.Number == 231);
        var spawns = configuration.Maps.SelectMany(map => map.MonsterSpawns).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(alex.IsActive && thompson.IsActive, Is.True);
            Assert.That(spawns.Where(spawn => spawn.MonsterDefinition == alex).Select(spawn => ((int)spawn.GameMap!.Number, (int)spawn.X1, (int)spawn.Y1)), Is.EqualTo(new[] { (0, 62, 130) }));
            Assert.That(spawns.Where(spawn => spawn.MonsterDefinition == thompson), Is.Empty);
            Assert.That(alex.MerchantStore!.Items.Where(item => !item.Definition!.IsActive), Is.Empty);
            Assert.That(thompson.MerchantStore!.Items.Where(item => !item.Definition!.IsActive).Select(item => (item.Definition!.Group, item.Definition.Number)), Is.EqualTo(new[] { ((byte)13, (short)29) }));
            foreach (var store in new[] { alex.MerchantStore, thompson.MerchantStore })
            {
                Assert.That(store.GetOfferedItems(), Is.Not.Empty);
                Assert.That(store.GetOfferedItems().Where(item => !ClassicRules.BelongsToClassic(item.Definition!)), Is.Empty);
            }
        });
    }

    /// <summary>
    /// The update brings an existing Classic database to the state of a new one. It keeps what the host edited or switched off,
    /// a second run changes nothing, and when the host switches the content off afterwards, it is not offered again.
    /// </summary>
    [Test]
    public async Task UpdateEnables097pContentOnceAndKeepsEditsOfTheHostAsync()
    {
        var provider = await CreateClassicAsync().ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var fresh = ActiveStates(configuration);
        var update = new EnableClassic097pContentUpdatePlugIn();
        var entry = (await context.GetAsync<ConfigurationUpdate>().ConfigureAwait(false)).Single(installed => installed.Key == update.Key);
        await context.DeleteAsync(entry).ConfigureAwait(false);
        SetActiveOfUpdate(configuration, false);

        // What the host edited.
        var marlon = configuration.Monsters.Single(npc => npc.Number == 229);
        var nova = configuration.Items.Single(item => item is { Group: 15, Number: 18 });
        var lorencia = configuration.Maps.Single(map => map.Number == 0);
        var quest = marlon.Quests.Single(q => q.Number == 3);
        nova.DropLevel = 77;
        nova.DropsFromMonsters = false;
        nova.Value = 12345;
        quest.RequiredStartMoney = 5;
        lorencia.MonsterSpawns.Remove(lorencia.MonsterSpawns.Single(spawn => spawn.MonsterDefinition == marlon));
        var switchedOff = configuration.Items.First(item => item is { IsActive: true, Group: 0 });
        switchedOff.IsActive = false;
        await context.SaveChangesAsync().ConfigureAwait(false);

        var manager = new PlugInManager(null, new NullLoggerFactory(), null, null);
        manager.RegisterPlugInAtPlugInPoint<IConfigurationUpdatePlugIn>(update);
        var service = new DataUpdateService(provider, manager);
        var pending = (await service.DetermineAvailableUpdatesAsync().ConfigureAwait(false)).ToList();
        Assert.That(pending.Select(available => available.Key), Is.EqualTo(new[] { update.Key }));
        await service.ApplyUpdatesAsync(pending, new Progress<(Guid CurrentUpdatingKey, bool IsCompleted)>()).ConfigureAwait(false);

        void AssertState()
        {
            Assert.Multiple(() =>
            {
                Assert.That(ActiveStates(configuration).Except(fresh), Is.EqualTo(new[] { $"{switchedOff.Group}/{switchedOff.Number} False" }), "Only the item which the host switched off differs from a new database.");
                Assert.That((nova.DropLevel, nova.DropsFromMonsters, nova.Value, quest.RequiredStartMoney), Is.EqualTo((77, false, 12345, 5)));
                Assert.That(lorencia.MonsterSpawns.Any(spawn => spawn.MonsterDefinition == marlon), Is.False);
            });
        }

        AssertState();
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        AssertState();

        SetActiveOfUpdate(configuration, false);
        await context.SaveChangesAsync().ConfigureAwait(false);
        Assert.That(await service.DetermineAvailableUpdatesAsync().ConfigureAwait(false), Is.Empty);
    }

    /// <summary>
    /// A new Season 6 database (which Season 9 and Arena share) has all its skills and quests: the rules of Classic do nothing there,
    /// and the update of Classic is not one of its updates.
    /// </summary>
    [Test]
    public async Task OtherRealmsKeepAllSkillsAndQuestsAsync()
    {
        var (_, configuration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        ClassicRules.ActiveOverride = false;

        Assert.Multiple(() =>
        {
            Assert.That(configuration.Skills.Select(skill => skill.Number).Intersect(ClassicRules.LaterSkillNumbers).Count(), Is.GreaterThan(100));
            Assert.That(configuration.Skills.All(skill => ClassicRules.IsSkillAllowed(skill.Number)), Is.True);
            Assert.That(configuration.Monsters.SelectMany(npc => npc.Quests).All(ClassicRules.IsQuestAllowed), Is.True);
            Assert.That(new EnableClassic097pContentUpdatePlugIn().DataInitializationKey, Is.Not.EqualTo(VersionSeasonSix.DataInitialization.Id));
        });
    }

    /// <summary>
    /// The configurations of all realms with their shipped skills and quests: a new Classic database, and a new Season 6 database
    /// with the updates of Season 9.
    /// </summary>
    private static async Task<IReadOnlyList<GameConfiguration>> GetShippedConfigurationsAsync()
    {
        using var classicContext = (await CreateClassicAsync().ConfigureAwait(false)).CreateNewContext();
        var classic = (await classicContext.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();

        var (context, seasonNine) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        var isSeasonNine = () => true;
        var updates = typeof(SeasonNineUpdatePlugInBase).Assembly.GetTypes()
            .Where(type => type is { IsAbstract: false, IsClass: true } && type.IsAssignableTo(typeof(SeasonNineUpdatePlugInBase)))
            .Select(type => Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, [isSeasonNine], null))
            .Cast<SeasonNineUpdatePlugInBase>()
            .OrderBy(update => update.CreatedAt)
            .ToList();
        Assert.That(updates.OfType<SeasonNineSystemsUpdatePlugIn>().Count(), Is.EqualTo(1));
        foreach (var update in updates)
        {
            await update.ApplyUpdateAsync(context, seasonNine).ConfigureAwait(false);
        }

        Assert.That(seasonNine.Skills.Any(skill => skill.Number == 618), Is.True, "The skills of Season 9 have to be part of this test.");
        return [classic, seasonNine];
    }

    private static void SetActiveOfUpdate(GameConfiguration configuration, bool isActive)
    {
        configuration.Monsters.Where(npc => npc.Number is 78 or (>= 80 and <= 83) or (>= 229 and <= 231)).ToList().ForEach(npc => npc.IsActive = isActive);
        configuration.Items.Where(item => item is { Group: 4, Number: 19 } or { Group: 13, Number: >= 20 and <= 28 } or { Group: 15, Number: >= 16 and <= 18 }).ToList().ForEach(item => item.IsActive = isActive);
    }

    private static HashSet<string> ActiveStates(GameConfiguration configuration) =>
        configuration.Items.Select(item => $"{item.Group}/{item.Number} {item.IsActive}")
            .Concat(configuration.Monsters.Select(monster => $"{monster.Number} {monster.IsActive}"))
            .ToHashSet();

    private static async Task<InMemoryPersistenceContextProvider> CreateClassicAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new Version097d.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        return provider;
    }

    private static async Task AssertMonstersAreUnchangedAsync(InMemoryPersistenceContextProvider provider)
    {
        using var context = provider.CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var actual = Describe(configuration).ToList();
        var actualFile = Path.Combine(TestContext.CurrentContext.WorkDirectory, "actual-" + SnapshotFileName);
        await File.WriteAllLinesAsync(actualFile, actual).ConfigureAwait(false);

        var expected = await File.ReadAllLinesAsync(Path.Combine(TestContext.CurrentContext.TestDirectory, SnapshotFileName)).ConfigureAwait(false);
        var differences = expected.Except(actual).Select(line => "- " + line)
            .Concat(actual.Except(expected).Select(line => "+ " + line))
            .Take(40)
            .ToList();
        Assert.That(differences, Is.Empty, $"Classic must stay original 0.97d. The current values are in {actualFile}.");
        Assert.That(actual, Is.EqualTo(expected));
    }

    /// <summary>
    /// One line for the values of every active monster and one for its spawns on every active map.
    /// The places of the spawns are a hash, because they would be thousands of lines.
    /// </summary>
    private static IEnumerable<string> Describe(GameConfiguration configuration)
    {
        foreach (var monster in configuration.Monsters.Where(monster => monster.IsActive).OrderBy(monster => monster.Number))
        {
            var attributes = monster.Attributes
                .Select(attribute => $"{attribute.AttributeDefinition!.Designation}={attribute.Value.ToString("R", CultureInfo.InvariantCulture)}")
                .Order(StringComparer.Ordinal);
            yield return FormattableString.Invariant($"MONSTER {monster.Number} {monster.ObjectKind} range={monster.MoveRange}/{monster.AttackRange}/{monster.ViewRange} delay={monster.MoveDelay.TotalMilliseconds}/{monster.AttackDelay.TotalMilliseconds}/{monster.RespawnDelay.TotalMilliseconds} attribute={monster.Attribute} drops={monster.NumberOfMaximumItemDrops} skill={monster.AttackSkill?.Number} | {string.Join("; ", attributes)}").TrimEnd();
        }

        foreach (var map in configuration.Maps.Where(map => map.IsActive).OrderBy(map => map.Number).ThenBy(map => map.Discriminator))
        {
            foreach (var spawns in map.MonsterSpawns.Where(spawn => spawn.MonsterDefinition is { IsActive: true }).GroupBy(spawn => spawn.MonsterDefinition!.Number).OrderBy(group => group.Key))
            {
                var places = spawns
                    .Select(spawn => FormattableString.Invariant($"{spawn.X1},{spawn.Y1},{spawn.X2},{spawn.Y2},{spawn.Direction},{spawn.Quantity},{spawn.SpawnTrigger},{spawn.WaveNumber},{spawn.MaximumHealthOverride}"))
                    .Order(StringComparer.Ordinal);
                var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(';', places))))[..16];
                yield return FormattableString.Invariant($"SPAWN map={map.Number}/{map.Discriminator} monster={spawns.Key} areas={spawns.Count()} quantity={spawns.Sum(spawn => spawn.Quantity)} places={hash}");
            }
        }
    }
}
