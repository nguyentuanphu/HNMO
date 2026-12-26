// <copyright file="BotErrandTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Bots;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.Tests.Actions.Crafting;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests what bots do at NPCs.</summary>
[TestFixture]
internal sealed class BotErrandTests : BotProgressTestBase
{
    private const byte Bag = 20;

    private readonly Dictionary<(int Group, int Number), Model.ItemDefinition> _kinds = [];

    /// <summary>Forgets the kinds of the last test. Bots want nothing by themselves but potions.</summary>
    [SetUp]
    public void ClearKinds()
    {
        this._kinds.Clear();
        this.Settings.AutoEquipMilestoneWings = false;
        this.Settings.PotionStockCharges = 60;
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;
    }

    /// <summary>When a bot goes shopping.</summary>
    /// <param name="health">The charges of its health potions.</param>
    /// <param name="mana">The charges of its mana potions.</param>
    /// <param name="stock">The wanted stock.</param>
    /// <param name="isExpected">Whether it goes.</param>
    /// <returns>The task.</returns>
    [TestCase(10, 10, 60, false)]
    [TestCase(9, 10, 60, true)]
    [TestCase(10, 9, 60, true)]
    [TestCase(9, 9, 59, false)]
    [TestCase(5, 5, 10, false)]
    [TestCase(4, 5, 10, true)]
    [TestCase(41, 42, 255, true)]
    [TestCase(42, 42, 255, false)]
    public async Task PotionsAsync(int health, int mana, int stock, bool isExpected)
    {
        this.Settings.PotionStockCharges = stock;
        var bot = await this.SpawnAsync(50).ConfigureAwait(false);
        await this.GiveAsync(bot, Bag, 14, 0, health - 1).ConfigureAwait(false);
        await this.GiveAsync(bot, Bag + 1, 14, 3, 1).ConfigureAwait(false);
        await this.GiveAsync(bot, Bag + 2, 14, 4, mana - 1).ConfigureAwait(false);
        await this.GiveAsync(bot, Bag + 3, 14, 6, 1).ConfigureAwait(false);
        await this.GiveAsync(bot, Bag + 4, 14, 7, 100).ConfigureAwait(false);
        Assert.That(new BotShoppingHandler().IsNeeded(bot), Is.EqualTo(isExpected));
    }

    /// <summary>Broken equipment, a full bag and little ammunition are reasons, too.</summary>
    /// <param name="reason">The reason.</param>
    /// <param name="isExpected">Whether it goes.</param>
    /// <returns>The task.</returns>
    [TestCase("worn 30", false)]
    [TestCase("worn 29", true)]
    [TestCase("free 8", false)]
    [TestCase("free 7", true)]
    [TestCase("arrows 50", false)]
    [TestCase("arrows 49", true)]
    [TestCase("bolts 50", true)]
    public async Task ReasonsAsync(string reason, bool isExpected)
    {
        var bot = await this.SpawnFullAsync().ConfigureAwait(false);
        var number = int.Parse(reason.Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture);
        switch (reason.Split(' ')[0])
        {
            case "worn":
                var armor = this.Kind(8, 1, 3);
                (armor.Durability, armor.IsRepairable) = (100, true);
                await this.GiveAsync(bot, 3, 8, 1, number).ConfigureAwait(false);
                break;
            case "free":
                while (bot.Inventory!.FreeSlots.Count(x => x is >= 12 and < 236) > number)
                {
                    await this.GiveAsync(bot, bot.Inventory.CheckInvSpace(ModelBuilder.Item(this.Kind(14, 99)))!.Value, 14, 99, 1).ConfigureAwait(false);
                }

                break;
            default:
                this.Kind(4, 3, 1);
                await this.GiveAsync(bot, 1, 4, 3, 1).ConfigureAwait(false);
                await this.GiveAmmunitionAsync(bot, Bag + 5, reason[0] == 'a' ? 15 : 7, number).ConfigureAwait(false);
                break;
        }

        Assert.That(new BotShoppingHandler().IsNeeded(bot), Is.EqualTo(isExpected));
    }

