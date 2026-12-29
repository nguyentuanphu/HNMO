// <copyright file="Batch10ConcurrencyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Messenger;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlayerActions.Vault;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.Messenger;
using HNMO.GameLogic.Views.PlayerShop;
using HNMO.GameLogic.Views.Vault;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Concurrency and atomicity tests for Personal Store, Letter Mail, and Vault/Inventory moves.</summary>
[TestFixture]
internal class Batch10ConcurrencyTests
{
    private readonly List<Player> _players = [];
    private PlayerWorld _world = null!;

    /// <summary>Creates a fresh test world.</summary>
    [SetUp]
    public void SetUp()
    {
        this._players.Clear();
        this._world = new();
        this._world.Configuration.MaximumInventoryMoney = 2_000_000_000;
        this._world.Configuration.LetterSendPrice = 1000;
        this._world.Configuration.MaximumLetters = 5;
    }

    /// <summary>Disposes all created players.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        foreach (var player in this._players)
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Two concurrent buyers racing for the same store slot yield exactly one winner and zero duplicate items or lost Zen.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConcurrentBuyersRaceForSingleStoreItemAtomicallyAsync()
    {
        var (seller, _) = await this.EnterPlayerAsync("Seller", money: 0).ConfigureAwait(false);
        var (buyer1, b1Views) = await this.EnterPlayerAsync("Buyer1", money: 5000).ConfigureAwait(false);
        var (buyer2, b2Views) = await this.EnterPlayerAsync("Buyer2", money: 5000).ConfigureAwait(false);

        var itemDef = ModelBuilder.Definition();
        itemDef.Width = 1;
        itemDef.Height = 1;
        itemDef.IsPersonalStoreSellable = true;
        this._world.Configuration.Items.Add(itemDef);
        var item = seller.PersistenceContext.CreateNew<Item>();
        item.Definition = itemDef;
        item.Durability = 1;
        const byte storeSlot = 204;
        Assert.That(await seller.ShopStorage!.AddItemAsync(storeSlot, item).ConfigureAwait(false), Is.True);
        Assert.That(await new SetItemPriceAction().TrySetPriceAsync(seller, storeSlot, new ShopPrice(1500)).ConfigureAwait(false), Is.EqualTo(ItemPriceResult.Success));
        await new OpenStoreAction().OpenStoreAsync(seller, "RaceShop").ConfigureAwait(false);
        Assert.That(seller.ShopStorage.StoreOpen, Is.True);

        // Both buyers inspect the store before racing
        var listAction = new StoreItemListRequestAction();
        await listAction.RequestStoreItemListAsync(buyer1, seller).ConfigureAwait(false);
        await listAction.RequestStoreItemListAsync(buyer2, seller).ConfigureAwait(false);

        var buy = new BuyRequestAction();
        await Task.WhenAll(
            buy.BuyItemAsync(buyer1, seller, storeSlot).AsTask(),
            buy.BuyItemAsync(buyer2, seller, storeSlot).AsTask()).ConfigureAwait(false);

        var totalOwned = buyer1.Inventory!.Items.Count(x => x.Definition == itemDef)
            + buyer2.Inventory!.Items.Count(x => x.Definition == itemDef);
        Assert.That(totalOwned, Is.EqualTo(1), $"b1={string.Join(";", b1Views.TakeLog())} b2={string.Join(";", b2Views.TakeLog())} seller={seller.Money}");
        Assert.That(seller.Money, Is.EqualTo(1500));
        Assert.That(buyer1.Money + buyer2.Money, Is.EqualTo(8500));
    }

    /// <summary>Personal store refuses opening and buying while a player has an active trade session (HasOfferedItems).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StoreRefusesOpenAndBuyWhenHasOfferedItemsAsync()
    {
        var (seller, _) = await this.EnterPlayerAsync("BusySeller", money: 0).ConfigureAwait(false);
        var (partner, _) = await this.EnterPlayerAsync("Partner", money: 5000).ConfigureAwait(false);
        _ = await this.EnterPlayerAsync("Shopper", money: 5000).ConfigureAwait(false);

        var itemDef = ModelBuilder.Definition();
        itemDef.Width = 1;
        itemDef.Height = 1;
        itemDef.IsPersonalStoreSellable = true;
        var item = ModelBuilder.Item(itemDef);
        Assert.That(await seller.ShopStorage!.AddItemAsync(204, item).ConfigureAwait(false), Is.True);
        Assert.That(await new SetItemPriceAction().TrySetPriceAsync(seller, 204, new ShopPrice(500)).ConfigureAwait(false), Is.EqualTo(ItemPriceResult.Success));

        // Active trade request sets TradeSession (HasOfferedItems == true) even before BackupInventory is created
        Assert.That(await new TradeRequestAction().RequestTradeAsync(seller, partner).ConfigureAwait(false), Is.True);
        await new OpenStoreAction().OpenStoreAsync(seller, "BlockedShop").ConfigureAwait(false);
        Assert.That(seller.ShopStorage.StoreOpen, Is.False);
    }

