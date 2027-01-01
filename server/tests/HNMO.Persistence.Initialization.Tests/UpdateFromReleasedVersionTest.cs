// <copyright file="UpdateFromReleasedVersionTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.CharacterClasses;
using HNMO.Persistence.Initialization.Skills;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;

/// <summary>
/// A server of the released version 1.0.8 gets all updates since then. An update which uses a stat, an effect, a skill or an item
/// that only new databases have ends the start of the server, so the updates run here on the data as 1.0.8 had it.
/// </summary>
/// <remarks>
/// <c>TestData/released-1.0.8.json</c> lists what the databases made by 1.0.8 contain, and which updates they have. The rest is
/// taken out of today's data before the updates run.
/// </remarks>
[TestFixture]
internal class UpdateFromReleasedVersionTest
{
    private const string Classic = "classic";
    private const string SeasonSix = "season6";
    private const string SeasonNine = "season9";

    /// <summary>What the update of an older database leaves out on purpose.</summary>
    private static readonly HashSet<string> OnlyInNewDatabases =
    [
        // Only the rings of Season 9 use them.
        SeasonSix + ":Attributes/Is Pet Panda Equipped",
        SeasonSix + ":Attributes/Is Brown Panda Ring Equipped",
    ];

    private static readonly Dictionary<Type, Type> ClassicTwins = new()
    {
        [typeof(CapeOfLordAbsorptionUpdatePlugInSeason6)] = typeof(CapeOfLordAbsorptionUpdatePlugIn097d),
        [typeof(CrestOfMonarchPriceUpdatePlugIn)] = typeof(CrestOfMonarchPriceUpdatePlugIn097d),
        [typeof(DuelSpectatorsUpdatePlugInSeason6)] = typeof(DuelSpectatorsUpdatePlugIn097d),
        [typeof(DropGroupDescriptionsUpdatePlugInSeason6)] = typeof(DropGroupDescriptionsUpdatePlugIn097d),
        [typeof(AppleHealingUpdatePlugInSeason6)] = typeof(AppleHealingUpdatePlugIn097d),
        [typeof(PandoraPickRepairMaxDurabilityUpdatePlugInSeason6)] = typeof(PandoraPickRepairMaxDurabilityUpdatePlugIn097d),
        [typeof(BotGearLevelUpdatePlugIn)] = typeof(BotGearLevelUpdatePlugInClassic),
        [typeof(BotIncludeBotsInLoadUpdatePlugIn)] = typeof(BotIncludeBotsInLoadUpdatePlugInClassic),
        [typeof(BoxOfKundunItemsUpdatePlugInSeason6)] = typeof(BoxOfKundunItemsUpdatePlugIn097d),
        [typeof(ClientItemPricesUpdatePlugIn)] = typeof(ClientItemPricesUpdatePlugIn097d),
        [typeof(ConvertFixedItemOptionsUpdatePlugInSeason6)] = typeof(ConvertFixedItemOptionsUpdatePlugIn097d),
        [typeof(EffectNamesUpdatePlugInSeason6)] = typeof(EffectNamesUpdatePlugIn097d),
        [typeof(EventMonsterValuesUpdatePlugInSeason6)] = typeof(EventMonsterValuesUpdatePlugIn097d),

        // The second version changes the fruit mix only.
        [typeof(FixChaosMixesPlugInSeason6)] = typeof(ClassicFruitLevelTableUpdatePlugIn),
        [typeof(GoldenMonstersAppearUpdatePlugIn)] = typeof(GoldenSoldierBoxUpdatePlugInClassic),
        [typeof(MapGroundsUpdatePlugIn)] = typeof(MapGroundsUpdatePlugIn097d),
        [typeof(QuestKillsUpdatePlugInSeason6)] = typeof(QuestKillsUpdatePlugIn097d),

        // The other values of this update belong to the Rage Fighter and to Medusa, which Classic doesn't have.
        [typeof(ReferenceValuesUpdatePlugIn)] = typeof(SecretOfTheDarkStoneUpdatePlugIn097d),
        [typeof(SetsQuestsAndMixesUpdatePlugInSeason6)] = typeof(SetsQuestsAndMixesUpdatePlugIn097d),
        [typeof(SkillEnergyAndShieldDecreaseUpdatePlugIn)] = typeof(SkillEnergyAndShieldDecreaseUpdatePlugIn097d),
        [typeof(SkillNamesUpdatePlugInSeason6)] = typeof(SkillNamesUpdatePlugIn097d),
        [typeof(UpdateVietnameseNamesUpdatePlugInSeason6)] = typeof(UpdateVietnameseNamesUpdatePlugIn097d),
        [typeof(ConsistentVietnameseNamesUpdatePlugInSeason6)] = typeof(ConsistentVietnameseNamesUpdatePlugIn097d),
        [typeof(HolidayBoxContentsUpdatePlugInSeason6)] = typeof(HolidayBoxContentsUpdatePlugInClassic),
        [typeof(LocalizeEventNoticesUpdatePlugInSeason6)] = typeof(LocalizeEventNoticesUpdatePlugIn097d),
        [typeof(AttackRhythmWindowUpdatePlugInSeason6)] = typeof(AttackRhythmWindowUpdatePlugIn097d),
        [typeof(DeduplicateMapSpawnsUpdatePlugInSeason6)] = typeof(DeduplicateMapSpawnsUpdatePlugIn097d),
        [typeof(DeduplicatePoisonAndIceEffectsUpdatePlugInSeason6)] = typeof(DeduplicatePoisonAndIceEffectsUpdatePlugIn097d),
        [typeof(Wave2Data110UpdatePlugIn)] = typeof(Wave2Data110UpdatePlugIn097d),
        [typeof(Row147ExistingServersUpdatePlugInSeason6)] = typeof(Row147ExistingServersUpdatePlugInClassic),
    };