    /// <summary>A bot sells what it doesn't want, and keeps the rest.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SellAsync()
    {
        this.Settings.JewelStockPerKind = 2;
        var bot = await this.SpawnFullAsync().ConfigureAwait(false);
        var kinds = new[] { this.Kind(8, 1, 3), this.Kind(8, 2, 3), this.Kind(9, 1, 4), this.Kind(4, 15, 0), this.Kind(13, 16), this.Kind(15, 1) };
        kinds[0].DropLevel = 30;
        kinds[3].IsAmmunition = true;
        kinds[5].Skill = new Model.Skill { Id = Guid.NewGuid(), Number = 41 };
        await this.GiveAsync(bot, 3, 8, 1, 1).ConfigureAwait(false);
        byte slot = 30;
        foreach (var (group, number) in new[] { (8, 1), (8, 2), (9, 1), (4, 15), (13, 16), (15, 1), (15, 1), (14, 13), (14, 13), (14, 13), (12, 15) })
        {
            await this.GiveAsync(bot, slot++, group, number, 1).ConfigureAwait(false);
        }

        await new BotShoppingHandler().PerformAsync(bot, await this.AddMerchantAsync().ConfigureAwait(false)).ConfigureAwait(false);
        Assert.That(bot.Inventory!.Items.Where(x => x.ItemSlot >= 30).Select(x => (int)x.ItemSlot).Order(), Is.EqualTo(new[] { 32, 33, 34, 35, 37, 38, 40 }));
        Assert.That((bot.OpenedNpc, bot.PlayerState.CurrentState), Is.EqualTo(((NonPlayerCharacter?)null, PlayerState.EnteredWorld)));
    }

    /// <summary>Potions are bought until the stock is full, the best which it can pay.</summary>
    /// <param name="money">The money.</param>
    /// <param name="expected">The number of the potion which it buys, or nothing.</param>
    /// <returns>The task.</returns>
    [TestCase(100_000_000, 3)]
    [TestCase(0, null)]
    public async Task BuyAsync(int money, int? expected)
    {
        var bot = await this.SpawnAsync(50).ConfigureAwait(false);
        Assert.That(bot.TryAddMoney(money), Is.True);
        var npc = await this.AddMerchantAsync((14, 1, 10), (14, 3, 10), (14, 2, 10), (14, 4, 10)).ConfigureAwait(false);
        await new BotShoppingHandler().PerformAsync(bot, npc).ConfigureAwait(false);
        var items = bot.Inventory!.Items.GroupBy(x => (int)x.Definition!.Number).ToDictionary(x => x.Key, x => x.Sum(y => (int)y.Durability));
        Assert.That(items, Is.EqualTo(expected is { } number ? new Dictionary<int, int> { [number] = 60, [4] = 60 } : []));
        Assert.That(new BotShoppingHandler().IsNeeded(bot), Is.EqualTo(expected is null));
        Assert.That(bot.Money, expected is null ? Is.Zero : Is.LessThan(money));
    }

    /// <summary>With little money it buys the cheapest potions.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CheapestAsync()
    {
        var bot = await this.SpawnAsync(50).ConfigureAwait(false);
        var npc = await this.AddMerchantAsync((14, 1, 10), (14, 3, 10)).ConfigureAwait(false);
        (this.Kind(14, 1).Value, this.Kind(14, 3).Value) = (10, 1000);
        var price = (int)this.World.ItemPrices.GetBuyingPrice(npc.Definition.MerchantStore!.Items.Single(x => x.Definition!.Number == 1))!.Value;
        Assert.That(price, Is.Positive);
        Assert.That(bot.TryAddMoney(3 * price), Is.True);
        await new BotShoppingHandler().PerformAsync(bot, npc).ConfigureAwait(false);
        Assert.That((bot.Inventory!.Items.Sum(x => (int)x.Durability), bot.Inventory.Items.All(x => x.Definition!.Number == 1), bot.Money), Is.EqualTo((30, true, 0)));
    }

