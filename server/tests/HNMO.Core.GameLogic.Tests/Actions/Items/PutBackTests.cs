// <copyright file="PutBackTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Items;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.Tests.Players;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests that nothing is doubled or lost when a trade or the work of an NPC ends in any way.</summary>
[TestFixture]
internal class PutBackTests : ActionTestBase
{
    private const byte Shop = 204;

    private Model.ItemDefinition _potion = null!;
    private ItemStorage _stored = null!;

    /// <summary>Makes a kind of item of which ten fit on a stack.</summary>
    [SetUp]
    public void SetUp()
    {
        this._potion = this.Kind();
        (this._potion.Durability, this._potion.IsTradable, this._potion.IsPersonalStoreSellable) = (10, true, true);
        this._stored = this.Player.SelectedCharacter!.Inventory!;
    }

    /// <summary>After stacking parts of the bag and the personal store in a trade, both have their amount back.</summary>
    /// <param name="isStoreFirst">Whether the item of the store is offered.</param>
    [Test]
    public async Task StackInATradeAsync([Values] bool isStoreFirst)
    {
        await this.AddAsync(Bag, this._potion, 8).ConfigureAwait(false);
        await this.AddAsync(Shop, this._potion, 5, this.Player.ShopStorage).ConfigureAwait(false);
        var partner = await this.TradeAsync().ConfigureAwait(false);
        await using var _ = partner.ConfigureAwait(false);
        if (isStoreFirst)
        {
            await this.MoveAsync(Storages.PersonalStore, Shop, Storages.Trade, 0).ConfigureAwait(false);
            await this.MoveAsync(Storages.Inventory, Bag, Storages.Trade, 0).ConfigureAwait(false);
        }
        else
        {
            await this.MoveAsync(Storages.Inventory, Bag, Storages.Trade, 0).ConfigureAwait(false);
            await this.MoveAsync(Storages.Trade, 0, Storages.PersonalStore, Shop).ConfigureAwait(false);
        }

        await new TradeCancelAction().CancelTradeAsync(this.Player).ConfigureAwait(false);
        Assert.That(this.Content(), Is.EqualTo("12:8 204:5"));
        Assert.That(this.Player.ShopStorage!.GetItem(Shop)?.Durability, Is.EqualTo(5));
    }

    /// <summary>An item of the personal store goes back there, also when it was put into the bag in between.</summary>
    /// <param name="end">What it was moved to last.</param>
    [Test]
    public async Task StoreItemInATradeAsync([Values(Storages.Trade, Storages.Inventory)] Storages end)
    {
        await this.AddAsync(Shop, this._potion, 5, this.Player.ShopStorage).ConfigureAwait(false);
        var partner = await this.TradeAsync().ConfigureAwait(false);
        await using var _ = partner.ConfigureAwait(false);
        await this.MoveAsync(Storages.PersonalStore, Shop, Storages.Trade, 0).ConfigureAwait(false);
        await this.MoveAsync(Storages.Trade, 0, end, 20).ConfigureAwait(false);
        await new TradeCancelAction().CancelTradeAsync(this.Player).ConfigureAwait(false);
        Assert.That(this.Content(), Is.EqualTo("204:5"));
        Assert.That((this.Player.ShopStorage!.GetItem(Shop)?.Durability, this.Player.Inventory!.GetItem(20)), Is.EqualTo(((double?)5, (Item?)null)));
    }

    /// <summary>What was left in the window of an NPC returns to its former inventory slot when the dialog closes.</summary>
    /// <param name="how">How the dialog ends.</param>
    /// <param name="expected">Where the item is.</param>
    [TestCase("leave", "30:5")]
    [TestCase("die", "30:5")]
    [TestCase("close", "30:5")]
    public async Task LeftItemAsync(string how, string expected)
    {
        await this.LeaveInWindowAsync().ConfigureAwait(false);
        await this.TalkAsync(NpcWindow.ChaosMachine).ConfigureAwait(false);
        Assert.That(this.Player.TemporaryStorage!.Items, Is.Empty);
        Assert.That(this.Content(), Is.EqualTo("30:5"));
        await this.EndAsync(how).ConfigureAwait(false);
        Assert.That(this.Content(), Is.EqualTo(expected));
    }

