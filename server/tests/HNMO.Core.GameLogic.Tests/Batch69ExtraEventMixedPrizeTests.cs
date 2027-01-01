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

        store.FailSection = ExtraEventPrizesPlugIn.SectionKey;
        var first = await ExtraEventPrizesPlugIn.DeliverPendingOnLoginAsync(this.Player).ConfigureAwait(false);
        this.World.Logger.Errors.Clear();

        store.FailSection = null;
        var second = await ExtraEventPrizesPlugIn.DeliverPendingOnLoginAsync(this.Player).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(first, Is.EqualTo(1));
            Assert.That(second, Is.Zero);
            Assert.That(this.Player.Money, Is.EqualTo(600));
        });
    }

    private sealed class MemoryStore : IHnmoStateStore
    {
        private readonly Dictionary<string, object?> _items = new(StringComparer.Ordinal);

        public string? FailSection { get; set; }

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._items.TryGetValue($"{fileName}:{sectionKey}", out var v) ? v as T : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> updater)
            where T : class
        {
            if (string.Equals(this.FailSection, sectionKey, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Simulated award-ledger write failure.");
            }

            var key = $"{fileName}:{sectionKey}";
            var next = updater(this._items.TryGetValue(key, out var v) ? v as T : null);
            this._items[key] = next;
            return next;
        }
    }
}
