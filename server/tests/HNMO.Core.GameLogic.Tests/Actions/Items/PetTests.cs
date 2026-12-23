// <copyright file="PetTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Items;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Pet;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerActions.Trade;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for asking for a pet and for giving orders to it.</summary>
[TestFixture]
internal sealed class PetTests : ActionTestBase
{
    private readonly PetInfoRequestAction _info = new();
    private readonly SetPetBehaviourRequestAction _order = new();

    /// <summary>The own inventory and an open vault are looked up.</summary>
    /// <param name="location">Where the client sees the pet.</param>
    /// <param name="isShown">Whether there is one.</param>
    [TestCase(PetStorageLocation.Inventory, true)]
    [TestCase(PetStorageLocation.InventoryPetSlot, true)]
    [TestCase(PetStorageLocation.Vault, false)]
    [TestCase(PetStorageLocation.TradeOwn, false)]
    [TestCase(PetStorageLocation.TradeOther, false)]
    [TestCase(PetStorageLocation.Crafting, false)]
    [TestCase(PetStorageLocation.PersonalShop, false)]
    [TestCase(PetStorageLocation.NpcShop, false)]
    [TestCase((PetStorageLocation)99, false)]
    public async Task InventoryAsync(PetStorageLocation location, bool isShown)
    {
        (await this.AddAsync(20, this.Pet(8)).ConfigureAwait(false)).Level = 7;
        await this._info.RequestPetInfoAsync(this.Player, 20, location).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(isShown ? [$"pet 20 +7 {location}"] : Array.Empty<string>()));
    }

    /// <summary>Other items and empty slots say nothing.</summary>
    [Test]
    public async Task OtherItemAsync()
    {
        await this.AddAsync(20).ConfigureAwait(false);
        await this._info.RequestPetInfoAsync(this.Player, 20, PetStorageLocation.Inventory).ConfigureAwait(false);
        await this._info.RequestPetInfoAsync(this.Player, 21, PetStorageLocation.Inventory).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.Empty);
    }

    /// <summary>The windows of NPCs are looked up while they are open.</summary>
    /// <param name="window">The window.</param>
    /// <param name="location">Where the client sees the pet.</param>
    [TestCase(NpcWindow.VaultStorage, PetStorageLocation.Vault)]
    [TestCase(NpcWindow.ChaosMachine, PetStorageLocation.Crafting)]
    public async Task WindowAsync(NpcWindow window, PetStorageLocation location)
    {
        await this.TalkAsync(window).ConfigureAwait(false);
        await this.AddAsync(3, this.Pet(8), storage: window == NpcWindow.VaultStorage ? this.Player.Vault : this.Player.TemporaryStorage).ConfigureAwait(false);
        await this._info.RequestPetInfoAsync(this.Player, 3, location).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { $"pet 3 +0 {location}" }));
        await new CloseNpcDialogAction().CloseNpcDialogAsync(this.Player).ConfigureAwait(false);
        this.Views.TakeLog();
        await this._info.RequestPetInfoAsync(this.Player, 3, location).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.Empty);
    }

    /// <summary>The goods of a merchant are looked up by their slot.</summary>
    [Test]
    public async Task MerchantAsync()
    {
        var npc = this.Npc(NpcWindow.Merchant);
        var offer = new Model.Item { Id = Guid.NewGuid(), Definition = this.Pet(8), ItemSlot = 5, Level = 2 };
        npc.Definition.MerchantStore = new Model.ItemStorage { Id = Guid.NewGuid() };
        npc.Definition.MerchantStore.Items.Add(offer);
        await new TalkNpcAction().TalkToNpcAsync(this.Player, npc).ConfigureAwait(false);
        this.Views.TakeLog();
        await this._info.RequestPetInfoAsync(this.Player, 5, PetStorageLocation.NpcShop).ConfigureAwait(false);
        await this._info.RequestPetInfoAsync(this.Player, 0, PetStorageLocation.NpcShop).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "pet 5 +2 NpcShop" }));
    }

    /// <summary>In a trade, both sides are looked up.</summary>
    [Test]
    public async Task TradeAsync()
    {
        var (partner, _) = await this.EnterAsync("B").ConfigureAwait(false);
        await using var gone = partner.ConfigureAwait(false);
        await new TradeRequestAction().RequestTradeAsync(this.Player, partner).ConfigureAwait(false);
        await new TradeAcceptAction().HandleTradeAcceptAsync(partner, true).ConfigureAwait(false);
        await this.AddAsync(1, this.Pet(8), storage: this.Player.TemporaryStorage).ConfigureAwait(false);
        await this.AddAsync(2, this.Pet(1), storage: partner.TemporaryStorage).ConfigureAwait(false);
        await this._info.RequestPetInfoAsync(this.Player, 1, PetStorageLocation.TradeOwn).ConfigureAwait(false);
        await this._info.RequestPetInfoAsync(this.Player, 2, PetStorageLocation.TradeOther).ConfigureAwait(false);
        await this._info.RequestPetInfoAsync(this.Player, 1, PetStorageLocation.TradeOther).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "pet 1 +0 TradeOwn", "pet 2 +0 TradeOther" }));
    }

    /// <summary>The own store counts, until the player looks at another one.</summary>
    [Test]
    public async Task StoreAsync()
    {
        var (seller, _) = await this.EnterAsync("B").ConfigureAwait(false);
        await using var gone = seller.ConfigureAwait(false);
        seller.Attributes!.AddElement(new HNMO.AttributeSystem.SimpleElement(6, HNMO.AttributeSystem.AggregateType.AddRaw), HNMO.GameLogic.Attributes.Stats.Level);
        (await this.AddAsync(204, this.Pet(8), storage: this.Player.ShopStorage).ConfigureAwait(false)).Level = 1;
        var offer = await this.AddAsync(204, this.Pet(8), storage: seller.ShopStorage).ConfigureAwait(false);
        (offer.Level, offer.StorePrice) = (2, 10);
        await this._info.RequestPetInfoAsync(this.Player, 204, PetStorageLocation.PersonalShop).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "pet 204 +1 PersonalShop" }));
        await new OpenStoreAction().OpenStoreAsync(seller, "x").ConfigureAwait(false);
        await new StoreItemListRequestAction().RequestStoreItemListAsync(this.Player, seller).ConfigureAwait(false);
        this.Views.TakeLog();
        await this._info.RequestPetInfoAsync(this.Player, 204, PetStorageLocation.PersonalShop).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "pet 204 +2 PersonalShop" }));
    }

    /// <summary>Orders go to the pet in the right hand, with the target which the player sees.</summary>
    /// <param name="behaviour">The order.</param>
    /// <param name="hasTarget">Whether the target exists.</param>
    /// <param name="isDone">Whether the pet gets the order.</param>
    [TestCase(PetBehaviour.Idle, false, true)]
    [TestCase(PetBehaviour.AttackRandom, false, true)]
    [TestCase(PetBehaviour.AttackWithOwner, false, true)]
    [TestCase(PetBehaviour.AttackTarget, true, true)]
    [TestCase(PetBehaviour.AttackTarget, false, false)]
    [TestCase((PetBehaviour)4, true, false)]
    public async Task OrderAsync(PetBehaviour behaviour, bool hasTarget, bool isDone)
    {
        await this.AddAsync(1, this.Pet(1)).ConfigureAwait(false);
        var manager = new Manager();
        this.Player.PetCommandManager = manager;
        var (target, _) = await this.EnterAsync("B").ConfigureAwait(false);
        await using var gone = target.ConfigureAwait(false);
        await this._order.RequestChangeAsync(this.Player, hasTarget ? target.Id : (ushort)4711, behaviour).ConfigureAwait(false);
        Assert.That(manager.Orders, Is.EqualTo(isDone ? [(behaviour, hasTarget ? target : null)] : Array.Empty<(PetBehaviour, IAttackable?)>()));
    }

    /// <summary>Without a living player with a pet in the right hand nothing happens.</summary>
    /// <param name="slot">Where the pet is.</param>
    /// <param name="isPet">Whether it's a pet.</param>
    /// <param name="isAlive">Whether the player is alive.</param>
    /// <param name="count">The orders which the pet gets.</param>
    [TestCase(1, true, true, 1)]
    [TestCase(20, true, true, 0)]
    [TestCase(1, false, true, 0)]
    [TestCase(1, true, false, 0)]
    public async Task NoPetAsync(byte slot, bool isPet, bool isAlive, int count)
    {
        await this._order.RequestChangeAsync(this.Player, 0, PetBehaviour.Idle).ConfigureAwait(false);
        await this.AddAsync(slot, isPet ? this.Pet(1) : this.Kind(1)).ConfigureAwait(false);
        var manager = new Manager();
        this.Player.PetCommandManager = manager;
        if (!isAlive)
        {
            await this.KillAsync().ConfigureAwait(false);
        }

        await this._order.RequestChangeAsync(this.Player, 0, PetBehaviour.AttackRandom).ConfigureAwait(false);
        Assert.That(manager.Orders, Has.Count.EqualTo(count));
    }

    private Model.ItemDefinition Pet(int slot)
    {
        var result = this.Kind(slot);
        result.PetExperienceFormula = "level";
        return result;
    }

    private sealed class Manager : IPetCommandManager
    {
        public List<(PetBehaviour Behaviour, IAttackable? Target)> Orders { get; } = [];

        public PetBehaviour Behaviour { get; private set; }

        public IAttackable? Target { get; private set; }

        public ValueTask SetBehaviourAsync(PetBehaviour newBehaviour, IAttackable? target)
        {
            (this.Behaviour, this.Target) = (newBehaviour, target);
            this.Orders.Add((newBehaviour, target));
            return default;
        }

        public void Start()
        {
        }

        public void Stop()
        {
        }
    }
}