    /// <summary>After closing returns the left item to its former slot, reopening and stacking behaves normally.</summary>
    /// <param name="isFromBag">Whether the item of the bag is put on the other one.</param>
    /// <param name="how">How the dialog ends.</param>
    [Test]
    public async Task StackOnLeftItemAsync([Values] bool isFromBag, [Values("leave", "die", "close")] string how)
    {
        await this.LeaveInWindowAsync().ConfigureAwait(false);
        await this.AddAsync(20, this._potion, 8).ConfigureAwait(false);
        await this.TalkAsync(NpcWindow.ChaosMachine).ConfigureAwait(false);
        await this.MoveAsync(Storages.Inventory, 30, Storages.ChaosMachine, 0).ConfigureAwait(false);
        await (isFromBag
            ? this.MoveAsync(Storages.Inventory, 20, Storages.ChaosMachine, 0)
            : this.MoveAsync(Storages.ChaosMachine, 0, Storages.Inventory, 20)).ConfigureAwait(false);
        await this.EndAsync(how).ConfigureAwait(false);
        Assert.That(this.Content(), Is.EqualTo((how, isFromBag) switch
        {
            ("close", true) => "20:3 30:10",
            ("close", false) => "20:10 30:3",
            _ => "20:8 30:5",
        }));
    }

    /// <summary>Whatever is moved, everything is still there in the end, and once.</summary>
    /// <param name="seed">Selects the moves.</param>
    [Test]
    public async Task AnyMovesAsync([Range(1, 40)] int seed)
    {
        var random = new Random(seed);
        var isTrade = seed % 2 == 0;
        var (thing, amounts) = (this.Kind(), new List<double>());
        (thing.IsTradable, thing.IsPersonalStoreSellable) = (true, true);
        foreach (var slot in Enumerable.Range(Bag, 6).Concat(Enumerable.Range(Shop, 4)))
        {
            var isPotion = random.Next(4) > 0;
            amounts.Add(isPotion ? random.Next(1, 11) : 1);
            await this.AddAsync((byte)slot, isPotion ? this._potion : thing, amounts[^1], slot < Shop ? this.Player.Inventory : this.Player.ShopStorage).ConfigureAwait(false);
        }

        if (!isTrade)
        {
            await this.TalkAsync(NpcWindow.ChaosMachine).ConfigureAwait(false);
            await MoveAnythingAsync(5).ConfigureAwait(false);
            await new CloseNpcDialogAction().CloseNpcDialogAsync(this.Player).ConfigureAwait(false);
            await this.TalkAsync(NpcWindow.ChaosMachine).ConfigureAwait(false);
        }

        var partner = isTrade ? await this.TradeAsync().ConfigureAwait(false) : null;
        await MoveAnythingAsync(30).ConfigureAwait(false);
        switch (random.Next(3))
        {
            case 0 when isTrade:
                await new TradeCancelAction().CancelTradeAsync(this.Player).ConfigureAwait(false);
                break;
            case 0:
                await this.EndAsync("close").ConfigureAwait(false);
                break;
            case 1:
                await this.EndAsync("die").ConfigureAwait(false);
                break;
            default:
                await this.EndAsync("leave").ConfigureAwait(false);
                break;
        }

        await (partner?.DisposeAsync() ?? default).ConfigureAwait(false);
        var items = this._stored.Items.ToList();
        Assert.That((items.Where(x => x.Definition == this._potion).Sum(x => x.Durability) + items.Count(x => x.Definition == thing), items.Distinct().Count()), Is.EqualTo((amounts.Sum(), items.Count)));
        Assert.That(items.Select(x => x.ItemSlot), Is.Unique);

        async Task MoveAnythingAsync(int count)
        {
            var other = isTrade ? Storages.Trade : Storages.ChaosMachine;
            for (var i = 0; i < count; i++)
            {
                var (from, fromSlot) = Any();
                var (to, toSlot) = Any();
                await this.MoveAsync(from, fromSlot, to, toSlot).ConfigureAwait(false);
            }

            (Storages Storage, byte Slot) Any() => random.Next(4) switch
            {
                0 => (Storages.Inventory, (byte)(Bag + random.Next(8))),
                1 => (Storages.PersonalStore, (byte)(Shop + random.Next(6))),
                _ => (other, (byte)random.Next(5)),
            };
        }
    }