    /// <summary>Equipment is repaired, and new arrows go into the hand.</summary>
    /// <param name="worn">The arrows in the hand before, or nothing.</param>
    /// <param name="expected">The arrows in the hand then.</param>
    /// <returns>The task.</returns>
    [TestCase(null, 255)]
    [TestCase(0, 255)]
    [TestCase(1, 1)]
    [TestCase(40, 40)]
    public async Task RepairAndReloadAsync(int? worn, int expected)
    {
        var bot = await this.SpawnFullAsync().ConfigureAwait(false);
        Assert.That(bot.TryAddMoney(100_000_000), Is.True);
        var armor = this.Kind(8, 1, 3);
        (armor.Durability, armor.IsRepairable, armor.Value) = (100, true, 100);
        await this.GiveAsync(bot, 3, 8, 1, 5).ConfigureAwait(false);
        this.Kind(4, 3, 1);
        await this.GiveAsync(bot, 1, 4, 3, 1).ConfigureAwait(false);
        if (worn is { } amount)
        {
            await this.GiveAmmunitionAsync(bot, 0, 15, amount).ConfigureAwait(false);
        }

        this.Kind(4, 15, 0).IsAmmunition = true;
        var npc = await this.AddMerchantAsync((4, 15, 255)).ConfigureAwait(false);
        await new BotShoppingHandler().PerformAsync(bot, npc).ConfigureAwait(false);
        Assert.That((bot.Inventory!.GetItem(3)!.Durability, bot.Inventory.GetItem(0)?.Durability), Is.EqualTo((100d, (double)expected)));
        Assert.That(bot.Inventory.Items.Where(x => x.Definition!.Group == 4 && x.Definition.IsAmmunition).Sum(x => (int)x.Durability), Is.EqualTo((worn ?? 0) + 255), "It buys them once.");
        Assert.That(new BotShoppingHandler().IsNeeded(bot), Is.False);
    }

    /// <summary>A stack with a single arrow in the inventory is still moved into the empty hand.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ReloadsSingleArrowFromInventoryAsync()
    {
        var bot = await this.SpawnFullAsync().ConfigureAwait(false);
        this.Kind(4, 3, 1);
        await this.GiveAsync(bot, 1, 4, 3, 1).ConfigureAwait(false);
        await this.GiveAmmunitionAsync(bot, 0, 15, 0).ConfigureAwait(false);
        await this.GiveAmmunitionAsync(bot, Bag + 5, 15, 1).ConfigureAwait(false);
        var npc = await this.AddMerchantAsync().ConfigureAwait(false);
        await new BotShoppingHandler().PerformAsync(bot, npc).ConfigureAwait(false);
        Assert.That((bot.Inventory!.GetItem(0)?.Durability, bot.Inventory.GetItem(Bag + 5)), Is.EqualTo((1d, (Item?)null)));
    }

    /// <summary>When a bot can't use the new arrows, the old ones go back into the hand.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UselessArrowsAsync()
    {
        var bot = await this.SpawnFullAsync().ConfigureAwait(false);
        this.Kind(4, 3, 1);
        await this.GiveAsync(bot, 1, 4, 3, 1).ConfigureAwait(false);
        await this.GiveAmmunitionAsync(bot, 0, 15, 0).ConfigureAwait(false);
        var old = bot.Inventory!.GetItem(0);
        var kind = this.AddItem(4, 0, 0, (Stats.Level, 51));
        (kind.Number, kind.IsAmmunition) = (15, true);
        var arrows = ModelBuilder.Item(kind);
        arrows.Durability = 100;
        Assert.That(await bot.Inventory.AddItemAsync(Bag + 5, arrows).ConfigureAwait(false), Is.True);
        await new BotShoppingHandler().PerformAsync(bot, await this.AddMerchantAsync().ConfigureAwait(false)).ConfigureAwait(false);
        Assert.That(bot.Inventory.GetItem(0), Is.SameAs(old));
        Assert.That(arrows.ItemSlot, Is.EqualTo(Bag + 5));
    }

