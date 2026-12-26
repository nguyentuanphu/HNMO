// <copyright file="EconomyIntegrationLeftoversTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns.CombiningLeftovers;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.Persistence;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Combining Leftovers with stacked materials: amounts taken across slots, the remainder left in the bag, locked
/// materials never used, and the reward that waits while the bag is full, delivered once after a login.
/// </summary>
[TestFixture]
public class EconomyIntegrationLeftoversTests
{
    private const string RecipeId = "test-mix";

    private const string ExchangeId = "test-exchange";

    private static readonly byte FirstBagSlot = InventoryConstants.EquippableSlotsCount;

    private string _tempDir = string.Empty;

    /// <summary>Creates an isolated directory for the state file.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-economy-leftovers-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Deletes the directory.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Five materials are taken as two from one stack and three from another; the locked stack is skipped.</summary>
    [Test]
    public void ThePlanTakesAmountsAcrossSlotsAndSkipsLockedMaterials()
    {
        var engine = this.CreateEngine(outputWidth: 1);
        IReadOnlyList<BagItemDescriptor> bag =
        [
            new(12, 14, 16, 0, Locked: false, Quantity: 2),
            new(13, 14, 16, 0, Locked: true, Quantity: 9),
            new(14, 14, 16, 0, Locked: false, Quantity: 4),
        ];

        Assert.That(engine.PlanCombine(RecipeId, bag, 0, null, out var picked), Is.EqualTo(LeftoversCheckResult.Ok));

        Assert.That(picked.Count(s => s == 12), Is.EqualTo(2));
        Assert.That(picked.Count(s => s == 13), Is.Zero, "a locked stack is never used");
        Assert.That(picked.Count(s => s == 14), Is.EqualTo(3));
    }

    /// <summary>When only locked stacks would make up the amount, the plan is refused and picks nothing.</summary>
    [Test]
    public void LockedMaterialsDoNotMakeUpAMissingAmount()
    {
        var engine = this.CreateEngine(outputWidth: 1);
        IReadOnlyList<BagItemDescriptor> bag =
        [
            new(12, 14, 16, 0, Locked: false, Quantity: 4),
            new(13, 14, 16, 0, Locked: true, Quantity: 9),
        ];

        Assert.That(engine.PlanCombine(RecipeId, bag, 0, null, out var picked), Is.EqualTo(LeftoversCheckResult.MissingIngredients));
        Assert.That(picked, Is.Empty);
    }

    /// <summary>
    /// A real combine with stacks of 2 and 4: the stack of 2 is used up and removed, the other keeps 1, and the
    /// output lands in the bag.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task CombiningStackedMaterialsLeavesTheRemainderAsync()
    {
        var (plugIn, player, life, output) = await this.CreatePlayerAsync(outputWidth: 1).ConfigureAwait(false);
        var first = await AddAsync(player, life, FirstBagSlot, 2).ConfigureAwait(false);
        var second = await AddAsync(player, life, (byte)(FirstBagSlot + 1), 4).ConfigureAwait(false);

        await plugIn.CombineAsync(player, RecipeId).ConfigureAwait(false);

        Assert.That(player.Inventory!.Items, Does.Not.Contain(first), "the used-up stack is removed");
        Assert.That(player.Inventory.GetItem((byte)(FirstBagSlot + 1)), Is.SameAs(second));
        Assert.That(second.Durability, Is.EqualTo(1));
        Assert.That(player.Inventory.Items.Count(i => i.Definition == output), Is.EqualTo(1));
    }

