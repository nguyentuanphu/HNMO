// <copyright file="Batch54FollowUp2BTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.GameLogic.Tests.Players;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Deterministic tests for Batch #54 Group 2 follow-up Track F2B (Item 15).</summary>
[TestFixture]
internal sealed class Batch54FollowUp2BTests
{
    /// <summary>Item 15: Every synchronous Try* method on MarketPlugIn and JewelBankPlugIn refuses immediately before mutating any state or invoking saves.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item15_SyncTryMethodsRefuseImmediatelyWithoutMutatingStateAsync()
    {
        var world = new PlayerWorld();
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "sync54";
            player.Account.WCoinC = 500;
            player.TryAddMoney(1000);

            var def = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 5 };
            var item = player.PersistenceContext.CreateNew<HNMO.DataModel.Entities.Item>();
            item.Definition = def;
            item.Durability = 5;
            Assert.That(await player.Inventory!.AddItemAsync(12, item).ConfigureAwait(false), Is.True);

            var stateStore = new ThrowingStateStore();
            var saveCalls = 0;
            var market = new MarketPlugIn
            {
                Configuration = new MarketConfiguration { FileName = "m.json", SafeZoneOnly = false, AccessFee = 10, ListingZenFee = 10 },
                StateStore = stateStore,
                SavePlayer = _ =>
                {
                    saveCalls++;
                    throw new InvalidOperationException("must not be called");
                },
            };
            var bank = new JewelBankPlugIn
            {
                Configuration = new JewelBankConfiguration { FileName = "j.json", SafeZoneOnly = false, DepositZenFee = 10 },
                StateStore = stateStore,
                SavePlayer = _ =>
                {
                    saveCalls++;
                    throw new InvalidOperationException("must not be called");
                },
            };

            Assert.Multiple(() =>
            {
                Assert.That(market.TryCreateListingAtSlot(player, 12, "Zen", 100, out var e1), Is.False);
                Assert.That(e1, Is.EqualTo("asyncOperationRequired"));
                Assert.That(market.TryCreateListing(player, 14, 13, 0, "Zen", 100, out var e2), Is.False);
                Assert.That(e2, Is.EqualTo("asyncOperationRequired"));
                Assert.That(market.TryPayAccess(player, isBuyer: false, out var e3), Is.False);
                Assert.That(e3, Is.EqualTo("asyncOperationRequired"));
                Assert.That(market.TryBuyListing(player, "x", out var e4), Is.False);
                Assert.That(e4, Is.EqualTo("asyncOperationRequired"));
                Assert.That(market.TryCancelListing(player, "x", out var e5), Is.False);
                Assert.That(e5, Is.EqualTo("asyncOperationRequired"));
                Assert.That(market.TryClaimPending(player, out var cz1, out var e6), Is.False);
                Assert.That((cz1, e6), Is.EqualTo((0L, "asyncOperationRequired")));
                Assert.That(market.TryClaimPending(player, out var cz2, out _, out var e7), Is.False);
                Assert.That((cz2, e7), Is.EqualTo((0L, "asyncOperationRequired")));
                Assert.That(bank.TryDeposit(player, "bless", 2, bound: false, out var e8), Is.False);
                Assert.That(e8, Is.EqualTo("asyncOperationRequired"));
                Assert.That(bank.TryWithdraw(player, "bless", 2, bound: false, out var e9), Is.False);
                Assert.That(e9, Is.EqualTo("asyncOperationRequired"));

                // Zero mutations and zero save/state-store calls.
                Assert.That(saveCalls, Is.Zero);
                Assert.That(stateStore.Calls, Is.Zero);
                Assert.That(player.Inventory.GetItem(12), Is.SameAs(item));
                Assert.That(item.Durability, Is.EqualTo(5));
                Assert.That(player.Money, Is.EqualTo(1000));
                Assert.That(player.Account.WCoinC, Is.EqualTo(500));
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class ThrowingStateStore : IHnmoStateStore
    {
        public int Calls { get; private set; }

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
        {
            this.Calls++;
            throw new InvalidOperationException("must not be called");
        }

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            this.Calls++;
            throw new InvalidOperationException("must not be called");
        }
    }
}
