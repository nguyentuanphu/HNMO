// <copyright file="Batch69ExtraEventMixedPrizeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ExtraEventPrizes;
using HNMO.GameLogic.Tests.Actions;

/// <summary>Tests Batch #69 Critical #2: mixed prizes with already-granted coins deliver remaining Zen/items without re-paying coins, and failed delivered-mark pauses account.</summary>
[TestFixture]
internal sealed class Batch69ExtraEventMixedPrizeTests : ActionTestBase
{
    /// <summary>When coins were already granted for a mixed pending prize, login delivery awards Zen cleanly without paying coins again.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MixedPrizeWithCoinsAlreadyGrantedDeliversZenOnlyAsync()
    {
        var store = new MemoryStore();
        this.Player.Account!.LoginName = "mixed-acc";
        this.Player.Account.WCoinC = 150;
        this.Player.SelectedCharacter!.Inventory!.Money = 500;
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;

        ExtraEventPrizesPlugIn.ConfigureForContext(this.World, store, "eep.json");
        var grantRef = $"extraprize:mixed:{Guid.NewGuid():N}";

        ExtraEventPrizesPlugIn.TryQueuePendingPrize(
            this.World,
            new PendingExtraEventPrize
            {
                GrantReference = grantRef,
                CharacterId = this.Player.SelectedCharacter.Id,
                AccountLogin = "mixed-acc",
                Kind = ExtraEventPrizeKind.BloodCastle,
                Zen = 2_000,
                Coins = 50,
                CoinType = CashShopCoinType.WCoinC,
                CoinsAlreadyGranted = true,
                Reason = "Extra event prize: BloodCastle",
                CreatedAtUtc = this.World.Clock.UtcNow,
            });

        var delivered = await ExtraEventPrizesPlugIn.DeliverPendingOnLoginAsync(this.Player).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(delivered, Is.EqualTo(1));
            Assert.That(this.Player.Money, Is.EqualTo(2_500));
            Assert.That(this.Player.Account.WCoinC, Is.EqualTo(150));
            Assert.That(ExtraEventPrizesPlugIn.GetPendingForCharacter(this.World, this.Player.SelectedCharacter.Id), Is.Empty);
        });
    }

    /// <summary>When persisting the delivered mark fails, the account is paused so a subsequent login never pays a second time.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FailedDeliveredMarkPausesAccountAgainstDoublePayAsync()
    {
        var store = new MemoryStore();
        this.Player.Account!.LoginName = "pause-acc";
        this.Player.SelectedCharacter!.Inventory!.Money = 100;
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;

        ExtraEventPrizesPlugIn.ConfigureForContext(this.World, store, "eep-fail.json");
        var grantRef = $"extraprize:failmark:{Guid.NewGuid():N}";
        ExtraEventPrizesPlugIn.TryQueuePendingPrize(
            this.World,
            new PendingExtraEventPrize
            {
                GrantReference = grantRef,
                CharacterId = this.Player.SelectedCharacter.Id,
                AccountLogin = "pause-acc",
                Kind = ExtraEventPrizeKind.DevilSquare,
                Zen = 500,
                Reason = "Extra event prize: DevilSquare",
                CreatedAtUtc = this.World.Clock.UtcNow,
            });

        store.FailSections.Add(ExtraEventPrizesPlugIn.SectionKey);
        var first = await ExtraEventPrizesPlugIn.DeliverPendingOnLoginAsync(this.Player).ConfigureAwait(false);
        this.World.Logger.Errors.Clear();

        store.FailSections.Clear();
        var second = await ExtraEventPrizesPlugIn.DeliverPendingOnLoginAsync(this.Player).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(first, Is.EqualTo(1));
            Assert.That(second, Is.Zero);
            Assert.That(this.Player.Money, Is.EqualTo(600));
        });
    }

    /// <summary>
    /// Refusing writes to awarded only, pending only, or both (and even paused accounts) still never double-pays
    /// after a simulated realm restart with a brand-new context and ledger.
    /// </summary>
    /// <param name="failAwarded">Whether saving the awarded list fails.</param>
    /// <param name="failPending">Whether saving the pending list fails.</param>
    /// <param name="failPaused">Whether saving the paused-accounts list fails.</param>
    /// <returns>The task.</returns>
    [TestCase(true, false, false)]
    [TestCase(false, true, false)]
    [TestCase(true, true, false)]
    [TestCase(true, true, true)]
    public async Task WriteFailuresSurviveRestartWithoutDoublePayAsync(bool failAwarded, bool failPending, bool failPaused)
    {
        var store = new MemoryStore();
        var accountLogin = $"restart-acc-{failAwarded}-{failPending}-{failPaused}";
        this.Player.Account!.LoginName = accountLogin;
        this.Player.SelectedCharacter!.Inventory!.Money = 100;
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;
        var charId = this.Player.SelectedCharacter.Id;

        var fileName = $"eep-restart-{failAwarded}-{failPending}-{failPaused}.json";
        ExtraEventPrizesPlugIn.ConfigureForContext(this.World, store, fileName);
        var grantRef = $"extraprize:restart:{Guid.NewGuid():N}";
        ExtraEventPrizesPlugIn.TryQueuePendingPrize(
            this.World,
            new PendingExtraEventPrize
            {
                GrantReference = grantRef,
                CharacterId = charId,
                AccountLogin = accountLogin,
                Kind = ExtraEventPrizeKind.BloodCastle,
                Zen = 750,
                Reason = "Extra event prize: BloodCastle",
                CreatedAtUtc = this.World.Clock.UtcNow,
            });

        if (failAwarded)
        {
            store.FailSections.Add(ExtraEventPrizesPlugIn.SectionKey);
        }

        if (failPending)
        {
            store.FailSections.Add(ExtraEventPrizesPlugIn.PendingSectionKey);
        }

        if (failPaused)
        {
            store.FailSections.Add(ExtraEventPrizesPlugIn.PausedAccountsSectionKey);
        }

        var first = await ExtraEventPrizesPlugIn.DeliverPendingOnLoginAsync(this.Player).ConfigureAwait(false);
        this.World.Logger.Errors.Clear();

        // Simulate a realm restart: brand-new world/context (so brand-new AwardLedger) bound to the same store.
        store.FailSections.Clear();
        var restartedWorld = new Players.PlayerWorld();
        restartedWorld.Configuration.MaximumInventoryMoney = 2_000_000_000;
        ExtraEventPrizesPlugIn.ConfigureForContext(restartedWorld, store, fileName);
        var restartedCharacter = restartedWorld.Character();
        restartedCharacter.Id = charId;
        restartedCharacter.Name = this.Player.SelectedCharacter.Name;
        restartedCharacter.Inventory!.Money = this.Player.Money;
        var (restartedPlayer, _) = await restartedWorld.EnterAsync(restartedCharacter).ConfigureAwait(false);
        try
        {
            restartedPlayer.Account!.LoginName = accountLogin;

            var second = await ExtraEventPrizesPlugIn.DeliverPendingOnLoginAsync(restartedPlayer).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(first, Is.EqualTo(1));
                Assert.That(second, Is.Zero);
                Assert.That(restartedPlayer.Money, Is.EqualTo(850));
            });
        }
        finally
        {
            await restartedPlayer.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>When persisting the pre-delivery in-progress marker fails, no Zen or coins are granted.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FailedPreDeliveryInProgressWriteBlocksDeliveryAsync()
    {
        var store = new MemoryStore();
        this.Player.Account!.LoginName = "pre-fail-acc";
        this.Player.SelectedCharacter!.Inventory!.Money = 200;
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;

        ExtraEventPrizesPlugIn.ConfigureForContext(this.World, store, "eep-prefail.json");
        ExtraEventPrizesPlugIn.TryQueuePendingPrize(
            this.World,
            new PendingExtraEventPrize
            {
                GrantReference = $"extraprize:prefail:{Guid.NewGuid():N}",
                CharacterId = this.Player.SelectedCharacter.Id,
                AccountLogin = "pre-fail-acc",
                Kind = ExtraEventPrizeKind.ChaosCastle,
                Zen = 900,
                CreatedAtUtc = this.World.Clock.UtcNow,
            });

        store.FailSections.Add(ExtraEventPrizesPlugIn.InProgressSectionKey);
        var delivered = await ExtraEventPrizesPlugIn.DeliverPendingOnLoginAsync(this.Player).ConfigureAwait(false);
        this.World.Logger.Errors.Clear();

        Assert.Multiple(() =>
        {
            Assert.That(delivered, Is.Zero);
            Assert.That(this.Player.Money, Is.EqualTo(200));
        });
    }

    private sealed class MemoryStore : IHnmoStateStore
    {
        private readonly Dictionary<string, object?> _items = new(StringComparer.Ordinal);

        public HashSet<string> FailSections { get; } = new(StringComparer.Ordinal);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._items.TryGetValue($"{fileName}:{sectionKey}", out var v) ? v as T : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> updater)
            where T : class
        {
            if (this.FailSections.Contains(sectionKey))
            {
                throw new InvalidOperationException($"Simulated write failure for {sectionKey}.");
            }

            var key = $"{fileName}:{sectionKey}";
            var next = updater(this._items.TryGetValue(key, out var v) ? v as T : null);
            this._items[key] = next;
            return next;
        }
    }
}
