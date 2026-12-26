// <copyright file="CastleSeniorMixBoxTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.CastleSiege.Actions;
using HNMO.GameLogic.CastleSiege.NPC;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns.ItemStacks;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameLogic.Views.NPC;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;

/// <summary>
/// Tests the mix box of the castle senior together with the other operations at the senior.
/// </summary>
[TestFixture]
internal class CastleSeniorMixBoxTest
{
    private const long TributeAmount = 1_000_000;

    private InMemoryPersistenceContextProvider _provider = null!;
    private GameConfiguration _configuration = null!;
    private CastleSeniorTestCastle _castle = null!;
    private Player _player = null!;
    private ItemStorage _inventory = null!;
    private bool _countFails;

    /// <summary>An operation at the castle senior.</summary>
    internal enum Operation
    {
        /// <summary>Buys a destroyed gate.</summary>
        Buy,

        /// <summary>Repairs a gate.</summary>
        Repair,

        /// <summary>Upgrades a gate, which also takes Jewels of Guardian.</summary>
        Upgrade,

        /// <summary>Withdraws tribute.</summary>
        Withdraw,

        /// <summary>Changes a tax rate.</summary>
        ChangeTax,

        /// <summary>Changes who may enter the Land of Trials.</summary>
        ChangeHuntZone,
    }

    /// <summary>Creates the season 6 data.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateDataAsync()
    {
        this._provider = new InMemoryPersistenceContextProvider();
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(this._provider, NullLoggerFactory.Instance).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = this._provider.CreateNewContext();
        this._configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
    }

    /// <summary>Creates the castle and its owner.</summary>
    /// <returns>A task.</returns>
    [SetUp]
    public async Task CreateCastleAsync()
    {
        this._countFails = false;
        this._castle = await CastleSeniorTestCastle.CreateAsync(this.CreateProvider(), this._configuration).ConfigureAwait(false);
        var character = PlayerTestHelper.CreateCharacter(this._castle.GameContext);
        var spawnGate = character.CurrentMap!.ExitGates.First(gate => gate.IsSpawnGate);
        character.PositionX = spawnGate.X1;
        character.PositionY = spawnGate.Y1;
        this._player = await PlayerTestHelper.CreatePlayerAsync(this._castle.GameContext, character).ConfigureAwait(false);
        this._inventory = character.Inventory!;
        CastleSeniorTestCastle.MakeOwner(this._player);
    }

    /// <summary>
    /// The ingredients fit into the box of the senior, and the mix takes them and its price and creates one item.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task LordsMixCanBeCompletedAsync()
    {
        var ingredients = await this.OpenWithIngredientsAsync().ConfigureAwait(false);
        var money = this._player.Money;

        await this.MixAsync().ConfigureAwait(false);

        this.VerifyMixResult(CraftingResult.Success);
        Assert.That(this._player.TemporaryStorage!.Items.Count(), Is.EqualTo(1));
        Assert.That(this._player.TemporaryStorage.Items, Has.None.Matches<Item>(ingredients.Contains));
        Assert.That(this._player.Money, Is.EqualTo(money - CastleSeniorTestCastle.LordsMixPrice));
        Assert.That(await this.GetCountAsync().ConfigureAwait(false), Is.EqualTo(1));
    }

    /// <summary>
    /// Of a stack which is bigger than needed, the mix of the castle's owner takes only the needed jewels.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task LordsMixTakesOnlyTheNeededJewelsOfAStackAsync()
    {
        ItemStackRules.Configure(new ItemStackConfiguration());
        try
        {
            var stack = (await this._castle.AddItemsAsync(this._player, 14, 31, 0).ConfigureAwait(false)).Single();
            stack.Durability = 37;
            var ingredients = new List<Item> { stack };
            ingredients.AddRange(await this._castle.AddItemsAsync(this._player, 12, 30, 2).ConfigureAwait(false));
            ingredients.AddRange(await this._castle.AddItemsAsync(this._player, 12, 31, 2).ConfigureAwait(false));
            await this._castle.TalkToSeniorAsync(this._player).ConfigureAwait(false);
            await this._castle.MoveIntoBoxAsync(this._player, ingredients).ConfigureAwait(false);

            await this.MixAsync().ConfigureAwait(false);

            this.VerifyMixResult(CraftingResult.Success);
            var left = this._player.TemporaryStorage!.Items.ToList();
            Assert.That(left, Has.Count.EqualTo(2), "the rest of the stack and the made item");
            Assert.That(left, Does.Contain(stack));
            Assert.That(stack.Durability, Is.EqualTo(7));
            Assert.That(left, Has.None.Matches<Item>(ingredients.Skip(1).Contains));
        }
        finally
        {
            ItemStackRules.Configure(null);
        }
    }

