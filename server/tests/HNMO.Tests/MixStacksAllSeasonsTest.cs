// <copyright file="MixStacksAllSeasonsTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns.ItemStacks;
using HNMO.GameLogic.Views.NPC;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;

/// <summary>
/// Runs every mix of the four seasons which needs jewels, with the jewels as stacks.
/// </summary>
[TestFixture]
public class MixStacksAllSeasonsTest
{
    /// <summary>Switches the stacking of jewels on.</summary>
    [SetUp]
    public void SetUp() => ItemStackRules.Configure(new ItemStackConfiguration());

    /// <summary>Switches it off again.</summary>
    [TearDown]
    public void TearDown() => ItemStackRules.Configure(null);

    /// <summary>
    /// A stack as big as needed, a bigger one and two stacks: a successful and a failed mix take only the needed jewels.
    /// </summary>
    /// <param name="season">The season.</param>
    /// <param name="expectedMixes">The least number of mixes with jewels which the season has.</param>
    /// <returns>The task.</returns>
    [TestCase("s6", 20)]
    [TestCase("s9", 20)]
    [TestCase("arena", 20)]
    [TestCase("classic", 5)]
    public async Task EveryMixTakesOnlyTheNeededJewelsAsync(string season, int expectedMixes)
    {
        var (gameContext, game) = await CreateAsync(season).ConfigureAwait(false);
        var tested = new HashSet<ItemCrafting>();
        var skipped = new List<string>();
        foreach (var crafting in game.Monsters.SelectMany(m => m.ItemCraftings).Distinct().Where(c => c.SimpleCraftingSettings?.RequiredItems.Any(IsJewel) is true))
        {
            var settings = crafting.SimpleCraftingSettings!;
            foreach (var extra in new[] { 0, 7 })
            {
                foreach (var stacks in new[] { 1, 2 })
                {
                    foreach (var success in new[] { true, false })
                    {
                        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
                        player.TryAddMoney(2_000_000_000);
                        var jewels = await FillAsync(player, settings, extra, stacks).ConfigureAwait(false);

                        // The Lord's Mix takes its items like a simple mix. That only the castle owner may use it, and that a stack is taken right for the owner, are tested on their own.
                        var handler = string.IsNullOrWhiteSpace(crafting.ItemCraftingHandlerClassName) || crafting.ItemCraftingHandlerClassName == typeof(LordsMixCrafting).FullName
                            ? new SimpleItemCraftingHandler(settings)
                            : ItemCraftingHandlerFactory.Create(crafting.ItemCraftingHandlerClassName, settings)!;
                        var name = $"{season}: {crafting.Number} {crafting.Name}, extra {extra}, stacks {stacks}, success {success}";
                        if (handler.TryGetRequiredItems(player, out var links, out _) is { } error)
                        {
                            skipped.Add($"{name}: {error}");
                            continue;
                        }

                        var expected = jewels.ToDictionary(j => j, j => (int)j.Durability - links.SelectMany(l => l.GetTakenPieces()).Single(t => ReferenceEquals(t.Item, j)).Pieces);
                        foreach (var link in links.Where(l => IsJewel(l.ItemRequirement) && !RaisesRate(settings, l.ItemRequirement)))
                        {
                            Assert.That(link.GetTakenPieces().Sum(t => t.Pieces), Is.EqualTo(Math.Max(link.ItemRequirement.MinimumAmount, link.Items.Count())), name);
                        }

                        var (result, _) = await MixAsync(settings, handler, player, success).ConfigureAwait(false);

                        Assert.That(result, Is.EqualTo(success ? CraftingResult.Success : CraftingResult.Failed), name);
                        foreach (var (jewel, left) in expected)
                        {
                            var isThere = player.TemporaryStorage!.Items.Contains(jewel);
                            Assert.That(isThere ? (int)jewel.Durability : 0, Is.EqualTo(left), $"{name}: {jewel.Definition!.Name}");
                        }

                        tested.Add(crafting);
                    }
                }
            }
        }

        TestContext.Out.WriteLine($"{season}: {tested.Count} mixes tested; not matched: {string.Join("; ", skipped)}");
        Assert.That(tested, Has.Count.GreaterThanOrEqualTo(expectedMixes), string.Join(Environment.NewLine, skipped));
    }