    /// <summary>Money which the party gives during a dialog isn't lost.</summary>
    /// <param name="how">How the dialog ends.</param>
    [Test]
    public async Task PartyMoneyAsync([Values("leave", "die", "close")] string how)
    {
        var (other, _) = await this.EnterAsync("P").ConfigureAwait(false);
        await using var end = other.ConfigureAwait(false);
        this.World.PartyManager.CreateParty(this.Player, other);
        await this.TalkAsync(NpcWindow.ChaosMachine).ConfigureAwait(false);
        var drop = new DroppedMoney(100, new(100, 100), this.World.FirstMap, TimeSpan.FromHours(1), null, this.World.Clock) { Shares = [new(this.Player, 1), new(other, 1)] };
        await this.World.FirstMap.AddAsync(drop).ConfigureAwait(false);
        await new PickupItemAction().PickupItemAsync(other, drop.Id).ConfigureAwait(false);
        await this.EndAsync(how).ConfigureAwait(false);
        Assert.That(this._stored.Money, Is.EqualTo(550));
    }

    /// <summary>What the pet trainer has repaired stays repaired and paid.</summary>
    /// <param name="how">How the dialog ends.</param>
    [Test]
    public async Task RepairAsync([Values("leave", "die", "close")] string how)
    {
        var kind = this.Kind(0);
        (kind.DropLevel, kind.Durability, kind.IsRepairable) = (20, 50, true);
        var item = await this.AddAsync(0, kind, 25).ConfigureAwait(false);
        await this.TalkAsync(NpcWindow.PetTrainer).ConfigureAwait(false);
        await new ItemRepairAction().RepairItemAsync(this.Player, 0).ConfigureAwait(false);
        await this.EndAsync(how).ConfigureAwait(false);
        Assert.That((item.Durability, this._stored.Money), Is.EqualTo((50.0, 240)));
    }

    private string Content() => string.Join(' ', this._stored.Items.OrderBy(x => x.ItemSlot).Select(x => $"{x.ItemSlot}:{x.Durability}"));

    private Task MoveAsync(Storages from, byte slot, Storages to, byte toSlot) => new MoveItemAction().MoveItemAsync(this.Player, slot, from, toSlot, to).AsTask();

    private async Task<Player> TradeAsync()
    {
        var (partner, _) = await this.EnterAsync("P").ConfigureAwait(false);
        await new TradeRequestAction().RequestTradeAsync(this.Player, partner).ConfigureAwait(false);
        await new TradeAcceptAction().HandleTradeAcceptAsync(partner, true).ConfigureAwait(false);
        Assert.That(this.Player.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
        return partner;
    }

    private async Task LeaveInWindowAsync()
    {
        await this.AddAsync(30, this._potion, 5).ConfigureAwait(false);
        await this.TalkAsync(NpcWindow.ChaosMachine).ConfigureAwait(false);
        await this.MoveAsync(Storages.Inventory, 30, Storages.ChaosMachine, 0).ConfigureAwait(false);
        await new CloseNpcDialogAction().CloseNpcDialogAsync(this.Player).ConfigureAwait(false);
        Assert.That(this.Player.TemporaryStorage!.Items, Is.Empty);
        Assert.That(this.Content(), Is.EqualTo("30:5"));
    }

    private async Task EndAsync(string how)
    {
        switch (how)
        {
            case "close":
                await new CloseNpcDialogAction().CloseNpcDialogAsync(this.Player).ConfigureAwait(false);
                break;
            case "die":
                await this.KillAsync().ConfigureAwait(false);
                Assert.That(() => this.Player.BackupInventory, Is.Null.After(2000, 5));
                break;
        }

        await this.Player.RemoveFromGameAsync().ConfigureAwait(false);
    }
}
