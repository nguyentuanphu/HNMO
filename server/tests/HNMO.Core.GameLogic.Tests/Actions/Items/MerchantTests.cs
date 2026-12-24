// <copyright file="MerchantTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Items;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests what players buy from merchants, sell to them and let them repair.</summary>
[TestFixture]
internal class MerchantTests : ActionTestBase
{
    private const string TooPoor = "BlueNormal: You don't have enough Zen for the repair.";

    /// <summary>Whoever buys pays the price and gets an item of its own. NPC-BUY-TAX-001 with and without the tax.</summary>
    /// <param name="percent">The tax; -1 if nobody owns the castle.</param>
    /// <param name="money">The money which is left.</param>
    /// <param name="tribute">What the owner of the castle gets.</param>
    [TestCase(3, 6807, 93)]
    [TestCase(-1, 6900, 0)]
    [TestCase(0, 6900, 0)]
    [TestCase(1, 6869, 31)]
    [TestCase(50, 6807, 93)]
    public async Task BuyAsync(int percent, int money, long tribute)
    {
        var received = 0L;
        this.World.CastleSiegeTaxes = new CastleSiegeTaxProvider(x => x == this.Player && percent >= 0 ? new(percent, 99, tax => received += tax) : null);
        this.Money = 10_000;
        var offer = await this.OpenStoreAsync().ConfigureAwait(false);
        await this.BuyAsync(5).ConfigureAwait(false);
        var bought = this.Player.Inventory!.Items.Single();
        Assert.That((this.Player.Money, received, bought.ItemSlot, bought.Definition, bought.Durability), Is.EqualTo((money, tribute, Bag, offer.Definition, 50.0)));
        Assert.That(bought, Is.Not.SameAs(offer));
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { $"money {money}", $"bought {Bag} x50" }));
    }

    /// <summary>A plug-in is asked before somebody buys, and told afterwards.</summary>
    /// <param name="isPrevented">Whether it says no.</param>
    [Test]
    public async Task PlugInsAsync([Values] bool isPrevented)
    {
        var events = ItemEventRecorder.Register(this.World.PlugInManager);
        (events.IsPreventing, events.Price) = (isPrevented, 3200);
        this.Money = 10_000;
        await this.OpenStoreAsync().ConfigureAwait(false);
        var npc = this.Player.OpenedNpc!.Definition.Number;
        await this.BuyAsync(6).ConfigureAwait(false);
        this.Views.TakeLog();
        await this.BuyAsync(5).ConfigureAwait(false);
        var name = this.Player.Name;
        string[] expected = [$"{name} buys 5 from {npc} with 10000", $"{name} bought {Bag} like 5 from {npc} with 6800 left", $"{name} paid 3200 for {Bag}"];
        Assert.That(events.Log, Is.EqualTo(isPrevented ? expected[..1] : expected));
        Assert.That((this.Player.Money, this.Player.Inventory!.Items.Count), Is.EqualTo(isPrevented ? (10_000, 0) : (6800, 1)));
        Assert.That(this.Views.TakeLog(), Has.Length.EqualTo(isPrevented ? 1 : 2));
    }

    /// <summary>A plug-in can give something else, for the usual price or its own. Something which doesn't fit isn't bought.</summary>
    /// <param name="price">The own price.</param>
    /// <param name="width">How wide the other item is.</param>
    /// <param name="money">What the player has afterwards.</param>
    /// <returns>The task.</returns>
    [TestCase(null, 1, 6900)]
    [TestCase(1, 8, 9999)]
    [TestCase(1, 9, 10_000)]
    public async Task ReplacementAsync(int? price, int width, int money)
    {
        var kind = this.Equipment();
        kind.Width = (byte)width;
        var other = ModelBuilder.Item(kind);
        other.Durability = 7;
        var events = ItemEventRecorder.Register(this.World.PlugInManager);
        (events.Price, events.Replacement) = (price, other);
        this.Money = 10_000;
        await this.OpenStoreAsync().ConfigureAwait(false);
        await this.BuyAsync(5).ConfigureAwait(false);
        var isBought = width < 9;
        Assert.That(this.Player.Money, Is.EqualTo(money));
        Assert.That(this.Player.Inventory!.Items.Select(x => (x.Definition, x.Durability)), Is.EqualTo(isBought ? [(other.Definition, 7d)] : Array.Empty<(ItemDefinition?, double)>()));
        Assert.That(this.Player.Inventory.Items, Has.None.SameAs(other));
        Assert.That(this.Views.TakeLog(), Is.EqualTo(isBought ? [$"money {money}", $"bought {Bag} x7"] : new[] { "not bought", $"BlueNormal: {PlayerMessage.InventoryFull}" }));
    }

    /// <summary>The tax on the work on items is another one.</summary>
    [Test]
    public async Task ChaosTaxAsync()
    {
        var received = 0L;
        var taxes = new CastleSiegeTaxProvider(_ => new(1, 2, tax => received += tax));
        await this.TalkAsync(NpcWindow.ChaosMachine).ConfigureAwait(false);
        Assert.That(await taxes.TryPayChaosCostAsync(this.Player, 490).ConfigureAwait(false), Is.True);
        Assert.That((this.Player.Money, received), Is.EqualTo((1, 9L)));
        Assert.That(await taxes.TryPayChaosCostAsync(this.Player, 2).ConfigureAwait(false), Is.False);
        Assert.That(await taxes.TryPayStoreCostAsync(this.Player, -5).ConfigureAwait(false), Is.False);
        Assert.That(await taxes.TryPayStoreCostAsync(this.Player, 1L << 32).ConfigureAwait(false), Is.False);
        this.Money = int.MaxValue;
        Assert.That(await taxes.TryPayStoreCostAsync(this.Player, 1L << 32).ConfigureAwait(false), Is.False);
        Assert.That(await taxes.TryPayStoreCostAsync(this.Player, int.MaxValue).ConfigureAwait(false), Is.False);
        Assert.That((this.Player.Money, received), Is.EqualTo((int.MaxValue, 9L)));
    }

    /// <summary>Nothing is bought or paid if something is missing. The player learns why.</summary>
    /// <param name="reason">What is missing.</param>
    [Test]
    public async Task NotBoughtAsync([Values("money", "space", "item", "price", "dialog", "other dialog", "dead", "outlaw")] string reason)
    {
        this.Money = reason == "money" ? 3099 : 3100;
        var offer = await this.OpenStoreAsync(reason == "other dialog" ? NpcWindow.VaultStorage : NpcWindow.Merchant).ConfigureAwait(false);
        string? message = null;
        switch (reason)
        {
            case "money":
                message = PlayerMessage.NotEnoughMoney;
                break;
            case "space":
                (offer.Definition!.Width, offer.Definition.Height) = (9, 1);
                message = PlayerMessage.InventoryFull;
                break;
            case "price":
                offer.Definition!.PriceDefinition = new Model.ItemPriceDefinition { Id = Guid.NewGuid(), BasePriceFormula = "Level", Modifiers = ItemPriceModifiers.All };
                break;
            case "dialog":
                await new CloseNpcDialogAction().CloseNpcDialogAsync(this.Player).ConfigureAwait(false);
                break;
            case "dead":
                await this.KillAsync().ConfigureAwait(false);
                break;
            case "outlaw":
                this.Player.SelectedCharacter!.State = HeroState.PlayerKiller1stStage;
                break;
        }

        this.Views.TakeLog();
        var money = this.Player.Money;
        await this.BuyAsync((byte)(reason == "item" ? 6 : 5)).ConfigureAwait(false);
        Assert.That((this.Player.Money, this.Player.Inventory!.Items.Count), Is.EqualTo((money, 0)));
        Assert.That(this.Views.TakeLog(), Is.EqualTo(message is null ? new[] { "not bought" } : ["not bought", $"BlueNormal: {message}"]));
    }

    /// <summary>NPC-OUTLAW-001: somebody who is only warned can still buy.</summary>
    [Test]
    public async Task WarnedPlayerAsync()
    {
        this.Money = 3100;
        this.Player.SelectedCharacter!.State = HeroState.PlayerKillWarning;
        await this.OpenStoreAsync().ConfigureAwait(false);
        await this.BuyAsync(5).ConfigureAwait(false);
        Assert.That((this.Player.Money, this.Player.Inventory!.Items.Count), Is.EqualTo((0, 1)));
    }

    /// <summary>NPC-PRICE-SELL-REPAIR-001: a merchant pays a third, and less for a damaged item.</summary>
    /// <param name="durability">The durability.</param>
    /// <param name="price">What it pays.</param>
    [TestCase(50, 1000)]
    [TestCase(25, 720)]
    public async Task SellAsync(int durability, int price)
    {
        var plugIn = new SoldPlugIn();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IItemSoldToMerchantPlugIn>(plugIn);
        this.World.Configuration.MaximumInventoryMoney = 500 + price;
        var kind = this.Equipment();
        await this.AddAsync(Bag, kind, durability).ConfigureAwait(false);
        var npc = await this.TalkToMerchantAsync().ConfigureAwait(false);
        Assert.That(await new SellItemToNpcAction().SellItemAsync(this.Player, Bag).ConfigureAwait(false), Is.True);
        Assert.That((this.Player.Money, this.Player.Inventory!.Items.Count), Is.EqualTo((500 + price, 0)));
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { $"money {500 + price}", "sold True" }));
        Assert.That(plugIn.Sales, Is.EqualTo(new[] { ((ItemDefinition?)kind, (double)durability, npc) }));
    }

    /// <summary>A sold item is deleted for good.</summary>
    [Test]
    public async Task SoldItemIsDeletedAsync()
    {
        var provider = await this.ReplacePlayerAsync().ConfigureAwait(false);
        this.World.Configuration.MaximumInventoryMoney = 10_000;
        await this.AddAsync(Bag, this.Equipment(), 50).ConfigureAwait(false);
        await this.TalkToMerchantAsync().ConfigureAwait(false);
        provider.Log.Clear();
        await new SellItemToNpcAction().SellItemAsync(this.Player, Bag).ConfigureAwait(false);
        Assert.That(provider.Log, Is.EqualTo(new[] { nameof(IContext.DeleteAsync) }));
    }

    /// <summary>An item whose value was set below zero is sold for nothing.</summary>
    [Test]
    public async Task ValueBelowZeroAsync()
    {
        var kind = this.Equipment();
        (kind.Value, kind.DropLevel) = (-500, 0);
        await this.AddAsync(Bag, kind, 50).ConfigureAwait(false);
        await this.TalkToMerchantAsync().ConfigureAwait(false);
        await new SellItemToNpcAction().SellItemAsync(this.Player, Bag).ConfigureAwait(false);
        Assert.That(this.Player.Money, Is.GreaterThanOrEqualTo(500));
    }

    /// <summary>What can't be sold stays.</summary>
    /// <param name="reason">The reason.</param>
    [Test]
    public async Task NotSoldAsync([Values("worn", "pentagram", "empty", "unsellable", "bound", "locked", "maximum", "dialog", "other dialog", "dead", "outlaw", "price")] string reason)
    {
        this.World.Configuration.MaximumInventoryMoney = reason == "maximum" ? 1499 : 1500;
        var kind = this.Equipment(reason == "pentagram" ? EquipmentSlots.PentagramSlot : (byte)0);
        var slot = reason switch
        {
            "worn" => (byte)0,
            "pentagram" => EquipmentSlots.PentagramSlot,
            _ => Bag,
        };
        var item = await this.AddAsync(slot, kind, 50).ConfigureAwait(false);
        if (reason != "dialog")
        {
            await this.TalkToMerchantAsync(reason == "other dialog" ? NpcWindow.VaultStorage : NpcWindow.Merchant).ConfigureAwait(false);
        }

        string? message = null;
        switch (reason)
        {
            case "unsellable":
                kind.IsSellableToNpc = false;
                message = PlayerMessage.ItemCannotBeSoldToNpc;
                break;
            case "bound":
                this.Restrictions.Bound.Add(item);
                message = PlayerMessage.ItemCannotBeSoldToNpc;
                break;
            case "locked":
                this.Restrictions.Locked.Add(RestrictedAction.Sell);
                message = "locked";
                break;
            case "price":
                kind.PriceDefinition = new Model.ItemPriceDefinition { Id = Guid.NewGuid(), BasePriceFormula = "Level", Modifiers = ItemPriceModifiers.All };
                break;
            case "dead":
                await this.KillAsync().ConfigureAwait(false);
                break;
            case "outlaw":
                this.Player.SelectedCharacter!.State = HeroState.PlayerKiller2ndStage;
                break;
        }

        this.Views.TakeLog();
        Assert.That(await new SellItemToNpcAction().SellItemAsync(this.Player, reason == "empty" ? (byte)(Bag + 1) : slot).ConfigureAwait(false), Is.False);
        Assert.That((this.Player.Money, this.Player.Inventory!.GetItem(slot)), Is.EqualTo((500, (Item)item)));
        Assert.That(this.Views.TakeLog(), Is.EqualTo(message is null ? new[] { "sold False" } : ["sold False", $"BlueNormal: {message}"]));
    }

    /// <summary>NPC-PRICE-SELL-REPAIR-001: a merchant repairs for less money than the player pays for doing it on its own.</summary>
    /// <param name="window">The window of the NPC, or none.</param>
    /// <param name="price">The price.</param>
    [TestCase(null, 660)]
    [TestCase(NpcWindow.Merchant, 260)]
    [TestCase(NpcWindow.Merchant1, 260)]
    [TestCase(NpcWindow.PetTrainer, 260)]
    public async Task RepairAsync(NpcWindow? window, int price)
    {
        this.Money = price;
        var item = await this.AddAsync(0, this.Equipment(), 25).ConfigureAwait(false);
        if (window is not null)
        {
            await this.TalkToMerchantAsync(window.Value).ConfigureAwait(false);
        }

        await new ItemRepairAction().RepairItemAsync(this.Player, 0).ConfigureAwait(false);
        Assert.That((item.Durability, this.Player.Money), Is.EqualTo((50.0, 0)));
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "money 0", "durability 50" }));

        await new ItemRepairAction().RepairItemAsync(this.Player, 0).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { $"BlueNormal: {PlayerMessage.NoItemToRepair}" }));
    }

    /// <summary>A broken item has its effect again.</summary>
    [Test]
    public async Task RepairBrokenAsync()
    {
        this.Money = 10_000;
        var kind = this.Equipment();
        kind.BasePowerUpAttributes.Add(new Model.ItemBasePowerUpDefinition { Id = Guid.NewGuid(), TargetAttribute = HNMO.GameLogic.Attributes.Stats.DefenseBase, BaseValue = 30 });
        await this.AddAsync(0, kind, 0).ConfigureAwait(false);
        var broken = this.Player.Attributes![HNMO.GameLogic.Attributes.Stats.DefenseBase];
        await new ItemRepairAction().RepairItemAsync(this.Player, 0).ConfigureAwait(false);
        Assert.That(this.Player.Attributes[HNMO.GameLogic.Attributes.Stats.DefenseBase] - broken, Is.EqualTo(30));
    }

    /// <summary>Not everything can be repaired by everybody.</summary>
    /// <param name="reason">Why it can't.</param>
    [Test]
    public async Task NotRepairedAsync([Values("money", "unrepairable", "amount", "ammunition", "pet", "pet at a merchant", "outlaw", "vault", "dead", "asked", "empty")] string reason)
    {
        this.Money = reason == "money" ? 659 : 660;
        var kind = reason == "amount" ? this.Kind() : this.Equipment();
        (kind.IsRepairable, kind.IsAmmunition) = (reason != "unrepairable", reason == "ammunition");
        kind.PetExperienceFormula = reason.StartsWith("pet", StringComparison.Ordinal) ? "level" : null;
        var item = await this.AddAsync(Bag, kind, 25).ConfigureAwait(false);
        var window = reason switch
        {
            "pet at a merchant" or "outlaw" => NpcWindow.Merchant,
            "vault" => NpcWindow.VaultStorage,
            _ => NpcWindow.Undefined,
        };
        if (window != NpcWindow.Undefined)
        {
            await this.TalkToMerchantAsync(window).ConfigureAwait(false);
        }

        if (reason == "outlaw")
        {
            this.Player.SelectedCharacter!.State = HeroState.PlayerKiller1stStage;
        }
        else if (reason == "dead")
        {
            await this.KillAsync().ConfigureAwait(false);
        }

        else if (reason == "asked")
        {
            await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.PartyRequest).ConfigureAwait(false);
        }

        this.Views.TakeLog();
        var money = this.Player.Money;
        await new ItemRepairAction().RepairItemAsync(this.Player, (byte)(reason == "empty" ? Bag + 1 : Bag)).ConfigureAwait(false);
        Assert.That((item.Durability, this.Player.Money), Is.EqualTo((25.0, money)));
        Assert.That(this.Views.TakeLog(), Is.EqualTo(reason switch
        {
            "money" => new[] { TooPoor },
            "outlaw" => [$"BlueNormal: {PlayerMessage.PlayerKillersCantUseNpcShops}"],
            "vault" or "dead" or "asked" or "empty" => [],
            _ => [$"BlueNormal: {PlayerMessage.ItemCannotBeRepaired}"],
        }));
    }

    /// <summary>An outlaw can repair its items on its own.</summary>
    [Test]
    public async Task OutlawRepairsAsync()
    {
        this.Money = 660;
        this.Player.SelectedCharacter!.State = HeroState.PlayerKiller2ndStage;
        var item = await this.AddAsync(Bag, this.Equipment(), 25).ConfigureAwait(false);
        await new ItemRepairAction().RepairItemAsync(this.Player, Bag).ConfigureAwait(false);
        Assert.That((item.Durability, this.Player.Money), Is.EqualTo((50.0, 0)));
    }

    /// <summary>All worn items are repaired, but the pet only by its trainer.</summary>
    /// <param name="isTrainer">Whether the trainer does it.</param>
    /// <param name="money">The money, which can be too little for all.</param>
    /// <param name="isTold">Whether the player is told that it isn't enough.</param>
    [TestCase(false, 520, false)]
    [TestCase(false, 519, true)]
    [TestCase(true, 100_000, false)]
    public async Task RepairAllAsync(bool isTrainer, int money, bool isTold)
    {
        this.Money = money;
        var items = new List<Item>();
        foreach (var slot in new byte[] { 0, 3, EquipmentSlots.PetSlot, Bag })
        {
            var kind = this.Equipment(slot == Bag ? (byte)0 : slot);
            kind.PetExperienceFormula = slot == EquipmentSlots.PetSlot ? "level" : null;
            items.Add(await this.AddAsync(slot, kind, 25).ConfigureAwait(false));
        }

        await this.TalkToMerchantAsync(isTrainer ? NpcWindow.PetTrainer : NpcWindow.Merchant).ConfigureAwait(false);
        await new ItemRepairAction().RepairAllItemsAsync(this.Player).ConfigureAwait(false);
        Assert.That(items.Select(x => x.Durability), Is.EqualTo(new double[] { 50, isTold ? 25 : 50, isTrainer ? 255 : 25, 25 }));
        Assert.That(this.Views.TakeLog().Contains(TooPoor), Is.EqualTo(isTold));
        Assert.That(this.Player.Money, isTrainer ? Is.LessThan(money - 520) : Is.EqualTo(isTold ? money - 260 : 0));
    }

    /// <summary>The player is told if nothing is damaged.</summary>
    [Test]
    public async Task NothingToRepairAsync()
    {
        await this.AddAsync(0, this.Equipment(), 50).ConfigureAwait(false);
        await new ItemRepairAction().RepairAllItemsAsync(this.Player).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { $"BlueNormal: {PlayerMessage.NoItemToRepair}" }));
        Assert.That(this.Player.Money, Is.EqualTo(500));
    }

    private Model.ItemDefinition Equipment(byte slot = 0)
    {
        var result = this.Kind(slot);
        (result.DropLevel, result.Durability, result.IsRepairable, result.IsSellableToNpc) = (20, 50, true, true);
        return result;
    }

    private async Task<Item> OpenStoreAsync(NpcWindow window = NpcWindow.Merchant)
    {
        var offer = ModelBuilder.Item(this.Equipment());
        (offer.ItemSlot, offer.Durability) = (5, 50);
        await this.TalkToMerchantAsync(window, offer).ConfigureAwait(false);
        return offer;
    }

    private async Task<NonPlayerCharacter> TalkToMerchantAsync(NpcWindow window = NpcWindow.Merchant, params Item[] offers)
    {
        var npc = this.Npc(window);
        npc.Definition.MerchantStore = new Model.ItemStorage { Id = Guid.NewGuid() };
        offers.ToList().ForEach(npc.Definition.MerchantStore.Items.Add);
        await new TalkNpcAction().TalkToNpcAsync(this.Player, npc).ConfigureAwait(false);
        Assert.That(this.Player.OpenedNpc, Is.SameAs(npc));
        this.Views.TakeLog();
        return npc;
    }

    private async Task BuyAsync(byte slot) => await new BuyNpcItemAction().BuyItemAsync(this.Player, slot).ConfigureAwait(false);

    [Guid("B5B2E2A2-7E3C-4C39-9C0A-6B0E6B5B8D11")]
    private sealed class SoldPlugIn : IItemSoldToMerchantPlugIn
    {
        public List<(ItemDefinition? Definition, double Durability, NonPlayerCharacter Merchant)> Sales { get; } = [];

        public ValueTask ItemSoldAsync(Player player, Item item, NonPlayerCharacter merchant)
        {
            this.Sales.Add((item.Definition, item.Durability, merchant));
            return default;
        }
    }
}