    /// <summary>The best potions are bought only if the money is enough for the whole stock. After each purchase the bot decides again.</summary>
    /// <param name="pieces">The pieces in one offer.</param>
    /// <param name="stock">The wanted stock.</param>
    /// <param name="offers">For how many offers of the best potion the money is enough.</param>
    /// <param name="cheap">How many cheap potions it has then.</param>
    /// <param name="good">How many of the best ones it has then.</param>
    /// <returns>The task.</returns>
    [TestCase(10, 61, 7, 0, 70)]
    [TestCase(10, 61, 6, 20, 50)]
    [TestCase(1, 60, 60, 0, 60)]
    [TestCase(1, 60, 59, 2, 58)]
    [TestCase(1, 60, 30, 31, 29)]
    public async Task WholeStockAsync(int pieces, int stock, int offers, int cheap, int good)
    {
        this.Settings.PotionStockCharges = stock;
        this.Kind(14, 3).DropLevel = 80;
        this.Kind(14, 1).Durability = this.Kind(14, 3).Durability = 255;
        var bot = await this.SpawnAsync(50).ConfigureAwait(false);
        var npc = await this.AddMerchantAsync((14, 1, pieces), (14, 3, pieces)).ConfigureAwait(false);
        var (low, high) = (this.GetPrice(npc, 0), this.GetPrice(npc, 1));
        Assert.That(low * stock, Is.LessThan(high));
        Assert.That(bot.TryAddMoney(offers * high), Is.True);
        await new BotShoppingHandler().PerformAsync(bot, npc).ConfigureAwait(false);
        var expected = new[] { (1, cheap), (3, good) }.Where(x => x.Item2 > 0);
        Assert.That(bot.Inventory!.Items.Select(x => ((int)x.Definition!.Number, (int)x.Durability)), Is.EquivalentTo(expected), "Each kind is in one stack.");
        Assert.That(bot.Money, Is.EqualTo((offers * high) - (cheap / pieces * low) - (good / pieces * high)));
    }

    /// <summary>When only one offer is enough for the whole stock, another one doesn't matter whose pieces are cheaper.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OnlyOneOfferIsEnoughAsync()
    {
        this.Settings.PotionStockCharges = 60;
        (this.Kind(14, 1).DropLevel, this.Kind(14, 3).DropLevel) = (30, 29);
        this.Kind(14, 1).Durability = this.Kind(14, 3).Durability = 255;
        var bot = await this.SpawnAsync(50).ConfigureAwait(false);
        var npc = await this.AddMerchantAsync((14, 1, 60), (14, 3, 59)).ConfigureAwait(false);
        var (whole, part) = (this.GetPrice(npc, 0), this.GetPrice(npc, 1));
        Assert.That((part * 60 < whole * 59, part * 2 > whole, part < whole), Is.EqualTo((true, true, true)));
        Assert.That(bot.TryAddMoney(whole), Is.True);
        await new BotShoppingHandler().PerformAsync(bot, npc).ConfigureAwait(false);
        Assert.That((bot.Inventory!.Items.Select(x => ((int)x.Definition!.Number, (int)x.Durability)).Single(), bot.Money), Is.EqualTo(((1, 60), 0)));
    }

    /// <summary>At one visit it buys something at most 60 times.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MostPurchasesAsync()
    {
        this.Settings.PotionStockCharges = 255;
        this.Kind(14, 1).Durability = 255;
        var bot = await this.SpawnAsync(50).ConfigureAwait(false);
        Assert.That(bot.TryAddMoney(100_000_000), Is.True);
        var npc = await this.AddMerchantAsync((14, 1, 1)).ConfigureAwait(false);
        await new BotShoppingHandler().PerformAsync(bot, npc).ConfigureAwait(false);
        Assert.That(bot.Inventory!.Items.Select(x => (int)x.Durability), Is.EqualTo(new[] { 60 }));
        Assert.That(bot.Money, Is.EqualTo(100_000_000 - (60 * this.GetPrice(npc, 0))));
    }

    /// <summary>The merchant who has most of what's missing is the best one.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MerchantAsync()
    {
        var bot = await this.SpawnAsync(50).ConfigureAwait(false);
        var handler = new BotShoppingHandler();
        var smith = await this.AddMerchantAsync((8, 1, 1)).ConfigureAwait(false);
        var girl = await this.AddMerchantAsync((14, 1, 1), (14, 2, 1), (14, 5, 1)).ConfigureAwait(false);
        var vault = await this.AddNpcAsync(NpcWindow.VaultStorage).ConfigureAwait(false);
        Assert.That(new[] { smith, girl, vault }.Select(x => handler.GetUse(bot, x.Definition)), Is.EqualTo(new[] { 1, 3, 0 }));
    }