    /// <summary>
    /// With no room for the output the reward waits in the database; a login while the bag is still full keeps it
    /// waiting (not lost); the first login with room delivers it, and a further login doesn't deliver it again.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AWaitingRewardIsDeliveredOnceAfterLoginAsync()
    {
        var (plugIn, player, life, output) = await this.CreatePlayerAsync(outputWidth: 2).ConfigureAwait(false);
        await AddAsync(player, life, FirstBagSlot, 5).ConfigureAwait(false);
        var filler = new BasicModel.ItemDefinition { Group = 14, Number = 0, Width = 1, Height = 1, Durability = 1 };
        player.GameContext.Configuration.Items.Add(filler);
        var fillers = new List<Item>();
        for (var slot = FirstBagSlot + 1; slot < FirstBagSlot + 64; slot++)
        {
            fillers.Add(await AddAsync(player, filler, (byte)slot, 1).ConfigureAwait(false));
        }

        await plugIn.CombineAsync(player, RecipeId).ConfigureAwait(false);

        var characterId = player.SelectedCharacter!.GetId().ToString();
        Assert.That(player.Inventory!.Items.Count(i => i.Definition == output), Is.Zero);
        Assert.That(await WaitingAsync(player).ConfigureAwait(false), Is.EqualTo(1), "the reward waits");

        await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(await WaitingAsync(player).ConfigureAwait(false), Is.EqualTo(1), "a login with a full bag keeps it waiting");

        foreach (var item in fillers.Take(10))
        {
            await player.Inventory.RemoveItemAsync(item).ConfigureAwait(false);
        }

        await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.That(player.Inventory.Items.Count(i => i.Definition == output), Is.EqualTo(1));
        Assert.That(await WaitingAsync(player).ConfigureAwait(false), Is.Zero);
    }