    private static readonly Dictionary<Type, string> NotForClassic = new()
    {
        [typeof(AddCashShopCharmsUpdatePlugIn)] = "Classic has its own packages, which are off sale until the host changes it",
        [typeof(AddGladiatorsHonorUpdatePlugIn)] = "Classic has its own packages, and no Vulcanus",
        [typeof(AddIllusionTempleArenaMonstersUpdatePlugIn)] = "Classic has no Illusion Temple",
        [typeof(AddLuckyItemRefiningUpdatePlugIn)] = "the lucky items and David's window are switched off in Classic",
        [typeof(AddLordsMixUpdatePlugIn)] = "Classic has no castle siege, so there is no castle senior",
        [typeof(BossDropsUpdatePlugIn)] = "these bosses, the GM Gift and the golden monsters 493 to 502 are switched off in Classic",
        [typeof(CastleSiegeRegistrationScheduleUpdatePlugIn)] = "Classic has no Castle Siege",
        [typeof(ChaosCastleExperienceRewardUpdatePlugIn)] = "Classic has no Chaos Castle",
        [typeof(CherryBlossomPlayBoxUpdatePlugIn)] = "the box is switched off in Classic",
        [typeof(DarkSideMasteryRangeUpdatePlugIn)] = "Classic has no Rage Fighter and no master skills",
        [typeof(FixCrywolfGateTerrainUpdatePlugIn)] = "Valley of Loren is switched off in Classic",
        [typeof(FixItemOptionsAndAttackSpeedPlugInSeason6)] = "its second version repairs what its first one did, and that never ran on Classic",
        [typeof(FixKarutanTerrainUpdatePlugIn)] = "Karutan is switched off in Classic",
        [typeof(FlameOfCondorDropLevelUpdatePlugIn)] = "the item is switched off in Classic",
        [typeof(IgnoreDefenseMasterRankUpdatePlugIn)] = "Classic has no master skills",
        [typeof(KeepTimeLimitedPackagesOffUpdatePlugIn)] = "Classic has its own packages, which are off sale until the host changes it",
        [typeof(KundunAncientItemsUpdatePlugIn)] = "Classic has no Kundun",
        [typeof(LuckyCoinItemUpdatePlugIn)] = "the item is switched off in Classic",
        [typeof(MasterSkillDisplayValuesUpdatePlugIn)] = "Classic has no master skills",
        [typeof(RemoveGoldChannelPackagesUpdatePlugIn)] = "Classic has its own packages, which are off sale until the host changes it",
        [typeof(SealItemDropRateUpdatePlugIn)] = "the seals are switched off in Classic",
        [typeof(SellTimeLimitedPackagesUpdatePlugIn)] = "Classic has its own packages, which are off sale until the host changes it",
        [typeof(SocketItemDropsUpdatePlugIn)] = "Classic has no socket items",
        [typeof(StarterKitWeaponsDefaultsUpdatePlugIn)] = "a Classic database of 1.0.8 has today's kit already",
        [typeof(SwapMonsterIceAndPoisonResistancesUpdatePlugIn)] = "restores what MonsterResistancesFromSuitesUpdatePlugIn swapped, and that never ran on Classic",
        [typeof(SwampMedusaAndLorenCrownUpdatePlugIn)] = "Swamp of Calmness and Valley of Loren are switched off in Classic",
        [typeof(TableCorrectionsUpdatePlugIn)] = "the Life Stone, the Cursed Santa and Jack O'Lantern Blessings are switched off in Classic",
    };