    /// <summary>The help of the Elf Soldier depends on the level, and isn't needed twice.</summary>
    /// <param name="level">The level.</param>
    /// <param name="isExpected">Whether it helps.</param>
    /// <returns>The task.</returns>
    [TestCase(9, false)]
    [TestCase(10, true)]
    [TestCase(50, true)]
    [TestCase(51, false)]
    public async Task BuffAsync(int level, bool isExpected)
    {
        var npc = await this.AddBuffNpcAsync(10, 50).ConfigureAwait(false);
        var bot = await this.SpawnAsync(level).ConfigureAwait(false);
        var handler = new BotBuffHandler();
        Assert.That((handler.IsNeeded(bot), handler.GetUse(bot, npc.Definition)), Is.EqualTo((true, isExpected ? 1 : 0)));
        await handler.PerformAsync(bot, npc).ConfigureAwait(false);
        Assert.That(bot.MagicEffectList.HasEffect(3), Is.EqualTo(isExpected));
        Assert.That((handler.GetUse(bot, npc.Definition), bot.OpenedNpc), Is.EqualTo((0, (NonPlayerCharacter?)null)));
    }

    /// <summary>Which pieces of tickets a bot takes.</summary>
    /// <param name="group">The group.</param>
    /// <param name="number">The number.</param>
    /// <param name="level">The level of the piece.</param>
    /// <param name="ownLevel">The level of the bot.</param>
    /// <param name="isExpected">Whether it takes it.</param>
    /// <returns>The task.</returns>
    [TestCase(13, 16, 2, 50, true)]
    [TestCase(13, 17, 2, 81, true)]
    [TestCase(13, 17, 2, 82, false)]
    [TestCase(13, 17, 2, 49, false)]
    [TestCase(13, 17, 1, 50, false)]
    [TestCase(13, 18, 2, 50, false)]
    [TestCase(14, 17, 2, 50, false)]
    public async Task PiecesAsync(int group, int number, int level, int ownLevel, bool isExpected)
    {
        this.AddEvent(MiniGameType.BloodCastle, 2, 50, 81);
        var bot = await this.SpawnAsync(ownLevel).ConfigureAwait(false);
        var item = ModelBuilder.Item(this.Kind(group, number), (byte)level);
        Assert.That(BotChaosMachineHandler.WantsPiece(bot, item), Is.EqualTo(isExpected));
        Assert.That(await bot.Inventory!.AddItemAsync(Bag, item).ConfigureAwait(false), Is.True);
        Assert.That(BotChaosMachineHandler.WantsPiece(bot, ModelBuilder.Item(this.Kind(group, number), (byte)level)), Is.False);
    }

