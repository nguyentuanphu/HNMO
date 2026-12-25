// <copyright file="EscrowConsistencyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text.Json;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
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
    /// The seller's save after creating a contract hits a pre-commit <see cref="PersistenceConflictException"/>:
    /// the contract is withdrawn and the Zen comes back, so the database and the escrow store never both hold it.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AContractWhoseSellerCouldNotBeSavedIsWithdrawnAsync()
    {
        var (plugIn, player) = await this.CreateAsync("escrow-seller").ConfigureAwait(false);
        player.Money = 5_000;
        var saveFails = true;
        CoinConcurrencyD5BatchATests.SaveOutcomeProxy.Install(
            player,
            onSave: () => saveFails ? ValueTask.FromException<bool>(new PersistenceConflictException(new InvalidOperationException("conflict"))) : null);

        var request = JsonSerializer.Serialize(new { escrowedZen = 1_000, priceCurrency = "WCoinC", priceAmount = 10, deadlineHours = 24 });
        await plugIn.HandlePacketAsync(player, 1, request).ConfigureAwait(false);
        saveFails = false;

        Assert.That(this._states, Has.Some.Contains("nothing was placed in escrow"), "the seller is told");
        Assert.That(player.Money, Is.EqualTo(5_000), "the Zen is back in the bag");
        var contracts = plugIn.GetEngine().Store.Read(d => d.Contracts.Count(c => c.SellerLogin == "escrow-seller"));
        Assert.That(contracts, Is.Zero, "no contract holds the Zen");
    }

    /// <summary>
    /// H2: an unknown-outcome save exception after creating an escrow contract propagates without withdrawing the
    /// contract, restoring coins, or queueing a refund grant.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AContractWhoseSellerSaveThrowsUnknownExceptionDoesNotRollbackAsync()
    {
        var (plugIn, player) = await this.CreateAsync("escrow-unknown").ConfigureAwait(false);
        player.Money = 5_000;
        player.Account!.WCoinC = 500;
        plugIn.Configuration!.DirectVndEnabled = true;
        plugIn.Configuration.DirectVndComplianceAcknowledged = true;
        plugIn.Configuration.DirectVndMaxSellerBondCoins = 200;
        plugIn.Configuration.DirectVndServiceFeeCoins = 0;

        CoinConcurrencyD5BatchATests.SaveOutcomeProxy.Install(
            player,
            onSave: () => ValueTask.FromException<bool>(new InvalidOperationException("connection dropped")));

        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await plugIn.HandlePacketAsync(player, 5, JsonSerializer.Serialize(new
            {
                escrowedZen = 1_000,
                priceAmount = 100_000,
                bankBin = "970436",
                bankName = "Vietcombank",
                bankAccountNumber = "0123456789",
                bankAccountName = "SELLER",
                sellerBondCoins = 50,
                deadlineHours = 24,
            })).ConfigureAwait(false));

        Assert.That(player.Account.WCoinC, Is.EqualTo(450), "unknown commit outcome must not restore bond coins");
        Assert.That(await player.PersistenceContext.GetPendingCashShopCoinGrantsAsync(player.Account.GetId()).ConfigureAwait(false), Is.Empty);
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
    /// K3 round 8: the goods of a paid Zen contract found bound at the buyer's claim, whole and with the seller's payout
    /// waiting, are frozen with that payout for an admin: nothing is refunded or undone automatically (code
    /// <c>BoundAfterSale</c>). The admin returns the goods to the seller; the payout then can't be released to them too.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task APaidSaleFoundBoundIsAlwaysFrozenAsync()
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

            Assert.That(buyer.Money, Is.Zero, "nothing is refunded automatically");
            Assert.That(buyer.Inventory!.Items.Any(i => ReferenceEquals(i, item)), Is.False);
            Assert.That(engine.PeekOwedDeliveries("escrow-held-buyer"), Is.Empty);
            var contract = engine.Store.Read(d => d.Contracts.Single(c => c.ContractId == "C-PAID"));
            Assert.That((contract.BoundAlertCode, contract.BoundPayoutClaimedBy), Is.EqualTo(("BoundAfterSale", string.Empty)));
            var frozen = engine.PeekFrozenBoundDeliveries();
            Assert.That(frozen.Select(f => f.DeliveryId), Is.EquivalentTo(new[] { "c-paid-goods", "c-paid-payout" }), "the goods and the payout are frozen");

            await plugIn.HandlePacketAsync(seller, 4, "{}").ConfigureAwait(false);
            Assert.That(seller.Money, Is.Zero, "the frozen payout isn't claimable");
            Assert.That(seller.Inventory.Items.Any(i => ReferenceEquals(i, item)), Is.False, "the frozen goods aren't claimable");

            Assert.That(engine.ReturnFrozenGoods("c-paid-goods", "escrow-held-seller"), Is.EqualTo(HNMO.GameLogic.PlugIns.BoundAdminResult.Done));
            Assert.That(engine.ReleaseFrozenPayout("c-paid-payout"), Is.EqualTo(HNMO.GameLogic.PlugIns.BoundAdminResult.WouldGetBoth), "never both");
            await plugIn.HandlePacketAsync(seller, 4, "{}").ConfigureAwait(false);
            Assert.That(seller.Inventory.Items.Any(i => ReferenceEquals(i, item)), Is.True, "the goods went back by the admin");
            Assert.That(seller.Money, Is.Zero);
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
            var sellerCharacter = seller.SelectedCharacter!;
            plugIn.CommitForTests = async (player, request) =>
            {
                var status = await AssetOperationCommitter.CommitAsync(player, request).ConfigureAwait(false);
                return request.Kind == "escrow-claim" ? null : status;
            };
            await plugIn.HandlePacketAsync(seller, 4, "{}").ConfigureAwait(false);
            plugIn.CommitForTests = null;

            Assert.That(sellerCharacter.Inventory!.Money, Is.EqualTo(900), "precondition: the commit went through");
            Assert.That(seller.SavesDisabled, Is.True, "round 9: the seller is disconnected without a save");
            await seller.DisconnectWithoutSaveTask!.ConfigureAwait(false);
            Assert.That(engine.PeekOwedDeliveries("escrow-held-seller").Single().ClaimId, Is.Not.Empty, "the mark stays");

            // The seller logs in again; the commit put the 900 Zen in the database (an in-memory player starts without them).
            var relogged = await this.ReloginAsync(seller).ConfigureAwait(false);
            await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);
            await plugIn.HandlePacketAsync(relogged, 4, "{}").ConfigureAwait(false);
            await plugIn.HandlePacketAsync(relogged, 4, "{}").ConfigureAwait(false);

            Assert.That(buyer.Money, Is.Zero, "nothing is refunded");
            Assert.That(relogged.Money, Is.Zero, "not given again: its receipt is written");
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
    /// K3 round 6/8: a paid contract recorded before the held storage (items without a storage id, made at the give) with
    /// one item bound by its serial counts as whole (not partly delivered) and is frozen with the payout; nothing is
    /// refunded.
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
            Assert.That(contract.BoundAlertCode, Is.EqualTo("BoundAfterSale"), "not partly delivered");
            Assert.That(buyer.Money, Is.Zero, "nothing is refunded");
            Assert.That(engine.PeekOwedDeliveries("escrow-held-seller"), Is.Empty, "the payout is frozen");
            Assert.That(engine.PeekFrozenBoundDeliveries().Single(f => f.DeliveryId == "c-leg-goods").Items.Single().Serial, Is.EqualTo(serial));
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>
    /// K3 round 9 (nit): a legacy item (no storage id) whose delivery's goods receipt is written was given already, so it
    /// isn't "held" any more: an item bound after that doesn't freeze the sale, and the delivery closes by its receipt.
    /// Negative control: <see cref="ALegacyItemWithNoStorageCountsAsHeldAsync"/> (no receipt) is frozen.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ALegacyItemWhoseReceiptIsWrittenIsNotHeldAsync()
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var (plugIn, _, buyer) = await this.CreatePairAsync().ConfigureAwait(false);
            var serial = Guid.NewGuid();
            var snapshot = new EscrowItemSnapshot { Group = 0, Number = 1, NameEn = "Kris", Durability = 20, HeldByLogin = "escrow-held-seller", Serial = serial };
            var engine = plugIn.GetEngine();
            engine.Store.Mutate(d =>
            {
                d.Contracts.Add(new EscrowContract { ContractId = "C-LEGR", Status = EscrowContractStatus.Completed, SellerLogin = "escrow-held-seller", AcceptedByLogin = "escrow-held-buyer", PriceCurrency = EscrowCurrency.Zen, PriceAmount = 1_000, BuyerTotalDebit = 1_000, NetSellerProceeds = 900, Items = [snapshot] });
                d.OwedDeliveries.Add(new EscrowOwedDelivery { DeliveryId = "c-legr-goods", ContractId = "C-LEGR", RecipientLogin = "escrow-held-buyer", ReasonEn = "goods", ReasonVi = "hàng", Items = [snapshot] });
                d.OwedDeliveries.Add(new EscrowOwedDelivery { DeliveryId = "c-legr-payout", ContractId = "C-LEGR", RecipientLogin = "escrow-held-seller", ReasonEn = "payout", ReasonVi = "tiền", Zen = 900 });
                return (true, true);
            });

            // An earlier claim gave the goods (its receipt is written) but the delivery's removal was lost.
            var receipt = new AssetOperationRequest(EscrowContractsPlugIn.DeterministicOperationId("escrow:claim-goods:c-legr-goods"), buyer.Account!.GetId(), "escrow-claim", "earlier", "game", "earlier", []);
            Assert.That(await buyer.PersistenceContext.SaveChangesWithAssetOperationAsync(receipt).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));
            HNMO.Interfaces.GiftItemRegistry.Register(new HNMO.Interfaces.GiftItemTag(serial, IsGift: true, IsBound: true, Guid.NewGuid(), "GiftBox", "host", "test", DateTimeOffset.UtcNow));

            await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);

            var contract = engine.Store.Read(d => d.Contracts.Single(c => c.ContractId == "C-LEGR"));
            Assert.That(contract.BoundAlertCode, Is.Empty, "not frozen: the item was given before it was bound");
            Assert.That(engine.PeekOwedDeliveries("escrow-held-buyer"), Is.Empty, "closed by its receipt");
            Assert.That(engine.PeekOwedDeliveries("escrow-held-seller").Single().Zen, Is.EqualTo(900), "the payout stays the seller's");
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>
    /// K3 round 8 (MF-E): a claim gives a held item and then stops short: the goods commit loses its answer (outcome
    /// unknown), or the jewels are refused. What is left is written back while the delivery is marked (the held item
    /// leaves it; with the jewels refused, the Zen too), and the next claim gives every part exactly once.
    /// </summary>
    /// <param name="jewelRefused">The jewels are refused (else the goods commit loses its answer).</param>
    /// <returns>A task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task APartlyGivenDeliveryGivesEachPartOnceAsync(bool jewelRefused)
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var (plugIn, seller, buyer) = await this.CreatePairAsync().ConfigureAwait(false);
            var item = new BasicModel.Item { Definition = new BasicModel.ItemDefinition { Name = "Kris", Group = 0, Number = 1, Width = 1, Height = 1, Durability = 20, IsTradable = true }, Durability = 20 };
            Assert.That(await seller.Inventory!.AddItemAsync(20, item).ConfigureAwait(false), Is.True);
            var held = await HNMO.GameLogic.PlugIns.HeldItems.HoldAsync(seller, item).ConfigureAwait(false);
            Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
            var snapshot = new EscrowItemSnapshot { Group = 0, Number = 1, NameEn = "Kris", StorageId = held!.Id, HeldByAccountId = seller.Account!.GetId(), HeldByLogin = "escrow-held-seller" };
            var engine = plugIn.GetEngine();
            engine.RestoreOwedDelivery(new EscrowOwedDelivery { DeliveryId = "d-parts", ContractId = "C-PARTS", RecipientLogin = "escrow-held-buyer", ReasonEn = "parts", ReasonVi = "phần", Items = [snapshot], Zen = 500, Jewels = [new EscrowJewelLine { JewelKey = "JewelBless", Quantity = 3 }], Coins = 7 });
            var grants = new List<string>();
            plugIn.CoinGrantForTests = grant =>
            {
                var result = grants.Contains(grant.Reference) ? HNMO.GameLogic.PlugIns.Missions.CoinGrantResult.AlreadyGranted : HNMO.GameLogic.PlugIns.Missions.CoinGrantResult.Granted;
                grants.Add(grant.Reference);
                return ValueTask.FromResult(result);
            };
            var stopped = false;
            plugIn.CommitForTests = async (player, request) =>
            {
                if (!stopped && request.Kind == (jewelRefused ? "escrow-refund" : "escrow-claim"))
                {
                    stopped = true;
                    if (jewelRefused)
                    {
                        return AssetCommitStatus.Refused;
                    }

                    await AssetOperationCommitter.CommitAsync(player, request).ConfigureAwait(false);
                    return null;
                }

                return await AssetOperationCommitter.CommitAsync(player, request).ConfigureAwait(false);
            };

            await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);

            var left = engine.PeekOwedDeliveries("escrow-held-buyer").Single();
            Assert.That(left.Items, Is.Empty, "the held item given left the delivery");
            Assert.That(left.Zen, Is.EqualTo(jewelRefused ? 0 : 500), "the Zen given left it; with its outcome unknown it stays for its receipt");
            Assert.That(left.Jewels.Sum(j => j.Quantity), Is.EqualTo(3));
            Assert.That(left.Coins, Is.EqualTo(7));
            Assert.That(left.ClaimId, Is.Not.Empty, "a delivery given in part keeps its mark (outcome unknown)");
            Assert.That(buyer.SavesDisabled, Is.EqualTo(!jewelRefused), "round 9: a lost answer disconnects without a save");

            // Round 9: after a lost answer the buyer logs in again (an in-memory relog starts with an empty bag and no Zen;
            // the commit put the 500 Zen in the database).
            var claimer = buyer;
            if (!jewelRefused)
            {
                await buyer.DisconnectWithoutSaveTask!.ConfigureAwait(false);
                claimer = await this.ReloginAsync(buyer).ConfigureAwait(false);
            }

            await plugIn.HandlePacketAsync(claimer, 4, "{}").ConfigureAwait(false);
            await plugIn.HandlePacketAsync(claimer, 4, "{}").ConfigureAwait(false);

            Assert.That(engine.PeekOwedDeliveries("escrow-held-buyer"), Is.Empty);
            Assert.That(new[] { buyer, claimer }.Distinct().Sum(p => p.Inventory!.Items.Count(i => ReferenceEquals(i, item))), Is.EqualTo(1), "the item once");
            Assert.That(claimer.Money + (jewelRefused ? 0 : 500), Is.EqualTo(500), "the Zen once");
            var jewels = await claimer.PersistenceContext.GetJewelBankBalancesAsync(buyer.Account!.GetId()).ConfigureAwait(false);
            Assert.That(jewels.Values.Sum(), Is.EqualTo(3), "the jewels once");
            Assert.That(grants, Is.EqualTo(new[] { "escrow-owed:d-parts" }), "the coins once");
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>
    /// K3 round 9 (SF-4, MF-1): the commit of a delivery's Zen loses its answer. The buyer is disconnected without a save at
    /// once: the 500 Zen in the context can't be spent or moved into the database (a save writes nothing, a commit is
    /// refused), the claim stops (the second delivery isn't touched), and the flag ends with the disconnect. Before (round
    /// 8), the Zen could be spent before the next save and only what was left in the bag was taken back.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ALostAnswerDisconnectsWithoutASaveAsync()
    {
        var (plugIn, _, buyer) = await this.CreatePairAsync().ConfigureAwait(false);
        var engine = plugIn.GetEngine();
        engine.RestoreOwedDelivery(new EscrowOwedDelivery { DeliveryId = "d-lost", ContractId = "C-LOST", RecipientLogin = "escrow-held-buyer", ReasonEn = "lost", ReasonVi = "mất", Zen = 500 });
        engine.RestoreOwedDelivery(new EscrowOwedDelivery { DeliveryId = "d-next", ContractId = "C-NEXT", RecipientLogin = "escrow-held-buyer", ReasonEn = "next", ReasonVi = "sau", Zen = 300 });
        var commits = 0;
        var character = buyer.SelectedCharacter!;
        plugIn.CommitForTests = (player, request) =>
        {
            commits++;
            return ValueTask.FromResult<AssetCommitStatus?>(null);
        };

        await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);
        plugIn.CommitForTests = null;

        Assert.That(commits, Is.EqualTo(1), "the claim stops after the unknown outcome");
        Assert.That(buyer.SavesDisabled, Is.True);
        var accountId = buyer.Account!.GetId();

        // MF-1: spending the goods (the character's Zen changed in the context) and saving writes nothing; another asset
        // operation is refused.
        character.Inventory!.Money = 0;
        Assert.That(await buyer.SaveProgressAsync().ConfigureAwait(false), Is.False, "no save of this context");
        var refused = await AssetOperationCommitter.CommitAsync(buyer, new AssetOperationRequest(Guid.NewGuid(), accountId, "escrow-claim", "x", "game", "x", [])).ConfigureAwait(false);
        Assert.That(refused, Is.EqualTo(AssetCommitStatus.Refused), "the central gate");

        await buyer.DisconnectWithoutSaveTask!.ConfigureAwait(false);
        Assert.That(buyer.PlayerState.CurrentState, Is.AnyOf(PlayerState.Disconnected, PlayerState.Finished), "disconnected");
        Assert.That(AssetOperationCommitter.IsUncertain(accountId), Is.False, "cleared by the disconnect");
        Mock.Get(buyer.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!).Verify(v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("log in again")), MessageType.BlueNormal), Times.Once);

        var waiting = engine.PeekOwedDeliveries("escrow-held-buyer");
        Assert.That(waiting.Select(d => d.DeliveryId), Is.EquivalentTo(new[] { "d-lost", "d-next" }), "both wait: the lost one for its receipt");
        Assert.That(waiting.Single(d => d.DeliveryId == "d-next").ClaimId, Is.Empty, "the second wasn't touched");
    }

    /// <summary>
    /// K3 round 9 (SF-4): after a lost answer, the next login loads the character from the database and the goods are there
    /// exactly once: with the receipt written, the next claim gives nothing again; with no receipt, it gives them once.
    /// </summary>
    /// <param name="receiptWritten">The lost commit went through.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task AfterALostAnswerTheRelogHasTheGoodsOnceAsync(bool receiptWritten)
    {
        var (plugIn, _, buyer) = await this.CreatePairAsync().ConfigureAwait(false);
        var engine = plugIn.GetEngine();
        engine.RestoreOwedDelivery(new EscrowOwedDelivery { DeliveryId = "d-relog", ContractId = "C-RELOG", RecipientLogin = "escrow-held-buyer", ReasonEn = "relog", ReasonVi = "lại", Zen = 500 });
        plugIn.CommitForTests = async (player, request) =>
        {
            if (receiptWritten)
            {
                await AssetOperationCommitter.CommitAsync(player, request).ConfigureAwait(false);
            }

            return null;
        };

        await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);
        plugIn.CommitForTests = null;
        await buyer.DisconnectWithoutSaveTask!.ConfigureAwait(false);

        // An in-memory relog starts with no Zen; with the receipt written the database has the 500 from the commit.
        var relogged = await this.ReloginAsync(buyer).ConfigureAwait(false);
        await plugIn.HandlePacketAsync(relogged, 4, "{}").ConfigureAwait(false);
        await plugIn.HandlePacketAsync(relogged, 4, "{}").ConfigureAwait(false);

        Assert.That((receiptWritten ? 500 : 0) + relogged.Money, Is.EqualTo(500), "the goods once");
        Assert.That(engine.PeekOwedDeliveries("escrow-held-buyer"), Is.Empty);
    }

    /// <summary>
    /// K3 round 9 (MF-2): while an outcome of the account is unknown, a Jewel Bank adjustment of escrow is refused by the
    /// central gate (the jewels of a delivery aren't given and it waits); once the flag is lifted, they are given once.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AJewelAdjustWhileUncertainIsRefusedAsync()
    {
        var (plugIn, _, buyer) = await this.CreatePairAsync().ConfigureAwait(false);
        var engine = plugIn.GetEngine();
        engine.RestoreOwedDelivery(new EscrowOwedDelivery { DeliveryId = "d-jewels", ContractId = "C-JEWELS", RecipientLogin = "escrow-held-buyer", ReasonEn = "jewels", ReasonVi = "ngọc", Jewels = [new EscrowJewelLine { JewelKey = "JewelBless", Quantity = 3 }] });
        var accountId = buyer.Account!.GetId();
        var operation = Guid.NewGuid();
        AssetOperationCommitter.SetUncertainForTests(accountId, operation, DateTime.UtcNow);
        try
        {
            await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);
            var jewels = await buyer.PersistenceContext.GetJewelBankBalancesAsync(accountId).ConfigureAwait(false);
            Assert.That(jewels.Values.Sum(), Is.Zero, "refused while uncertain");
            Assert.That(engine.PeekOwedDeliveries("escrow-held-buyer").Single().ClaimId, Is.Empty, "certainly not given: it waits unmarked");
        }
        finally
        {
            AssetOperationCommitter.ClearUncertain(accountId, operation);
        }

        // Negative control: the same claim with the flag lifted gives them.
        await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);
        var after = await buyer.PersistenceContext.GetJewelBankBalancesAsync(accountId).ConfigureAwait(false);
        Assert.That(after.Values.Sum(), Is.EqualTo(3));
        Assert.That(engine.PeekOwedDeliveries("escrow-held-buyer"), Is.Empty);
    }

    /// <summary>
    /// K3 round 9 (SF-b): a commit whose answer is lost but whose receipt is found afterwards counts as committed. For
    /// escrow and the market, the context isn't accepted as saved: the player is disconnected without a save and the next
    /// login loads what the commit wrote. Negative control: any other kind (here a Gremory claim) is accepted as before.
    /// </summary>
    /// <param name="kind">The operation's kind.</param>
    /// <param name="disconnects">Whether the player is disconnected without a save.</param>
    /// <returns>A task.</returns>
    [TestCase("escrow-claim", true)]
    [TestCase("market-zen-payout", true)]
    [TestCase("gremory-claim", false)]
    public async Task AFoundReceiptAfterALostAnswerDisconnectsEscrowAndMarketAsync(string kind, bool disconnects)
    {
        AssetOperationCommitter.OutcomeReadDelay = TimeSpan.FromMilliseconds(1);
        try
        {
            var (_, _, buyer) = await this.CreatePairAsync().ConfigureAwait(false);
            var request = new AssetOperationRequest(Guid.NewGuid(), buyer.Account!.GetId(), kind, "hash", "game", "x", []);
            using (var other = buyer.GameContext.PersistenceContextProvider.CreateNewPlayerContext(buyer.GameContext.Configuration))
            {
                Assert.That(await other.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed), "the database took it");
            }

            CashShopActionsTest.SaveFailingContext.Install(buyer, () => true);
            Assert.That(await AssetOperationCommitter.CommitAsync(buyer, request).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));
            Assert.That(buyer.SavesDisabled, Is.EqualTo(disconnects));
            if (disconnects)
            {
                await buyer.DisconnectWithoutSaveTask!.ConfigureAwait(false);
            }
        }
        finally
        {
            AssetOperationCommitter.OutcomeReadDelay = TimeSpan.FromSeconds(2);
        }
    }

    /// <summary>
    /// K3 round 10 (SF-1): a packet queued behind the running action (waiting for the player's persistence lock) isn't
    /// handled once that action's commit lost its answer. Negative control: without the lost answer it is handled.
    /// </summary>
    /// <param name="lost">The running action's commit loses its answer.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task APacketQueuedBehindALostAnswerIsNotHandledAsync(bool lost)
    {
        var (_, _, buyer) = await this.CreatePairAsync().ConfigureAwait(false);
        var inAction = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishAction = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var action = buyer.RunPersistenceExclusiveAsync(async () =>
        {
            inAction.SetResult();
            await finishAction.Task.ConfigureAwait(false);
            if (lost)
            {
                AssetOperationCommitter.MarkOutcomeLost(buyer, new AssetOperationRequest(Guid.NewGuid(), buyer.Account!.GetId(), "escrow-claim", "x", "game", "x", []));
            }
        }).AsTask();
        await inAction.Task.ConfigureAwait(false);

        var handled = 0;
        var packet = Task.Run(async () => await buyer.HandlePacketExclusiveAsync(() =>
        {
            handled++;
            return ValueTask.CompletedTask;
        }).ConfigureAwait(false));
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(handled, Is.Zero, "precondition: the packet waits for the lock");
        finishAction.SetResult();
        await action.ConfigureAwait(false);

        Assert.That(await packet.ConfigureAwait(false), Is.EqualTo(!lost));
        Assert.That(handled, Is.EqualTo(lost ? 0 : 1));
        if (lost)
        {
            await buyer.DisconnectWithoutSaveTask!.ConfigureAwait(false);
        }
    }

    /// <summary>
    /// K3 round 9 (SF-a): the uncertain flag doesn't block an account until a restart: a login clears it (the character is
    /// loaded fresh), and it ends by itself after <see cref="AssetOperationCommitter.UncertainLimit"/>.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheUncertainFlagEndsAtALoginOrAfterItsLimitAsync()
    {
        var (_, _, buyer) = await this.CreatePairAsync().ConfigureAwait(false);
        var account = buyer.Account!;
        var accountId = account.GetId();
        AssetOperationCommitter.SetUncertainForTests(accountId, Guid.NewGuid(), DateTime.UtcNow);
        Assert.That(AssetOperationCommitter.IsUncertain(accountId), Is.True, "precondition");

        var relogged = await PlayerTestHelper.CreatePlayerAsync(buyer.GameContext).ConfigureAwait(false);
        await relogged.SetAccountAsync(account).ConfigureAwait(false);
        Assert.That(AssetOperationCommitter.IsUncertain(accountId), Is.False, "cleared at the login");

        AssetOperationCommitter.SetUncertainForTests(accountId, Guid.NewGuid(), DateTime.UtcNow - AssetOperationCommitter.UncertainLimit - TimeSpan.FromMinutes(1));
        Assert.That(AssetOperationCommitter.IsUncertain(accountId), Is.False, "ended after its limit");

        // Negative control: a fresh flag holds.
        var fresh = Guid.NewGuid();
        AssetOperationCommitter.SetUncertainForTests(accountId, fresh, DateTime.UtcNow);
        Assert.That(AssetOperationCommitter.IsUncertain(accountId), Is.True);
        AssetOperationCommitter.ClearUncertain(accountId, fresh);
    }

    /// <summary>
    /// K3 round 8 (SF-3): the coins of a delivery are given by their reference. Given before (the reference is there),
    /// the delivery closes; a failed save keeps the coins waiting (the Zen given leaves the delivery) for the next claim.
    /// Before, the result was ignored and the delivery closed with the coins lost.
    /// </summary>
    /// <param name="first">What the first grant returns.</param>
    /// <returns>A task.</returns>
    [TestCase(HNMO.GameLogic.PlugIns.Missions.CoinGrantResult.Failed)]
    [TestCase(HNMO.GameLogic.PlugIns.Missions.CoinGrantResult.AlreadyGranted)]
    public async Task CoinsWhoseSaveFailedKeepTheirDeliveryAsync(HNMO.GameLogic.PlugIns.Missions.CoinGrantResult first)
    {
        var (plugIn, _, buyer) = await this.CreatePairAsync().ConfigureAwait(false);
        var engine = plugIn.GetEngine();
        engine.RestoreOwedDelivery(new EscrowOwedDelivery { DeliveryId = "d-coins", ContractId = "C-COINS", RecipientLogin = "escrow-held-buyer", ReasonEn = "coins", ReasonVi = "xu", Zen = 300, Coins = 5 });
        var results = new List<HNMO.GameLogic.PlugIns.Missions.CoinGrantResult>();
        plugIn.CoinGrantForTests = grant =>
        {
            var result = results.Count == 0 ? first : HNMO.GameLogic.PlugIns.Missions.CoinGrantResult.Granted;
            results.Add(result);
            return ValueTask.FromResult(result);
        };

        await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);
        if (first == HNMO.GameLogic.PlugIns.Missions.CoinGrantResult.Failed)
        {
            var left = engine.PeekOwedDeliveries("escrow-held-buyer").Single();
            Assert.That((left.Zen, left.Coins), Is.EqualTo((0L, 5L)), "the coins keep waiting; the Zen given left");
            await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);
        }

        await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);
        Assert.That(engine.PeekOwedDeliveries("escrow-held-buyer"), Is.Empty);
        Assert.That(buyer.Money, Is.EqualTo(300), "the Zen once");
        Assert.That(results.Last(), Is.Not.EqualTo(HNMO.GameLogic.PlugIns.Missions.CoinGrantResult.Failed));
        Assert.That(results, Has.Count.EqualTo(first == HNMO.GameLogic.PlugIns.Missions.CoinGrantResult.Failed ? 2 : 1));
    }

    /// <summary>
    /// K3 round 8 (SF-A): a delivery with Zen and coins left marked by a claim which stopped after the Zen was given
    /// (its receipt is written) runs its claim again: the Zen isn't given again (receipt) and the coins are given by their
    /// reference. Before, the receipt closed the delivery and the coins were never given.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AStoppedClaimWithCoinsLeftGivesTheCoinsAsync()
    {
        var (plugIn, _, buyer) = await this.CreatePairAsync().ConfigureAwait(false);
        var engine = plugIn.GetEngine();
        var given = await EscrowContractsPlugIn.GiveGoodsOnceAsync(buyer, "escrow:claim-goods:d-sfa", "escrow-claim", "d-sfa", new HNMO.GameLogic.PlugIns.GiftCodes.GiftCodeOwedReward { Reference = "d-sfa", Zen = 300 }).ConfigureAwait(false);
        Assert.That(given, Is.EqualTo(HNMO.GameLogic.PlugIns.GiveOutcome.Given), "precondition: the stopped claim gave the Zen");
        engine.RestoreOwedDelivery(new EscrowOwedDelivery { DeliveryId = "d-sfa", ContractId = "C-SFA", RecipientLogin = "escrow-held-buyer", ReasonEn = "sfa", ReasonVi = "sfa", Zen = 300, Coins = 5, ClaimId = "stopped-claim" });
        var grants = new List<string>();
        plugIn.CoinGrantForTests = grant =>
        {
            grants.Add(grant.Reference);
            return ValueTask.FromResult(HNMO.GameLogic.PlugIns.Missions.CoinGrantResult.Granted);
        };

        await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);

        Assert.That(grants, Is.EqualTo(new[] { "escrow-owed:d-sfa" }), "the coins are given, by their reference");
        Assert.That(buyer.Money, Is.EqualTo(300), "the Zen isn't given again");
        Assert.That(engine.PeekOwedDeliveries("escrow-held-buyer"), Is.Empty);
    }

    /// <summary>
    /// K3 round 8 (SF-B): a partly delivered sale whose seller had claimed the payout already is frozen with the code
    /// <c>PartlyDelivered</c>, and the seller is recorded as having the payout: the goods don't go back to the seller
    /// while the alert is open. Before, only the codes <c>PayoutClaimed</c>/<c>CoinPrice</c> recorded it.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task APartlyDeliveredSaleWhoseSellerClaimedKeepsTheGoodsFromTheSellerAsync()
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var (plugIn, seller, buyer) = await this.CreatePairAsync().ConfigureAwait(false);
            var (engine, itemA, itemB) = await this.PaidTwoItemSaleAsync(plugIn, seller, EscrowCurrency.Zen, payoutUnclaimed: false).ConfigureAwait(false);
            var filler = await FillBagButOneSlotAsync(buyer).ConfigureAwait(false);
            await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);
            var left = buyer.Inventory!.Items.Any(i => ReferenceEquals(i, itemA)) ? itemB : itemA;
            Bind(left);
            await buyer.Inventory.RemoveItemAsync(filler).ConfigureAwait(false);

            await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);

            var contract = engine.Store.Read(d => d.Contracts.Single(c => c.ContractId == "C-TWO"));
            Assert.That((contract.BoundAlertCode, contract.BoundPayoutClaimedBy), Is.EqualTo(("PartlyDelivered", "escrow-held-seller")));
            var goods = engine.PeekFrozenBoundDeliveries().Single();
            Assert.That(engine.ReturnFrozenGoods(goods.DeliveryId, "escrow-held-seller"), Is.EqualTo(HNMO.GameLogic.PlugIns.BoundAdminResult.ClaimedByThem));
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

    // A new session of the same account (a relog): a new player of the same game, logged in with the account.
    private async Task<Player> ReloginAsync(Player old)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(old.GameContext).ConfigureAwait(false);
        player.SelectedCharacter!.Name = old.SelectedCharacter?.Name ?? "relog-char";
        await player.SetAccountAsync(old.Account!).ConfigureAwait(false);
        Mock.Get(player.ViewPlugIns.GetPlugIn<IHnmoEscrowViewPlugIn>()!)
            .Setup(v => v.ShowEscrowAsync(It.IsAny<string>(), It.IsAny<bool>()))
            .Callback<string, bool>((json, _) => this._states.Add(json))
            .Returns(ValueTask.CompletedTask);
        return player;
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

    /// <summary>
    /// Verifies coin debits across DirectVND creation and Coin-contract acceptance write negative
    /// <see cref="HNMO.GameLogic.CashShop.CashShopBalanceReason.Escrow"/> grants, and save rollback removes phantom receipts.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task CoinDebitsRecordEscrowReceipts_AndRollbackRemovesPhantomReceiptAsync()
    {
        var (plugIn, seller, buyer) = await this.CreatePairAsync().ConfigureAwait(false);
        seller.Account!.WCoinC = 500;
        buyer.Account!.WCoinC = 500;
        seller.Money = 10_000;

        // 1. Coin contract: seller creates (Zen), buyer accepts (100 WCoinC).
        await plugIn.HandlePacketAsync(seller, 1, JsonSerializer.Serialize(new
        {
            escrowedZen = 1_000,
            priceCurrency = "WCoinC",
            priceAmount = 100,
            deadlineHours = 24,
        })).ConfigureAwait(false);
        var contractId = plugIn.GetEngine().Store.Read(d => d.Contracts.Single(c => c.SellerLogin == "escrow-held-seller").ContractId);

        await plugIn.HandlePacketAsync(buyer, 2, JsonSerializer.Serialize(new { contractId, confirmHighValue = true })).ConfigureAwait(false);
        var buyerGrants = await buyer.PersistenceContext.GetCashShopCoinHistoryAsync(buyer.Account.GetId(), 0, 20).ConfigureAwait(false);
        Assert.That(buyerGrants.Any(g => g.Amount == -100 && HNMO.GameLogic.CashShop.CashShopBalanceReceipt.Read(g.Reason)?.Action == nameof(HNMO.GameLogic.CashShop.CashShopBalanceReason.Escrow)), Is.True);

        // 2. Direct VND creation with seller bond: save failure rolls back both coins and phantom receipt.
        plugIn.Configuration!.DirectVndEnabled = true;
        plugIn.Configuration.DirectVndComplianceAcknowledged = true;
        plugIn.Configuration.DirectVndMaxSellerBondCoins = 200;
        plugIn.Configuration.DirectVndServiceFeeCoins = 0;

        var saveFails = true;
        CoinConcurrencyD5BatchATests.SaveOutcomeProxy.Install(
            seller,
            onSave: () => saveFails ? ValueTask.FromException<bool>(new PersistenceConflictException(new InvalidOperationException("conflict"))) : null);
        await plugIn.HandlePacketAsync(seller, 5, JsonSerializer.Serialize(new
        {
            escrowedZen = 1_000,
            priceAmount = 100_000,
            bankBin = "970436",
            bankName = "Vietcombank",
            bankAccountNumber = "0123456789",
            bankAccountName = "SELLER",
            sellerBondCoins = 50,
            deadlineHours = 24,
        })).ConfigureAwait(false);
        saveFails = false;
        Assert.That(seller.Account.WCoinC, Is.EqualTo(500), "rolled back bond debit");
        var sellerGrants = await seller.PersistenceContext.GetCashShopCoinHistoryAsync(seller.Account.GetId(), 0, 20).ConfigureAwait(false);
        Assert.That(sellerGrants.Any(g => g.Amount == -50), Is.False, "rolled-back escrow debit must not leave a phantom negative grant");

        // 3. Direct VND creation succeeds cleanly and persists -50 Escrow receipt.
        await plugIn.HandlePacketAsync(seller, 5, JsonSerializer.Serialize(new
        {
            escrowedZen = 1_000,
            priceAmount = 100_000,
            bankBin = "970436",
            bankName = "Vietcombank",
            bankAccountNumber = "0123456789",
            bankAccountName = "SELLER",
            sellerBondCoins = 50,
            deadlineHours = 24,
        })).ConfigureAwait(false);
        Assert.That(seller.Account.WCoinC, Is.EqualTo(450));
        sellerGrants = await seller.PersistenceContext.GetCashShopCoinHistoryAsync(seller.Account.GetId(), 0, 20).ConfigureAwait(false);
        Assert.That(sellerGrants.Any(g => g.Amount == -50 && HNMO.GameLogic.CashShop.CashShopBalanceReceipt.Read(g.Reason)?.Action == nameof(HNMO.GameLogic.CashShop.CashShopBalanceReason.Escrow)), Is.True);
    }
}