    private static readonly Dictionary<Type, PropertyInfo[]> Properties = new();

    /// <summary>All updates since 1.0.8 run, leave no empty reference, and a second run changes nothing.</summary>
    /// <param name="season">The season; the Arena has the data and the updates of Season 6.3.</param>
    /// <returns>The task.</returns>
    [TestCase(SeasonSix)]
    [TestCase(SeasonNine)]
    [TestCase(Classic)]
    public async Task AllUpdatesRunOnTheDataOfTheReleasedVersionAsync(string season)
    {
        var provider = new InMemoryPersistenceContextProvider();
        IDataInitializationPlugIn initialization = season == Classic
            ? new Version097d.DataInitialization(provider, new NullLoggerFactory())
            : new VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory());
        await initialization.CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var updates = CreateUpdates(season);
        await NewDatabaseUpdates.InstallAsync(context, configuration, updates).ConfigureAwait(false);
        var newContent = Content(configuration);
        var emptyInNewDatabase = Describe(configuration).Empty;

        using var released = JsonDocument.Parse(typeof(UpdateFromReleasedVersionTest).Assembly.GetManifestResourceStream("released-1.0.8.json")!);
        var before = Walk(configuration).ToHashSet(ReferenceEqualityComparer.Instance);
        RemoveNewContent(configuration, released.RootElement, season);
        RemoveStatsWhichWereNotSaved(configuration);
        before.ExceptWith(Walk(configuration));
        foreach (var removed in before)
        {
            await provider.RepositoryProvider.GetRepository(removed.GetType())!.DeleteAsync(removed).ConfigureAwait(false);
        }

        await context.SaveChangesAsync().ConfigureAwait(false);
        var installed = await MarkUpdatesAsync(context, released.RootElement, season).ConfigureAwait(false);
        var pending = updates.Where(update => !installed.TryGetValue(update.Key, out var version) || version < update.Version).ToList();
        Assert.That(pending, Has.Count.GreaterThan(10));
        Assert.That(newContent.Except(Content(configuration)), Is.Not.Empty, "the data has to be older than today's");

        var service = new DataUpdateService(provider, new PlugInManager(null, NullLoggerFactory.Instance, null, null));
        await service.ApplyUpdatesAsync(pending, new Progress<(Guid CurrentUpdatingKey, bool IsCompleted)>()).ConfigureAwait(false);

        var first = Describe(configuration);
        Assert.Multiple(() =>
        {
            Assert.That(service.BlockedUpdates, Is.Empty);
            Assert.That(first.Foreign, Is.Empty, "references to something which isn't in the configuration");
            Assert.That(first.Empty.Except(emptyInNewDatabase), Is.Empty, "references which are only empty after the updates");
        });

        // Classic only gets what it shows; it holds the data of the later seasons without using them.
        if (season != Classic)
        {
            Assert.That(newContent.Except(Content(configuration)).Select(name => season + ":" + name).Except(OnlyInNewDatabases), Is.Empty, "new databases have it, updated ones don't");
        }

        await service.ApplyUpdatesAsync(pending, new Progress<(Guid CurrentUpdatingKey, bool IsCompleted)>()).ConfigureAwait(false);