    /// <summary>With both pieces, a Jewel of Chaos and money, a bot makes a ticket and takes it with it. It can fail, too.</summary>
    /// <param name="problem">What is missing.</param>
    /// <param name="isExpected">Whether it mixes.</param>
    /// <returns>The task.</returns>
    [TestCase(null, true)]
    [TestCase("luck", true)]
    [TestCase("piece", false)]
    [TestCase("level", false)]
    [TestCase("jewel", false)]
    [TestCase("money", false)]
    [TestCase("ticket", false)]
    [TestCase("inactive", false)]
    public async Task MixAsync(string? problem, bool isExpected)
    {
        this.World.RateTuning = new TestRateTuning { TicketBonus = problem == "luck" ? -100 : 20 };
        this.AddEvent(MiniGameType.DevilSquare, 1, 1, 100).IsActive = problem != "inactive";
        this.Kind(14, 19);
        var bot = await this.SpawnAsync(50).ConfigureAwait(false);
        Assert.That(bot.TryAddMoney(problem == "money" ? 99_999 : 100_000), Is.True);
        await this.GiveAsync(bot, Bag, 14, 17, 1, 1).ConfigureAwait(false);
        if (problem != "piece")
        {
            await this.GiveAsync(bot, Bag + 1, 14, 18, 1, (byte)(problem == "level" ? 2 : 1)).ConfigureAwait(false);
        }

        if (problem != "jewel")
        {
            await this.GiveAsync(bot, Bag + 2, 12, 15, 1).ConfigureAwait(false);
        }

        if (problem == "ticket")
        {
            await this.GiveAsync(bot, Bag + 3, 14, 19, 1, 1).ConfigureAwait(false);
        }

        var npc = await this.AddNpcAsync(NpcWindow.ChaosMachine).ConfigureAwait(false);
        var handler = new BotChaosMachineHandler();
        Assert.That(handler.GetUse(bot, npc.Definition), Is.Zero, "It has no recipe.");
        var vault = await this.AddNpcAsync(NpcWindow.VaultStorage).ConfigureAwait(false);
        foreach (var definition in new[] { npc.Definition, vault.Definition })
        {
            definition.ItemCraftings.Add(new Model.ItemCrafting { Id = Guid.NewGuid(), Number = 2, ItemCraftingHandlerClassName = typeof(DevilSquareTicketCrafting).FullName! });
        }

        Assert.That(handler.GetUse(bot, vault.Definition), Is.Zero, "It has no machine.");
        Assert.That((handler.IsNeeded(bot), handler.GetUse(bot, npc.Definition)), Is.EqualTo((isExpected, isExpected ? 1 : 0)));
        var before = bot.Inventory!.Items.Count();
        await handler.PerformAsync(bot, npc).ConfigureAwait(false);
        Assert.That((bot.OpenedNpc, bot.PlayerState.CurrentState), Is.EqualTo(((NonPlayerCharacter?)null, PlayerState.EnteredWorld)));
        if (!isExpected)
        {
            Assert.That(bot.Inventory.Items.Count(), Is.EqualTo(before));
            return;
        }

        Assert.That(bot.Money, Is.Zero);
        Assert.That(bot.Inventory.Items.Select(x => (x.Definition!.Number, x.Level)), Is.EqualTo(problem is null ? new[] { ((short)19, (byte)1) } : []));
        Assert.That(handler.IsNeeded(bot), Is.False);
    }

    /// <summary>A bot walks to the merchant by itself, but not again for some minutes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WalkAsync()
    {
        var npc = await this.AddMerchantAsync((14, 1, 10), (14, 4, 10)).ConfigureAwait(false);
        await this.World.FirstMap.MoveAsync(npc, new Point(130, 100), MoveType.Instant).ConfigureAwait(false);
        var bot = await this.SpawnAsync(50).ConfigureAwait(false);
        Assert.That(bot.TryAddMoney(100_000_000), Is.True);
        await this.PassAsync(20).ConfigureAwait(false);
        Assert.That(bot.Inventory!.Items, Is.Empty, "It waits half a minute.");
        await this.PassUntilAsync(() => bot.Inventory.Items.Sum(x => (int)x.Durability) == 120 && bot.OpenedNpc is null, 60).ConfigureAwait(false);
        Assert.That((int)bot.Position.X, Is.GreaterThanOrEqualTo(124), "It talks at most 6 steps away.");
        foreach (var item in bot.Inventory.Items.ToList())
        {
            await bot.Inventory.RemoveItemAsync(item).ConfigureAwait(false);
        }

        this.World.Clock.Shift += TimeSpan.FromMinutes(4);
        await this.PassAsync(35).ConfigureAwait(false);
        Assert.That(bot.Inventory.Items, Is.Empty);
        this.World.Clock.Shift += TimeSpan.FromMinutes(10);
        await this.PassUntilAsync(() => bot.Inventory.Items.Any(), 40).ConfigureAwait(false);
    }