    /// <summary>
    /// After a mix, closing the dialog or leaving the game returns only the created item, and the price stays paid.
    /// </summary>
    /// <param name="isClosed">Whether the dialog is closed first.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task OnlyTheResultIsReturnedAfterAMixAsync(bool isClosed)
    {
        await this.OpenWithIngredientsAsync().ConfigureAwait(false);
        await this.MixAsync().ConfigureAwait(false);
        var result = this._player.TemporaryStorage!.Items.Single();
        var money = this._player.Money;

        await this.LeaveAsync(isClosed).ConfigureAwait(false);

        Assert.That(this.InventoryItems, Is.EqualTo(new[] { result }));
        Assert.That(this._inventory.Money, Is.EqualTo(money));
    }

    /// <summary>
    /// Items which are in the box without a mix return to the inventory, whichever way the player leaves.
    /// </summary>
    /// <param name="isClosed">Whether the dialog is closed first.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ItemsWithoutAMixAreReturnedAsync(bool isClosed)
    {
        var ingredients = await this.OpenWithIngredientsAsync().ConfigureAwait(false);
        var money = this._player.Money;

        await this.LeaveAsync(isClosed).ConfigureAwait(false);

        Assert.That(this.InventoryItems, Is.EquivalentTo(ingredients));
        Assert.That(this._inventory.Money, Is.EqualTo(money));
    }

    /// <summary>
    /// A castle senior without a recipe has no box: an item stays in the inventory.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task SeniorWithoutRecipesTakesNoItemAsync()
    {
        var recipes = this.TakeRecipesFromSenior();
        try
        {
            var item = (await this._castle.AddItemsAsync(this._player, 14, 31).ConfigureAwait(false)).Single();
            await new TalkNpcAction().TalkToNpcAsync(this._player, new NonPlayerCharacter(null!, this.Senior, null!)).ConfigureAwait(false);
            Assert.That(this._player.PlayerState.CurrentState, Is.EqualTo(PlayerState.NpcDialogOpened));

            await new MoveItemAction().MoveItemAsync(this._player, item.ItemSlot, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);

            Assert.That(this._player.TemporaryStorage!.Items, Is.Empty);
            Assert.That(this.InventoryItems, Is.EqualTo(new[] { item }));
        }
        finally
        {
            recipes.ForEach(this.Senior.ItemCraftings.Add);
        }
    }

    /// <summary>
    /// When the host removes the recipes while the box holds items, every item returns once, whichever way the player leaves.
    /// </summary>
    /// <param name="isClosed">Whether the dialog is closed first.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ItemsAreReturnedWhenTheRecipesWereRemovedAsync(bool isClosed)
    {
        var ingredients = await this.OpenWithIngredientsAsync().ConfigureAwait(false);
        var recipes = this.TakeRecipesFromSenior();
        try
        {
            if (isClosed)
            {
                await new CloseNpcDialogAction().CloseNpcDialogAsync(this._player).ConfigureAwait(false);
                Assert.That(this._player.TemporaryStorage!.Items, Is.Empty);
                Assert.That(this._player.BackupInventory, Is.Null);
                Assert.That(this.InventoryItems, Is.EquivalentTo(ingredients));
            }

            await this._player.RemoveFromGameAsync().ConfigureAwait(false);
            Assert.That(this.InventoryItems, Is.EquivalentTo(ingredients));
        }
        finally
        {
            recipes.ForEach(this.Senior.ItemCraftings.Add);
        }
    }