        var second = Describe(configuration);
        Assert.That(second.Rows.Except(first.Rows).Take(10), Is.Empty, "the second run added or changed it");
        Assert.That(first.Rows.Except(second.Rows).Take(10), Is.Empty, "the second run removed or changed it");
    }

    /// <summary>
    /// An update of Season 6.3 doesn't reach the databases of Classic. Each one since 1.0.8 needs its twin there, or a reason here.
    /// </summary>
    [Test]
    public void UpdatesOfSeasonSixHaveATwinForClassicOrAReason()
    {
        using var released = JsonDocument.Parse(typeof(UpdateFromReleasedVersionTest).Assembly.GetManifestResourceStream("released-1.0.8.json")!);
        var installed = GetInstalled(released.RootElement, SeasonSix);
        var updates = CreateUpdates(SeasonSix)
            .Where(update => update is not SeasonNineUpdatePlugInBase && (!installed.TryGetValue(update.Key, out var version) || version < update.Version))
            .Select(update => update.GetType())
            .ToList();
        var classic = CreateUpdates(Classic).Select(update => update.GetType()).ToHashSet();

        Assert.Multiple(() =>
        {
            Assert.That(updates.Where(type => !ClassicTwins.ContainsKey(type) && !NotForClassic.ContainsKey(type)).Select(type => type.Name), Is.Empty, "add the twin for Classic, or the reason why it needs none");
            Assert.That(ClassicTwins.Values.Where(type => !classic.Contains(type)).Select(type => type.Name), Is.Empty, "these don't run on Classic");
            Assert.That(ClassicTwins.Keys.Concat(NotForClassic.Keys).Except(updates).Select(type => type.Name), Is.Empty, "these aren't new updates of Season 6.3");
        });
    }

    /// <summary>Classic gets the level of the Dark Stone's drop, too; a level which the host changed stays.</summary>
    /// <param name="level">The level before the update.</param>
    /// <param name="expected">The level after it.</param>
    /// <returns>The task.</returns>
    [TestCase(78, 72)]
    [TestCase(80, 80)]
    public async Task DarkStoneOfClassicDropsFromLevel72Async(byte level, byte expected)
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new Version097d.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var group = configuration.Monsters.SelectMany(monster => monster.Quests)
            .Single(quest => quest is { Group: 0, Number: 3 } && quest.QualifiedCharacter?.Number == (byte)CharacterClassNumber.BladeKnight)
            .RequiredItems.Single().DropItemGroup!;
        Assert.That(group.MinimumMonsterLevel, Is.EqualTo(72), "new databases have it");
        group.MinimumMonsterLevel = level;

        await ((IConfigurationUpdatePlugIn)new SecretOfTheDarkStoneUpdatePlugIn097d()).ApplyUpdateAsync(context, configuration).ConfigureAwait(false);

        Assert.That(group.MinimumMonsterLevel, Is.EqualTo(expected));
    }

    /// <summary>Classic gets the energy of Cometfall and Inferno, too; a value which the host changed stays.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SkillsOfClassicAskForTheirEnergyAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new Version097d.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var cometfall = Energy(SkillNumber.Cometfall);
        var inferno = Energy(SkillNumber.Inferno);
        Assert.That((cometfall.MinimumValue, inferno.MinimumValue), Is.EqualTo((500, 724)), "new databases have them");
        cometfall.MinimumValue = 436;
        inferno.MinimumValue = 600;

        await ((IConfigurationUpdatePlugIn)new SkillEnergyAndShieldDecreaseUpdatePlugIn097d()).ApplyUpdateAsync(context, configuration).ConfigureAwait(false);

        Assert.That((cometfall.MinimumValue, inferno.MinimumValue), Is.EqualTo((500, 600)));

        AttributeRequirement Energy(SkillNumber number)
            => configuration.Skills.Single(skill => skill.Number == (short)number).Requirements.Single(requirement => requirement.Attribute == Stats.TotalEnergy);
    }

    private static List<IConfigurationUpdatePlugIn> CreateUpdates(string season)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var key = season == Classic ? Version097d.DataInitialization.Id : VersionSeasonSix.DataInitialization.Id;
        return typeof(UpdatePlugInBase).Assembly.GetTypes()
            .Where(type => type is { IsAbstract: false } && type.IsAssignableTo(typeof(UpdatePlugInBase)))
            .Select(type => type.GetConstructor(flags, [typeof(Func<bool>)]) is { } withSeason
                ? (IConfigurationUpdatePlugIn)withSeason.Invoke([() => season == SeasonNine])
                : (IConfigurationUpdatePlugIn)Activator.CreateInstance(type)!)
            .Where(update => update.DataInitializationKey == key)
            .ToList();
    }

    private static async Task<Dictionary<Guid, int>> MarkUpdatesAsync(IContext context, JsonElement released, string season)
    {
        var installed = GetInstalled(released, season);
        foreach (var update in (await context.GetAsync<ConfigurationUpdate>().ConfigureAwait(false)).ToList())
        {
            await context.DeleteAsync(update).ConfigureAwait(false);
        }

        foreach (var (key, version) in installed)
        {
            var entry = context.CreateNew<ConfigurationUpdate>();
            entry.Key = key;
            entry.Version = version;
            entry.InstalledAt = DateTime.UtcNow;
        }

        return installed;
    }

    private static Dictionary<Guid, int> GetInstalled(JsonElement released, string season)
        => released.GetProperty("Updates").GetProperty(season == Classic ? Classic : SeasonSix).EnumerateArray()
            .Select(entry => entry.GetString()!.Split(':'))
            .ToDictionary(entry => Guid.Parse(entry[0]), entry => int.Parse(entry[1], CultureInfo.InvariantCulture));

    /// <summary>The parts which have a list of their own in the configuration, with the name they have in the file.</summary>
    private static IEnumerable<(object Entry, string Name)> Entries(GameConfiguration configuration)
        => configuration.Attributes.Select(entry => ((object)entry, $"Attributes/{entry.Designation}"))
            .Concat(configuration.MagicEffects.Select(entry => ((object)entry, $"MagicEffects/{entry.Number}")))
            .Concat(configuration.Skills.Select(entry => ((object)entry, $"Skills/{entry.Number}")))
            .Concat(configuration.Items.Select(entry => ((object)entry, $"Items/{entry.Group}/{entry.Number}")))
            .Concat(configuration.ItemOptions.Select(entry => ((object)entry, $"ItemOptions/{entry.Name.ValueInNeutralLanguage}")))
            .Concat(configuration.ItemSetGroups.Select(entry => ((object)entry, $"ItemSetGroups/{entry.Name.ValueInNeutralLanguage}")))
            .Concat(configuration.DropItemGroups.Select(entry => ((object)entry, $"DropItemGroups/{entry.Description.ValueInNeutralLanguage}")))
            .Concat(configuration.Monsters.Select(entry => ((object)entry, $"Monsters/{entry.Number}")))
            .Concat(configuration.Maps.Select(entry => ((object)entry, $"Maps/{entry.Number}")))
            .Concat(configuration.ItemPriceDefinitions.Select(entry => ((object)entry, $"ItemPriceDefinitions/{entry.Name.ValueInNeutralLanguage}")));

    private static HashSet<string> Content(GameConfiguration configuration) => Entries(configuration).Select(entry => entry.Name).ToHashSet();

    /// <summary>Takes out what 1.0.8 didn't have, with the rows which need it: a value of a new stat, a drop of a new item.</summary>
    private static void RemoveNewContent(GameConfiguration configuration, JsonElement released, string season)
    {
        var known = new[] { released.GetProperty("Content") }.Concat(season == SeasonNine ? [released.GetProperty("SeasonNine")] : [])
            .SelectMany(content => content.EnumerateObject())
            .SelectMany(list => list.Value.EnumerateArray().Select(name => $"{list.Name}/{name.GetString()}"))
            .ToHashSet();
        var entries = Entries(configuration).ToList();
        var listed = entries.Select(entry => entry.Entry).ToHashSet(ReferenceEqualityComparer.Instance);
        var removed = entries.Where(entry => !known.Contains(entry.Name)).Select(entry => entry.Entry).ToHashSet(ReferenceEqualityComparer.Instance);
        foreach (var current in Walk(configuration).ToList())
        {
            foreach (var property in GetProperties(current))
            {
                if (property.GetValue(current) is not { } value)
                {
                    continue;
                }

                if (removed.Contains(value) && property.CanWrite)
                {
                    property.SetValue(current, null);
                }
                else if (value is IEnumerable collection and not string and not byte[])
                {
                    var remove = value.GetType().GetInterfaces().First(type => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ICollection<>)).GetMethod("Remove")!;
                    foreach (var element in collection.Cast<object>().Where(element => removed.Contains(element) || (!listed.Contains(element) && NeedsRemoved(element))).ToList())
                    {
                        remove.Invoke(value, [element]);
                    }
                }
                else
                {
                    // It stays.
                }
            }
        }

        bool NeedsRemoved(object row) => IsPart(row.GetType()) && GetProperties(row).Any(property => property.GetValue(row) is { } value && removed.Contains(value));
    }

    /// <summary>1.0.8 saved the values of the monsters 300 to 303 and 466 without their stats.</summary>
    private static void RemoveStatsWhichWereNotSaved(GameConfiguration configuration)
    {
        foreach (var attribute in configuration.Monsters.Where(monster => monster.Number is >= 300 and <= 303 or 466).SelectMany(monster => monster.Attributes))
        {
            attribute.AttributeDefinition = null;
        }
    }

    /// <summary>Describes each part of the configuration by its own values, and finds references which are empty or lead out of it.</summary>
    private static (HashSet<string> Rows, HashSet<string> Empty, HashSet<string> Foreign) Describe(GameConfiguration configuration)
    {
        var listed = Entries(configuration).Select(entry => entry.Entry).ToHashSet(ReferenceEqualityComparer.Instance);
        var counts = new Dictionary<string, int>();
        var empty = new HashSet<string>();
        var foreign = new HashSet<string>();
        foreach (var current in Walk(configuration))
        {
            var values = new List<string>();
            foreach (var property in GetProperties(current))
            {
                var value = property.GetValue(current);
                if (property.PropertyType.IsAssignableTo(typeof(AttributeDefinition)))
                {
                    var place = $"{ModelType(current.GetType())!.Name}.{property.Name}";
                    if (value is null)
                    {
                        empty.Add(place);
                    }
                    else if (!listed.Contains(value))
                    {
                        foreign.Add($"{place}: {((AttributeDefinition)value).Designation}");
                    }
                    else
                    {
                        // As it has to be.
                    }

                    values.Add($"{property.Name}={(value as AttributeDefinition)?.Designation}");
                }
                else if (value is byte[] bytes)
                {
                    values.Add($"{property.Name}={Convert.ToHexString(SHA256.HashData(bytes))}");
                }
                else if (value is null || (!IsPart(value.GetType()) && value is string or not IEnumerable))
                {
                    if (value is null || !IsPart(value.GetType()))
                    {
                        values.Add(string.Create(CultureInfo.InvariantCulture, $"{property.Name}={value}"));
                    }
                }
                else
                {
                    values.Add($"{property.Name}: {(value as ICollection)?.Count ?? (value as IEnumerable)?.Cast<object>().Count()}");
                }
            }

            var row = $"{ModelType(current.GetType())!.Name} {string.Join(", ", values)}";
            counts[row] = counts.GetValueOrDefault(row) + 1;
        }

        return (counts.Select(entry => $"{entry.Value} x {entry.Key}").ToHashSet(), empty, foreign);
    }

    private static IEnumerable<object> Walk(object root)
    {
        var known = new HashSet<object>(ReferenceEqualityComparer.Instance) { root };
        var open = new Queue<object>([root]);
        while (open.TryDequeue(out var current))
        {
            yield return current;
            foreach (var value in GetProperties(current).Select(property => property.GetValue(current)))
            {
                var parts = value switch
                {
                    null or string or byte[] => [],
                    IEnumerable collection => collection.Cast<object>(),
                    _ => [value],
                };
                foreach (var part in parts.Where(part => IsPart(part.GetType()) && known.Add(part)))
                {
                    open.Enqueue(part);
                }
            }
        }
    }

    private static PropertyInfo[] GetProperties(object part)
    {
        var type = ModelType(part.GetType())!;
        if (!Properties.TryGetValue(type, out var properties))
        {
            properties = type.GetProperties(BindingFlags.Instance | BindingFlags.Public).Where(property => property.CanRead && property.GetIndexParameters().Length == 0).ToArray();
            Properties.Add(type, properties);
        }

        return properties;
    }

    private static bool IsPart(Type type) => ModelType(type) is not null;

    /// <summary>The type of the data model, without the lists which the persistence adds for itself.</summary>
    private static Type? ModelType(Type type)
    {
        for (var current = type; current is not null && current != typeof(object); current = current.BaseType)
        {
            if (current.IsClass && current != typeof(LocalizedString)
                && (current == typeof(AttributeDefinition) || current == typeof(AttributeRelationship) || current == typeof(ConstValueAttribute) || current.Assembly == typeof(GameConfiguration).Assembly))
            {
                return current;
            }
        }

        return null;
    }
}
