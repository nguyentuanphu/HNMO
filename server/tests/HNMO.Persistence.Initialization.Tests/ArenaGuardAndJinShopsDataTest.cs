// <copyright file="ArenaGuardAndJinShopsDataTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;
using HNMO.Persistence.Initialization.Properties;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.Updates.SeasonNine;

/// <summary>
/// Verifies <see cref="ArenaGuardShopUpdatePlugIn"/> and <see cref="SeasonNineJinShopsUpdatePlugIn"/> equip
/// Arena Guard (239) and the Season 9 Jin merchants (583, 604) with the 32-item potion/arrow shop while
/// preserving existing customizations and keeping Season 6 untouched by Season 9 Jin updates.
/// </summary>
[TestFixture]
internal class ArenaGuardAndJinShopsDataTest
{
    /// <summary>New Season 6 databases include the Arena Guard (239) shop.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ArenaGuardHasMerchantShopAndCustomizationsPreservedAsync()
    {
        var (context, config) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;

        var guard = config.Monsters.Single(m => m.Number == 239);
        Assert.That(guard.NpcWindow, Is.EqualTo(NpcWindow.Merchant));
        Assert.That(guard.MerchantStore, Is.Not.Null);
        Assert.That(guard.MerchantStore!.Items, Has.Count.EqualTo(32));
        Assert.That(guard.MerchantStore.Items.Any(i => i.Definition is { Group: 14, Number: 10 }), Is.True, "Town Portal Scroll");
        Assert.That(guard.MerchantStore.Items.Any(i => i.Definition is { Group: 13, Number: 29 }), Is.True, "Armor of Guardsman");
        Assert.That(guard.MerchantStore.Items.Any(i => i.Definition is { Group: 13, Number: 7 }), Is.False, "13-7 omitted");

        // Running again or when customized preserves the existing shop.
        guard.MerchantStore.Items.Clear();
        var update = new ArenaGuardShopUpdatePlugIn();
        await update.ApplyUpdateAsync(context, config).ConfigureAwait(false);
        Assert.That(guard.MerchantStore.Items, Is.Empty, "Customized store must be preserved.");

        // An existing database lacking Arena Guard's shop receives it via the mandatory update plug-in.
        guard.MerchantStore = null;
        guard.NpcWindow = NpcWindow.Undefined;
        await update.ApplyUpdateAsync(context, config).ConfigureAwait(false);
        Assert.That(guard.NpcWindow, Is.EqualTo(NpcWindow.Merchant));
        Assert.That(guard.MerchantStore, Is.Not.Null);
        Assert.That(guard.MerchantStore!.Items, Has.Count.EqualTo(32));
    }