    /// <summary>
    /// When the host removes the recipes while the box holds an item, the player can still take it out, but not put it back.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ItemCanBeTakenOutWhenTheRecipesWereRemovedAsync()
    {
        var item = (await this._castle.AddItemsAsync(this._player, 14, 31).ConfigureAwait(false)).Single();
        var slot = item.ItemSlot;
        await this._castle.TalkToSeniorAsync(this._player).ConfigureAwait(false);
        await this._castle.MoveIntoBoxAsync(this._player, [item]).ConfigureAwait(false);
        var recipes = this.TakeRecipesFromSenior();
        try
        {
            await new MoveItemAction().MoveItemAsync(this._player, 0, Storages.ChaosMachine, slot, Storages.Inventory).ConfigureAwait(false);
            Assert.That(this.InventoryItems, Is.EqualTo(new[] { item }));

            await new MoveItemAction().MoveItemAsync(this._player, slot, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);
            Assert.That(this.InventoryItems, Is.EqualTo(new[] { item }));
            Assert.That(this._player.TemporaryStorage!.Items, Is.Empty);
        }
        finally
        {
            recipes.ForEach(this.Senior.ItemCraftings.Add);
        }
    }

    /// <summary>
    /// After a map change with items in the box, they are back in the inventory. An item which is gone afterwards, e.g.
    /// because it was sold, doesn't come back when the player leaves the game.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ItemsAreReturnedOnceAfterAMapChangeAsync()
    {
        var items = await this._castle.AddItemsAsync(this._player, 14, 31, 0, 3).ConfigureAwait(false);
        await this._castle.TalkToSeniorAsync(this._player).ConfigureAwait(false);
        await this._castle.MoveIntoBoxAsync(this._player, items.Take(1)).ConfigureAwait(false);

        await this._player.WarpToAsync(this._player.SelectedCharacter!.CurrentMap!.ExitGates.First(gate => gate.IsSpawnGate)).ConfigureAwait(false);
        await this._player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        Assert.That(this._player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        Assert.That(this._player.TemporaryStorage!.Items, Is.Empty);
        Assert.That(this._player.BackupInventory, Is.Null);
        Assert.That(this.InventoryItems, Is.EquivalentTo(items));

        await this._player.Inventory!.RemoveItemAsync(items[2]).ConfigureAwait(false);
        await this._player.RemoveFromGameAsync().ConfigureAwait(false);
        Assert.That(this.InventoryItems, Is.EquivalentTo(items.Take(2)));
    }

    /// <summary>
    /// While the box holds an item, no operation of the senior changes the money, the items or the castle.
    /// </summary>
    /// <param name="operation">The operation.</param>
    /// <returns>A task.</returns>
    [Test]
    public async Task OperationNeedsAnEmptyBoxAsync([Values] Operation operation)
    {
        await this.PrepareGateAsync(operation).ConfigureAwait(false);
        var jewels = await this._castle.AddItemsAsync(this._player, 14, 31, 0, 6).ConfigureAwait(false);
        await this._castle.TalkToSeniorAsync(this._player).ConfigureAwait(false);
        await this._castle.MoveIntoBoxAsync(this._player, jewels.Take(1)).ConfigureAwait(false);
        var money = this._player.Money;
        var before = this.GetCastleState();

        Assert.That(await this.ExecuteAsync(operation).ConfigureAwait(false), Is.False, "refused");
        Assert.That(this._player.Money, Is.EqualTo(money));
        Assert.That(this.InventoryItems, Is.EquivalentTo(jewels.Skip(1)));
        Assert.That(this.GetCastleState(), Is.EqualTo(before));

        await new MoveItemAction().MoveItemAsync(this._player, 0, Storages.ChaosMachine, jewels[0].ItemSlot, Storages.Inventory).ConfigureAwait(false);
        if (this._player.TemporaryStorage!.Items.Any())
        {
            await new MoveItemAction().MoveItemAsync(this._player, 0, Storages.ChaosMachine, 60, Storages.Inventory).ConfigureAwait(false);
        }

        Assert.That(await this.ExecuteAsync(operation).ConfigureAwait(false), Is.True, "allowed with an empty box");
        Assert.That(this.GetCastleState(), Is.Not.EqualTo(before));
    }

    /// <summary>
    /// What an operation took or paid stays that way when the player leaves the game with an item in the box.
    /// </summary>
    /// <param name="operation">The operation.</param>
    /// <param name="isMapChanged">Whether the player changes the map before.</param>
    /// <returns>A task.</returns>
    [Test]
    public async Task OperationIsKeptWhenLeavingWithAnItemInTheBoxAsync([Values(Operation.Buy, Operation.Repair, Operation.Upgrade, Operation.Withdraw)] Operation operation, [Values] bool isMapChanged)
    {
        await this.PrepareGateAsync(operation).ConfigureAwait(false);
        await this._castle.AddItemsAsync(this._player, 14, 31, 0, 6).ConfigureAwait(false);
        await this._castle.TalkToSeniorAsync(this._player).ConfigureAwait(false);
        var moneyBefore = this._player.Money;
        Assert.That(await this.ExecuteAsync(operation).ConfigureAwait(false), Is.True);
        var money = this._player.Money;
        var items = this.InventoryItems;
        Assert.That(money, Is.Not.EqualTo(moneyBefore));
        Assert.That(items, operation == Operation.Upgrade ? Has.Count.LessThan(6) : Has.Count.EqualTo(6));

        await this._castle.MoveIntoBoxAsync(this._player, items.Take(1)).ConfigureAwait(false);
        if (isMapChanged)
        {
            await this._player.WarpToAsync(this._configuration.Maps.First(map => map.Number == 2).ExitGates.First(gate => gate.IsSpawnGate)).ConfigureAwait(false);
            Assert.That(await this.ExecuteAsync(operation).ConfigureAwait(false), Is.False, "the box still holds the item");
        }

        await this._player.RemoveFromGameAsync().ConfigureAwait(false);

        Assert.That(this._inventory.Money, Is.EqualTo(money));
        Assert.That(this.InventoryItems, Is.EquivalentTo(items));
    }

    /// <summary>
    /// An item gets into the box only after a running operation ended.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ItemWaitsForTheEndOfAnOperationAsync()
    {
        var item = (await this._castle.AddItemsAsync(this._player, 14, 31).ConfigureAwait(false)).Single();
        await this._castle.TalkToSeniorAsync(this._player).ConfigureAwait(false);
        var operation = await CastleSeniorOperation.TryBeginAsync(this._player).ConfigureAwait(false);
        Assert.That(operation, Is.Not.Null);

        var move = new MoveItemAction().MoveItemAsync(this._player, item.ItemSlot, Storages.Inventory, 0, Storages.ChaosMachine).AsTask();
        await Task.Delay(100).ConfigureAwait(false);
        Assert.That(this._player.TemporaryStorage!.Items, Is.Empty);
        operation!.Dispose();
        await move.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);

        Assert.That(this._player.TemporaryStorage.Items, Is.EqualTo(new[] { item }));
        Assert.That(await CastleSeniorOperation.TryBeginAsync(this._player).ConfigureAwait(false), Is.Null);
    }

