// <copyright file="Batch74Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.IO;
using System.Text.Json;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ExtraEventPrizes;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Players;

/// <summary>Tests all three Batch #74 items: GiftCodes owed-claim crash safety, ExtraEventPrizes CompletePending write check, and BankTopUp stop-between-credit-and-remove safety.</summary>
[TestFixture]
internal sealed class Batch74Tests : ActionTestBase
{
    /// <summary>
    /// Batch 74 #1: GiftCodes claim-owed follows mark → deliver → save → clear.
    /// Tests failing at mark, clean delivery failure (Zen limit), and full delivery with restart safety.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GiftCodesOwedClaimFollowsMarkDeliverSaveClearAcrossStopsAsync()
    {
        var store = new ControlledStore();
        var fileName = $"b74-gc-{Guid.NewGuid():N}.json";
        var plugIn = new GiftCodesPlugIn
        {
            StateStore = store,
            Configuration = new GiftCodesConfiguration
            {
                FileName = fileName,
            },
        };
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;
        var login = this.Player.Account!.LoginName;

        // Seed one owed reward via JSON matching GiftCodesState schema.
        store.SeedRaw(fileName, GiftCodesPlugIn.SectionKey, JsonSerializer.Serialize(new
        {
            OwedByAccount = new Dictionary<string, object[]>
            {
                [login] =
                [
                    new { Id = "owed-1", Code = "TESTCODE", Zen = 1_500, Items = Array.Empty<object>() },
                ],
            },
        }));

        var startMoney = this.Player.Money;

        // Stop 1: fail the pre-delivery mark write -> nothing delivered, owed stays intact.
        store.FailNextUpdate = true;
        var (okMarkFail, _) = await plugIn.ClaimOwedAsync(this.Player).ConfigureAwait(false);
        this.World.Logger.Errors.Clear();
        var stateAfterMarkFail = store.ReadRaw(fileName, GiftCodesPlugIn.SectionKey);
        Assert.Multiple(() =>
        {
            Assert.That(okMarkFail, Is.False);
            Assert.That(this.Player.Money, Is.EqualTo(startMoney));
            Assert.That(stateAfterMarkFail, Does.Contain("owed-1"));
        });

        // Stop 2: clean delivery failure (Zen limit) -> mark cleared, owed stays intact for retry.
        this.World.Configuration.MaximumInventoryMoney = this.Player.Money + 10;
        var (okZenFail, _) = await plugIn.ClaimOwedAsync(this.Player).ConfigureAwait(false);
        var stateAfterZenFail = store.ReadRaw(fileName, GiftCodesPlugIn.SectionKey);
        Assert.Multiple(() =>
        {
            Assert.That(okZenFail, Is.False);
            Assert.That(this.Player.Money, Is.EqualTo(startMoney));
            Assert.That(stateAfterZenFail, Does.Contain("owed-1"));
            Assert.That(stateAfterZenFail, Does.Not.Contain("\"InProgressOwedIds\":[\"owed-1\"]"));
        });

        // Stop 3: simulate pre-existing crash between mark/save and clear (owed-1 still in InProgressOwedIds) -> never double-delivers.
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;
        store.SeedRaw(fileName, GiftCodesPlugIn.SectionKey, JsonSerializer.Serialize(new
        {
            OwedByAccount = new Dictionary<string, object[]>
            {
                [login] =
                [
                    new { Id = "owed-1", Code = "TESTCODE", Zen = 1_500, Items = Array.Empty<object>() },
                ],
            },
            InProgressOwedIds = new[] { "owed-1" },
        }));
        var (okRecoverSkip, _) = await plugIn.ClaimOwedAsync(this.Player).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(okRecoverSkip, Is.False);
            Assert.That(this.Player.Money, Is.EqualTo(startMoney));
        });

        // Happy path: mark -> deliver -> save -> clear delivers once and second claim finds nothing.
        store.SeedRaw(fileName, GiftCodesPlugIn.SectionKey, JsonSerializer.Serialize(new
        {
            OwedByAccount = new Dictionary<string, object[]>
            {
                [login] =
                [
                    new { Id = "owed-2", Code = "TESTCODE", Zen = 1_500, Items = Array.Empty<object>() },
                ],
            },
        }));
        var (okClaim, _) = await plugIn.ClaimOwedAsync(this.Player).ConfigureAwait(false);
        var (okSecond, _) = await plugIn.ClaimOwedAsync(this.Player).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(okClaim, Is.True);
            Assert.That(okSecond, Is.False);
            Assert.That(this.Player.Money, Is.EqualTo(startMoney + 1_500));
        });
    }

    /// <summary>
    /// Batch 74 #2: when persisting the cleared in-progress mark fails during CompletePending,
    /// the account is paused and the durable in-progress mark stays active across restart.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ExtraEventPrizesCompletePendingChecksInProgressWriteResultAsync()
    {
        var store = new ControlledStore();
        var fileName = $"b74-eep-{Guid.NewGuid():N}.json";
        var plugIn = new ExtraEventPrizesPlugIn
        {
            Configuration = new ExtraEventPrizesConfiguration
            {
                Enabled = true,
                BloodCastle = new HnmoRewardConfig { Zen = 900 },
            },
            StateStore = store,
            StateFileName = fileName,
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;
        ExtraEventPrizesPlugIn.ConfigureForContext(this.World, store, fileName);

        var grantRef = $"extraprize:b74-ip:{Guid.NewGuid():N}";
        this.Player.Account!.LoginName = "b74-user";
        var startMoney = this.Player.Money;

        // Allow pre-delivery InProgress write (#1), fail the CompletePending cleanup write (#2).
        store.FailInProgressWriteAfterCount = 1;

        var awarded = await ExtraEventPrizesPlugIn.TryAwardAsync(this.Player, ExtraEventPrizeKind.BloodCastle, grantRef).ConfigureAwait(false);
        this.World.Logger.Errors.Clear();

        var paused = store.Read<List<string>>(fileName, ExtraEventPrizesPlugIn.PausedAccountsSectionKey);
        var inProgress = store.Read<List<string>>(fileName, ExtraEventPrizesPlugIn.InProgressSectionKey);

        Assert.Multiple(() =>
        {
            Assert.That(awarded, Is.True);
            Assert.That(this.Player.Money, Is.EqualTo(startMoney + 900));
            Assert.That(paused, Is.Not.Null.And.Contains(this.Player.Account!.LoginName));
            Assert.That(inProgress, Is.Not.Null.And.Contains(grantRef));
        });

        // A retry after restart must never pay twice.
        store.FailInProgressWriteAfterCount = null;
        var restartedWorld = new PlayerWorld();
        ExtraEventPrizesPlugIn.ConfigureForContext(restartedWorld, store, fileName);
        var pending = ExtraEventPrizesPlugIn.GetPendingForCharacter(restartedWorld, this.Player.SelectedCharacter!.Id);
        Assert.That(pending.Where(p => p.GrantReference == grantRef), Is.Empty);
    }

    /// <summary>
    /// Batch 74 #3: BankTopUpPendingStore handles a stop between crediting and cleanup/removal
    /// without double-crediting or losing the record/receipt.
    /// </summary>
    [Test]
    public void BankTopUpStopBetweenCreditAndRemovalNeverCreditsTwiceOrLosesRecord()
    {
        var store = new ControlledStore();
        var fileName = $"b74-bank-{Guid.NewGuid():N}.json";
        var now = new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);
        var bankStore = new BankTopUpPendingStore(store, fileName);

        var (created, refusal) = bankStore.Create(
            "acc-1",
            100_000,
            100,
            new BankTopUpAccount { Bin = "970436", Number = "0123456789" },
            "HNMO",
            "ticket-1",
            now);
        Assert.Multiple(() =>
        {
            Assert.That(refusal, Is.EqualTo(BankTopUpPendingStore.CreateRefusal.None));
            Assert.That(created, Is.Not.Null);
        });

        const string txRef = "TX-B74-001";
        var firstFinish = bankStore.Finish(created!.Id, BankTopUpPendingStatus.Credited, "webhook", 100_000, now, txRef);

        // Simulate crash right here: receipt not yet cleared / entry still present in store, restarted store instance.
        var restartedStore = new BankTopUpPendingStore(store, fileName);
        var secondFinish = restartedStore.Finish(created.Id, BankTopUpPendingStatus.Credited, "webhook", 100_000, now.AddSeconds(5), txRef);
        var entryAfter = restartedStore.All().SingleOrDefault(e => e.Id == created.Id);

        Assert.Multiple(() =>
        {
            Assert.That(firstFinish, Is.EqualTo(BankTopUpPendingStatus.Credited));
            Assert.That(secondFinish, Is.Null, "A second credit attempt after restart must be refused.");
            Assert.That(entryAfter, Is.Not.Null, "Entry must not be lost after crash.");
            Assert.That(entryAfter!.Status, Is.EqualTo(BankTopUpPendingStatus.Credited));
            Assert.That(entryAfter.TransactionReference, Is.EqualTo(txRef));
        });

        // Once receipt is recorded after restart, FindReceipt identifies it deterministically.
        restartedStore.RecordReceipt(new BankTopUpTransferReceipt
        {
            Reference = txRef,
            Provider = "webhook",
            AmountVnd = 100_000,
            Code = created.Code,
            ReceivedUtc = now,
        });
        var receipt = restartedStore.FindReceipt(txRef);
        Assert.That(receipt, Is.Not.Null);
        Assert.That(receipt!.AmountVnd, Is.EqualTo(100_000));
    }

    private sealed class ControlledStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _json = new(StringComparer.Ordinal);
        private int _inProgressWrites;

        public bool FailNextUpdate { get; set; }

        public int? FailInProgressWriteAfterCount { get; set; }

        public void SeedRaw(string? fileName, string sectionKey, string rawJson)
            => this._json[$"{fileName}:{sectionKey}"] = rawJson;

        public string ReadRaw(string? fileName, string sectionKey)
            => this._json.TryGetValue($"{fileName}:{sectionKey}", out var v) ? v : string.Empty;

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._json.TryGetValue($"{fileName}:{sectionKey}", out var v)
                ? JsonSerializer.Deserialize<T>(v)
                : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> updater)
            where T : class
        {
            if (this.FailNextUpdate)
            {
                this.FailNextUpdate = false;
                throw new IOException("Simulated state write failure.");
            }

            if (string.Equals(sectionKey, ExtraEventPrizesPlugIn.InProgressSectionKey, StringComparison.Ordinal))
            {
                this._inProgressWrites++;
                if (this.FailInProgressWriteAfterCount is { } limit && this._inProgressWrites > limit)
                {
                    throw new IOException("Simulated in-progress write failure.");
                }
            }

            var key = $"{fileName}:{sectionKey}";
            var current = this._json.TryGetValue(key, out var raw) ? JsonSerializer.Deserialize<T>(raw) : null;
            var next = updater(current);
            this._json[key] = JsonSerializer.Serialize(next);
            return next;
        }
    }
}
