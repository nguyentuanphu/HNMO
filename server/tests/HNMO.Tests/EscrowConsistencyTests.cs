// <copyright file="EscrowConsistencyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text.Json;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.Views;
using HNMO.Persistence;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Escrow keeps its contracts in a store of its own, apart from the player's bag and Zen in the database:
/// a contract whose seller couldn't be saved is withdrawn and everything goes back, and the Zen and items of an owed
/// delivery are given once, with a receipt saved together with the bag.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class EscrowConsistencyTests
{
    private readonly List<string> _states = [];

    private string _file = null!;

    /// <summary>Uses a store file of its own.</summary>
    [SetUp]
    public void SetUp()
    {
        this._states.Clear();
        this._file = Path.Combine(Path.GetTempPath(), $"hnmo-escrow-consistency-{Guid.NewGuid():N}.json");
    }

    /// <summary>Deletes the store file.</summary>
    [TearDown]
    public void TearDown()
    {
        if (File.Exists(this._file))
        {
            File.Delete(this._file);
        }
    }

    /// <summary>
    /// The seller's save after creating a contract fails: the contract is withdrawn and the Zen comes back, so the
    /// database (which still has the Zen) and the escrow store never both hold it.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AContractWhoseSellerCouldNotBeSavedIsWithdrawnAsync()
    {
        var (plugIn, player) = await this.CreateAsync("escrow-seller").ConfigureAwait(false);
        player.Money = 5_000;
        var saveFails = true;
        CashShopActionsTest.SaveFailingContext.Install(player, () => saveFails);

        var request = JsonSerializer.Serialize(new { escrowedZen = 1_000, priceCurrency = "WCoinC", priceAmount = 10, deadlineHours = 24 });
        await plugIn.HandlePacketAsync(player, 1, request).ConfigureAwait(false);
        saveFails = false;

        Assert.That(this._states, Has.Some.Contains("nothing was placed in escrow"), "the seller is told");
        Assert.That(player.Money, Is.EqualTo(5_000), "the Zen is back in the bag");
        var contracts = plugIn.GetEngine().Store.Read(d => d.Contracts.Count(c => c.SellerLogin == "escrow-seller"));
        Assert.That(contracts, Is.Zero, "no contract holds the Zen");
    }

    /// <summary>A contract whose seller was saved stays, and the Zen stays in it.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AContractWhoseSellerWasSavedStaysAsync()
    {
        var (plugIn, player) = await this.CreateAsync("escrow-seller-ok").ConfigureAwait(false);
        player.Money = 5_000;

        var request = JsonSerializer.Serialize(new { escrowedZen = 1_000, priceCurrency = "WCoinC", priceAmount = 10, deadlineHours = 24 });
        await plugIn.HandlePacketAsync(player, 1, request).ConfigureAwait(false);

        Assert.That(player.Money, Is.EqualTo(4_000), string.Join(" | ", this._states));
        Assert.That(plugIn.GetEngine().Store.Read(d => d.Contracts.Count(c => c.SellerLogin == "escrow-seller-ok" && c.EscrowedZen == 1_000)), Is.EqualTo(1));
    }

    /// <summary>
    /// An owed delivery is claimed, and the escrow store still has it afterwards (a stop came before it was taken out, or
    /// the claim ran twice): the second claim gives no Zen again, because the receipt of the first one was saved with it.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnOwedDeliveryIsGivenOnceAsync()
    {
        var (plugIn, player) = await this.CreateAsync("escrow-buyer").ConfigureAwait(false);
        player.Money = 0;
        var delivery = new EscrowOwedDelivery { RecipientLogin = "escrow-buyer", ContractId = "C-TEST", ReasonEn = "test", ReasonVi = "thử", Zen = 1_000 };
        string Snapshot() => JsonSerializer.Serialize(delivery);
        var stored = Snapshot();
        void PutBack() => plugIn.GetEngine().Store.Mutate(d =>
        {
            d.OwedDeliveries.RemoveAll(o => o.DeliveryId == delivery.DeliveryId);
            d.OwedDeliveries.Add(JsonSerializer.Deserialize<EscrowOwedDelivery>(stored)!);
            return (true, true);
        });

        PutBack();
        await plugIn.HandlePacketAsync(player, 4, "{}").ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(1_000), "the first claim gives the Zen");

        PutBack();
        await plugIn.HandlePacketAsync(player, 4, "{}").ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(1_000), "the same delivery gives nothing again");
        Assert.That(plugIn.GetEngine().PeekOwedDeliveries("escrow-buyer"), Is.Empty, "and leaves the escrow store");

        var receipts = (await player.PersistenceContext.GetPendingAssetOperationsAsync(player.Account!.GetId()).ConfigureAwait(false)).Count;
        Assert.That(receipts, Is.Zero, "the receipt isn't a waiting row");
    }

    /// <summary>The save of a claim fails: the Zen leaves the bag again and the delivery keeps waiting.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AClaimWhichCouldNotBeSavedKeepsTheDeliveryAsync()
    {
        var (plugIn, player) = await this.CreateAsync("escrow-buyer-fail").ConfigureAwait(false);
        player.Money = 0;
        plugIn.GetEngine().Store.Mutate(d =>
        {
            d.OwedDeliveries.Add(new EscrowOwedDelivery { RecipientLogin = "escrow-buyer-fail", ContractId = "C-FAIL", ReasonEn = "test", ReasonVi = "thử", Zen = 1_000 });
            return (true, true);
        });
        var saveFails = true;
        CashShopActionsTest.SaveFailingContext.Install(player, () => saveFails);

        await plugIn.HandlePacketAsync(player, 4, "{}").ConfigureAwait(false);
        saveFails = false;

        Assert.That(player.Money, Is.Zero, "nothing is kept which wasn't saved");
        Assert.That(plugIn.GetEngine().PeekOwedDeliveries("escrow-buyer-fail"), Has.Count.EqualTo(1), "the delivery keeps waiting");
    }

    /// <summary>
    /// K3: escrow takes jewels only from the free balances of the jewels it deals in, named by currency
    /// (<c>JewelBless</c>) or bank key (<c>bless</c>); a key from the client naming a bound balance (<c>bound:bless</c>)
    /// is refused and nothing is taken. Before, escrow used the client's key as it was: a crafted request moved the bound
    /// balance, and the currency name debited a balance the Jewel Bank never fills.
    /// </summary>
    /// <param name="key">The jewel key the client sends.</param>
    /// <param name="accepted">Whether the contract is made.</param>
    /// <returns>A task.</returns>
    [TestCase("bound:bless", false)]
    [TestCase("BOUND:bless", false)]
    [TestCase("JewelBless", true)]
    [TestCase("bless", true)]
    public async Task EscrowTakesOnlyFreeEscrowJewelsAsync(string key, bool accepted)
    {
        var (plugIn, player) = await this.CreateAsync("escrow-jewels").ConfigureAwait(false);
        var accountId = player.Account!.GetId();
        var seed = new AssetOperationRequest(Guid.NewGuid(), accountId, "jewel-deposit", "seed", "test", null, [new JewelBankDelta("bless", 10, int.MaxValue), new JewelBankDelta("bound:bless", 10, int.MaxValue)]);
        Assert.That(await player.PersistenceContext.SaveChangesWithAssetOperationAsync(seed).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));

        var request = JsonSerializer.Serialize(new { escrowedJewelKey = key, escrowedJewelQty = 3, priceCurrency = "WCoinC", priceAmount = 10, deadlineHours = 24 });
        await plugIn.HandlePacketAsync(player, 1, request).ConfigureAwait(false);

        var balances = await player.PersistenceContext.GetJewelBankBalancesAsync(accountId).ConfigureAwait(false);
        Assert.That(balances.GetValueOrDefault("bound:bless"), Is.EqualTo(10), "the bound balance never goes into escrow");
        Assert.That(balances.GetValueOrDefault("bless"), Is.EqualTo(accepted ? 7 : 10), string.Join(" | ", this._states));
        Assert.That(plugIn.GetEngine().Store.Read(d => d.Contracts.Count(c => c.SellerLogin == "escrow-jewels")), Is.EqualTo(accepted ? 1 : 0));
    }

    /// <summary>
    /// K3: an escrowed item bound after the contract was made (the account editor can bind existing items) is not sold:
    /// the accept is refused before the buyer pays, the contract is cancelled and the seller gets the item back. A free
    /// item is sold as usual.
    /// </summary>
    /// <param name="bound">Whether the item is bound after the contract was made.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task AnItemBoundInEscrowIsNotSoldAsync(bool bound)
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var (plugIn, seller, buyer) = await this.CreatePairAsync().ConfigureAwait(false);
            var item = new BasicModel.Item { Definition = new BasicModel.ItemDefinition { Name = "Kris", Group = 0, Number = 1, Width = 1, Height = 1, Durability = 20, IsTradable = true }, Durability = 20 };
            Assert.That(await seller.Inventory!.AddItemAsync(20, item).ConfigureAwait(false), Is.True);
            await plugIn.HandlePacketAsync(seller, 1, JsonSerializer.Serialize(new { slot = 20, priceCurrency = "Zen", priceAmount = 1_000, deadlineHours = 24 })).ConfigureAwait(false);
            var contract = plugIn.GetEngine().Store.Read(d => d.Contracts.Single(c => c.SellerLogin == "escrow-held-seller"));
            Assert.That(seller.Inventory.GetItem(20), Is.Null, string.Join(" | ", this._states));
            if (bound)
            {
                HNMO.Interfaces.GiftItemRegistry.Register(new HNMO.Interfaces.GiftItemTag(item.EnsureSerial(), IsGift: true, IsBound: true, Guid.NewGuid(), "GiftBox", "host", "test", DateTimeOffset.UtcNow));
            }

            buyer.Money = 10_000;
            using var accept = JsonDocument.Parse(JsonSerializer.Serialize(new { contractId = contract.ContractId, pin = string.Empty, confirmHighValue = true, clientRequestId = "req-bound-1" }));
            await plugIn.AcceptContractFromPlayerAsync(buyer, accept.RootElement).ConfigureAwait(false);

            var status = plugIn.GetEngine().Store.Read(d => d.Contracts.Single(c => c.ContractId == contract.ContractId).Status);
            Assert.That(buyer.Money, bound ? Is.EqualTo(10_000) : Is.LessThan(10_000), "the buyer pays only for a free item");
            Assert.That(status, Is.EqualTo(bound ? EscrowContractStatus.Cancelled : EscrowContractStatus.Completed));
            Assert.That(buyer.Inventory!.Items.Any(i => ReferenceEquals(i, item)), Is.EqualTo(!bound));
            if (bound)
            {
                await plugIn.HandlePacketAsync(seller, 4, "{}").ConfigureAwait(false);
                Assert.That(seller.Inventory.Items.Any(i => ReferenceEquals(i, item)), Is.True, "back to the seller");
                Assert.That(seller.Money, Is.Zero, "the seller is paid nothing");
            }
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>
    /// K3: a delivery holding an item bound while held goes to the buyer's claim without that item (it goes back to the
    /// account which held it); the delivery's Zen is given, and the claim doesn't stop at it or give the Zen twice.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ABoundItemInADeliveryGoesBackAndTheRestIsGivenAsync()
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var (plugIn, seller, buyer) = await this.CreatePairAsync().ConfigureAwait(false);
            var item = new BasicModel.Item { Definition = new BasicModel.ItemDefinition { Name = "Kris", Group = 0, Number = 1, Width = 1, Height = 1, Durability = 20, IsTradable = true }, Durability = 20 };
            Assert.That(await seller.Inventory!.AddItemAsync(20, item).ConfigureAwait(false), Is.True);
            var held = await HNMO.GameLogic.PlugIns.HeldItems.HoldAsync(seller, item).ConfigureAwait(false);
            Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
            HNMO.Interfaces.GiftItemRegistry.Register(new HNMO.Interfaces.GiftItemTag(item.EnsureSerial(), IsGift: true, IsBound: true, Guid.NewGuid(), "GiftBox", "host", "test", DateTimeOffset.UtcNow));
            var snapshot = new EscrowItemSnapshot { Group = 0, Number = 1, NameEn = "Kris", StorageId = held!.Id, HeldByAccountId = seller.Account!.GetId(), HeldByLogin = "escrow-held-seller" };
            plugIn.GetEngine().RestoreOwedDelivery(new EscrowOwedDelivery { ContractId = "C-BOUND", RecipientLogin = "escrow-held-buyer", ReasonEn = "test", ReasonVi = "thử", Items = [snapshot], Zen = 500 });

            await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);
            await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);

            Assert.That(buyer.Money, Is.EqualTo(500), "the Zen is given once");
            Assert.That(buyer.Inventory!.Items.Any(i => ReferenceEquals(i, item)), Is.False);
            Assert.That(plugIn.GetEngine().PeekOwedDeliveries("escrow-held-buyer"), Is.Empty, "nothing is left waiting");

            await plugIn.HandlePacketAsync(seller, 4, "{}").ConfigureAwait(false);
            Assert.That(seller.Inventory.Items.Any(i => ReferenceEquals(i, item)), Is.True, "the bound item went back");
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>
    /// K3 (SF1): the goods of a paid Zen contract found bound at the buyer's claim undo the sale once: the buyer gets
    /// the full debit back, the seller's unclaimed payout is taken back and the goods go back to the seller. Before,
    /// the item went back but the buyer stayed out of pocket.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task APaidSaleFoundBoundRefundsTheBuyerOnceAsync()
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var (plugIn, seller, buyer) = await this.CreatePairAsync().ConfigureAwait(false);
            var item = new BasicModel.Item { Definition = new BasicModel.ItemDefinition { Name = "Kris", Group = 0, Number = 1, Width = 1, Height = 1, Durability = 20, IsTradable = true }, Durability = 20 };
            Assert.That(await seller.Inventory!.AddItemAsync(20, item).ConfigureAwait(false), Is.True);
            var held = await HNMO.GameLogic.PlugIns.HeldItems.HoldAsync(seller, item).ConfigureAwait(false);
            Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
            var snapshot = new EscrowItemSnapshot { Group = 0, Number = 1, NameEn = "Kris", StorageId = held!.Id, HeldByAccountId = seller.Account!.GetId(), HeldByLogin = "escrow-held-seller", Serial = item.EnsureSerial() };
            var engine = plugIn.GetEngine();
            engine.Store.Mutate(d =>
            {
                d.Contracts.Add(new EscrowContract { ContractId = "C-PAID", Status = EscrowContractStatus.Completed, SellerLogin = "escrow-held-seller", AcceptedByLogin = "escrow-held-buyer", PriceCurrency = EscrowCurrency.Zen, PriceAmount = 1_000, BuyerTotalDebit = 1_000, NetSellerProceeds = 900, Items = [snapshot] });
                d.OwedDeliveries.Add(new EscrowOwedDelivery { DeliveryId = "c-paid-goods", ContractId = "C-PAID", RecipientLogin = "escrow-held-buyer", ReasonEn = "goods", ReasonVi = "hàng", Items = [snapshot] });
                d.OwedDeliveries.Add(new EscrowOwedDelivery { DeliveryId = "c-paid-payout", ContractId = "C-PAID", RecipientLogin = "escrow-held-seller", ReasonEn = "payout", ReasonVi = "tiền", Zen = 900 });
                return (true, true);
            });
            HNMO.Interfaces.GiftItemRegistry.Register(new HNMO.Interfaces.GiftItemTag(item.EnsureSerial(), IsGift: true, IsBound: true, Guid.NewGuid(), "GiftBox", "host", "test", DateTimeOffset.UtcNow));

            await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);
            await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);

            Assert.That(buyer.Money, Is.EqualTo(1_000), "the buyer gets the full debit back, once");
            Assert.That(buyer.Inventory!.Items.Any(i => ReferenceEquals(i, item)), Is.False);
            Assert.That(engine.PeekOwedDeliveries("escrow-held-buyer"), Is.Empty);

            await plugIn.HandlePacketAsync(seller, 4, "{}").ConfigureAwait(false);
            Assert.That(seller.Inventory.Items.Any(i => ReferenceEquals(i, item)), Is.True, "the goods went back");
            Assert.That(seller.Money, Is.Zero, "the seller's unclaimed payout was taken back");
            Assert.That(engine.Store.Read(d => d.Contracts.Single(c => c.ContractId == "C-PAID").BoundRefundAtUtc), Is.Not.Null);
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>
    /// K3 (SF3): a bound held item with no holder recorded doesn't block the delivery: the rest is given, the item is
    /// set aside, and an admin returns it to the account which held it.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ABoundItemWithNoHolderIsSetAsideAndAnAdminReturnsItAsync()
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var (plugIn, seller, buyer) = await this.CreatePairAsync().ConfigureAwait(false);
            var item = new BasicModel.Item { Definition = new BasicModel.ItemDefinition { Name = "Kris", Group = 0, Number = 1, Width = 1, Height = 1, Durability = 20, IsTradable = true }, Durability = 20 };
            Assert.That(await seller.Inventory!.AddItemAsync(20, item).ConfigureAwait(false), Is.True);
            var held = await HNMO.GameLogic.PlugIns.HeldItems.HoldAsync(seller, item).ConfigureAwait(false);
            Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
            HNMO.Interfaces.GiftItemRegistry.Register(new HNMO.Interfaces.GiftItemTag(item.EnsureSerial(), IsGift: true, IsBound: true, Guid.NewGuid(), "GiftBox", "host", "test", DateTimeOffset.UtcNow));
            var snapshot = new EscrowItemSnapshot { Group = 0, Number = 1, NameEn = "Kris", StorageId = held!.Id, HeldByAccountId = seller.Account!.GetId(), HeldByLogin = string.Empty };
            var engine = plugIn.GetEngine();
            engine.RestoreOwedDelivery(new EscrowOwedDelivery { DeliveryId = "legacy", ContractId = "C-OLD", RecipientLogin = "escrow-held-buyer", ReasonEn = "test", ReasonVi = "thử", Items = [snapshot], Zen = 500 });

            await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);

            Assert.That(buyer.Money, Is.EqualTo(500), "the rest is given");
            Assert.That(engine.PeekOwedDeliveries("escrow-held-buyer"), Is.Empty, "nothing is left blocking");
            var stuck = engine.PeekStuckBoundItems();
            Assert.That(stuck, Has.Count.EqualTo(1));

            Assert.That(engine.ReturnStuckBoundItems(stuck[0].DeliveryId, "escrow-held-seller"), Is.True);
            await plugIn.HandlePacketAsync(seller, 4, "{}").ConfigureAwait(false);
            Assert.That(seller.Inventory.Items.Any(i => ReferenceEquals(i, item)), Is.True);
            Assert.That(engine.PeekStuckBoundItems(), Is.Empty);
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    private async Task<(EscrowContractsPlugIn PlugIn, Player Seller, Player Buyer)> CreatePairAsync()
    {
        var (plugIn, seller) = await this.CreateAsync("escrow-held-seller").ConfigureAwait(false);
        var buyer = await PlayerTestHelper.CreatePlayerAsync(seller.GameContext).ConfigureAwait(false);
        buyer.SelectedCharacter!.Name = "escrow-held-buyer-char";
        buyer.Account = new BasicModel.Account { Id = Guid.NewGuid(), LoginName = "escrow-held-buyer", RegistrationDate = DateTime.UtcNow.AddYears(-1) };
        Mock.Get(buyer.ViewPlugIns.GetPlugIn<IHnmoEscrowViewPlugIn>()!)
            .Setup(v => v.ShowEscrowAsync(It.IsAny<string>(), It.IsAny<bool>()))
            .Callback<string, bool>((json, _) => this._states.Add(json))
            .Returns(ValueTask.CompletedTask);
        return (plugIn, seller, buyer);
    }

    private async Task<(EscrowContractsPlugIn PlugIn, Player Player)> CreateAsync(string login)
    {
        var context = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.SelectedCharacter!.Name = login + "-char";
        player.Account = new BasicModel.Account { Id = Guid.NewGuid(), LoginName = login, RegistrationDate = DateTime.UtcNow.AddYears(-1) };
        Mock.Get(player.ViewPlugIns.GetPlugIn<IHnmoEscrowViewPlugIn>()!)
            .Setup(v => v.ShowEscrowAsync(It.IsAny<string>(), It.IsAny<bool>()))
            .Callback<string, bool>((json, _) => this._states.Add(json))
            .Returns(ValueTask.CompletedTask);
        var plugIn = new EscrowContractsPlugIn
        {
            Configuration = new EscrowConfiguration
            {
                Enabled = true,
                FileName = this._file,
                MinAccountAgeDays = 0,
                RequireSecondPassword = false,
            },
        };
        return (plugIn, player);
    }
}