    /// <summary>It looks for the first time after 30 seconds, and goes for the same thing again after 6 to 14 minutes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CooldownAsync()
    {
        await this.AddBuffNpcAsync(10, 50).ConfigureAwait(false);
        var bot = await this.SpawnFullAsync().ConfigureAwait(false);

        // One of 481 possible times is drawn by each. So nearly surely each of them occurs.
        var groups = Enumerable.Range(0, 4).Select(_ => Enumerable.Range(0, 8000).Select(_ => new BotErrands(bot)).ToList()).ToList();
        this.World.Clock.Shift += TimeSpan.FromMilliseconds(29_999);
        Assert.That(await CountAsync(groups[0].Take(1)).ConfigureAwait(false), Is.Zero);
        this.World.Clock.Shift += TimeSpan.FromMilliseconds(1);
        foreach (var group in groups)
        {
            Assert.That(await CountAsync(group).ConfigureAwait(false), Is.EqualTo(8000));
        }

        this.World.Clock.Shift += TimeSpan.FromMilliseconds(359_999);
        Assert.That(await CountAsync(groups[0]).ConfigureAwait(false), Is.Zero);
        this.World.Clock.Shift += TimeSpan.FromMilliseconds(1);
        Assert.That(await CountAsync(groups[1]).ConfigureAwait(false), Is.Positive.And.LessThan(100));
        this.World.Clock.Shift += TimeSpan.FromMilliseconds(479_999);
        Assert.That(await CountAsync(groups[2]).ConfigureAwait(false), Is.LessThan(8000).And.GreaterThan(7900));
        this.World.Clock.Shift += TimeSpan.FromMilliseconds(1);
        Assert.That(await CountAsync(groups[3]).ConfigureAwait(false), Is.EqualTo(8000));

        static async Task<int> CountAsync(IEnumerable<BotErrands> all)
        {
            var result = 0;
            foreach (var errands in all)
            {
                result += await errands.ChooseAsync(_ => true).ConfigureAwait(false) is { Errand: BotBuffHandler } ? 1 : 0;
            }

            return result;
        }
    }

    /// <summary>It goes for a repair to a merchant who has nothing else for it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WalkForRepairAsync()
    {
        await this.AddMerchantAsync((8, 2, 1)).ConfigureAwait(false);
        var armor = this.Kind(8, 1, 3);
        (armor.Durability, armor.IsRepairable, armor.Value) = (100, true, 100);
        var bot = await this.SpawnFullAsync().ConfigureAwait(false);
        Assert.That(bot.TryAddMoney(100_000_000), Is.True);
        await this.GiveAsync(bot, 3, 8, 1, 5).ConfigureAwait(false);
        await this.PassUntilAsync(() => bot.Inventory!.GetItem(3)!.Durability >= 100, 90).ConfigureAwait(false);
    }

    /// <summary>A bot which needs something stays where it is while nobody has it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NobodyHelpsAsync()
    {
        var npc = await this.AddNpcAsync(NpcWindow.Merchant).ConfigureAwait(false);
        var bot = await this.SpawnAsync(50).ConfigureAwait(false);
        var errands = new BotErrands(bot);
        this.World.Clock.Shift += TimeSpan.FromSeconds(30);
        Assert.That(await errands.ChooseAsync(_ => true).ConfigureAwait(false), Is.Null);
        npc.Definition.MerchantStore = new Model.ItemStorage { Id = Guid.NewGuid() };
        this.World.Clock.Shift += TimeSpan.FromSeconds(30);
        Assert.That((await errands.ChooseAsync(_ => true).ConfigureAwait(false))?.Npc, Is.SameAs(npc.Definition));
    }

    /// <summary>A bot goes to a merchant on another map, too.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OtherMapAsync()
    {
        var npc = await this.AddMerchantAsync(this.World.SecondMap, (14, 1, 10), (14, 4, 10)).ConfigureAwait(false);
        var gate = new Model.ExitGate { Id = Guid.NewGuid(), Map = this.World.SecondMap.Definition, X1 = 100, X2 = 101, Y1 = 100, Y2 = 101 };
        this.World.Configuration.WarpList.Add(new Model.WarpInfo { Id = Guid.NewGuid(), Index = 1, Name = "Town", Gate = gate });
        var bot = await this.SpawnAsync(50).ConfigureAwait(false);
        Assert.That(bot.TryAddMoney(100_000_000), Is.True);
        await this.PassUntilAsync(() => bot.Inventory?.Items.Sum(x => (int)x.Durability) == 120, 90).ConfigureAwait(false);
        Assert.That(bot.CurrentMap, Is.SameAs(npc.CurrentMap));
    }

    private int GetPrice(NonPlayerCharacter npc, int slot) => (int)this.World.ItemPrices.GetBuyingPrice(npc.Definition.MerchantStore!.Items.Single(x => x.ItemSlot == slot))!.Value;

