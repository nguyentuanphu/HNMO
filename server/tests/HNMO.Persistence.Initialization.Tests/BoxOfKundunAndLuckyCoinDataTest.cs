// <copyright file="BoxOfKundunAndLuckyCoinDataTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Tests the items of the boxes of Kundun +3 and +4 and the Lucky Coin, for new and existing databases.
/// </summary>
[TestFixture]
internal class BoxOfKundunAndLuckyCoinDataTest
{
    private static readonly (byte Group, short Number)[] DivineWeapons = [(0, 19), (2, 13), (4, 18), (5, 10)];

    /// <summary>
    /// New databases have the right items; existing ones get them by the update, once. A box which the host changed is left alone.
    /// </summary>
    /// <param name="classic">Whether it's Classic, else Season 6.3 (as Season 9 and the Arena).</param>
    /// <returns>A task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task BoxesHaveTheRightItemsAsync(bool classic)
    {
        var (context, configuration) = await CreateAsync(classic).ConfigureAwait(false);
        var plus3 = Box(configuration, 10);
        var plus4 = Box(configuration, 11);
        AssertCorrected(plus3, plus4);

        BoxOfKundunItemsUpdatePlugInBase update = classic ? new BoxOfKundunItemsUpdatePlugIn097d() : new BoxOfKundunItemsUpdatePlugInSeason6();
        Assert.That(update.DataInitializationKey, Is.EqualTo(classic ? Version097d.DataInitialization.Id : VersionSeasonSix.DataInitialization.Id));
        MakeOld(configuration, plus3, plus4);
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        AssertCorrected(plus3, plus4);

        // The host took one item out of each box.
        MakeOld(configuration, plus3, plus4);
        plus3.PossibleItems.Remove(plus3.PossibleItems.First(i => i.Group == 0));
        plus4.PossibleItems.Remove(plus4.PossibleItems.First(i => i.Group == 6));
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        Assert.That(Gives(plus3, 5, 3) && !Gives(plus3, 5, 6), Is.True);
        Assert.That(DivineWeapons.All(w => Gives(plus4, w.Group, w.Number)), Is.True);
    }

    /// <summary>
    /// The Lucky Coin exists in new databases, and an existing one gets it by the update, with its name in each language
    /// and the price of 300 Zen for each piece.
    /// </summary>
    /// <param name="seasonNine">Whether the updates of Season 9 change the items as well.</param>
    /// <returns>A task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task LuckyCoinExistsAsync(bool seasonNine)
    {
        var (context, configuration) = await CreateAsync(classic: false).ConfigureAwait(false);
        if (seasonNine)
        {
            await new SeasonNineSharedItemsUpdatePlugIn(() => true).ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
            await new SeasonNineExtendedSharedItemsUpdatePlugIn(() => true).ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
            await new SeasonNineOnlyItemsUpdatePlugIn(() => true).ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        }

        var coin = configuration.Items.Single(i => i.Group == 14 && i.Number == 100);
        Assert.That(coin.DropsFromMonsters, Is.False);
        Assert.That(coin.PriceDefinition?.BasePriceFormula, Is.EqualTo("300"));
        AssertPrice(context, coin);
        configuration.Items.Remove(coin);

        await new LuckyCoinItemUpdatePlugIn().ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        await new LuckyCoinItemUpdatePlugIn().ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        coin = configuration.Items.Single(i => i.Group == 14 && i.Number == 100);
        Assert.Multiple(() =>
        {
            Assert.That(coin.Name.ValueInNeutralLanguage, Is.EqualTo("Lucky Coin"));
            Assert.That(coin.Name.GetTranslation(System.Globalization.CultureInfo.GetCultureInfo("vi")), Is.EqualTo("Đồng Xu May Mắn"));
            Assert.That(coin.PriceDefinition?.BasePriceFormula, Is.EqualTo("300"));
            AssertPrice(context, coin);
            Assert.That((coin.Width, coin.Height, coin.Durability), Is.EqualTo(((byte)1, (byte)1, (byte)255)));
        });
    }

    private static void AssertPrice(IContext context, ItemDefinition coin)
    {
        var stack = context.CreateNew<Item>();
        stack.Definition = coin;
        foreach (var (pieces, price) in new[] { (1, 300), (10, 3_000), (255, 76_500) })
        {
            stack.Durability = pieces;
            Assert.That(new ItemPriceCalculator().CalculateFinalBuyingPrice(stack), Is.EqualTo(price), $"{pieces} pieces");
        }
    }

    private static void AssertCorrected(ItemDropItemGroup plus3, ItemDropItemGroup plus4)
    {
        Assert.Multiple(() =>
        {
            Assert.That(Gives(plus3, 5, 6), Is.True, "Staff of Resurrection");
            Assert.That(Gives(plus3, 5, 3), Is.False, "Thunder Staff belongs to the box +2");
            Assert.That(plus3.PossibleItems, Has.Count.EqualTo(72));
            Assert.That(DivineWeapons.Where(w => Gives(plus4, w.Group, w.Number)), Is.Empty);
            Assert.That(Gives(plus4, 8, 19), Is.True, "the divine armour stays");
            Assert.That(plus4.PossibleItems, Has.Count.EqualTo(54));
        });
    }

    private static void MakeOld(GameConfiguration configuration, ItemDropItemGroup plus3, ItemDropItemGroup plus4)
    {
        plus3.PossibleItems.Remove(plus3.PossibleItems.Single(i => i.Group == 5 && i.Number == 6));
        plus3.PossibleItems.Add(Item(configuration, 5, 3));
        foreach (var weapon in DivineWeapons)
        {
            plus4.PossibleItems.Add(Item(configuration, weapon.Group, weapon.Number));
        }
    }

    private static bool Gives(ItemDropItemGroup box, byte group, short number) => box.PossibleItems.Any(i => i.Group == group && i.Number == number);

    private static ItemDefinition Item(GameConfiguration configuration, byte group, short number) => configuration.Items.Single(i => i.Group == group && i.Number == number);

    private static ItemDropItemGroup Box(GameConfiguration configuration, byte level)
        => Item(configuration, 14, 11).DropItems.Single(g => g.SourceItemLevel == level && g.PossibleItems.Count > 0);

    private static async Task<(IContext Context, GameConfiguration Configuration)> CreateAsync(bool classic)
    {
        if (!classic)
        {
            return await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        }

        var provider = new InMemoryPersistenceContextProvider();
        await new Version097d.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
        var context = provider.CreateNewContext();
        return (context, (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First());
    }
}