    /// <summary>
    /// When the mix can't be counted, nothing is paid, taken or created, the failure is logged, and all items return.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task FailingCountChangesNothingAsync()
    {
        var ingredients = await this.OpenWithIngredientsAsync().ConfigureAwait(false);
        var money = this._player.Money;
        this._countFails = true;

        await this.MixAsync().ConfigureAwait(false);

        this.VerifyMixResult(CraftingResult.LackingMixItems);
        Assert.That(this._player.TemporaryStorage!.Items, Is.EquivalentTo(ingredients));
        Assert.That(this._player.Money, Is.EqualTo(money));
        Assert.That(this._castle.LoggedExceptions, Has.Some.InstanceOf<TimeoutException>());

        await this._player.RemoveFromGameAsync().ConfigureAwait(false);
        Assert.That(this.InventoryItems, Is.EquivalentTo(ingredients));
        Assert.That(this._inventory.Money, Is.EqualTo(money));
    }

    /// <summary>
    /// A mix which can't be paid isn't counted.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task UnpaidMixIsNotCountedAsync()
    {
        var ingredients = await this.OpenWithIngredientsAsync().ConfigureAwait(false);
        this._player.Money = CastleSeniorTestCastle.LordsMixPrice - 1;

        await this.MixAsync().ConfigureAwait(false);

        this.VerifyMixResult(CraftingResult.NotEnoughMoney);
        Assert.That(this._player.TemporaryStorage!.Items, Is.EquivalentTo(ingredients));
        Assert.That(await this.GetCountAsync().ConfigureAwait(false), Is.Zero);
    }