    private void AddKindsForStock()
    {
        this.Kind(14, 1);
        this.Kind(14, 5);
    }

    private Model.ItemDefinition Kind(int group, int number, int? slot = null)
    {
        if (!this._kinds.TryGetValue((group, number), out var result))
        {
            result = this.AddItem(group, 0, slot);
            (result.Number, result.Value, result.IsSellableToNpc) = ((short)number, 10, true);
            this._kinds.Add((group, number), result);
        }

        return result;
    }

    private async Task GiveAsync(BotPlayer bot, int slot, int group, int number, int amount, byte level = 0)
    {
        var item = ModelBuilder.Item(this.Kind(group, number), level);
        item.Durability = amount;
        Assert.That(await bot.Inventory!.AddItemAsync((byte)slot, item).ConfigureAwait(false), Is.True);
    }

    private Task GiveAmmunitionAsync(BotPlayer bot, int slot, int number, int amount)
    {
        this.Kind(4, number, number == 15 ? 0 : 1).IsAmmunition = true;
        return this.GiveAsync(bot, slot, 4, number, amount);
    }

    private async Task<BotPlayer> SpawnFullAsync()
    {
        this.AddKindsForStock();
        var bot = await this.SpawnAsync(50).ConfigureAwait(false);
        await this.GiveAsync(bot, Bag, 14, 1, 60).ConfigureAwait(false);
        await this.GiveAsync(bot, Bag + 1, 14, 5, 60).ConfigureAwait(false);
        return bot;
    }

    private Model.MiniGameDefinition AddEvent(MiniGameType type, byte level, int minimum, int maximum)
    {
        var result = new Model.MiniGameDefinition { Id = Guid.NewGuid(), Type = type, GameLevel = level, MinimumCharacterLevel = minimum, MaximumCharacterLevel = maximum };
        this.World.Configuration.MiniGameDefinitions.Add(result);
        return result;
    }

    private Task<NonPlayerCharacter> AddMerchantAsync(params (int Group, int Number, int Amount)[] offers) => this.AddMerchantAsync(this.World.FirstMap, offers);

    private async Task<NonPlayerCharacter> AddMerchantAsync(GameMap map, params (int Group, int Number, int Amount)[] offers)
    {
        var npc = await this.AddNpcAsync(NpcWindow.Merchant, map).ConfigureAwait(false);
        var store = new Model.ItemStorage { Id = Guid.NewGuid() };
        foreach (var (group, number, amount) in offers)
        {
            var item = ModelBuilder.Item(this.Kind(group, number));
            (item.ItemSlot, item.Durability) = ((byte)store.Items.Count, amount);
            store.Items.Add(item);
        }

        npc.Definition.MerchantStore = store;
        return npc;
    }

    private async Task<NonPlayerCharacter> AddBuffNpcAsync(int minimum, int maximum)
    {
        var npc = await this.AddNpcAsync(NpcWindow.NpcDialog).ConfigureAwait(false);
        var effect = new Model.MagicEffectDefinition { Id = Guid.NewGuid(), Number = 3, Duration = ModelBuilder.PowerUp(Stats.Level, 60).Boost };
        npc.Definition.Buffs.Add(new Model.Buff { Id = Guid.NewGuid(), MagicEffectDefinition = effect, MinimumLevel = minimum, MaximumLevel = maximum });
        return npc;
    }

    private async Task<NonPlayerCharacter> AddNpcAsync(NpcWindow window, GameMap? map = null)
    {
        map ??= this.World.FirstMap;
        var kind = new Model.MonsterDefinition { Id = Guid.NewGuid(), NpcWindow = window, Number = 7, Designation = "Helper", ObjectKind = NpcObjectKind.PassiveNpc };
        var area = new Model.MonsterSpawnArea { Id = Guid.NewGuid(), MonsterDefinition = kind, GameMap = map.Definition, X1 = 102, X2 = 102, Y1 = 100, Y2 = 100, Quantity = 1 };
        map.Definition.MonsterSpawns.Add(area);
        var result = new NonPlayerCharacter(area, kind, map);
        result.Position = new(102, 100);
        await map.AddAsync(result).ConfigureAwait(false);
        return result;
    }
}