    /// <summary>
    /// A reward that has to wait (full bag) is a row of the player's own context, not a write of its own: a failed save
    /// leaves the materials and the reward for the next save together, and nothing goes to the JSON state file.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AWaitingRewardGoesIntoTheMaterialsSaveAsync()
    {
        var (plugIn, player, life, output) = await this.CreatePlayerAsync(outputWidth: 2).ConfigureAwait(false);
        await AddAsync(player, life, FirstBagSlot, 5).ConfigureAwait(false);
        var fillers = await FillBagAsync(player).ConfigureAwait(false);
        var characterId = player.SelectedCharacter!.GetId().ToString();
        var fails = true;
        CashShopActionsTest.SaveFailingContext.Install(player, () => fails);

        await plugIn.CombineAsync(player, RecipeId).ConfigureAwait(false);

        Assert.That(TakeAndReturnOwed(plugIn, characterId), Is.Empty, "nothing is written outside the player's save");
        fails = false;
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(await WaitingAsync(player).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(player.Inventory!.Items.Where(i => i.Definition == life), Is.Empty);

        await FreeAsync(player, fillers).ConfigureAwait(false);
        await plugIn.PlayerStateChangedAsync(player, PlayerState.EnteredWorld, PlayerState.EnteredWorld).ConfigureAwait(false);
        await plugIn.PlayerStateChangedAsync(player, PlayerState.EnteredWorld, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.That(player.Inventory.Items.Count(i => i.Definition == output), Is.EqualTo(1), "delivered once");
        Assert.That(await WaitingAsync(player).ConfigureAwait(false), Is.Zero);
    }

    /// <summary>
    /// A reward an earlier version left in the JSON state file moves into the database and is delivered once, however
    /// often the character logs in.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ARewardFromTheJsonFileIsDeliveredOnceAsync()
    {
        var (plugIn, player, _, output) = await this.CreatePlayerAsync(outputWidth: 1).ConfigureAwait(false);
        var characterId = player.SelectedCharacter!.GetId().ToString();
        plugIn.GetEngine().Store.AddOwed(characterId, new GiftCodeOwedReward
        {
            Reference = "leftover-cb:test-mix:old",
            Items = [new GiftCodeItem { Group = 13, Number = 90 }],
        });

        await plugIn.PlayerStateChangedAsync(player, PlayerState.EnteredWorld, PlayerState.EnteredWorld).ConfigureAwait(false);
        await plugIn.PlayerStateChangedAsync(player, PlayerState.EnteredWorld, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.That(player.Inventory!.Items.Count(i => i.Definition == output), Is.EqualTo(1));
        Assert.That(TakeAndReturnOwed(plugIn, characterId), Is.Empty);
        Assert.That(await WaitingAsync(player).ConfigureAwait(false), Is.Zero);
    }

    /// <summary>
    /// The coins of a surplus exchange are a grant in the player's own save, with the materials: a failed save applies
    /// none, and the next good save gives them once.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ExchangeCoinsGoIntoTheMaterialsSaveAsync()
    {
        var (plugIn, player, life, _) = await this.CreatePlayerAsync(outputWidth: 1).ConfigureAwait(false);
        await AddAsync(player, life, FirstBagSlot, 5).ConfigureAwait(false);
        var fails = true;
        CashShopActionsTest.SaveFailingContext.Install(player, () => fails);

        await plugIn.ExchangeAsync(player, ExchangeId).ConfigureAwait(false);
        Assert.That(player.Account!.WCoinC, Is.Zero, "no coins while the materials aren't saved");

        fails = false;
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
        await player.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);
        await player.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);

        Assert.That(player.Account.WCoinC, Is.EqualTo(7), "given once");
        Assert.That(player.Inventory!.Items.Where(i => i.Definition == life), Is.Empty);
    }

    /// <summary>Neither command does anything while the bag has a backup (an open trade or crafting dialog).</summary>
    /// <param name="exchange">Whether it's the exchange, otherwise the combine.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task NothingIsTakenOrGivenWhileTheBagHasABackupAsync(bool exchange)
    {
        var (plugIn, player, life, output) = await this.CreatePlayerAsync(outputWidth: 1).ConfigureAwait(false);
        var materials = await AddAsync(player, life, FirstBagSlot, 5).ConfigureAwait(false);
        ValueTask Run() => exchange ? plugIn.ExchangeAsync(player, ExchangeId) : plugIn.CombineAsync(player, RecipeId);

        player.BackupInventory = new BackupItemStorage(player.Inventory!.ItemStorage);
        await Run().ConfigureAwait(false);

        Assert.That(player.Inventory.GetItem(FirstBagSlot), Is.SameAs(materials));
        Assert.That(materials.Durability, Is.EqualTo(5));
        Assert.That(player.Inventory.Items.Count(i => i.Definition == output), Is.Zero);
        Assert.That(player.Account!.WCoinC, Is.Zero);

        // The same command works as soon as the dialog is closed.
        player.BackupInventory = null;
        await Run().ConfigureAwait(false);
        Assert.That(player.Inventory.Items, Does.Not.Contain(materials));
    }

    /// <summary>K3: a bound material makes the combine's output bound; free materials make a free output.</summary>
    /// <param name="bound">Whether one of the stacks is bound.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ABoundMaterialMakesABoundOutputAsync(bool bound)
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var (plugIn, player, life, output) = await this.CreatePlayerAsync(outputWidth: 1).ConfigureAwait(false);
            await AddAsync(player, life, FirstBagSlot, 2).ConfigureAwait(false);
            var second = await AddAsync(player, life, (byte)(FirstBagSlot + 1), 3).ConfigureAwait(false);
            BindIf(bound, second);

            await plugIn.CombineAsync(player, RecipeId).ConfigureAwait(false);

            var made = player.Inventory!.Items.Single(i => i.Definition == output);
            Assert.That(HNMO.Interfaces.GiftItemRegistry.IsBound(made.Serial), Is.EqualTo(bound));
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>K3: a combine output that waits for room is still bound when it is delivered after a login.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AWaitingOutputOfABoundMaterialIsDeliveredBoundAsync()
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var (plugIn, player, life, output) = await this.CreatePlayerAsync(outputWidth: 2).ConfigureAwait(false);
            BindIf(true, await AddAsync(player, life, FirstBagSlot, 5).ConfigureAwait(false));
            var fillers = await FillBagAsync(player).ConfigureAwait(false);

            await plugIn.CombineAsync(player, RecipeId).ConfigureAwait(false);
            Assert.That(await WaitingAsync(player).ConfigureAwait(false), Is.EqualTo(1), "the reward waits");

            await FreeAsync(player, fillers).ConfigureAwait(false);
            await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);

