// <copyright file="ConfigurationNameResourcesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Collections;
using System.Globalization;
using System.Resources;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Captions;
using HNMO.Persistence.Initialization.Properties;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Checks the configuration name resources and their usage by the initializations.</summary>
[TestFixture]
[NonParallelizable]
internal class ConfigurationNameResourcesTests
{
    /// <summary>
    /// The keys which only existing databases use: a host may have changed one of the removed Gold Channel packages, so it
    /// stays in the shop there, and its name has to stay translated.
    /// </summary>
    private static readonly string[] KeysOfFormerData =
    [
        "CashShopPackageNames/BlueGoldChannelPackage",
        "CashShopPackageNames/BonusGPGoldChannelTicket30Day",
        "CashShopPackageNames/BonusGPGoldChannelTicket7Day",
        "CashShopPackageNames/BracketedGoldChannelTicket",
        "CashShopPackageNames/GoldChannelTicket",
        "CashShopPackageNames/PlatinumGoldChannelPackage",
        "CashShopPackageNames/PremiumService",
        "CashShopPackageNames/RareItemTicket11",
        "CashShopPackageNames/RareItemTicket8",

        // Fireworks and stars without a content; since the gift boxes have one, only databases of earlier versions use these names.
        "ItemDropDescriptions/ChristmasFirecrackerDropEffect",
        "ItemDropDescriptions/ChristmasStarDropEffect",
        "ItemDropDescriptions/FirecrackerDropEffect",
    ];

    /// <summary>The contents of the Season 9 gift boxes, which only an update adds (see HolidayBoxContentsTests).</summary>
    private static readonly string[] KeysOfSeasonNineBoxes =
    [
        "ItemDropDescriptions/GiftBoxJewelsAndScrolls",
        "ItemDropDescriptions/GiftBoxPackedJewels",
        "ItemDropDescriptions/GiftBoxWeapons",
    ];

    private static readonly (string Name, ResourceManager ResourceManager)[] Sources =
    [
        (nameof(CharacterClassNames), CharacterClassNames.ResourceManager),
        (nameof(CashShopPackageNames), CashShopPackageNames.ResourceManager),
        (nameof(MapNames), MapNames.ResourceManager),
        (nameof(MerchantNames), MerchantNames.ResourceManager),
        (nameof(MonsterNames), MonsterNames.ResourceManager),
        (nameof(MiniGameNames), MiniGameNames.ResourceManager),
        (nameof(MiniGameDescriptions), MiniGameDescriptions.ResourceManager),
        (nameof(SkillNames), SkillNames.ResourceManager),
        (nameof(ItemOptionNames), ItemOptionNames.ResourceManager),
        (nameof(ItemOptionTypeNames), ItemOptionTypeNames.ResourceManager),
        (nameof(ItemOptionDescriptions), ItemOptionDescriptions.ResourceManager),
        (nameof(ItemSetNames), ItemSetNames.ResourceManager),
        (nameof(ArmorSetNames), ArmorSetNames.ResourceManager),
        (nameof(CraftingNames), CraftingNames.ResourceManager),
        (nameof(DropGroupDescriptions), DropGroupDescriptions.ResourceManager),
        (nameof(ItemDropDescriptions), ItemDropDescriptions.ResourceManager),
        (nameof(ItemPriceDefinitionNames), ItemPriceDefinitionNames.ResourceManager),
        (nameof(ItemSlotNames), ItemSlotNames.ResourceManager),
        (nameof(LevelBonusDescriptions), LevelBonusDescriptions.ResourceManager),
        (nameof(LevelBonusNames), LevelBonusNames.ResourceManager),
        (nameof(MagicEffectNames), MagicEffectNames.ResourceManager),
        (nameof(MasterSkillRootNames), MasterSkillRootNames.ResourceManager),
        (nameof(MiniGameEventTexts), MiniGameEventTexts.ResourceManager),
        (nameof(MiniGameWaveTexts), MiniGameWaveTexts.ResourceManager),
        (nameof(QuestNames), QuestNames.ResourceManager),
        (nameof(SkillComboNames), SkillComboNames.ResourceManager),
        (nameof(WarpNames), WarpNames.ResourceManager),
        (nameof(WeightedValueTableNames), WeightedValueTableNames.ResourceManager),
    ];

