// <copyright file="ItemPricesAndSocketDropsDataTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.InMemory;

/// <summary>
/// Tests the prices which the clients show, the drop of socket items, and the pieces of quest rewards in the start data.
/// </summary>
[TestFixture]
internal class ItemPricesAndSocketDropsDataTest
{
    private IContext _context = null!;
    private GameConfiguration _configuration = null!;

    /// <summary>Creates the start data.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        await new VersionSeasonSix.DataInitialization(contextProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
        this._context = contextProvider.CreateNewContext();
        this._configuration = (await this._context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
    }

    /// <summary>Disposes the context.</summary>
    [TearDown]
    public void TearDown() => this._context.Dispose();

    /// <summary>The server asks the price which the clients show.</summary>
    /// <param name="group">The item group.</param>
    /// <param name="number">The item number.</param>
    /// <param name="price">The price.</param>
    [TestCase(12, 60, 500_000)]
    [TestCase(12, 70, 100_000)]
    [TestCase(12, 74, 300_000)]
    [TestCase(12, 100, 1_050_000)]
    [TestCase(12, 111, 1_125_000)]
    [TestCase(12, 129, 1_350_000)]
    [TestCase(14, 23, 9_000)]
    [TestCase(14, 65, 9_000)]
    [TestCase(14, 111, 600_000)]
    [TestCase(14, 141, 672_000)]
    [TestCase(15, 30, 100_000)]
    [TestCase(15, 36, 25_000)]
    public void NewDatabaseHasTheClientsPrices(byte group, short number, int price)
    {
        Assert.That(this.GetBuyingPrice(group, number), Is.EqualTo(price));
    }

    /// <summary>No item costs less than nothing, at any level.</summary>
    [Test]
    public void NoPriceIsNegative()
    {
        var calculator = new ItemPriceCalculator();
        var wrong = this._configuration.Items
            .SelectMany(d => Enumerable.Range(0, d.MaximumItemLevel + 1).Select(level => this.CreateItem(d, (byte)level)))
            .Where(item => calculator.CalculateFinalBuyingPrice(item) < 0 || calculator.CalculateSellingPrice(item) < 0)
            .Select(item => $"{item.Definition!.Group},{item.Definition.Number} +{item.Level}")
            .ToList();
        Assert.That(wrong, Is.Empty);
    }

    /// <summary>The update changes the old values, keeps those of the host, and can run twice.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UpdateKeepsTheValuesOfTheHostAsync()
    {
        var accessories = this._configuration.ItemPriceDefinitions.Single(d => d.BasePriceFormula?.StartsWith("(dropLevel^3") is true);
        var seed = this.GetItem(12, 60);
        seed.Value = 0;
        seed.PriceDefinition = accessories;
        var hostSeed = this.GetItem(12, 61);
        hostSeed.Value = 777;
        var scroll = this.GetItem(15, 30);
        scroll.Value = 175_000;
        scroll.DropLevel = 80;
        var hostScroll = this.GetItem(15, 31);
        hostScroll.Value = 1;
        hostScroll.DropLevel = 5;
        var sphere = this.GetItem(12, 73);
        sphere.DropLevel = 0;

        var invitation = this.GetItem(14, 19).PriceDefinition!;
        invitation.PricePerLevel.Remove(invitation.PricePerLevel.Single(row => row.Level == 0));

        Assert.That(new ItemPriceCalculator().CalculateSellingPrice(this.CreateItem(this.GetItem(14, 19), 0)), Is.Zero, "An NPC never takes money from the seller.");

        var update = new ClientItemPricesUpdatePlugIn();
        await update.ApplyUpdateAsync(this._context, this._configuration).ConfigureAwait(false);
        await update.ApplyUpdateAsync(this._context, this._configuration).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(this.GetBuyingPrice(12, 60), Is.EqualTo(500_000));
            Assert.That(hostSeed.Value, Is.EqualTo(777));
            Assert.That((scroll.Value, (int)scroll.DropLevel), Is.EqualTo((100_000, 70)));
            Assert.That((hostScroll.Value, (int)hostScroll.DropLevel), Is.EqualTo((1, 5)));
            Assert.That(sphere.DropLevel, Is.EqualTo(142));
            Assert.That(invitation.PricePerLevel.Count(row => row.Level == 0), Is.EqualTo(1));
            Assert.That(this.GetBuyingPrice(14, 19), Is.EqualTo(60_000));
        });
    }

    /// <summary>Classic has its own databases, so the update has a twin for them.</summary>
    [Test]
    public void ClassicDatabasesGetThePricesToo()
    {
        Assert.That(new ClientItemPricesUpdatePlugIn097d().DataInitializationKey, Is.EqualTo(HNMO.Persistence.Initialization.Version097d.DataInitialization.Id));
        Assert.That(typeof(ClientItemPricesUpdatePlugIn097d).GUID, Is.Not.EqualTo(typeof(ClientItemPricesUpdatePlugIn).GUID));
    }

    /// <summary>The group for socket items is on the maps, and the update adds it once to an old database.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SocketItemsDropFromMonstersAsync()
    {
        var group = this._configuration.DropItemGroups.Single(g => g.ItemType == SpecialItemType.SocketItem);
        var maps = this._configuration.Maps.Where(m => m.DropItemGroups.Contains(group)).ToList();
        Assert.That(maps, Is.Not.Empty);
        Assert.That(group.Chance, Is.EqualTo(SocketItemDropsUpdatePlugIn.Chance));

        maps.ForEach(m => m.DropItemGroups.Remove(group));
        this._configuration.DropItemGroups.Remove(group);
        var update = new SocketItemDropsUpdatePlugIn();
        await update.ApplyUpdateAsync(this._context, this._configuration).ConfigureAwait(false);
        await update.ApplyUpdateAsync(this._context, this._configuration).ConfigureAwait(false);

        var added = this._configuration.DropItemGroups.Single(g => g.ItemType == SpecialItemType.SocketItem);
        Assert.That(this._configuration.Maps.Count(m => m.DropItemGroups.Contains(added)), Is.EqualTo(maps.Count));
        Assert.That(this._configuration.Items.Where(i => i.MaximumSockets > 0 && i.DropsFromMonsters).Min(i => i.DropLevel), Is.EqualTo(SocketItemDropsUpdatePlugIn.MinimumMonsterLevel));
    }

    /// <summary>Every item which a quest gives has at least one piece, and equipment has its full durability.</summary>
    [Test]
    public void QuestItemsHaveTheirPieces()
    {
        var wrong = this._configuration.Monsters.SelectMany(m => m.Quests).SelectMany(q => q.Rewards)
            .Select(r => r.ItemReward).OfType<Item>()
            .Where(i => i.Durability < 1 || (i.IsWearable() && i.Durability < i.GetMaximumDurabilityOfOnePiece()))
            .Select(i => $"{i.Definition!.Group},{i.Definition.Number} +{i.Level}: {i.Durability}")
            .ToList();
        Assert.That(wrong, Is.Empty);
    }

    private long GetBuyingPrice(byte group, short number)
        => new ItemPriceCalculator().CalculateFinalBuyingPrice(this.CreateItem(this.GetItem(group, number), 0));

    private Item CreateItem(ItemDefinition definition, byte level)
    {
        var item = this._context.CreateNew<Item>();
        item.Definition = definition;
        item.Level = level;
        item.Durability = Math.Max((byte)1, definition.Durability);
        return item;
    }

    private ItemDefinition GetItem(byte group, short number) => this._configuration.Items.Single(i => i.Group == group && i.Number == number);
}