    private static bool IsJewel(ItemCraftingRequiredItem requirement) =>
        requirement.PossibleItems.Count == 1 && requirement.PossibleItems.Any(i => ItemStackRules.KindOf(i.Group, i.Number)?.Key == "jewels");

    private static bool RaisesRate(SimpleCraftingSettings settings, ItemCraftingRequiredItem requirement) =>
        settings.NpcPriceDivisor > 0 || requirement.NpcPriceDivisor > 0 || requirement.AddPercentage > 0;

    /// <summary>Runs the mix with the given outcome, where its rate doesn't decide what it takes.</summary>
    private static async ValueTask<(CraftingResult Result, Item? Item)> MixAsync(SimpleCraftingSettings settings, IItemCraftingHandler handler, Player player, bool success)
    {
        if (settings.NpcPriceDivisor > 0 || settings.RequiredItems.Any(r => RaisesRate(settings, r)))
        {
            // The taken pieces depend on the rate, so it can't be changed. Both outcomes take the same.
            var outcome = await handler.DoMixAsync(player, 0).ConfigureAwait(false);
            return outcome.Result is CraftingResult.Success or CraftingResult.Failed
                ? (success ? CraftingResult.Success : CraftingResult.Failed, outcome.Item)
                : outcome;
        }

        var (rate, maximum) = (settings.SuccessPercent, settings.MaximumSuccessPercent);
        (settings.SuccessPercent, settings.MaximumSuccessPercent) = ((byte)(success ? 100 : 0), 100);
        try
        {
            return await handler.DoMixAsync(player, 0).ConfigureAwait(false);
        }
        finally
        {
            (settings.SuccessPercent, settings.MaximumSuccessPercent) = (rate, maximum);
        }
    }

    private static async ValueTask<List<Item>> FillAsync(Player player, SimpleCraftingSettings settings, int extra, int stacks)
    {
        var jewels = new List<Item>();
        foreach (var requirement in settings.RequiredItems.Where(r => r.MinimumAmount > 0))
        {
            var isJewel = IsJewel(requirement);
            var definition = requirement.PossibleItems.FirstOrDefault()
                ?? player.GameContext.Configuration.Items.First(i => i.Group == 0 && i.Number == 5);
            var pieces = requirement.MinimumAmount + (isJewel ? extra : 0);
            var items = isJewel && requirement.MaximumAmount != 1 && pieces > 1 ? stacks : 1;
            for (var i = 0; i < items; i++)
            {
                var item = player.PersistenceContext.CreateNew<Item>();
                item.Definition = definition;
                item.Level = requirement.MinimumItemLevel;
                item.Durability = isJewel ? (i == 0 ? pieces - (items - 1) : 1) : Math.Max(definition.Durability, (byte)1);
                foreach (var type in requirement.RequiredItemOptions)
                {
                    if (definition.PossibleItemOptions.SelectMany(o => o.PossibleOptions).FirstOrDefault(o => o.OptionType == type) is { } option)
                    {
                        var link = player.PersistenceContext.CreateNew<ItemOptionLink>();
                        link.ItemOption = option;
                        link.Level = 1;
                        item.ItemOptions.Add(link);
                    }
                }

                await player.TemporaryStorage!.AddItemAsync(item).ConfigureAwait(false);
                if (isJewel)
                {
                    jewels.Add(item);
                }
            }
        }

        return jewels;
    }

    // Arena runs on Season 6 data, Season 9 on Season 6 data with its own items added.
    private static async ValueTask<(IGameContext Context, GameConfiguration Game)> CreateAsync(string season)
    {
        var provider = new InMemoryPersistenceContextProvider();
        DataInitializationBase initialization = season == "classic"
            ? new HNMO.Persistence.Initialization.Version097d.DataInitialization(provider, new NullLoggerFactory())
            : new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory());
        await initialization.CreateInitialDataAsync(0, false).ConfigureAwait(false);
        var context = provider.CreateNewContext();
        var game = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        if (season == "s9")
        {
            await new SeasonNineOnlyItemsUpdatePlugIn(() => true).ApplyUpdateAsync(context, game).ConfigureAwait(false);
        }

        var mapInitializer = new MapInitializer(game, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(game, provider, mapInitializer, new NullLoggerFactory(), new PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        return (gameContext, game);
    }
}