    /// <summary>Season 9 Jin (583, 604) receives the 32-item shop and map 91/92 spawns only in Season 9 mode.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SeasonNineJinShopsAndSpawnsApplyOnlyInSeasonNineAsync()
    {
        var (s6Context, s6Config) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using (s6Context)
        {
            await new SeasonNineJinShopsUpdatePlugIn(() => false).ApplyUpdateAsync(s6Context, s6Config).ConfigureAwait(false);
            Assert.That(s6Config.Monsters.Any(m => m.Number is 583 or 604), Is.False, "Season 6 stays unchanged.");
        }

        var (context, config) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;
        await new SeasonNineMonstersUpdatePlugIn(() => true).ApplyUpdateAsync(context, config).ConfigureAwait(false);
        await new SeasonNineMapsAndGatesUpdatePlugIn(() => true).ApplyUpdateAsync(context, config).ConfigureAwait(false);

        var jinUpdate = new SeasonNineJinShopsUpdatePlugIn(() => true);
        await jinUpdate.ApplyUpdateAsync(context, config).ConfigureAwait(false);

        var jin583 = config.Monsters.Single(m => m.Number == 583);
        var jin604 = config.Monsters.Single(m => m.Number == 604);
        Assert.Multiple(() =>
        {
            Assert.That(jin583.NpcWindow, Is.EqualTo(NpcWindow.Merchant));
            Assert.That(jin583.MerchantStore!.Items, Has.Count.EqualTo(32));
            Assert.That(jin604.NpcWindow, Is.EqualTo(NpcWindow.Merchant));
            Assert.That(jin604.MerchantStore!.Items, Has.Count.EqualTo(32));
            Assert.That(jin583.MerchantStore, Is.Not.SameAs(jin604.MerchantStore));

            var acheron = config.Maps.Single(m => m.Number == 91);
            var acheronWar = config.Maps.Single(m => m.Number == 92);
            Assert.That(acheron.MonsterSpawns.Any(s => s.MonsterDefinition?.Number == 583 && s.X1 == 55 && s.Y1 == 195), Is.True);
            Assert.That(acheronWar.MonsterSpawns.Any(s => s.MonsterDefinition?.Number == 604 && s.X1 == 56 && s.Y1 == 202), Is.True);
        });

        // Running again adds no second shop and no second place.
        var shop583 = jin583.MerchantStore;
        await jinUpdate.ApplyUpdateAsync(context, config).ConfigureAwait(false);
        Assert.That(jin583.MerchantStore, Is.SameAs(shop583));
        Assert.That(CountPlaces(config, 583), Is.EqualTo(1));
        Assert.That(CountPlaces(config, 604), Is.EqualTo(1));

        // Localization check in all 4 supported cultures.
        foreach (var culture in new[] { "en", "vi", "de", "zh-CN" })
        {
            var prev = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                Assert.That(new ArenaGuardShopUpdatePlugIn().Name, Is.Not.Empty);
                Assert.That(jinUpdate.Name, Is.Not.Empty);
            }
            finally
            {
                CultureInfo.CurrentUICulture = prev;
            }
        }
    }

    /// <summary>On a new Season 9 database, the merchants stand on their maps, whatever the order of the update dates is.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task JinMerchantsHaveTheirPlacesOnANewDatabaseAsync()
    {
        var (context, config) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;
        await ForgetSeasonNineUpdatesAsync(context).ConfigureAwait(false);

        await NewDatabaseUpdates.InstallAsync(context, config, CreateSeasonNineUpdates()).ConfigureAwait(false);

        AssertBothMerchantsAreComplete(config);
    }

    /// <summary>
    /// An existing Season 9 database counts version 1 as installed and has the shops, but no places: it gets the places once.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task JinMerchantsGetTheirMissingPlacesOnAnExistingDatabaseAsync()
    {
        var (context, config) = await CreateDatabaseWithoutPlacesAsync().ConfigureAwait(false);
        using var _ = context;
        var changedShop = config.Monsters.Single(m => m.Number == 583).MerchantStore!;
        changedShop.Items.Remove(changedShop.Items.First());

        await ApplyPendingAsync(context, config).ConfigureAwait(false);

        Assert.That(CountPlaces(config, 583), Is.EqualTo(1));
        Assert.That(CountPlaces(config, 604), Is.EqualTo(1));
        Assert.That(config.Monsters.Single(m => m.Number == 583).MerchantStore, Is.SameAs(changedShop));
        Assert.That(changedShop.Items, Has.Count.EqualTo(31), "The shop the host changed stays as it is.");
        var jinKey = typeof(SeasonNineJinShopsUpdatePlugIn).GUID;
        var entry = (await context.GetAsync<ConfigurationUpdate>().ConfigureAwait(false)).Single(update => update.Key == jinKey);
        Assert.That(entry.Version, Is.EqualTo(2));
        Assert.That(await ApplyPendingAsync(context, config).ConfigureAwait(false), Is.Zero, "The repair runs once.");
    }

    /// <summary>A merchant which the host placed elsewhere, even on another map, stays there and isn't doubled.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task JinMerchantPlacedByTheHostStaysAsync()
    {
        var (context, config) = await CreateDatabaseWithoutPlacesAsync().ConfigureAwait(false);
        using var _ = context;
        var lorencia = config.Maps.First(m => m.Number == 0);
        var place = context.CreateNew<MonsterSpawnArea>();
        place.GameMap = lorencia;
        place.MonsterDefinition = config.Monsters.Single(m => m.Number == 583);
        place.Quantity = 1;
        place.X1 = place.X2 = 130;
        place.Y1 = place.Y2 = 120;
        lorencia.MonsterSpawns.Add(place);

        await ApplyPendingAsync(context, config).ConfigureAwait(false);

        Assert.That(CountPlaces(config, 583), Is.EqualTo(1));
        Assert.That(lorencia.MonsterSpawns, Does.Contain(place));
        Assert.That(CountPlaces(config, 604), Is.EqualTo(1));
    }

    private static IConfigurationUpdatePlugIn[] CreateSeasonNineUpdates() =>
    [
        new SeasonNineJinShopsUpdatePlugIn(() => true),
        new SeasonNineMapsAndGatesUpdatePlugIn(() => true),
        new SeasonNineMonstersUpdatePlugIn(() => true),
    ];

    /// <summary>The Season 6 test data marks the Season 9 updates as installed; a new Season 9 database has no such entries.</summary>
    private static async Task ForgetSeasonNineUpdatesAsync(IContext context)
    {
        var keys = CreateSeasonNineUpdates().Select(update => update.Key).ToHashSet();
        foreach (var entry in (await context.GetAsync<ConfigurationUpdate>().ConfigureAwait(false)).Where(update => keys.Contains(update.Key)).ToList())
        {
            await context.DeleteAsync(entry).ConfigureAwait(false);
        }

        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    /// <summary>Creates what version 1 left behind: monsters, maps and shops, but no place of the merchants.</summary>
    private static async Task<(IContext Context, GameConfiguration Configuration)> CreateDatabaseWithoutPlacesAsync()
    {
        var (context, config) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        await ForgetSeasonNineUpdatesAsync(context).ConfigureAwait(false);
        await new SeasonNineMonstersUpdatePlugIn(() => true).ApplyUpdateAsync(context, config).ConfigureAwait(false);
        await new SeasonNineJinShopsUpdatePlugIn(() => true).ApplyUpdateAsync(context, config).ConfigureAwait(false);
        await new SeasonNineMapsAndGatesUpdatePlugIn(() => true).ApplyUpdateAsync(context, config).ConfigureAwait(false);
        await context.SaveChangesAsync().ConfigureAwait(false);

        var jinKey = typeof(SeasonNineJinShopsUpdatePlugIn).GUID;
        (await context.GetAsync<ConfigurationUpdate>().ConfigureAwait(false)).Single(update => update.Key == jinKey).Version = 1;
        await context.SaveChangesAsync().ConfigureAwait(false);
        Assert.That(CountPlaces(config, 583) + CountPlaces(config, 604), Is.Zero, "Precondition: the places are missing.");
        return (context, config);
    }

    private static async Task<int> ApplyPendingAsync(IContext context, GameConfiguration config)
    {
        var installed = (await context.GetAsync<ConfigurationUpdate>().ConfigureAwait(false))
            .Where(update => update.InstalledAt is not null)
            .ToDictionary(update => update.Key, update => update.Version);
        var pending = CreateSeasonNineUpdates()
            .Where(update => !installed.TryGetValue(update.Key, out var version) || version < update.Version)
            .ToList();
        foreach (var update in DataUpdateService.OrderByDependencies(pending, installed))
        {
            await update.ApplyUpdateAsync(context, config).ConfigureAwait(false);
        }

        await context.SaveChangesAsync().ConfigureAwait(false);
        return pending.Count;
    }

    private static int CountPlaces(GameConfiguration config, short npcNumber) =>
        config.Maps.Sum(map => map.MonsterSpawns.Count(spawn => spawn.MonsterDefinition?.Number == npcNumber));

    private static void AssertBothMerchantsAreComplete(GameConfiguration config)
    {
        foreach (var (npcNumber, mapNumber) in new[] { ((short)583, 91), ((short)604, 92) })
        {
            Assert.That(config.Monsters.Single(m => m.Number == npcNumber).MerchantStore!.Items, Has.Count.EqualTo(32), $"Shop of {npcNumber}");
            Assert.That(config.Maps.Single(m => m.Number == mapNumber).MonsterSpawns.Count(s => s.MonsterDefinition?.Number == npcNumber), Is.EqualTo(1), $"Place of {npcNumber}");
            Assert.That(CountPlaces(config, npcNumber), Is.EqualTo(1));
        }
    }
}
