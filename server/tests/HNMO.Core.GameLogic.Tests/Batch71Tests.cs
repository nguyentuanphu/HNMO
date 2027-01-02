// <copyright file="Batch71Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Quests;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ExtraEventPrizes;
using HNMO.GameLogic.Tests.Actions;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests all five Batch #71 items.</summary>
[TestFixture]
internal sealed class Batch71Tests : ActionTestBase
{
    /// <summary>Batch 71 #1: omitted fields keep stored values; AutoReset and ReturnSummary report whether the host allows each.</summary>
    [Test]
    public void AutoPlayChoicesPartialPatchPreservesOmittedFieldsAndReportsHostAllowFlags()
    {
        var choices = new AutoPlayPlayerChoices();
        choices.ApplyPatch(new AutoPlayChoicesPatch(
            AutoReset: true,
            ReturnSummary: true,
            ReturnWhenBagFull: true,
            StopAfterMinutes: 120));

        // Leave out AutoReset, ReturnWhenBagFull, and StopAfterMinutes; only change ReturnSummary.
        choices.ApplyPatch(new AutoPlayChoicesPatch(ReturnSummary: false, SellJunk: true));

        var cfgAllowed = new MuHelperConfiguration { Enabled = true, AllowAutoReset = true, AllowReturnSummary = false };
        var cfgDisabled = new MuHelperConfiguration { Enabled = false, AllowAutoReset = true, AllowReturnSummary = true };
        var respAllowed = choices.ToResponse(cfgAllowed);
        var respDisabled = choices.ToResponse(cfgDisabled);

        Assert.Multiple(() =>
        {
            Assert.That(respAllowed.AutoReset, Is.True);
            Assert.That(respAllowed.ReturnSummary, Is.False);
            Assert.That(respAllowed.ReturnWhenBagFull, Is.True);
            Assert.That(respAllowed.SellJunk, Is.True);
            Assert.That(respAllowed.StopAfterMinutes, Is.EqualTo(120));
            Assert.That(respAllowed.AutoResetAllowed, Is.True);
            Assert.That(respAllowed.ReturnSummaryAllowed, Is.False);

            Assert.That(respDisabled.AutoResetAllowed, Is.False);
            Assert.That(respDisabled.ReturnSummaryAllowed, Is.False);
        });
    }

