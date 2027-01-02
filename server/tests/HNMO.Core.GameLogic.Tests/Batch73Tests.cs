// <copyright file="Batch73Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.IO;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ExtraEventPrizes;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Players;

/// <summary>Tests Batch #73 review fixes for ExtraEventPrizesPlugIn.KeepCoinsOnlyPending.</summary>
[TestFixture]
internal sealed class Batch73Tests : ActionTestBase
{
    /// <summary>
    /// First prize while the shop/coin minting is off (not yet in the pending list) delivers goods immediately,
    /// creates a new coins-only pending entry, and pays the coins once when the shop is switched back on.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FirstPrizeWhileShopOffCreatesCoinsOnlyEntryAndPaysOnceWhenShopOnAsync()
    {
        var store = new ControlledStore();
        var fileName = $"b73-first-{Guid.NewGuid():N}.json";
        var shopPlugIn = new CashShopFeaturePlugIn
        {
            Configuration = new CashShopSettings { CoinMintingLocked = true },
        };
        var prizePlugIn = new ExtraEventPrizesPlugIn
        {
            Configuration = new ExtraEventPrizesConfiguration
            {
                Enabled = true,
                BloodCastle = new HnmoRewardConfig
                {
                    Zen = 2_000,
                    Coins = 75,
                    CoinType = CashShopCoinType.WCoinC,
                },
            },
            StateStore = store,
            StateFileName = fileName,
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(shopPlugIn);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(prizePlugIn);
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;
        ExtraEventPrizesPlugIn.ConfigureForContext(this.World, store, fileName);

        var startMoney = this.Player.Money;
        var startCoins = this.Player.Account!.WCoinC;
        var grantRef = $"extraprize:b73-first:{Guid.NewGuid():N}";

        var awarded = await ExtraEventPrizesPlugIn.TryAwardAsync(this.Player, ExtraEventPrizeKind.BloodCastle, grantRef).ConfigureAwait(false);

        var savedPending = store.Read<List<PendingExtraEventPrize>>(fileName, ExtraEventPrizesPlugIn.PendingSectionKey);
        var savedInProgress = store.Read<List<string>>(fileName, ExtraEventPrizesPlugIn.InProgressSectionKey);

        Assert.Multiple(() =>
        {
            Assert.That(awarded, Is.False);
            Assert.That(this.Player.Money, Is.EqualTo(startMoney + 2_000));
            Assert.That(this.Player.Account.WCoinC, Is.EqualTo(startCoins));
            Assert.That(savedPending, Is.Not.Null.And.Count.EqualTo(1));
            Assert.That(savedPending![0].GrantReference, Is.EqualTo(grantRef));
            Assert.That(savedPending[0].Zen, Is.EqualTo(0));
            Assert.That(savedPending[0].Items, Is.Empty);
            Assert.That(savedPending[0].Coins, Is.EqualTo(75));
            Assert.That(savedInProgress ?? [], Does.Not.Contain(grantRef));
        });

        // Switch shop back on and deliver pending: coins paid once, Zen untouched.
        shopPlugIn.Configuration.CoinMintingLocked = false;
        var delivered1 = await ExtraEventPrizesPlugIn.DeliverPendingOnLoginAsync(this.Player).ConfigureAwait(false);
        var delivered2 = await ExtraEventPrizesPlugIn.DeliverPendingOnLoginAsync(this.Player).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(delivered1, Is.EqualTo(1));
            Assert.That(delivered2, Is.EqualTo(0));
            Assert.That(this.Player.Money, Is.EqualTo(startMoney + 2_000));
            Assert.That(this.Player.Account.WCoinC, Is.EqualTo(startCoins + 75));
        });
    }

    /// <summary>
    /// When persisting the coins-only pending entry fails, the durable in-progress mark MUST remain set
    /// across a restart so the prize is never silently dropped or double-paid.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task KeepCoinsOnlyPendingWriteFailureKeepsInProgressMarkAcrossRestartAsync()
    {
        var store = new ControlledStore();
        var fileName = $"b73-fail-{Guid.NewGuid():N}.json";
        var shopPlugIn = new CashShopFeaturePlugIn
        {
            Configuration = new CashShopSettings { CoinMintingLocked = true },
        };
        var prizePlugIn = new ExtraEventPrizesPlugIn
        {
            Configuration = new ExtraEventPrizesConfiguration
            {
                Enabled = true,
                BloodCastle = new HnmoRewardConfig
                {
                    Zen = 1_000,
                    Coins = 40,
                    CoinType = CashShopCoinType.WCoinC,
                },
            },
            StateStore = store,
            StateFileName = fileName,
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(shopPlugIn);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(prizePlugIn);
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;
        ExtraEventPrizesPlugIn.ConfigureForContext(this.World, store, fileName);

        var grantRef = $"extraprize:b73-fail:{Guid.NewGuid():N}";
        var startMoney = this.Player.Money;
        var startCoins = this.Player.Account!.WCoinC;

        // Allow the initial pre-delivery Pending write (#1), then fail the KeepCoinsOnlyPending write (#2).
        store.FailPendingWriteAfterCount = 1;

        var awarded = await ExtraEventPrizesPlugIn.TryAwardAsync(this.Player, ExtraEventPrizeKind.BloodCastle, grantRef).ConfigureAwait(false);
        this.World.Logger.Errors.Clear();

        var inProgressAfterFail = store.Read<List<string>>(fileName, ExtraEventPrizesPlugIn.InProgressSectionKey);

        Assert.Multiple(() =>
        {
            Assert.That(awarded, Is.False);
            Assert.That(this.Player.Money, Is.EqualTo(startMoney + 1_000));
            Assert.That(this.Player.Account.WCoinC, Is.EqualTo(startCoins));
            Assert.That(inProgressAfterFail, Is.Not.Null.And.Contains(grantRef));
        });

        // Simulate restart with a brand-new context/ledger pointing at the same store.
        store.FailPendingWriteAfterCount = null;
        var restartedWorld = new PlayerWorld();
        ExtraEventPrizesPlugIn.ConfigureForContext(restartedWorld, store, fileName);
        var pendingOnRestart = ExtraEventPrizesPlugIn.GetPendingForCharacter(restartedWorld, this.Player.SelectedCharacter!.Id);

        Assert.That(pendingOnRestart.Where(p => p.GrantReference == grantRef), Is.Empty);
    }

    private sealed class ControlledStore : IHnmoStateStore
    {
        private readonly Dictionary<string, object?> _items = new(StringComparer.Ordinal);
        private int _pendingWrites;

        public int? FailPendingWriteAfterCount { get; set; }

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._items.TryGetValue($"{fileName}:{sectionKey}", out var v) ? v as T : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> updater)
            where T : class
        {
            if (string.Equals(sectionKey, ExtraEventPrizesPlugIn.PendingSectionKey, StringComparison.Ordinal))
            {
                this._pendingWrites++;
                if (this.FailPendingWriteAfterCount is { } limit && this._pendingWrites > limit)
                {
                    throw new IOException("Simulated pending-list write failure.");
                }
            }

            var key = $"{fileName}:{sectionKey}";
            var next = updater(this._items.TryGetValue(key, out var v) ? v as T : null);
            this._items[key] = next;
            return next;
        }
    }
}