    /// <summary>The resources are registered as sources, so source keys can be resolved without running an initialization.</summary>
    [Test]
    public void ResourcesAreRegisteredAsSources()
    {
        ConfigurationNameSources.Register();
        foreach (var (name, resourceManager) in Sources)
        {
            Assert.That(LocalizedStringResources.TryGetName(resourceManager, out var registeredName), Is.True, name);
            Assert.That(registeredName, Is.EqualTo(name));
        }

        Assert.That(new LocalizedString("Lorencia").WithSourceKey("MapNames/Lorencia").GetFromSource()?.GetOwnTranslation(CultureInfo.GetCultureInfo("zh-CN")), Is.EqualTo("勇者大陆"));
    }

    /// <summary>The German names use the same terms as the German game client.</summary>
    [Test]
    public void GermanNamesAreResolvedFromSources()
    {
        ConfigurationNameSources.Register();
        var german = CultureInfo.GetCultureInfo("de");
        Assert.That(new LocalizedString("Lost Tower").WithSourceKey("MapNames/LostTower").GetFromSource()?.GetOwnTranslation(german), Is.EqualTo("Verlorener Turm"));
        Assert.That(new LocalizedString("Dark Knight").WithSourceKey("CharacterClassNames/DarkKnight").GetFromSource()?.GetOwnTranslation(german), Is.EqualTo("Dunkler Ritter"));
        Assert.That(new LocalizedString("Lorencia").WithSourceKey("MapNames/Lorencia").GetFromSource()?.GetOwnTranslation(german), Is.Null, "names which are equal in German fall back to the neutral name");
        Assert.That(string.Format(MonsterNames.ResourceManager.GetString(nameof(MonsterNames.GateToKalima1OfPlayer), german)!, "Tester"), Is.EqualTo("Tor nach Kalima 1 von Tester"));
    }

    /// <summary>Every key of a satellite resource exists in the neutral resource.</summary>
    [Test]
    public void SatelliteKeysExistInNeutralResources()
    {
        foreach (var (name, resourceManager) in Sources)
        {
            var neutralKeys = GetKeys(resourceManager, CultureInfo.InvariantCulture);
            Assert.That(resourceManager.AvailableCultures, Is.Not.Empty, name);
            foreach (var culture in resourceManager.AvailableCultures)
            {
                Assert.That(GetKeys(resourceManager, culture), Is.SubsetOf(neutralKeys), $"{name}: {culture.Name}");
            }
        }
    }

    /// <summary>
    /// The built-in names of all initializations are taken from the resources, including their source keys,
    /// and every resource key is used by at least one initialization.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ResourceKeysMatchInitializedEntitiesAsync()
    {
        var usedSourceKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var version in new[] { "075", "095d", "Season6", "Season9" })
        {
            var provider = new InMemoryPersistenceContextProvider();
            DataInitializationBase initializer = version switch
            {
                "075" => new Version075.DataInitialization(provider, NullLoggerFactory.Instance),
                "095d" => new Version095d.DataInitialization(provider, NullLoggerFactory.Instance),
                _ => new VersionSeasonSix.DataInitialization(provider, NullLoggerFactory.Instance),
            };
            await initializer.CreateInitialDataAsync(1, false).ConfigureAwait(false);
            using var context = provider.CreateNewContext();
            var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
            if (version == "Season9")
            {
                // The Season 9 realm's database also has the nodes of the Season 9 master tree and its ancient sets.
                await new Updates.SeasonNine.SeasonNineMasterTreeUpdatePlugIn(() => true).ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
                await new Updates.SeasonNine.SeasonNineAncientSetsUpdatePlugIn(() => true).ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
            }

            var names = LocalizedCaption.FindAll(configuration).Select(caption => caption.Value)
                .Where(name => name.SourceKey is not null
                               && !name.SourceKey.StartsWith("ItemNames/", StringComparison.Ordinal)
                               && !name.SourceKey.StartsWith("SeasonNineItemNames/", StringComparison.Ordinal));
            foreach (var name in names.Where(n => n.SourceKey is not null))
            {
                usedSourceKeys.Add(name.SourceKey!);
                Assert.That(name.GetFromSource()?.Value, Is.EqualTo(name.Value), $"{version}: {name.SourceKey}");
                Assert.That(name.IsUnchangedSinceSourceStamp, Is.True, $"{version}: {name.SourceKey}");
            }
        }