    /// <summary>
    /// A mix which fails while its result is created isn't counted, and the old items and the price aren't restored
    /// when the player leaves the game.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task MixFailingAtItsResultIsNotCountedAndNotRestoredAsync()
    {
        var results = this._configuration.Monsters.Single(m => m.Number == 223).ItemCraftings.Single(c => c.Number == CastleSeniorTestCastle.LordsMixNumber).SimpleCraftingSettings!.ResultItems;
        var original = results.ToList();
        await this.OpenWithIngredientsAsync().ConfigureAwait(false);
        var money = this._player.Money;
        try
        {
            var definition = new Mock<Persistence.BasicModel.ItemDefinition> { CallBase = true };
            definition.Object.IsActive = true;
            definition.Setup(d => d.PossibleItemOptions).Throws<InvalidOperationException>();
            results.Clear();
            results.Add(new Persistence.BasicModel.ItemCraftingResultItem { ItemDefinition = definition.Object, ExcellentOptionChance = 100 });
            await this.MixAsync().ConfigureAwait(false);
        }
        finally
        {
            results.Clear();
            original.ForEach(results.Add);
        }

        this.VerifyMixResult(CraftingResult.LackingMixItems);
        Assert.That(this._castle.LoggedExceptions, Is.Not.Empty);
        Assert.That(this._player.BackupInventory, Is.Null);
        Assert.That(await this.GetCountAsync().ConfigureAwait(false), Is.Zero);
        await this._player.RemoveFromGameAsync().ConfigureAwait(false);
        Assert.That(this.InventoryItems, Is.Empty);
        Assert.That(this._inventory.Money, Is.EqualTo(money - CastleSeniorTestCastle.LordsMixPrice));
    }

    /// <summary>
    /// When the limit is reached, nothing is paid, taken or created.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task SecondMixOfTheDayIsRefusedAsync()
    {
        await this.OpenWithIngredientsAsync().ConfigureAwait(false);
        await this.MixAsync().ConfigureAwait(false);
        await new CloseNpcDialogAction().CloseNpcDialogAsync(this._player).ConfigureAwait(false);
        foreach (var item in this.InventoryItems)
        {
            await this._player.Inventory!.RemoveItemAsync(item).ConfigureAwait(false);
        }

        CastleSeniorTestCastle.MakeOwner(this._player);
        var ingredients = await this.OpenWithIngredientsAsync().ConfigureAwait(false);
        var money = this._player.Money;

        await this.MixAsync().ConfigureAwait(false);

        this.VerifyMixResult(CraftingResult.Failed);
        Assert.That(this._player.TemporaryStorage!.Items, Is.EquivalentTo(ingredients));
        Assert.That(this._player.Money, Is.EqualTo(money));
        Assert.That(await this.GetCountAsync().ConfigureAwait(false), Is.EqualTo(1));
    }

    private List<Item> InventoryItems => this._inventory.Items.ToList();

    private MonsterDefinition Senior => this._configuration.Monsters.Single(m => m.Number == 223);

    private CastleSiegeNpcRuntime Gate => this._castle.Context.ActiveNpcs.First(npc => npc.Definition.MonsterDefinition?.Number == CastleSiegeGate.MonsterNumber);

    private List<ItemCrafting> TakeRecipesFromSenior()
    {
        var recipes = this.Senior.ItemCraftings.ToList();
        Assert.That(recipes, Is.Not.Empty);
        this.Senior.ItemCraftings.Clear();
        return recipes;
    }

    private async Task<List<Item>> OpenWithIngredientsAsync()
    {
        var ingredients = await this._castle.AddIngredientsAsync(this._player).ConfigureAwait(false);
        await this._castle.TalkToSeniorAsync(this._player).ConfigureAwait(false);
        await this._castle.MoveIntoBoxAsync(this._player, ingredients).ConfigureAwait(false);
        return ingredients;
    }

    private ValueTask MixAsync() => new ItemCraftAction().MixItemsAsync(this._player, CastleSeniorTestCastle.LordsMixNumber, 0);