            var made = player.Inventory!.Items.Single(i => i.Definition == output);
            Assert.That(HNMO.Interfaces.GiftItemRegistry.IsBound(made.Serial), Is.True);
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>
    /// K3 (owner decision 12 Dec 2026): coins can leave the account, so an exchange of bound materials is made without
    /// its coins (the materials are taken, no coins are paid); free materials pay the coins.
    /// </summary>
    /// <param name="bound">Whether the materials are bound.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task BoundMaterialsAreExchangedWithoutCoinsAsync(bool bound)
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var (plugIn, player, life, _) = await this.CreatePlayerAsync(outputWidth: 1).ConfigureAwait(false);
            var materials = await AddAsync(player, life, FirstBagSlot, 5).ConfigureAwait(false);
            BindIf(bound, materials);

            await plugIn.ExchangeAsync(player, ExchangeId).ConfigureAwait(false);
            await player.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);

            Assert.That(player.Account!.WCoinC, Is.EqualTo(bound ? 0 : 7));
            Assert.That(player.Inventory!.Items.Contains(materials), Is.False, "the exchange is made");
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>
    /// Where no new coins are given, an exchange for coins alone leaves the materials in the bag, and one which gives Zen
    /// too is made without its coins.
    /// </summary>
    /// <param name="zen">The Zen of the offer.</param>
    /// <returns>A task.</returns>
    [TestCase(0)]
    [TestCase(300)]
    public async Task NoNewCoinsWhileTheShopClosesAsync(int zen)
    {
        var (plugIn, player, life, _) = await this.CreatePlayerAsync(outputWidth: 1).ConfigureAwait(false);
        plugIn.Configuration!.ExchangeOffers.Single().RewardZen = zen;
        var materials = await AddAsync(player, life, FirstBagSlot, 5).ConfigureAwait(false);
        var money = player.Money;
        HostFeatureSource.Use(now => new HNMO.Integrity.HostFeatureRules(false, null, now));
        try
        {
            await plugIn.ExchangeAsync(player, ExchangeId).ConfigureAwait(false);
            await player.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);
        }
        finally
        {
            HostFeatureSource.Use(null);
        }

        Assert.That(player.Account!.WCoinC, Is.Zero);
        Assert.That(player.Money, Is.EqualTo(money + zen));
        Assert.That(player.Inventory!.Items.Contains(materials), Is.EqualTo(zen == 0));
    }

    /// <summary>
    /// K3: only the bound part binds: with enough free materials in the bag, the exchange takes those (and pays its
    /// coins), and the bound ones stay, even when they come first in the bag.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task FreeMaterialsAreUsedBeforeBoundOnesAsync()
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var (plugIn, player, life, _) = await this.CreatePlayerAsync(outputWidth: 1).ConfigureAwait(false);
            var bound = await AddAsync(player, life, FirstBagSlot, 5).ConfigureAwait(false);
            BindIf(true, bound);
            var free = await AddAsync(player, life, (byte)(FirstBagSlot + 1), 5).ConfigureAwait(false);

            await plugIn.ExchangeAsync(player, ExchangeId).ConfigureAwait(false);
            await player.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);

            Assert.That(player.Account!.WCoinC, Is.EqualTo(7));
            Assert.That(player.Inventory!.Items.Contains(bound), Is.True, "the bound materials stay");
            Assert.That(player.Inventory.Items.Contains(free), Is.False);
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    private static void BindIf(bool bound, Item item)
    {
        if (bound)
        {
            HNMO.Interfaces.GiftItemRegistry.Register(new HNMO.Interfaces.GiftItemTag(item.EnsureSerial(), IsGift: true, IsBound: true, GiftId: Guid.NewGuid(), Source: "GiftBox", GrantedBy: "host", Reason: "test", CreatedAtUtc: DateTimeOffset.UtcNow));
        }
    }

    private static List<GiftCodeOwedReward> TakeAndReturnOwed(CombiningLeftoversPlugIn plugIn, string characterId)
    {
        var store = plugIn.GetEngine().Store;
        var owed = store.TakeOwed(characterId);
        store.ReturnOwed(characterId, owed);
        return owed;
    }

    private static async Task<List<Item>> FillBagAsync(Player player)
    {
        var filler = new BasicModel.ItemDefinition { Group = 14, Number = 0, Width = 1, Height = 1, Durability = 1 };
        player.GameContext.Configuration.Items.Add(filler);
        var items = new List<Item>();
        for (var slot = FirstBagSlot + 1; slot < FirstBagSlot + 64; slot++)
        {
            items.Add(await AddAsync(player, filler, (byte)slot, 1).ConfigureAwait(false));
        }

        return items;
    }

    private static async Task FreeAsync(Player player, IEnumerable<Item> items)
    {
        foreach (var item in items)
        {
            await player.Inventory!.RemoveItemAsync(item).ConfigureAwait(false);
        }
    }

    private static async Task<int> WaitingAsync(Player player)
        => (await player.PersistenceContext.GetPendingAssetOperationsAsync(player.Account!.GetId()).ConfigureAwait(false))
            .Count(row => row.Kind == CombiningLeftoversPlugIn.WaitingRewardKind);

    private static async Task<Item> AddAsync(Player player, BasicModel.ItemDefinition definition, byte slot, int count)
    {
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = definition;
        item.Durability = (byte)count;
        Assert.That(await player.Inventory!.AddItemAsync(slot, item).ConfigureAwait(false), Is.True);
        return item;
    }

    private CombiningLeftoversConfiguration CreateConfiguration() => new()
    {
        FileName = Path.Combine(this._tempDir, "hnmo-state.json"),
        Recipes =
        [
            new LeftoverRecipe
            {
                Id = RecipeId,
                NameEn = "Test mix",
                NameVi = "Ghép thử",
                SuccessRatePercent = 100,
                ZenCost = 0,
                OutputGroup = 13,
                OutputNumber = 90,
                Inputs = [new LeftoverIngredient { Group = 14, Number = 16, Count = 5 }],
            },
        ],
        ExchangeOffers =
        [
            new LeftoverExchangeOffer
            {
                Id = ExchangeId,
                NameEn = "Test exchange",
                NameVi = "Đổi thử",
                InputGroup = 14,
                InputNumber = 16,
                InputCount = 5,
                RewardCoins = 7,
                RewardCoinType = CashShopCoinType.WCoinC,
            },
        ],
    };

    private CombiningLeftoversEngine CreateEngine(int outputWidth)
    {
        _ = outputWidth;
        var configuration = this.CreateConfiguration();
        return new CombiningLeftoversEngine(configuration, CombiningLeftoversStore.Open(configuration.FileName), enabled: true);
    }

    private async Task<(CombiningLeftoversPlugIn PlugIn, Player Player, BasicModel.ItemDefinition Life, BasicModel.ItemDefinition Output)> CreatePlayerAsync(int outputWidth)
    {
        var context = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.Account!.LoginName = "leftovers-test";
        context.FeaturePlugIns.AddPlugIn(new HNMO.GameLogic.CashShop.CashShopFeaturePlugIn { Configuration = new CashShopSettings() }, true);
        var life = new BasicModel.ItemDefinition { Group = 14, Number = 16, Width = 1, Height = 1, Durability = 255 };
        var output = new BasicModel.ItemDefinition { Group = 13, Number = 90, Width = (byte)outputWidth, Height = (byte)outputWidth, Durability = 1 };
        context.Configuration.Items.Add(life);
        context.Configuration.Items.Add(output);
        return (new CombiningLeftoversPlugIn { Configuration = this.CreateConfiguration() }, player, life, output);
    }
}