        var allSourceKeys = Sources.SelectMany(source => GetKeys(source.ResourceManager, CultureInfo.InvariantCulture)
            .Select(key => LocalizedStringResources.CreateSourceKey(source.Name, key)));
        Assert.That(usedSourceKeys, Is.EquivalentTo(allSourceKeys.Except(KeysOfFormerData).Except(KeysOfSeasonNineBoxes)));
    }

    /// <summary>Every drop item group shown on the item drop page has a Vietnamese description.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EveryDropItemGroupHasVietnameseDescriptionAsync()
    {
        ConfigurationNameSources.Register();
        var vi = CultureInfo.GetCultureInfo("vi");
        var missing = new HashSet<string>(StringComparer.Ordinal);
        foreach (var version in new[] { "075", "095d", "097d", "Season6", "Season9" })
        {
            var provider = new InMemoryPersistenceContextProvider();
            DataInitializationBase initializer = version switch
            {
                "075" => new Version075.DataInitialization(provider, NullLoggerFactory.Instance),
                "095d" => new Version095d.DataInitialization(provider, NullLoggerFactory.Instance),
                "097d" => new Version097d.DataInitialization(provider, NullLoggerFactory.Instance),
                _ => new VersionSeasonSix.DataInitialization(provider, NullLoggerFactory.Instance),
            };
            await initializer.CreateInitialDataAsync(1, false).ConfigureAwait(false);
            using var context = provider.CreateNewContext();
            var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
            if (version == "Season9")
            {
                await new Updates.SeasonNine.SeasonNineMasterTreeUpdatePlugIn(() => true).ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
                await new Updates.SeasonNine.SeasonNineAncientSetsUpdatePlugIn(() => true).ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
                await new Updates.SeasonNine.SeasonNineMonstersUpdatePlugIn(() => true).ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
            }

            if (version is "Season6" or "Season9")
            {
                await new Updates.AddCrestOfMonarchDropGroupUpdateSeason6().ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
                await new Updates.AddItemDropGroupForJewelsUpdateSeason6().ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
                await new Updates.AddKalimaPlugIn().ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
                await new Updates.AddRenaItemUpdatePlugIn().ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
                await new Updates.AddWhiteWizardInvasionMobsUpdatePlugIn().ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
                await new Updates.BossDropsUpdatePlugIn(() => version == "Season9").ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
                await new Updates.CherryBlossomPlayBoxUpdatePlugIn().ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
                await new Updates.FixChaosMixesPlugInSeason6().ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
            }
            else if (version == "075")
            {
                await new Updates.AddItemDropGroupForJewelsUpdate075().ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
            }

            var groups = configuration.DropItemGroups
                .Concat(configuration.Maps.SelectMany(m => m.DropItemGroups))
                .Concat(configuration.Monsters.SelectMany(m => m.DropItemGroups))
                .Concat(configuration.Items.SelectMany(i => i.DropItems));
            foreach (var group in groups)
            {
                var en = group.Description.ValueInNeutralLanguage;
                if (string.IsNullOrWhiteSpace(en))
                {
                    continue;
                }

                var translated = group.Description.GetTranslation(vi);
                if (string.IsNullOrWhiteSpace(translated) || string.Equals(translated, en, StringComparison.Ordinal))
                {
                    missing.Add($"{version}: {en} (SourceKey={group.Description.SourceKey ?? "none"})");
                }
            }
        }

        Assert.That(missing, Is.Empty, "Drop item groups missing Vietnamese description:\n" + string.Join("\n", missing.OrderBy(x => x, StringComparer.Ordinal)));
    }

    /// <summary>
    /// Existing databases get untouched English drop group descriptions replaced with resource texts;
    /// host-changed texts stay, and a second run changes nothing.
    /// </summary>
    /// <param name="season">The season key.</param>
    /// <returns>The task.</returns>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task DropGroupDescriptionsUpdateReplacesUntouchedEnglishAndKeepsOwnTextAsync(string season)
    {
        var provider = new InMemoryPersistenceContextProvider();
        DataInitializationBase initializer = season == "classic"
            ? new Version097d.DataInitialization(provider, NullLoggerFactory.Instance)
            : new VersionSeasonSix.DataInitialization(provider, NullLoggerFactory.Instance);
        await initializer.CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();

        var oldGroup = configuration.DropItemGroups.First();
        oldGroup.Description = "Crest of Monarch";
        var customGroup = configuration.DropItemGroups.Skip(1).First();
        customGroup.Description = "My custom drop group";

        Updates.DropGroupDescriptionsUpdatePlugInBase update = season == "classic"
            ? new Updates.DropGroupDescriptionsUpdatePlugIn097d()
            : new Updates.DropGroupDescriptionsUpdatePlugInSeason6();
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);

        var vi = CultureInfo.GetCultureInfo("vi");
        Assert.Multiple(() =>
        {
            Assert.That(oldGroup.Description.GetTranslation(vi), Is.EqualTo("Huy hiệu của vua"));
            Assert.That(oldGroup.Description.SourceKey, Is.Not.Null);
            Assert.That(customGroup.Description.Value, Is.EqualTo("My custom drop group"));
        });

        var snapshot = oldGroup.Description.Value;
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(oldGroup.Description.Value, Is.EqualTo(snapshot));
            Assert.That(customGroup.Description.Value, Is.EqualTo("My custom drop group"));
        });
    }

    /// <summary>
    /// All initialized maps in every season and supported culture have unique, non-empty, marker-free display names
    /// so map selectors without leading numbers cannot show two maps under the same name.
    /// </summary>
    /// <param name="season">The season or legacy initialization key.</param>
    /// <returns>The task.</returns>
    [TestCase("075")]
    [TestCase("095d")]
    [TestCase("classic")]
    [TestCase("s6")]
    [TestCase("arena")]
    [TestCase("s9")]
    public async Task AllInitializedMapsHaveUniqueDisplayNamesAcrossCulturesAsync(string season)
    {
        ConfigurationNameSources.Register();
        var provider = new InMemoryPersistenceContextProvider();
        DataInitializationBase initializer = season switch
        {
            "075" => new Version075.DataInitialization(provider, NullLoggerFactory.Instance),
            "095d" => new Version095d.DataInitialization(provider, NullLoggerFactory.Instance),
            "classic" => new Version097d.DataInitialization(provider, NullLoggerFactory.Instance),
            _ => new VersionSeasonSix.DataInitialization(provider, NullLoggerFactory.Instance),
        };
        await initializer.CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        if (season == "s9")
        {
            await new Updates.SeasonNine.SeasonNineMapsAndGatesUpdatePlugIn(() => true).ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        }

        Assert.That(configuration.Maps, Is.Not.Empty, season);
        if (season == "classic")
        {
            Assert.That(configuration.Maps.Count(m => m.IsActive), Is.EqualTo(20), "classic active map count");
            Assert.That(configuration.Maps.Count(m => !m.IsActive), Is.EqualTo(53), "classic disabled map count");
        }
        else if (season == "s9")
        {
            Assert.That(configuration.Maps.Count(m => m.IsActive), Is.EqualTo(83), "s9 active map count");
        }
        else if (season is "s6" or "arena")
        {
            Assert.That(configuration.Maps.Count(m => m.IsActive), Is.EqualTo(73), $"{season} active map count");
        }

        var cultures = new[]
        {
            CultureInfo.InvariantCulture,
            CultureInfo.GetCultureInfo("en"),
            CultureInfo.GetCultureInfo("pt-BR"),
            CultureInfo.GetCultureInfo("vi"),
            CultureInfo.GetCultureInfo("de"),
            CultureInfo.GetCultureInfo("zh-CN"),
        };

        var duplicates = new List<string>();
        var leaks = new List<string>();
        foreach (var culture in cultures)
        {
            var seen = new Dictionary<string, GameMapDefinition>(StringComparer.Create(culture, ignoreCase: true));
            foreach (var map in configuration.Maps)
            {
                var displayName = map.Name.GetTranslation(culture)?.Trim() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(displayName)
                    || displayName.Contains("||", StringComparison.Ordinal)
                    || displayName.Contains("@src=", StringComparison.Ordinal)
                    || displayName.Contains("@stamp=", StringComparison.Ordinal))
                {
                    leaks.Add($"[{season}/{culture.Name}] map {map.Number}#{map.Discriminator}: '{displayName}'");
                    continue;
                }

                if (seen.TryGetValue(displayName, out var existing))
                {
                    duplicates.Add($"[{season}/{culture.Name}] '{displayName}' shared by ({existing.Number},{existing.Discriminator}) and ({map.Number},{map.Discriminator})");
                }
                else
                {
                    seen[displayName] = map;
                }
            }
        }

        Assert.That(leaks, Is.Empty, "Invalid or raw localized map names found:\n" + string.Join('\n', leaks));
        Assert.That(duplicates, Is.Empty, "Duplicate map display names found:\n" + string.Join('\n', duplicates));
    }

    private static IReadOnlyList<string> GetKeys(ResourceManager resourceManager, CultureInfo culture)
    {
        return resourceManager.GetResourceSet(culture, true, false)!
            .Cast<DictionaryEntry>()
            .Select(entry => (string)entry.Key)
            .ToList();
    }
}