    private void VerifyMixResult(CraftingResult result)
    {
        Mock.Get(this._player.ViewPlugIns.GetPlugIn<IShowItemCraftingResultPlugIn>()!)
            .Verify(view => view.ShowResultAsync(result, It.IsAny<Item?>()), Times.Once);
    }

    private async Task LeaveAsync(bool isClosed)
    {
        if (isClosed)
        {
            await new CloseNpcDialogAction().CloseNpcDialogAsync(this._player).ConfigureAwait(false);
        }

        await this._player.RemoveFromGameAsync().ConfigureAwait(false);
    }

    private ValueTask PrepareGateAsync(Operation operation)
    {
        var gate = this.Gate;
        gate.IsAlive = operation != Operation.Buy;
        gate.PersistedState!.DefenseLevel = 0;
        gate.PersistedState.CurrentHp = operation == Operation.Buy ? 0 : 1000;
        return ValueTask.CompletedTask;
    }

    private async Task<bool> ExecuteAsync(Operation operation)
    {
        var context = this._castle.Context;
        var number = (uint)CastleSiegeGate.MonsterNumber;
        var index = (uint)this.Gate.Definition.InstanceId;
        return operation switch
        {
            Operation.Buy => await CastleSiegeNpcBuyAction.BuyAsync(this._player, context, number, index).ConfigureAwait(false) == CastleSiegeNpcOperationResult.Success,
            Operation.Repair => await CastleSiegeNpcRepairAction.RepairAsync(this._player, context, number, index).ConfigureAwait(false) == CastleSiegeNpcOperationResult.Success,
            Operation.Upgrade => await CastleSiegeNpcUpgradeAction.UpgradeAsync(this._player, context, number, index, CastleSiegeUpgradeType.Defense, 1).ConfigureAwait(false) == CastleSiegeNpcOperationResult.Success,
            Operation.Withdraw => await new CastleSiegeTributeWithdrawAction().WithdrawAsync(this._player, context, TributeAmount).ConfigureAwait(false),
            Operation.ChangeTax => await new CastleSiegeTaxRateChangeAction().ChangeAsync(this._player, context, CastleSiegeTaxType.Store, context.SiegeData.TaxStore == 1 ? 2u : 1u).ConfigureAwait(false),
            Operation.ChangeHuntZone => await new CastleSiegeHuntZoneToggleAction().SetPublicAccessAsync(this._player, context, !context.SiegeData.IsHuntZoneEnabled).ConfigureAwait(false),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };
    }

    private (bool IsAlive, int Health, byte Defense, long Tribute, byte Tax, bool IsHuntZoneEnabled) GetCastleState()
    {
        var gate = this.Gate;
        var data = this._castle.Context.SiegeData;
        return (gate.IsAlive, gate.PersistedState!.CurrentHp, gate.PersistedState.DefenseLevel, data.TributeMoney, data.TaxStore, data.IsHuntZoneEnabled);
    }

    private async Task<int> GetCountAsync()
    {
        using var context = this._provider.CreateNewContext();
        return (await context.GetAsync<CastleSiegeData>().ConfigureAwait(false)).Single().LordsMixCount;
    }

    /// <summary>
    /// Creates a provider of the in-memory data whose Lord's Mix count can fail.
    /// </summary>
    private IPersistenceContextProvider CreateProvider()
    {
        var provider = new Mock<IPersistenceContextProvider>();
        provider.Setup(p => p.RepositoryProvider).Returns(this._provider.RepositoryProvider);
        provider.Setup(p => p.IsInMemory).Returns(true);
        provider.Setup(p => p.CreateNewContext()).Returns(this._provider.CreateNewContext);
        provider.Setup(p => p.CreateNewTypedContext(It.IsAny<Type>(), It.IsAny<bool>(), It.IsAny<GameConfiguration>()))
            .Returns((Type type, bool useCache, GameConfiguration configuration) => this._provider.CreateNewTypedContext(type, useCache, configuration));
        provider.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>()))
            .Returns((GameConfiguration configuration) =>
            {
                if (!this._countFails)
                {
                    return this._provider.CreateNewPlayerContext(configuration);
                }

                var context = new Mock<IPlayerContext>();
                context.Setup(c => c.TryCountLordsMixAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
                    .Throws(new TimeoutException());
                return context.Object;
            });
        return provider.Object;
    }
}