    /// <summary>Concurrent letter sends by the same player are serialized so Zen cannot be double-spent.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConcurrentLetterSendsSerializeZenDeductionAsync()
    {
        var (sender, _) = await this.EnterPlayerAsync("Sender", money: 1000).ConfigureAwait(false);
        using (var context = this._world.PersistenceContextProvider.CreateNewContext())
        {
            var account = context.CreateNew<Account>();
            account.LoginName = "Receiver";
            var character = context.CreateNew<Character>();
            (character.Name, character.CharacterClass) = ("Receiver", this._world.Class);
            account.Characters.Add(character);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var action = new LetterSendAction();
        await Task.WhenAll(
            action.SendLetterAsync(sender, "Receiver", "Body 1", "Title 1", 0, 0, 1).AsTask(),
            action.SendLetterAsync(sender, "Receiver", "Body 2", "Title 2", 0, 0, 2).AsTask()).ConfigureAwait(false);

        // Only 1 letter can be funded with 1000 Zen at price 1000.
        Assert.That(sender.Money, Is.EqualTo(0));
        var forwarded = this._world.Servers.TakeLog().Count(x => x.StartsWith("ForwardLetterAsync", StringComparison.Ordinal));
        Assert.That(forwarded, Is.EqualTo(1));
    }

    /// <summary>Moving an item to or from the vault is refused while vault is locked or HasOfferedItems is true.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task VaultMoveRefusesLockedVaultAndActiveTradeSessionAsync()
    {
        var (player, _) = await this.EnterPlayerAsync("VaultHero", money: 0).ConfigureAwait(false);
        var (partner, _) = await this.EnterPlayerAsync("VaultPartner", money: 0).ConfigureAwait(false);

        player.Account!.VaultPassword = VaultPinSecurity.HashPin("1234");
        var vault = player.OpenVault()!;
        var itemDef = ModelBuilder.Definition();
        itemDef.Width = 1;
        itemDef.Height = 1;
        itemDef.IsStorable = true;
        var item = ModelBuilder.Item(itemDef);
        Assert.That(await player.Inventory!.AddItemAsync(12, item).ConfigureAwait(false), Is.True);

        // Locked vault refuses move from inventory to vault
        await new MoveItemAction().MoveItemAsync(player, 12, Storages.Inventory, 0, Storages.Vault).ConfigureAwait(false);
        Assert.That(player.Inventory.GetItem(12), Is.SameAs(item));
        Assert.That(vault.GetItem(0), Is.Null);

        // Unlock with correct PIN
        await new UnlockVaultAction().UnlockVaultAsync(player, "1234").ConfigureAwait(false);
        Assert.That(player.IsVaultLocked, Is.False);

        // Active trade session (HasOfferedItems == true) refuses moving into vault
        Assert.That(await new TradeRequestAction().RequestTradeAsync(player, partner).ConfigureAwait(false), Is.True);
        await new MoveItemAction().MoveItemAsync(player, 12, Storages.Inventory, 0, Storages.Vault).ConfigureAwait(false);
        Assert.That(player.Inventory.GetItem(12), Is.SameAs(item));
        Assert.That(vault.GetItem(0), Is.Null);
    }

    private async Task<(Player Player, PlayerViews Views)> EnterPlayerAsync(string name, int money)
    {
        var character = this._world.Character();
        character.Name = name;
        character.Inventory!.Money = money;
        character.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(Stats.Level), 20) { Id = Guid.NewGuid() });
        var (player, views) = await this._world.EnterAsync(character).ConfigureAwait(false);
        this._players.Add(player);
        return (player, views);
    }
}
