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

    /// <summary>
    /// K3 round 5 (MF-A): an item given already doesn't count. Item A of a paid sale is given (room for A only), then A
    /// is bound in the buyer's bag; the next claim gives B as usual. Nothing is refunded and the buyer keeps both. Before,
    /// the bound serial of A undid the whole sale: a full refund while the buyer kept A.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnItemGivenBeforeItWasBoundDoesNotUndoTheSaleAsync()
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var (plugIn, seller, buyer) = await this.CreatePairAsync().ConfigureAwait(false);
            var (engine, itemA, itemB) = await this.PaidTwoItemSaleAsync(plugIn, seller, EscrowCurrency.Zen, payoutUnclaimed: true).ConfigureAwait(false);
            var filler = await FillBagButOneSlotAsync(buyer).ConfigureAwait(false);

            await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);
            Assert.That(buyer.Inventory!.Items.Count(i => ReferenceEquals(i, itemA) || ReferenceEquals(i, itemB)), Is.EqualTo(1), "precondition: room for one item only");
            var given = buyer.Inventory.Items.Any(i => ReferenceEquals(i, itemA)) ? itemA : itemB;
            Bind(given);
            await buyer.Inventory.RemoveItemAsync(filler).ConfigureAwait(false);

            await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);
            await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);

            Assert.That(buyer.Money, Is.Zero, "nothing is refunded");
            Assert.That(buyer.Inventory.Items.Any(i => ReferenceEquals(i, itemA)), Is.True);
            Assert.That(buyer.Inventory.Items.Any(i => ReferenceEquals(i, itemB)), Is.True, "the rest is given as usual");
            Assert.That(engine.PeekOwedDeliveries("escrow-held-buyer"), Is.Empty);
            var contract = engine.Store.Read(d => d.Contracts.Single(c => c.ContractId == "C-TWO"));
            Assert.That(contract.BoundRefundAtUtc, Is.Null, "not undone");
            Assert.That(contract.BoundAlertCode, Is.Empty);
            Assert.That(engine.PeekOwedDeliveries("escrow-held-seller").Sum(d => d.Zen), Is.EqualTo(900), "the seller's payout stands");
            Assert.That(engine.PeekOwedDeliveries("escrow-held-seller").Any(d => d.Items.Count > 0), Is.False, "no goods go back to the seller");
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>
    /// K3 round 5 (MF-A): a partly delivered sale whose item still held is bound is frozen, never undone: nothing is
    /// refunded, the held item stays in escrow storage and the seller's unclaimed payout is frozen too. An admin releases
    /// the payout, then can't also give the goods back to the seller, and marks the alert settled once.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task APartlyDeliveredSaleWithABoundItemIsFrozenAsync()
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var (plugIn, seller, buyer) = await this.CreatePairAsync().ConfigureAwait(false);
            var (engine, itemA, itemB) = await this.PaidTwoItemSaleAsync(plugIn, seller, EscrowCurrency.Zen, payoutUnclaimed: true).ConfigureAwait(false);
            var filler = await FillBagButOneSlotAsync(buyer).ConfigureAwait(false);

            await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);
            var left = buyer.Inventory!.Items.Any(i => ReferenceEquals(i, itemA)) ? itemB : itemA;
            Bind(left);
            await buyer.Inventory.RemoveItemAsync(filler).ConfigureAwait(false);

            await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);

            Assert.That(buyer.Money, Is.Zero, "nothing is refunded");
            Assert.That(buyer.Inventory.Items.Any(i => ReferenceEquals(i, left)), Is.False);
            Assert.That(engine.PeekOwedDeliveries("escrow-held-buyer"), Is.Empty);
            Assert.That(engine.PeekOwedDeliveries("escrow-held-seller"), Is.Empty, "the seller's payout is frozen");
            var contract = engine.Store.Read(d => d.Contracts.Single(c => c.ContractId == "C-TWO"));
            Assert.That(contract.BoundAlertCode, Is.EqualTo("PartlyDelivered"));
            Assert.That(contract.BoundRefundAtUtc, Is.Null);
            var frozen = engine.PeekFrozenBoundDeliveries();
            Assert.That(frozen, Has.Count.EqualTo(2));
            var goods = frozen.Single(f => f.Items.Count > 0);
            var held = await HNMO.GameLogic.PlugIns.HeldItems.ReadHeldAsync(buyer.PersistenceContext, goods.Items.Single().StorageId).ConfigureAwait(false);
            Assert.That(held, Is.EqualTo((true, true)), "the bound item stays held in escrow storage");

            var payout = frozen.Single(f => f.Items.Count == 0);
            Assert.That(engine.ReleaseFrozenPayout(payout.DeliveryId), Is.EqualTo(HNMO.GameLogic.PlugIns.BoundAdminResult.Done));
            Assert.That(engine.ReturnFrozenGoods(goods.DeliveryId, "escrow-held-seller"), Is.EqualTo(HNMO.GameLogic.PlugIns.BoundAdminResult.WouldGetBoth), "the seller never gets both");
            Assert.That(engine.SettleBoundAlert("C-TWO", "admin1", DateTime.UtcNow), Is.EqualTo(HNMO.GameLogic.PlugIns.BoundAdminResult.Done));
            Assert.That(engine.SettleBoundAlert("C-TWO", "admin1", DateTime.UtcNow), Is.EqualTo(HNMO.GameLogic.PlugIns.BoundAdminResult.AlreadyDone), "settled once");
            await plugIn.HandlePacketAsync(seller, 4, "{}").ConfigureAwait(false);
            Assert.That(seller.Money, Is.EqualTo(900), "the released payout is claimed");
            Assert.That(seller.Inventory!.Items.Any(i => ReferenceEquals(i, left)), Is.False);
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>
    /// K3 round 5 (MF-B/SF-B): a sale paid in coins (granted to the seller at the accept) or whose Zen payout the seller
    /// claimed already can't be undone inside escrow: nothing is refunded, the goods stay held and the contract gets an
    /// alert. The seller has the payout, so the goods go back to the seller only after the admin settled the alert.
    /// </summary>
    /// <param name="currency">The price's currency.</param>
    /// <param name="payoutUnclaimed">Whether the seller's payout delivery is still there.</param>
    /// <param name="code">The alert code expected.</param>
    /// <returns>A task.</returns>
    [TestCase(EscrowCurrency.WCoinC, false, "CoinPrice")]
    [TestCase(EscrowCurrency.Zen, false, "PayoutClaimed")]
    public async Task APaidSaleWhichCantBeUndoneIsFrozenWithNoRefundAsync(EscrowCurrency currency, bool payoutUnclaimed, string code)
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var (plugIn, seller, buyer) = await this.CreatePairAsync().ConfigureAwait(false);
            var (engine, itemA, itemB) = await this.PaidTwoItemSaleAsync(plugIn, seller, currency, payoutUnclaimed).ConfigureAwait(false);
            Bind(itemA);

            await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);
            await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);

            Assert.That(buyer.Money, Is.Zero, "no Zen is refunded");
            Assert.That(HNMO.GameLogic.CashShop.CashShopCoinExtensions.GetCashShopCoins(buyer.Account!, HNMO.DataModel.Configuration.CashShopCoinType.WCoinC), Is.Zero, "no coins are refunded");
            Assert.That(buyer.Inventory!.Items.Any(i => ReferenceEquals(i, itemA) || ReferenceEquals(i, itemB)), Is.False);
            Assert.That(engine.PeekOwedDeliveries("escrow-held-buyer"), Is.Empty);
            var contract = engine.Store.Read(d => d.Contracts.Single(c => c.ContractId == "C-TWO"));
            Assert.That(contract.BoundAlertCode, Is.EqualTo(code));
            Assert.That(contract.BoundRefundAtUtc, Is.Null);
            var goods = engine.PeekFrozenBoundDeliveries().Single();
            Assert.That(goods.Items, Has.Count.EqualTo(2), "the goods stay held");

            Assert.That(engine.ReturnFrozenGoods(goods.DeliveryId, "escrow-held-seller"), Is.EqualTo(HNMO.GameLogic.PlugIns.BoundAdminResult.ClaimedByThem), "the seller has the payout: not both while the alert is open");
            Assert.That(engine.SettleBoundAlert("C-TWO", "admin1", DateTime.UtcNow), Is.EqualTo(HNMO.GameLogic.PlugIns.BoundAdminResult.Done));
            Assert.That(engine.ReturnFrozenGoods(goods.DeliveryId, "escrow-held-seller"), Is.EqualTo(HNMO.GameLogic.PlugIns.BoundAdminResult.Done));
            await plugIn.HandlePacketAsync(seller, 4, "{}").ConfigureAwait(false);
            Assert.That(seller.Inventory!.Items.Any(i => ReferenceEquals(i, itemB)), Is.True, "the free item went back");
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>
    /// K3 round 6 (MF-C): the seller's claim gives the payout, the buyer's claim runs before the payout leaves the store,
    /// then the seller's claim ends. The buyer's claim sees the payout as claimed: the sale is frozen, nothing is
    /// refunded, and the 1,000 Zen paid stays 1,000 (900 to the seller). Before, the buyer got 1,000 back as well.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task APayoutClaimRacingTheBuyersClaimCreatesNoZenAsync()
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var (plugIn, seller, buyer) = await this.CreatePairAsync().ConfigureAwait(false);
            var (engine, itemA, _) = await this.PaidTwoItemSaleAsync(plugIn, seller, EscrowCurrency.Zen, payoutUnclaimed: true).ConfigureAwait(false);
            Bind(itemA);
            plugIn.AfterGiveForTests = async delivery =>
            {
                plugIn.AfterGiveForTests = null;
                await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);
            };

            await plugIn.HandlePacketAsync(seller, 4, "{}").ConfigureAwait(false);
            await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);
            await plugIn.HandlePacketAsync(seller, 4, "{}").ConfigureAwait(false);

            Assert.That(seller.Money, Is.EqualTo(900), "the seller is paid once");
            Assert.That(buyer.Money, Is.Zero, "nothing is refunded");
            var contract = engine.Store.Read(d => d.Contracts.Single(c => c.ContractId == "C-TWO"));
            Assert.That(contract.BoundAlertCode, Is.EqualTo("PayoutClaimed"));
            Assert.That(contract.BoundRefundAtUtc, Is.Null);
            Assert.That(engine.PeekOwedDeliveries("escrow-held-seller"), Is.Empty);
            Assert.That(engine.PeekOwedDeliveries("escrow-held-buyer"), Is.Empty);
            Assert.That(engine.PeekFrozenBoundDeliveries().Select(f => f.Items.Count), Is.EqualTo(new[] { 2 }), "only the goods are frozen; the payout was given");
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>
    /// K3 round 6/7 (MF-C, MF-D): the seller's claim stops, then the buyer's bound claim runs, then the seller claims
    /// twice. Stopped after the give (an error before the claim ended, the mark kept): the buyer's claim sees the payout
    /// as claimed, nothing is refunded, and the next seller claim closes the payout by its receipt, recorded as paid to
    /// the seller. Stopped before the give (the server stopped, the mark left): the payout wasn't given, so it is frozen
    /// with the sale and an admin releases it, given once. Either way the 1,000 Zen paid stays 1,000.
    /// </summary>
    /// <param name="stopAfterGive">Whether the claim stops after the give (else before it, leaving the mark).</param>
    /// <returns>A task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task APayoutOfAStoppedClaimIsGivenOnceAsync(bool stopAfterGive)
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var (plugIn, seller, buyer) = await this.CreatePairAsync().ConfigureAwait(false);
            var (engine, itemA, _) = await this.PaidTwoItemSaleAsync(plugIn, seller, EscrowCurrency.Zen, payoutUnclaimed: true).ConfigureAwait(false);
            Bind(itemA);
            if (stopAfterGive)
            {
                plugIn.AfterGiveForTests = _ =>
                {
                    plugIn.AfterGiveForTests = null;
                    throw new InvalidOperationException("stop after the give");
                };
                Assert.ThrowsAsync<InvalidOperationException>(async () => await plugIn.HandlePacketAsync(seller, 4, "{}").ConfigureAwait(false));
                Assert.That(seller.Money, Is.EqualTo(900), "precondition: given");
                Assert.That(engine.PeekOwedDeliveries("escrow-held-seller").Single().ClaimId, Is.Not.Empty, "the mark stays (MF-D)");
            }
            else
            {
                engine.Store.Mutate(d =>
                {
                    d.OwedDeliveries.Single(o => o.DeliveryId == "c-two-payout").ClaimId = "stopped-claim";
                    return (true, true);
                });
            }

            await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);
            await plugIn.HandlePacketAsync(seller, 4, "{}").ConfigureAwait(false);
            await plugIn.HandlePacketAsync(seller, 4, "{}").ConfigureAwait(false);

            Assert.That(buyer.Money, Is.Zero, "nothing is refunded");
            var contract = engine.Store.Read(d => d.Contracts.Single(c => c.ContractId == "C-TWO"));
            Assert.That(contract.BoundAlertCode, Is.EqualTo("PayoutClaimed"));
            Assert.That(contract.BoundRefundAtUtc, Is.Null);
            Assert.That(engine.PeekOwedDeliveries("escrow-held-seller"), Is.Empty);
            var frozenPayout = engine.PeekFrozenBoundDeliveries().SingleOrDefault(f => f.Items.Count == 0);
            if (stopAfterGive)
            {
                Assert.That(seller.Money, Is.EqualTo(900), "given once");
                Assert.That(frozenPayout, Is.Null);
                Assert.That(contract.BoundPayoutClaimedBy, Is.EqualTo("escrow-held-seller"), "recorded as paid to the seller (SF-A)");
            }
            else
            {
                Assert.That(seller.Money, Is.Zero, "not given: frozen with the sale");
                Assert.That(contract.BoundPayoutClaimedBy, Is.Empty);
                Assert.That(engine.ReleaseFrozenPayout(frozenPayout!.DeliveryId), Is.EqualTo(HNMO.GameLogic.PlugIns.BoundAdminResult.Done));
                await plugIn.HandlePacketAsync(seller, 4, "{}").ConfigureAwait(false);
                await plugIn.HandlePacketAsync(seller, 4, "{}").ConfigureAwait(false);
                Assert.That(seller.Money, Is.EqualTo(900), "released and given once");
            }
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>
    /// K3 round 7 (MF-D): the commit of the seller's payout goes through but its answer is lost (outcome unknown). The
    /// mark stays, so the buyer's bound claim refunds nothing and freezes the sale; the next seller claim closes the payout
    /// by its receipt. The 1,000 Zen paid stays 1,000 (900 to the seller). Before, the payout was unmarked and the buyer got
    /// 1,000 back as well.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task APayoutWithAnUnknownOutcomeKeepsItsMarkAsync()
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var (plugIn, seller, buyer) = await this.CreatePairAsync().ConfigureAwait(false);
            var (engine, itemA, _) = await this.PaidTwoItemSaleAsync(plugIn, seller, EscrowCurrency.Zen, payoutUnclaimed: true).ConfigureAwait(false);
            Bind(itemA);
            EscrowContractsPlugIn.CommitOutcomeForTests = (request, status) => request.Kind == "escrow-claim" ? null : status;
            try
            {
                await plugIn.HandlePacketAsync(seller, 4, "{}").ConfigureAwait(false);
            }
            finally
            {
                EscrowContractsPlugIn.CommitOutcomeForTests = null;
            }

            Assert.That(seller.Money, Is.EqualTo(900), "precondition: the commit went through");
            Assert.That(engine.PeekOwedDeliveries("escrow-held-seller").Single().ClaimId, Is.Not.Empty, "the mark stays");

            await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);
            await plugIn.HandlePacketAsync(seller, 4, "{}").ConfigureAwait(false);
            await plugIn.HandlePacketAsync(seller, 4, "{}").ConfigureAwait(false);

            Assert.That(buyer.Money, Is.Zero, "nothing is refunded");
            Assert.That(seller.Money, Is.EqualTo(900), "given once");
            var contract = engine.Store.Read(d => d.Contracts.Single(c => c.ContractId == "C-TWO"));
            Assert.That(contract.BoundAlertCode, Is.EqualTo("PayoutClaimed"));
            Assert.That(contract.BoundPayoutClaimedBy, Is.EqualTo("escrow-held-seller"));
            Assert.That(engine.PeekOwedDeliveries("escrow-held-seller"), Is.Empty);
            var goods = engine.PeekFrozenBoundDeliveries().Single();
            Assert.That(engine.ReturnFrozenGoods(goods.DeliveryId, "escrow-held-seller"), Is.EqualTo(HNMO.GameLogic.PlugIns.BoundAdminResult.ClaimedByThem), "SF-B: not both while the alert is open");
            Assert.That(engine.SettleBoundAlert("C-TWO", "admin1", DateTime.UtcNow), Is.EqualTo(HNMO.GameLogic.PlugIns.BoundAdminResult.Done));
            Assert.That(engine.ReturnFrozenGoods(goods.DeliveryId, "escrow-held-seller"), Is.EqualTo(HNMO.GameLogic.PlugIns.BoundAdminResult.Done), "after the admin settled the money");
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>
    /// K3 round 6 (SF-1): a contract stored in round 4 with the English alert text deserialises with the alert code
    /// <c>Legacy</c> and keeps the text; it isn't written back as a text field when empty.
    /// </summary>
    [Test]
    public void AnOldBoundAlertTextIsALegacyAlert()
    {
        var old = JsonSerializer.Deserialize<EscrowContract>("{\"ContractId\":\"C-OLD\",\"BoundAlert\":\"2026-12-13 10:00: Direct VND completion refused: an item is bound now.\"}")!;
        Assert.That(old.BoundAlertCode, Is.EqualTo("Legacy"));
        Assert.That(old.BoundAlert, Does.Contain("refused"));
        var again = JsonSerializer.Deserialize<EscrowContract>(JsonSerializer.Serialize(old))!;
        Assert.That(again.BoundAlertCode, Is.EqualTo("Legacy"), "kept across a save");

        var fresh = new EscrowContract { ContractId = "C-NEW" };
        Assert.That(fresh.BoundAlertCode, Is.Empty);
        Assert.That(JsonSerializer.Serialize(fresh), Does.Not.Contain("\"BoundAlert\""));
    }

    /// <summary>
    /// K3 round 6: a paid contract recorded before the held storage (items without a storage id, made at the give) with
    /// one item bound by its serial is undone whole, not taken for partly delivered.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ALegacyItemWithNoStorageCountsAsHeldAsync()
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var (plugIn, seller, buyer) = await this.CreatePairAsync().ConfigureAwait(false);
            var serial = Guid.NewGuid();
            var snapshot = new EscrowItemSnapshot { Group = 0, Number = 1, NameEn = "Kris", Durability = 20, HeldByLogin = "escrow-held-seller", Serial = serial };
            var engine = plugIn.GetEngine();
            engine.Store.Mutate(d =>
            {
                d.Contracts.Add(new EscrowContract { ContractId = "C-LEG", Status = EscrowContractStatus.Completed, SellerLogin = "escrow-held-seller", AcceptedByLogin = "escrow-held-buyer", PriceCurrency = EscrowCurrency.Zen, PriceAmount = 1_000, BuyerTotalDebit = 1_000, NetSellerProceeds = 900, Items = [snapshot] });
                d.OwedDeliveries.Add(new EscrowOwedDelivery { DeliveryId = "c-leg-goods", ContractId = "C-LEG", RecipientLogin = "escrow-held-buyer", ReasonEn = "goods", ReasonVi = "hàng", Items = [snapshot] });
                d.OwedDeliveries.Add(new EscrowOwedDelivery { DeliveryId = "c-leg-payout", ContractId = "C-LEG", RecipientLogin = "escrow-held-seller", ReasonEn = "payout", ReasonVi = "tiền", Zen = 900 });
                return (true, true);
            });
            HNMO.Interfaces.GiftItemRegistry.Register(new HNMO.Interfaces.GiftItemTag(serial, IsGift: true, IsBound: true, Guid.NewGuid(), "GiftBox", "host", "test", DateTimeOffset.UtcNow));

            await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);

            var contract = engine.Store.Read(d => d.Contracts.Single(c => c.ContractId == "C-LEG"));
            Assert.That(contract.BoundAlertCode, Is.Empty, "not partly delivered");
            Assert.That(contract.BoundRefundAtUtc, Is.Not.Null, "undone whole");
            Assert.That(buyer.Money, Is.EqualTo(1_000));
            Assert.That(engine.PeekOwedDeliveries("escrow-held-seller").Sum(d => d.Zen), Is.Zero, "the payout was taken back");
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    private static void Bind(BasicModel.Item item)
        => HNMO.Interfaces.GiftItemRegistry.Register(new HNMO.Interfaces.GiftItemTag(item.EnsureSerial(), IsGift: true, IsBound: true, Guid.NewGuid(), "GiftBox", "host", "test", DateTimeOffset.UtcNow));

    private static async Task<BasicModel.Item> FillBagButOneSlotAsync(Player player)
    {
        BasicModel.Item? last = null;
        while (player.Inventory!.FreeSlots.Any())
        {
            last = new BasicModel.Item { Definition = new BasicModel.ItemDefinition { Name = "Filler", Width = 1, Height = 1, Durability = 1 }, Durability = 1 };
            Assert.That(await player.Inventory.AddItemAsync(player.Inventory.FreeSlots.First(), last).ConfigureAwait(false), Is.True);
        }

        await player.Inventory.RemoveItemAsync(last!).ConfigureAwait(false);
        return (BasicModel.Item)player.Inventory.Items.First(i => i.Definition!.Name == "Filler");
    }

    private async Task<(EscrowEngine Engine, BasicModel.Item A, BasicModel.Item B)> PaidTwoItemSaleAsync(EscrowContractsPlugIn plugIn, Player seller, EscrowCurrency currency, bool payoutUnclaimed)
    {
        var itemA = new BasicModel.Item { Definition = new BasicModel.ItemDefinition { Name = "Kris", Group = 0, Number = 1, Width = 1, Height = 1, Durability = 20, IsTradable = true }, Durability = 20 };
        var itemB = new BasicModel.Item { Definition = new BasicModel.ItemDefinition { Name = "Kris", Group = 0, Number = 1, Width = 1, Height = 1, Durability = 20, IsTradable = true }, Durability = 20 };
        Assert.That(await seller.Inventory!.AddItemAsync(20, itemA).ConfigureAwait(false), Is.True);
        Assert.That(await seller.Inventory.AddItemAsync(21, itemB).ConfigureAwait(false), Is.True);
        var heldA = await HNMO.GameLogic.PlugIns.HeldItems.HoldAsync(seller, itemA).ConfigureAwait(false);
        var heldB = await HNMO.GameLogic.PlugIns.HeldItems.HoldAsync(seller, itemB).ConfigureAwait(false);
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
        var sellerId = seller.Account!.GetId();
        var snapA = new EscrowItemSnapshot { Group = 0, Number = 1, NameEn = "Kris A", StorageId = heldA!.Id, HeldByAccountId = sellerId, HeldByLogin = "escrow-held-seller", Serial = itemA.EnsureSerial() };
        var snapB = new EscrowItemSnapshot { Group = 0, Number = 1, NameEn = "Kris B", StorageId = heldB!.Id, HeldByAccountId = sellerId, HeldByLogin = "escrow-held-seller", Serial = itemB.EnsureSerial() };
        var engine = plugIn.GetEngine();
        engine.Store.Mutate(d =>
        {
            d.Contracts.Add(new EscrowContract { ContractId = "C-TWO", Status = EscrowContractStatus.Completed, SellerLogin = "escrow-held-seller", AcceptedByLogin = "escrow-held-buyer", PriceCurrency = currency, PriceAmount = 1_000, BuyerTotalDebit = 1_000, NetSellerProceeds = 900, Items = [snapA, snapB] });
            d.OwedDeliveries.Add(new EscrowOwedDelivery { DeliveryId = "c-two-goods", ContractId = "C-TWO", RecipientLogin = "escrow-held-buyer", ReasonEn = "goods", ReasonVi = "hàng", Items = [snapA, snapB] });
            if (payoutUnclaimed && currency == EscrowCurrency.Zen)
            {
                d.OwedDeliveries.Add(new EscrowOwedDelivery { DeliveryId = "c-two-payout", ContractId = "C-TWO", RecipientLogin = "escrow-held-seller", ReasonEn = "payout", ReasonVi = "tiền", Zen = 900 });
            }

            return (true, true);
        });
        return (engine, itemA, itemB);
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
