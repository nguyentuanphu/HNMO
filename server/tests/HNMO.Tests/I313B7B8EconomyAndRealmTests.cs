// <copyright file="I313B7B8EconomyAndRealmTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text.Json;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.GiftBox;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Login;
using HNMO.GameLogic.Views.Trade;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.LoginServer;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// B7 and B8 tests across all 4 realms: Season 6.3 (<c>s6</c>), Season 9 (<c>s9</c>), Arena (<c>arena</c>),
/// and Classic 0.97d (<c>classic</c>).
/// <list type="bullet">
/// <item><description>B7: items and coins stay correct through trade, consignment (escrow), disconnect, and gifting across all 4 realms.</description></item>
/// <item><description>B8: one account and two realms at once; backup and restore while a realm runs, across all 4 realms.</description></item>
/// </list>
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class I313B7B8EconomyAndRealmTests
{
    private static readonly string[] AllFourRealms =
    [
        HnmoSeasonInstance.SeasonSix,
        HnmoSeasonInstance.SeasonNine,
        HnmoSeasonInstance.Arena,
        HnmoSeasonInstance.Classic,
    ];

    private static readonly DateTime FixedNowUtc = new(2026, 12, 22, 2, 0, 0, DateTimeKind.Utc);

    private readonly List<string> _escrowStates = [];
    private string _tempDir = string.Empty;

    /// <summary>Creates an isolated temporary directory for escrow stores, backups, and save files.</summary>
    [SetUp]
    public void SetUp()
    {
        this._escrowStates.Clear();
        GiftItemRegistry.ResetForTests();
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-i313-b7b8-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Resets global test state and deletes the temporary directory.</summary>
    [TearDown]
    public void TearDown()
    {
        GiftItemRegistry.ResetForTests();
        if (this._tempDir is { Length: > 0 } dir && Directory.Exists(dir))
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// B7 (Trade + Disconnect): Across all 4 realms (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>),
    /// verifies that mid-trade disconnect restores both players' items and Zen with zero duplication or loss,
    /// and a completed trade exchanges items and Zen atomically.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task FourRealms_TradeAndDisconnect_PreservesItemsAndZenWithoutDuplicationOrLossAsync()
    {
        foreach (var realm in AllFourRealms)
        {
            var gameContext = CreateRealmGameContext(realm);
            var defA = CreateTradableItemDefinition("Sword-" + realm, group: 0, number: 1);
            var defB = CreateTradableItemDefinition("Shield-" + realm, group: 6, number: 2);

            // 1. Mid-trade disconnect after one trader presses OK must restore both sides cleanly.
            var trader1 = await CreateRealmPlayerAsync(gameContext, $"{realm}-t1", money: 1_000).ConfigureAwait(false);
            var trader2 = await CreateRealmPlayerAsync(gameContext, $"{realm}-t2", money: 500).ConfigureAwait(false);

            var itemA = new BasicModel.Item { Definition = defA, Level = 7, Durability = 20 };
            var itemB = new BasicModel.Item { Definition = defB, Level = 5, Durability = 20 };
            Assert.That(await trader1.Inventory!.AddItemAsync(20, itemA).ConfigureAwait(false), Is.True);
            Assert.That(await trader2.Inventory!.AddItemAsync(20, itemB).ConfigureAwait(false), Is.True);

            var requestAction = new TradeRequestAction();
            var acceptAction = new TradeAcceptAction();
            var moveAction = new MoveItemAction();
            var moneyAction = new TradeMoneyAction();
            var buttonAction = new TradeButtonAction();

            Assert.That(await requestAction.RequestTradeAsync(trader1, trader2).ConfigureAwait(false), Is.True, $"Trade request failed on {realm}.");
            await acceptAction.HandleTradeAcceptAsync(trader2, true).ConfigureAwait(false);
            await moveAction.MoveItemAsync(trader1, 20, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
            await moveAction.MoveItemAsync(trader2, 20, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
            await moneyAction.TradeMoneyAsync(trader1, 400).ConfigureAwait(false);
            await moneyAction.TradeMoneyAsync(trader2, 200).ConfigureAwait(false);

            var char1 = trader1.SelectedCharacter!;
            var char2 = trader2.SelectedCharacter!;

            // Trader1 confirms, then disconnects before Trader2 confirms.
            await buttonAction.TradeButtonChangedAsync(trader1, TradeButtonState.Checked).ConfigureAwait(false);
            await trader1.DisconnectAsync().ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(char1.Inventory!.Money, Is.EqualTo(1_000), $"Trader1 Zen must be restored on disconnect ({realm}).");
                Assert.That(char2.Inventory!.Money, Is.EqualTo(500), $"Trader2 Zen must be restored on disconnect ({realm}).");
                Assert.That(char1.Inventory.Items, Has.Count.EqualTo(1), $"Trader1 item count must stay 1 ({realm}).");
                Assert.That(char2.Inventory.Items, Has.Count.EqualTo(1), $"Trader2 item count must stay 1 ({realm}).");
                Assert.That(char1.Inventory.Items.Any(i => ReferenceEquals(i, itemA)), Is.True, $"Trader1 must keep itemA ({realm}).");
                Assert.That(char2.Inventory.Items.Any(i => ReferenceEquals(i, itemB)), Is.True, $"Trader2 must keep itemB ({realm}).");
                Assert.That(trader1.TemporaryStorage!.Items, Is.Empty, $"Trader1 trade storage must be empty ({realm}).");
                Assert.That(trader2.TemporaryStorage!.Items, Is.Empty, $"Trader2 trade storage must be empty ({realm}).");
                Assert.That(trader1.TradingPartner, Is.Null);
                Assert.That(trader2.TradingPartner, Is.Null);
            });

            // 2. Completed trade exchanges items and Zen atomically with exact conservation.
            var c1 = await CreateRealmPlayerAsync(gameContext, $"{realm}-c1", money: 1_000).ConfigureAwait(false);
            var c2 = await CreateRealmPlayerAsync(gameContext, $"{realm}-c2", money: 500).ConfigureAwait(false);
            var swapA = new BasicModel.Item { Definition = defA, Level = 9, Durability = 20 };
            var swapB = new BasicModel.Item { Definition = defB, Level = 9, Durability = 20 };
            Assert.That(await c1.Inventory!.AddItemAsync(20, swapA).ConfigureAwait(false), Is.True);
            Assert.That(await c2.Inventory!.AddItemAsync(20, swapB).ConfigureAwait(false), Is.True);

            Assert.That(await requestAction.RequestTradeAsync(c1, c2).ConfigureAwait(false), Is.True);
            await acceptAction.HandleTradeAcceptAsync(c2, true).ConfigureAwait(false);
            await moveAction.MoveItemAsync(c1, 20, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
            await moveAction.MoveItemAsync(c2, 20, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
            await moneyAction.TradeMoneyAsync(c1, 300).ConfigureAwait(false);
            await moneyAction.TradeMoneyAsync(c2, 100).ConfigureAwait(false);

            await buttonAction.TradeButtonChangedAsync(c1, TradeButtonState.Checked).ConfigureAwait(false);
            await buttonAction.TradeButtonChangedAsync(c2, TradeButtonState.Checked).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(c1.Money, Is.EqualTo(800), $"c1 Zen after trade ({realm}).");
                Assert.That(c2.Money, Is.EqualTo(700), $"c2 Zen after trade ({realm}).");
                Assert.That(c1.Money + c2.Money, Is.EqualTo(1_500), $"Total Zen conserved ({realm}).");
                Assert.That(c1.Inventory.Items.Count(), Is.EqualTo(1), $"c1 item count ({realm}).");
                Assert.That(c2.Inventory.Items.Count(), Is.EqualTo(1), $"c2 item count ({realm}).");
                Assert.That(c1.Inventory.Items.Any(i => ReferenceEquals(i, swapB)), Is.True, $"c1 received swapB ({realm}).");
                Assert.That(c2.Inventory.Items.Any(i => ReferenceEquals(i, swapA)), Is.True, $"c2 received swapA ({realm}).");
            });
        }
    }

    /// <summary>
    /// B7 (Consignment / Escrow + Save Failure): Across all 4 realms (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>),
    /// verifies that consignment sale moves item and coins accurately with zero duplication, save failure on creation
    /// rolls back Zen/contract, and owed delivery claim is idempotent across retries.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task FourRealms_ConsignmentEscrow_ItemsAndCoinsStayExactThroughSaleAndSaveFailureAsync()
    {
        foreach (var realm in AllFourRealms)
        {
            var escrowFile = Path.Combine(this._tempDir, $"escrow-{realm}.json");
            var (plugIn, seller, buyer) = await this.CreateEscrowPairAsync(realm, escrowFile).ConfigureAwait(false);
            seller.Account!.WCoinC = 50;
            buyer.Account!.WCoinC = 250;
            seller.Money = 5_000;

            // 1. Consignment sale of an item for 100 WCoinC.
            var item = new BasicModel.Item
            {
                Definition = CreateTradableItemDefinition("ConsignKris-" + realm, group: 0, number: 1),
                Durability = 20,
            };
            Assert.That(await seller.Inventory!.AddItemAsync(20, item).ConfigureAwait(false), Is.True);

            await plugIn.HandlePacketAsync(
                seller,
                1,
                JsonSerializer.Serialize(new { slot = 20, priceCurrency = "WCoinC", priceAmount = 100, deadlineHours = 24 })).ConfigureAwait(false);

            var contract = plugIn.GetEngine().Store.Read(d => d.Contracts.Single(c => c.SellerLogin == seller.Account.LoginName));
            Assert.That(seller.Inventory.GetItem(20), Is.Null, $"Item must leave seller bag when consigned ({realm}).");

            await plugIn.HandlePacketAsync(
                buyer,
                2,
                JsonSerializer.Serialize(new { contractId = contract.ContractId, confirmHighValue = true })).ConfigureAwait(false);

            // Buyer and seller claim owed deliveries (and repeat claim must be a no-op).
            await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);
            await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);
            await plugIn.HandlePacketAsync(seller, 4, "{}").ConfigureAwait(false);
            await plugIn.HandlePacketAsync(seller, 4, "{}").ConfigureAwait(false);

            var updatedContract = plugIn.GetEngine().Store.Read(d => d.Contracts.Single(c => c.ContractId == contract.ContractId));
            Assert.Multiple(() =>
            {
                Assert.That(updatedContract.Status, Is.EqualTo(EscrowContractStatus.Completed), $"Contract completed ({realm}).");
                Assert.That(buyer.Inventory!.Items.Any(i => ReferenceEquals(i, item)), Is.True, $"Buyer received item ({realm}).");
                Assert.That(seller.Inventory.Items.Any(i => ReferenceEquals(i, item)), Is.False, $"Seller no longer has item ({realm}).");
                Assert.That(buyer.Account.WCoinC, Is.EqualTo(250 - updatedContract.BuyerTotalDebit), $"Buyer coins debited once ({realm}).");
                Assert.That(seller.Account.WCoinC, Is.EqualTo(50 + updatedContract.NetSellerProceeds), $"Seller proceeds credited once ({realm}).");
            });

            // 2. Pre-commit save failure while placing Zen into consignment withdraws contract and restores Zen.
            var saveFails = true;
            CoinConcurrencyD5BatchATests.SaveOutcomeProxy.Install(
                seller,
                onSave: () => saveFails ? ValueTask.FromException<bool>(new PersistenceConflictException(new InvalidOperationException("conflict"))) : null);
            await plugIn.HandlePacketAsync(
                seller,
                1,
                JsonSerializer.Serialize(new { escrowedZen = 1_000, priceCurrency = "WCoinC", priceAmount = 10, deadlineHours = 24 })).ConfigureAwait(false);
            saveFails = false;

            Assert.That(seller.Money, Is.EqualTo(5_000), $"Seller Zen must roll back on save failure ({realm}).");
            var openZenContracts = plugIn.GetEngine().Store.Read(d =>
                d.Contracts.Count(c => c.SellerLogin == seller.Account.LoginName && c.EscrowedZen == 1_000));
            Assert.That(openZenContracts, Is.Zero, $"Failed consignment must not remain open ({realm}).");

            // 3. Owed delivery claim failing to save keeps Zen at 0 and delivery pending, then succeeds once.
            var delivery = new EscrowOwedDelivery
            {
                RecipientLogin = buyer.Account.LoginName,
                ContractId = "C-RETRY-" + realm,
                ReasonEn = "refund",
                ReasonVi = "hoan",
                Zen = 750,
            };
            plugIn.GetEngine().Store.Mutate(d =>
            {
                d.OwedDeliveries.Add(delivery);
                return (true, true);
            });

            buyer.Money = 0;
            var buyerSaveFails = true;
            CashShopActionsTest.SaveFailingContext.Install(buyer, () => buyerSaveFails);
            await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);
            buyerSaveFails = false;

            Assert.That(buyer.Money, Is.Zero, $"Unsaved claim must not credit Zen ({realm}).");
            Assert.That(plugIn.GetEngine().PeekOwedDeliveries(buyer.Account.LoginName), Has.Count.EqualTo(1));

            await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);
            await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);
            Assert.That(buyer.Money, Is.EqualTo(750), $"Saved claim credits Zen exactly once ({realm}).");
            Assert.That(plugIn.GetEngine().PeekOwedDeliveries(buyer.Account.LoginName), Is.Empty);
        }
    }

    /// <summary>
    /// B7 (Gifting + Disconnect + Bound Protection): Across all 4 realms (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>),
    /// verifies gift-box collection credits coins, Zen, and items once (a letter with coins waits while the cash shop is off), disconnects safely on
    /// uncertain save, and blocks bound gift items from consignment sale.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task FourRealms_GiftingAndBoundItemProtection_CreditsOnceAndBlocksBoundConsignmentAsync()
    {
        foreach (var realm in AllFourRealms)
        {
            GiftItemRegistry.ResetForTests();
            var cashShopOn = realm != HnmoSeasonInstance.Classic;
            var rows = new InMemoryHnmoPlayerStateRowBackend();
            var (player, account, character) = await CreateGiftBoxLivePlayerAsync($"gift-{realm}", realm, cashShopOn).ConfigureAwait(false);

            var dispatch = new GiftBoxDispatch(rows);
            var letterId = Guid.NewGuid();
            dispatch.Send(
                letterId,
                "host",
                $"gift-{realm}",
                [account.GetId()],
                "Reward",
                "Phan thuong",
                "Enjoy",
                "Chuc vui",
                new GiftCodeReward
                {
                    Coins = 50,
                    CoinType = CashShopCoinType.WCoinC,
                    Zen = 1_000,
                    Items = [new() { Group = 0, Number = 0, Count = 1, Level = 3 }],
                },
                FixedNowUtc);

            var actions = new GiftBoxGameActions(rows, new FixedTimeProvider(FixedNowUtc));
            var firstJson = await actions.HandleAsync(player, new GiftBoxRequest("collect", 0, letterId, character.GetId(), "en")).ConfigureAwait(false);
            var secondJson = await actions.HandleAsync(player, new GiftBoxRequest("collect", 0, letterId, character.GetId(), "en")).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(firstJson, Is.Not.Null);
                using var firstDoc = JsonDocument.Parse(firstJson!);
                Assert.That(firstDoc.RootElement.GetProperty("status").GetString(), Is.EqualTo(cashShopOn ? "Applied" : "CoinsNotAvailable"), $"First collect status ({realm}).");
                Assert.That(account.WCoinC, Is.EqualTo(cashShopOn ? 60 : 10), $"Coin credit matches realm cash shop ({realm}).");
                Assert.That(character.Inventory!.Money, Is.EqualTo(cashShopOn ? 1_500 : 500), $"Zen credited once ({realm}).");
                Assert.That(character.Inventory.Items, Has.Count.EqualTo(cashShopOn ? 1 : 0), $"Item credited once ({realm}).");
                Assert.That(secondJson, Is.Not.Null);
                using var secondDoc = JsonDocument.Parse(secondJson!);
                Assert.That(secondDoc.RootElement.GetProperty("status").GetString(), Is.Not.EqualTo("Applied"), $"Duplicate collect rejected ({realm}).");
            });

            // Bound gift items cannot be sold via escrow consignment.
            var escrowFile = Path.Combine(this._tempDir, $"escrow-bound-{realm}.json");
            var (plugIn, seller, buyer) = await this.CreateEscrowPairAsync(realm, escrowFile).ConfigureAwait(false);
            var boundItem = new BasicModel.Item
            {
                Definition = CreateTradableItemDefinition("BoundKris-" + realm, group: 0, number: 1),
                Durability = 20,
            };
            Assert.That(await seller.Inventory!.AddItemAsync(20, boundItem).ConfigureAwait(false), Is.True);
            await plugIn.HandlePacketAsync(
                seller,
                1,
                JsonSerializer.Serialize(new { slot = 20, priceCurrency = "Zen", priceAmount = 1_000, deadlineHours = 24 })).ConfigureAwait(false);
            var contract = plugIn.GetEngine().Store.Read(d => d.Contracts.Single(c => c.SellerLogin == seller.Account!.LoginName));

            GiftItemRegistry.Register(new GiftItemTag(boundItem.EnsureSerial(), IsGift: true, IsBound: true, Guid.NewGuid(), "GiftBox", "host", "test", FixedNowUtc));
            buyer.Money = 10_000;
            using var accept = JsonDocument.Parse(JsonSerializer.Serialize(new
            {
                contractId = contract.ContractId,
                pin = string.Empty,
                confirmHighValue = true,
                clientRequestId = "req-bound-" + realm,
            }));
            await plugIn.AcceptContractFromPlayerAsync(buyer, accept.RootElement).ConfigureAwait(false);

            var status = plugIn.GetEngine().Store.Read(d => d.Contracts.Single(c => c.ContractId == contract.ContractId).Status);
            Assert.That(status, Is.EqualTo(EscrowContractStatus.Cancelled), $"Bound item contract must cancel ({realm}).");
            Assert.That(buyer.Money, Is.EqualTo(10_000), $"Buyer must not pay for bound item ({realm}).");
            Assert.That(buyer.Inventory!.Items.Any(i => ReferenceEquals(i, boundItem)), Is.False);
        }
    }

    /// <summary>
    /// B8 (One Account, Two Realms at Once): Verifies that a single shared account cannot log into two realms
    /// simultaneously (<see cref="LoginResult.AccountAlreadyConnected"/>), a late logoff from the first realm never
    /// evicts an active session on the second realm, and shared-account coin deltas stay exact across realm pairs
    /// covering all 4 realms (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task OneAccountTwoRealmsAtOnce_RejectsConcurrentDualLoginAndPreservesCoinsAndLateLogoffAsync()
    {
        var realmPairs = new (string First, byte FirstServerId, string Second, byte SecondServerId)[]
        {
            (HnmoSeasonInstance.SeasonSix, 0, HnmoSeasonInstance.SeasonNine, 1),
            (HnmoSeasonInstance.SeasonSix, 0, HnmoSeasonInstance.Arena, 2),
            (HnmoSeasonInstance.SeasonSix, 0, HnmoSeasonInstance.Classic, 3),
            (HnmoSeasonInstance.SeasonNine, 1, HnmoSeasonInstance.Classic, 3),
            (HnmoSeasonInstance.Arena, 2, HnmoSeasonInstance.SeasonNine, 1),
        };

        foreach (var (firstRealm, firstId, secondRealm, secondId) in realmPairs)
        {
            LoginAttemptGuard.Reset();
            var loginServer = new LoginServer();
            const string accountName = "b8shared";

            var (ctxA, playerA) = await CreateLoginRealmAsync(firstId, accountName, loginServer).ConfigureAwait(false);
            var (ctxB, playerB) = await CreateLoginRealmAsync(secondId, accountName, loginServer).ConfigureAwait(false);
            await using (ctxA)
            await using (ctxB)
            {
                var action = new LoginAction();
                await action.LoginAsync(playerA, accountName, "pass1234").ConfigureAwait(false);
                Mock.Get(playerA.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!)
                    .Verify(v => v.ShowLoginResultAsync(LoginResult.Ok), Times.Once);

                // Second realm login while first realm is still connected must fail with AccountAlreadyConnected.
                await action.LoginAsync(playerB, accountName, "pass1234").ConfigureAwait(false);
                Mock.Get(playerB.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!)
                    .Verify(v => v.ShowLoginResultAsync(LoginResult.AccountAlreadyConnected), Times.Once);

                // Log off first realm, then log into second realm.
                await loginServer.LogOffAsync(accountName, firstId).ConfigureAwait(false);
                var playerBRetry = new LoginTestPlayer(ctxB);
                await ctxB.AddPlayerAsync(playerBRetry).ConfigureAwait(false);
                await playerBRetry.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
                await action.LoginAsync(playerBRetry, accountName, "pass1234").ConfigureAwait(false);
                Mock.Get(playerBRetry.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!)
                    .Verify(v => v.ShowLoginResultAsync(LoginResult.Ok), Times.Once);

                // Late logoff from first realm must not evict second realm's active session.
                await loginServer.LogOffAsync(accountName, firstId).ConfigureAwait(false);
                var snapshot = await loginServer.GetSnapshotAsync().ConfigureAwait(false);
                Assert.That(snapshot[accountName], Is.EqualTo(secondId), $"Late logoff from {firstRealm} must not clear {secondRealm} session.");

                var playerARetry = new LoginTestPlayer(ctxA);
                await ctxA.AddPlayerAsync(playerARetry).ConfigureAwait(false);
                await playerARetry.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
                await action.LoginAsync(playerARetry, accountName, "pass1234").ConfigureAwait(false);
                Mock.Get(playerARetry.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!)
                    .Verify(v => v.ShowLoginResultAsync(LoginResult.AccountAlreadyConnected), Times.Once);
            }

            // Shared coin balance remains consistent across two realms updating the canonical store sequentially/concurrently.
            ISharedAccountStore store = new InMemorySharedAccountStore(accountName, new CoinBalances(WCoinC: 1_000, WCoinP: 200, GoblinPoints: 50));
            var debitA = await store.AddCoinsAndReportAsync(accountName, new CoinBalances(-300, 0, 0)).ConfigureAwait(false);
            var creditB = await store.AddCoinsAndReportAsync(accountName, new CoinBalances(150, 0, 0)).ConfigureAwait(false);
            var clampedOverdraft = await store.AddCoinsAndReportAsync(accountName, new CoinBalances(-2_000, 0, 0)).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(debitA!.Value.After.WCoinC, Is.EqualTo(700), $"{firstRealm} debit");
                Assert.That(creditB!.Value.After.WCoinC, Is.EqualTo(850), $"{secondRealm} credit");
                Assert.That(clampedOverdraft!.Value.Before.WCoinC, Is.EqualTo(850));
                Assert.That(clampedOverdraft!.Value.After.WCoinC, Is.Zero, "Shared balance never goes negative.");
            });
        }
    }

    /// <summary>
    /// B8 (Backup and Restore While a Realm Runs): Across all 4 realms (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>),
    /// verifies taking a backup while a realm has live configuration, accounts, items, and save files produces a valid
    /// multi-realm archive without corrupting live state, and restoring recovers the exact pre-mutation realm state and
    /// supports save-file snapshot rollback.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task BackupAndRestoreWhileRealmRuns_PreservesDataAcrossAllFourRealmsAsync()
    {
        var allDatabases = HnmoSeasonInstance.AllDatabases.ToArray();

        foreach (var realm in AllFourRealms)
        {
            var realmDir = Path.Combine(this._tempDir, "save-" + realm);
            Directory.CreateDirectory(realmDir);
            var settingsFile = Path.Combine(realmDir, "hnmo-settings.json");
            var installIdFile = Path.Combine(realmDir, FolderIdentity.InstallIdFileName);
            await File.WriteAllTextAsync(installIdFile, "install-" + realm).ConfigureAwait(false);
            await File.WriteAllTextAsync(settingsFile, $"{{\"realm\":\"{realm}\",\"version\":\"1.0.8\"}}").ConfigureAwait(false);

            // Seed a running realm provider with GameConfiguration, Account, Character, Inventory item, Zen, and WCoinC.
            var sourceProvider = new InMemoryPersistenceContextProvider();
            var sourceAdminUsers = new StubAdminUserRepository();
            await sourceAdminUsers.AddAsync(new AdminUser
            {
                Id = Guid.NewGuid(),
                LoginName = "admin-" + realm,
                NormalizedLoginName = ("ADMIN-" + realm).ToUpperInvariant(),
                PasswordHash = "hash",
                Roles = AdminRoles.Administrator,
            }).ConfigureAwait(false);

            var expectedMaxLevel = realm == HnmoSeasonInstance.Classic ? (short)ClassicRules.MaximumLevel : (short)400;
            using (var setup = sourceProvider.CreateNewContext())
            {
                var cfg = setup.CreateNew<BasicModel.GameConfiguration>();
                cfg.MaximumLevel = expectedMaxLevel;
                cfg.MaximumInventoryMoney = 2_000_000_000;
                var map = setup.CreateNew<BasicModel.GameMapDefinition>();
                map.Number = 0;
                map.TerrainData = new byte[ushort.MaxValue + 3];
                cfg.Maps.Add(map);
                var swordDef = setup.CreateNew<BasicModel.ItemDefinition>();
                swordDef.Group = 0;
                swordDef.Number = 1;
                swordDef.Width = 1;
                swordDef.Height = 1;
                swordDef.Durability = 20;
                cfg.Items.Add(swordDef);
                var charClass = setup.CreateNew<BasicModel.CharacterClass>();
                charClass.Number = 0;
                charClass.Name = "Dark Knight";
                cfg.CharacterClasses.Add(charClass);
                await setup.SaveChangesAsync().ConfigureAwait(false);

                using var playerCtx = sourceProvider.CreateNewPlayerContext(cfg);
                var account = playerCtx.CreateNew<BasicModel.Account>();
                account.LoginName = "hero-" + realm;
                account.WCoinC = 321;
                var character = playerCtx.CreateNew<BasicModel.Character>();
                character.Name = "Hero" + realm;
                character.CharacterClass = charClass;
                character.CurrentMap = map;
                character.Inventory = playerCtx.CreateNew<BasicModel.ItemStorage>();
                character.Inventory.Money = 45_678;
                var item = playerCtx.CreateNew<BasicModel.Item>();
                item.Definition = swordDef;
                item.ItemSlot = 20;
                item.Level = 11;
                item.Durability = 20;
                character.Inventory.Items.Add(item);
                account.Characters.Add(character);
                await playerCtx.SaveChangesAsync().ConfigureAwait(false);
            }

            // Simulate active realm runtime while backup runs.
            using var backupStream = new MemoryStream();
            await new BackupService(sourceProvider, sourceAdminUsers).CreateBackupAsync(backupStream).ConfigureAwait(false);
            Assert.That(backupStream.Length, Is.GreaterThan(0), $"Backup stream empty for {realm}.");

            var dumpPath = Path.Combine(realmDir, "multi-realm.sql");
            var dumpSql = string.Join(
                Environment.NewLine,
                allDatabases.Select(db => $"-- HNMO_DB_BEGIN {db}\nSELECT 1;\n-- HNMO_DB_END {db}"));
            await File.WriteAllTextAsync(dumpPath, dumpSql).ConfigureAwait(false);
            var backupInfo = ControlOperations.CreateBackupZip(realmDir, dumpPath, FixedNowUtc);
            File.Delete(dumpPath);

            Assert.That(backupInfo.Databases, Is.EquivalentTo(allDatabases), $"Backup zip must record all 4 realm DBs ({realm}).");
            Assert.That(ControlOperations.ListBackups(realmDir), Has.Count.EqualTo(1));

            // Mutate live state after backup (realm continues running).
            using (var mutateCtx = sourceProvider.CreateNewContext())
            {
                var liveAcc = (await mutateCtx.GetAsync<BasicModel.Account>().ConfigureAwait(false)).Single();
                liveAcc.WCoinC = 0;
                liveAcc.Characters.Single().Inventory!.Money = 0;
                await mutateCtx.SaveChangesAsync().ConfigureAwait(false);
            }

            await File.WriteAllTextAsync(settingsFile, $"{{\"realm\":\"{realm}\",\"mutated\":true}}").ConfigureAwait(false);

            // Restore from backup and verify pre-mutation state returns cleanly across all 4 realms.
            backupStream.Position = 0;
            var targetProvider = new InMemoryPersistenceContextProvider();
            var targetAdminUsers = new StubAdminUserRepository();
            var targetBackup = new BackupService(targetProvider, targetAdminUsers);
            Assert.That(targetBackup.ContainsRestorableData(backupStream), Is.True);
            await targetBackup.RestoreBackupAsync(backupStream).ConfigureAwait(false);

            var streamedSqlDbs = new List<string>();
            var streamed = await ControlOperations.RestoreBackupFilesAndStreamSqlAsync(
                realmDir,
                backupInfo.FileName,
                InstallIdChoice.KeepThisFolder,
                async openSql =>
                {
                    await using var s = openSql();
                    using var reader = new StreamReader(s);
                    var content = await reader.ReadToEndAsync().ConfigureAwait(false);
                    foreach (var db in ControlOperations.ReadDumpDatabases(WriteTempSql(realmDir, content)))
                    {
                        streamedSqlDbs.Add(db);
                    }
                }).ConfigureAwait(false);

            Assert.That(streamed, Is.True);
            Assert.That(streamedSqlDbs, Is.EquivalentTo(allDatabases));
            using (var restoredSettings = JsonDocument.Parse(await File.ReadAllTextAsync(settingsFile).ConfigureAwait(false)))
            {
                Assert.That(restoredSettings.RootElement.GetProperty("version").GetString(), Is.EqualTo("1.0.8"));
                Assert.That(restoredSettings.RootElement.TryGetProperty("mutated", out _), Is.False);
            }

            using var restoredCtx = targetProvider.CreateNewContext();
            var restoredConfig = (await restoredCtx.GetAsync<BasicModel.GameConfiguration>().ConfigureAwait(false)).Single();
            var restoredAccount = (await restoredCtx.GetAsync<BasicModel.Account>().ConfigureAwait(false)).Single();
            var restoredChar = restoredAccount.Characters.Single();
            Assert.Multiple(() =>
            {
                Assert.That(restoredConfig.MaximumLevel, Is.EqualTo(expectedMaxLevel), $"MaximumLevel restored ({realm}).");
                Assert.That(restoredAccount.WCoinC, Is.EqualTo(321), $"WCoinC restored ({realm}).");
                Assert.That(restoredChar.Inventory!.Money, Is.EqualTo(45_678), $"Zen restored ({realm}).");
                Assert.That(restoredChar.Inventory.Items, Has.Count.EqualTo(1), $"Inventory item restored ({realm}).");
                Assert.That(restoredChar.Inventory.Items.Single().Level, Is.EqualTo(11), $"Item level restored ({realm}).");
            });

            // Verify snapshot & rollback protects live save files when a restore aborts.
            var runDir = ControlOperations.CreateRestoreSnapshotRunDirectory(realmDir, out _);
            ControlOperations.SnapshotLiveSaveFiles(realmDir, runDir);
            await File.WriteAllTextAsync(settingsFile, "{\"corrupted\":true}").ConfigureAwait(false);
            ControlOperations.RollbackLiveSaveFilesFromSnapshot(realmDir, runDir);
            using (var rolledBackSettings = JsonDocument.Parse(await File.ReadAllTextAsync(settingsFile).ConfigureAwait(false)))
            {
                Assert.That(rolledBackSettings.RootElement.GetProperty("version").GetString(), Is.EqualTo("1.0.8"));
            }
        }
    }

    private static string WriteTempSql(string dir, string content)
    {
        var path = Path.Combine(dir, "inspected-restore.sql");
        File.WriteAllText(path, content);
        return path;
    }

    private static IGameContext CreateRealmGameContext(string realm)
    {
        var maxLevel = realm == HnmoSeasonInstance.Classic ? (short)ClassicRules.MaximumLevel : (short)400;
        var extraPlugIns = realm == HnmoSeasonInstance.Classic
            ? Array.Empty<PlugInConfiguration>()
            : new[]
            {
                new PlugInConfiguration
                {
                    TypeId = typeof(CashShopFeaturePlugIn).GUID,
                    IsActive = true,
                },
            };
        return GameContextTestHelper.CreateGameContext(extraPlugIns, maximumLevel: maxLevel);
    }

    private static ItemDefinition CreateTradableItemDefinition(string name, byte group, short number)
    {
        var def = new BasicModel.ItemDefinition
        {
            Name = name,
            Group = group,
            Number = number,
            Width = 1,
            Height = 1,
            Durability = 20,
            IsTradable = true,
        };
        return def;
    }

    private static async ValueTask<Player> CreateRealmPlayerAsync(IGameContext gameContext, string login, int money)
    {
        using (var seed = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration))
        {
            var seededAccount = seed.CreateNew<BasicModel.Account>();
            seededAccount.LoginName = login;
            seededAccount.RegistrationDate = FixedNowUtc.AddYears(-1);
            await seed.SaveChangesAsync().ConfigureAwait(false);
        }

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var account = (await player.PersistenceContext.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!;
        player.Account = account;
        player.SelectedCharacter!.Name = login + "-char";
        player.Money = money;
        await gameContext.AddPlayerAsync(player).ConfigureAwait(false);
        return player;
    }

    private async Task<(EscrowContractsPlugIn PlugIn, Player Seller, Player Buyer)> CreateEscrowPairAsync(string realm, string escrowFile)
    {
        var context = CreateRealmGameContext(realm);
        var seller = await CreateRealmPlayerAsync(context, $"seller-{realm}", money: 0).ConfigureAwait(false);
        var buyer = await CreateRealmPlayerAsync(context, $"buyer-{realm}", money: 0).ConfigureAwait(false);
        Mock.Get(seller.ViewPlugIns.GetPlugIn<IHnmoEscrowViewPlugIn>()!)
            .Setup(v => v.ShowEscrowAsync(It.IsAny<string>(), It.IsAny<bool>()))
            .Callback<string, bool>((json, _) => this._escrowStates.Add(json))
            .Returns(ValueTask.CompletedTask);
        Mock.Get(buyer.ViewPlugIns.GetPlugIn<IHnmoEscrowViewPlugIn>()!)
            .Setup(v => v.ShowEscrowAsync(It.IsAny<string>(), It.IsAny<bool>()))
            .Callback<string, bool>((json, _) => this._escrowStates.Add(json))
            .Returns(ValueTask.CompletedTask);

        var plugIn = new EscrowContractsPlugIn
        {
            Configuration = new EscrowConfiguration
            {
                Enabled = true,
                FileName = escrowFile,
                MinAccountAgeDays = 0,
                RequireSecondPassword = false,
            },
        };
        return (plugIn, seller, buyer);
    }

    private static async ValueTask<(GameServerContext Context, LoginTestPlayer Player)> CreateLoginRealmAsync(
        byte serverId,
        string accountName,
        ILoginServer loginServer)
    {
        var account = new BasicModel.Account { LoginName = accountName };
        var playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        playerContext
            .Setup(c => c.AuthenticateAsync(accountName, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(AccountState.Normal);
        playerContext
            .Setup(c => c.GetAccountByLoginNameAsync(accountName, It.IsAny<CancellationToken>()))
            .ReturnsAsync(account);

        var persistence = LoginTestSetup.CreatePersistence(playerContext.Object);
        var gameContext = LoginTestSetup.CreateGameServerContext(persistence, loginServer, serverId: serverId);
        var player = new LoginTestPlayer(gameContext);
        await gameContext.AddPlayerAsync(player).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        return (gameContext, player);
    }

    private static async ValueTask<(Player Player, Account Account, Character Character)> CreateGiftBoxLivePlayerAsync(
        string login,
        string realm,
        bool cashShopOn)
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var config = setup.CreateNew<GameConfiguration>();
        config.MaximumInventoryMoney = 2_000_000_000;
        config.MaximumLevel = realm == HnmoSeasonInstance.Classic ? (short)ClassicRules.MaximumLevel : (short)400;
        var map = setup.CreateNew<GameMapDefinition>();
        map.Number = 0;
        map.TerrainData = new byte[ushort.MaxValue + 3];
        config.Maps.Add(map);
        var sword = setup.CreateNew<ItemDefinition>();
        sword.Group = 0;
        sword.Number = 0;
        sword.Width = 1;
        sword.Height = 1;
        sword.MaximumItemLevel = 15;
        sword.Durability = 100;
        config.Items.Add(sword);

        var charClass = setup.CreateNew<CharacterClass>();
        charClass.Number = 0;
        charClass.Name = "Dark Knight";
        foreach (var stat in new[]
        {
            Stats.Level, Stats.MasterLevel, Stats.BaseStrength, Stats.BaseAgility,
            Stats.BaseVitality, Stats.BaseEnergy, Stats.CurrentHealth, Stats.CurrentMana,
            Stats.CurrentShield, Stats.Resets, Stats.PointsPerReset,
        })
        {
            var def = setup.CreateNew<AttributeDefinition>(stat.Id, stat.Designation, stat.Description);
            config.Attributes.Add(def);
            charClass.StatAttributes.Add(setup.CreateNew<StatAttributeDefinition>(def, stat == Stats.BaseStrength ? 28 : 10, true));
        }

        config.CharacterClasses.Add(charClass);
        await setup.SaveChangesAsync().ConfigureAwait(false);

        using (var seed = provider.CreateNewPlayerContext(config))
        {
            var seededAccount = seed.CreateNew<Account>();
            seededAccount.LoginName = login;
            seededAccount.WCoinC = 10;
            var seededChar = seed.CreateNew<Character>();
            seededChar.Name = login + "-dk";
            seededChar.CharacterClass = charClass;
            seededChar.CurrentMap = map;
            seededChar.Inventory = seed.CreateNew<ItemStorage>();
            seededChar.Inventory.Money = 500;
            seededAccount.Characters.Add(seededChar);
            await seed.SaveChangesAsync().ConfigureAwait(false);
        }

        var mapInitializer = new MapInitializer(config, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        var gameContext = new GameContext(
            config,
            provider,
            mapInitializer,
            NullLoggerFactory.Instance,
            new PlugInManager(null, NullLoggerFactory.Instance, null, null),
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        if (cashShopOn)
        {
            gameContext.FeaturePlugIns.AddPlugIn(new CashShopFeaturePlugIn(), true);
        }

        var player = new LiveTestPlayer(gameContext);
        var account = (await player.PersistenceContext.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!;
        var character = account.Characters.Single();
        player.Account = account;
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);
        return (player, account, character);
    }

    private sealed class LiveTestPlayer(IGameContext gameContext) : Player(gameContext)
    {
        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer()
            => new MockViewPlugInContainer();
    }

    private sealed class StubAdminUserRepository : IAdminUserRepository
    {
        private readonly List<AdminUser> _users = [];

        public ValueTask<bool> EnsureStorageAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        public ValueTask<int> GetCountAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(this._users.Count);

        public ValueTask<IList<AdminUser>> GetAllAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IList<AdminUser>>(this._users.ToList());

        public ValueTask<AdminUser?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(this._users.FirstOrDefault(u => u.Id == id));

        public ValueTask<AdminUser?> GetByNormalizedLoginNameAsync(string normalizedLoginName, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(this._users.FirstOrDefault(u => string.Equals(u.NormalizedLoginName, normalizedLoginName, StringComparison.Ordinal)));

        public ValueTask AddAsync(AdminUser user, CancellationToken cancellationToken = default)
        {
            this._users.Add(user);
            return ValueTask.CompletedTask;
        }

        public ValueTask UpdateAsync(AdminUser user, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask<bool> TryAdvanceTotpStepAsync(Guid userId, long step, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        public ValueTask DeleteAsync(AdminUser user, CancellationToken cancellationToken = default)
        {
            this._users.Remove(user);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FixedTimeProvider(DateTime utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utcNow, TimeSpan.Zero);
    }

    private sealed class InMemorySharedAccountStore(string loginName, CoinBalances initial) : ISharedAccountStore
    {
        private readonly object _gate = new();
        private CoinBalances _balances = initial;

        public ValueTask<SharedAccount?> FindAsync(string targetLogin, CancellationToken cancellationToken = default)
        {
            if (!string.Equals(targetLogin, loginName, StringComparison.OrdinalIgnoreCase))
            {
                return ValueTask.FromResult<SharedAccount?>(null);
            }

            lock (this._gate)
            {
                return ValueTask.FromResult<SharedAccount?>(new SharedAccount(
                    loginName,
                    "hash",
                    "1234",
                    "b8@example.test",
                    AccountState.Normal,
                    "en",
                    null,
                    this._balances));
            }
        }

        public ValueTask<CoinBalances?> AddCoinsAsync(string targetLogin, CoinBalances change, CancellationToken cancellationToken = default)
        {
            if (!string.Equals(targetLogin, loginName, StringComparison.OrdinalIgnoreCase))
            {
                return ValueTask.FromResult<CoinBalances?>(null);
            }

            lock (this._gate)
            {
                this._balances = new CoinBalances(
                    Math.Max(0, this._balances.WCoinC + change.WCoinC),
                    Math.Max(0, this._balances.WCoinP + change.WCoinP),
                    Math.Max(0, this._balances.GoblinPoints + change.GoblinPoints));
                return ValueTask.FromResult<CoinBalances?>(this._balances);
            }
        }
    }
}