    /// <summary>Batch 71 #2: when reading earlier state fails, nothing is rolled or queued and the store is not poisoned.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ExtraEventPrizesFailClosedWhenReadingEarlierStateFailsAsync()
    {
        var store = new FlakyReadStore { FailReads = true };
        var plugIn = new ExtraEventPrizesPlugIn
        {
            Configuration = new ExtraEventPrizesConfiguration
            {
                Enabled = true,
                BloodCastle = new HnmoRewardConfig { Zen = 5000 },
            },
            StateStore = store,
            StateFileName = "ep.json",
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;
        ExtraEventPrizesPlugIn.ConfigureForContext(this.World, store, "ep.json");

        var startMoney = this.Player.Money;
        var awardedWhileFailing = await ExtraEventPrizesPlugIn.TryAwardAsync(this.Player, ExtraEventPrizeKind.BloodCastle, "ref-read-fail").ConfigureAwait(false);
        var queuedWhileFailing = ExtraEventPrizesPlugIn.TryQueuePendingPrize(this.World, new PendingExtraEventPrize
        {
            GrantReference = "ref-q-fail",
            CharacterId = this.Player.SelectedCharacter!.Id,
            AccountLogin = this.Player.Account!.LoginName,
            Kind = ExtraEventPrizeKind.BloodCastle,
            Zen = 1000,
        });

        Assert.Multiple(() =>
        {
            Assert.That(awardedWhileFailing, Is.False);
            Assert.That(queuedWhileFailing, Is.False);
            Assert.That(this.Player.Money, Is.EqualTo(startMoney));
            Assert.That(store.UpdateCalls, Is.EqualTo(0));
        });

        // Once reads recover, the next attempt succeeds cleanly.
        this.World.Logger.Errors.Clear();
        store.FailReads = false;
        var awardedAfterRecover = await ExtraEventPrizesPlugIn.TryAwardAsync(this.Player, ExtraEventPrizeKind.BloodCastle, "ref-read-fail").ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(awardedAfterRecover, Is.True);
            Assert.That(this.Player.Money, Is.EqualTo(startMoney + 5000));
        });
    }

    /// <summary>Batch 71 #3: mixed prize while shop/coin minting is off delivers goods immediately and keeps coins waiting alone until shop is on.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MixedPrizeWhileShopOffDeliversGoodsAndLeavesCoinsWaitingAloneAsync()
    {
        var store = new FlakyReadStore();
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
                    Zen = 1234,
                    Coins = 50,
                    CoinType = CashShopCoinType.WCoinC,
                },
            },
            StateStore = store,
            StateFileName = "ep-shop.json",
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(shopPlugIn);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(prizePlugIn);
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;
        ExtraEventPrizesPlugIn.ConfigureForContext(this.World, store, "ep-shop.json");

        var startMoney = this.Player.Money;
        var startCoins = this.Player.Account!.WCoinC;

        var firstResult = await ExtraEventPrizesPlugIn.TryAwardAsync(this.Player, ExtraEventPrizeKind.BloodCastle, "mixed-shop-off").ConfigureAwait(false);
        var pendingAfterFirst = ExtraEventPrizesPlugIn.GetPendingForCharacter(this.World, this.Player.SelectedCharacter!.Id);

        Assert.Multiple(() =>
        {
            Assert.That(firstResult, Is.False);
            Assert.That(this.Player.Money, Is.EqualTo(startMoney + 1234));
            Assert.That(this.Player.Account!.WCoinC, Is.EqualTo(startCoins));
            Assert.That(pendingAfterFirst, Has.Count.EqualTo(1));
            Assert.That(pendingAfterFirst[0].Zen, Is.EqualTo(0));
            Assert.That(pendingAfterFirst[0].Items, Is.Empty);
            Assert.That(pendingAfterFirst[0].Coins, Is.EqualTo(50));
        });

        // Turn shop back on and deliver pending on next login: coins paid once, goods NOT paid again.
        shopPlugIn.Configuration.CoinMintingLocked = false;
        var delivered = await ExtraEventPrizesPlugIn.DeliverPendingOnLoginAsync(this.Player).ConfigureAwait(false);
        var deliveredAgain = await ExtraEventPrizesPlugIn.DeliverPendingOnLoginAsync(this.Player).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(delivered, Is.EqualTo(1));
            Assert.That(deliveredAgain, Is.EqualTo(0));
            Assert.That(this.Player.Money, Is.EqualTo(startMoney + 1234));
            Assert.That(this.Player.Account!.WCoinC, Is.EqualTo(startCoins + 50));
            Assert.That(ExtraEventPrizesPlugIn.GetPendingForCharacter(this.World, this.Player.SelectedCharacter!.Id), Is.Empty);
        });
    }

    /// <summary>Batch 71 #5: time-of-day bot count is off by default, higher in peak hours, lower with real players, and never above host maximum.</summary>
    [Test]
    public void BotPresenceDefaultsOffAndRespectsPeakHoursRealPlayersAndHostCap()
    {
        var defaults = new BotConfiguration();
        var quiet = BotPresence.GetTarget(population: 20, minimumSharePercent: 20, hour: 3, realPlayerCount: 0, hostMaximum: null);
        var peak = BotPresence.GetTarget(population: 20, minimumSharePercent: 20, hour: 20, realPlayerCount: 0, hostMaximum: null);
        var withPlayers = BotPresence.GetTarget(population: 20, minimumSharePercent: 20, hour: 20, realPlayerCount: 8, hostMaximum: null);
        var capped = BotPresence.GetTarget(population: 50, minimumSharePercent: 50, hour: 20, realPlayerCount: 0, hostMaximum: 12);

        Assert.Multiple(() =>
        {
            Assert.That(defaults.PresenceRotation, Is.False);
            Assert.That(peak, Is.GreaterThan(quiet));
            Assert.That(withPlayers, Is.LessThan(peak));
            Assert.That(capped, Is.EqualTo(12));
            Assert.That(BotPresence.GetTarget(20, 20, 20, 999, 12), Is.EqualTo(0));
        });
    }

    private sealed class FlakyReadStore : IHnmoStateStore
    {
        private readonly Dictionary<string, object?> _items = new(StringComparer.Ordinal);

        public bool FailReads { get; set; }

        public int UpdateCalls { get; private set; }

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
        {
            if (this.FailReads)
            {
                throw new InvalidOperationException("Simulated state read failure.");
            }

            return this._items.TryGetValue($"{fileName}:{sectionKey}", out var v) ? v as T : null;
        }

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> updater)
            where T : class
        {
            this.UpdateCalls++;
            var key = $"{fileName}:{sectionKey}";
            var next = updater(this._items.TryGetValue(key, out var v) ? v as T : null);
            this._items[key] = next;
            return next;
        }
    }
}
