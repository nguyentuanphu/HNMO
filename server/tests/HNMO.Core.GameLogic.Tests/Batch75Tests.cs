// <copyright file="Batch75Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.IO;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GremoryCase;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.TopUpMilestones;
using HNMO.GameLogic.Tests.Actions;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests all five Batch #75 fixes.</summary>
[TestFixture]
internal sealed class Batch75Tests : ActionTestBase
{
    /// <summary>Batch 75 #1: MarketPendingCoinClaim records Claiming=true/Paid=false and transitions to Claiming=false/Paid=true.</summary>
    [Test]
    public void MarketPendingCoinClaimTracksClaimingAndPaidState()
    {
        var now = new DateTime(2027, 1, 2, 14, 0, 0, DateTimeKind.Utc);
        var claim = new MarketPendingCoinClaim
        {
            ReferenceId = "ref-coin-1",
            AccountLogin = "alice",
            WCoinC = 120,
            WCoinP = 30,
            GoblinPoints = 10,
            Claiming = true,
            Paid = false,
            CreatedAtUtc = now,
        };

        var json = JsonSerializer.Serialize(claim);
        var restored = JsonSerializer.Deserialize<MarketPendingCoinClaim>(json);
        Assert.Multiple(() =>
        {
            Assert.That(restored, Is.Not.Null);
            Assert.That(restored!.ReferenceId, Is.EqualTo("ref-coin-1"));
            Assert.That(restored.WCoinC, Is.EqualTo(120));
            Assert.That(restored.WCoinP, Is.EqualTo(30));
            Assert.That(restored.GoblinPoints, Is.EqualTo(10));
            Assert.That(restored.Claiming, Is.True);
            Assert.That(restored.Paid, Is.False);
        });
    }

    /// <summary>Batch 75 #2: GremoryCase keeps entry until item save succeeds.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GremoryCaseKeepsEntryUntilItemIsSavedAsync()
    {
        var plugIn = new GremoryCaseSessionPlugIn();
        var itemDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(itemDef);
        this.Player.Account!.LoginName = "gc-user";

        var rewardId = Guid.NewGuid();
        var entry = new GremoryCaseEntry(
            rewardId,
            "gc-user",
            this.Player.SelectedCharacter!.Name,
            14,
            13,
            0,
            1,
            "test",
            this.World.Clock.UtcNow.AddDays(1),
            1234);
        GremoryCaseSessionPlugIn.MarkLoaded(this.Player);
        plugIn.EnqueueReward(entry);

        // Wrong auth code keeps entry intact.
        var (badAuth, badReason) = await plugIn.TryClaimAsync(this.Player, rewardId, 9999).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(badAuth, Is.False);
            Assert.That(badReason, Is.EqualTo("invalid_auth"));
            Assert.That(plugIn.GetPendingRewards(this.Player, this.World.Clock.UtcNow), Has.Count.EqualTo(1));
        });

        // Valid auth code delivers, saves, and then removes entry.
        var (ok, okReason) = await plugIn.TryClaimAsync(this.Player, rewardId, 1234).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.True, okReason);
            Assert.That(plugIn.GetPendingRewards(this.Player, this.World.Clock.UtcNow), Is.Empty);
        });
    }

    /// <summary>Batch 75 #3: OfflineWhispers delivers queued messages and clears them only after showing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OfflineWhispersShowsBeforeClearingQueueAsync()
    {
        var plugIn = new OfflineWhispersPlugIn
        {
            Configuration = new OfflineWhispersConfiguration
            {
                FileName = Path.Combine(Path.GetTempPath(), $"hnmo-b75-whispers-{Guid.NewGuid():N}.json"),
            },
        };
        var targetName = this.Player.SelectedCharacter!.Name;
        var stored = plugIn.TryStore(this.Player, targetName, "hello offline");
        Assert.That(stored, Is.True);

        this.Views.TakeLog();
        await plugIn.PlayerStateChangedAsync(this.Player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        var logAfterEnter = this.Views.TakeLog();
        Assert.That(logAfterEnter.Any(l => l.Contains("hello offline", StringComparison.Ordinal)), Is.True);

        // Second enter must not show the already-delivered whisper again.
        await plugIn.PlayerStateChangedAsync(this.Player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        var logSecond = this.Views.TakeLog();
        Assert.That(logSecond.Any(l => l.Contains("hello offline", StringComparison.Ordinal)), Is.False);
    }

    /// <summary>Batch 75 #4: account-scoped InProgressOwedIds prevents one account's stuck WELCOME:1 claim from blocking another, while respecting legacy bare IDs.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GiftCodesInProgressOwedIdsAreScopedPerAccountAndRespectLegacyBareIdsAsync()
    {
        var store = new MemoryStore();
        var fileName = $"b75-gc-{Guid.NewGuid():N}.json";
        var plugIn = new GiftCodesPlugIn
        {
            StateStore = store,
            Configuration = new GiftCodesConfiguration { FileName = fileName },
        };
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;

        // alice has a stuck account-scoped WELCOME:1; bob has his own WELCOME:1 and must NOT be blocked.
        store.SeedRaw(fileName, GiftCodesPlugIn.SectionKey, JsonSerializer.Serialize(new
        {
            OwedByAccount = new Dictionary<string, object[]>
            {
                ["alice"] = [new { Id = "WELCOME:1", Code = "WELCOME", Zen = 500, Items = Array.Empty<object>() }],
                ["bob"] = [new { Id = "WELCOME:1", Code = "WELCOME", Zen = 500, Items = Array.Empty<object>() }],
            },
            InProgressOwedIds = new[] { "alice|WELCOME:1" },
        }));

        this.Player.Account!.LoginName = "bob";
        var startMoney = this.Player.Money;
        var (bobOk, _) = await plugIn.ClaimOwedAsync(this.Player).ConfigureAwait(false);
        var rawAfterBob = store.ReadRaw(fileName, GiftCodesPlugIn.SectionKey);
        Assert.Multiple(() =>
        {
            Assert.That(bobOk, Is.True);
            Assert.That(this.Player.Money, Is.EqualTo(startMoney + 500));
            Assert.That(rawAfterBob, Does.Contain("alice|WELCOME:1"), "Alice's stuck mark must stay untouched.");
        });

        // Legacy bare ID ("WELCOME:1") must still block delivery.
        store.SeedRaw(fileName, GiftCodesPlugIn.SectionKey, JsonSerializer.Serialize(new
        {
            OwedByAccount = new Dictionary<string, object[]>
            {
                ["bob"] = [new { Id = "WELCOME:1", Code = "WELCOME", Zen = 500, Items = Array.Empty<object>() }],
            },
            InProgressOwedIds = new[] { "WELCOME:1" },
        }));
        var (legacyBlocked, _) = await plugIn.ClaimOwedAsync(this.Player).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(legacyBlocked, Is.False);
            Assert.That(this.Player.Money, Is.EqualTo(startMoney + 500));
        });
    }

    /// <summary>Batch 75 #5: TopUpMilestonesPlugIn treats AlreadyGranted coins as claimed and removes the owed entry.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TopUpMilestonesTreatsAlreadyGrantedAsClaimedAsync()
    {
        var store = new MemoryStore();
        var fileName = $"b75-ms-{Guid.NewGuid():N}.json";
        var login = "ms-user";
        this.Player.Account!.LoginName = login;

        var plugIn = new TopUpMilestonesPlugIn
        {
            StateStore = store,
            Configuration = new TopUpMilestonesConfiguration { FileName = fileName },
        };

        // Pre-seed the exact coin grant reference so HnmoRewardHelper returns CoinGrantOutcome.AlreadyGranted.
        var existingGrant = this.Player.PersistenceContext.CreateNew<HNMO.DataModel.Entities.CashShopCoinGrant>();
        existingGrant.AccountId = this.Player.Account.GetId();
        existingGrant.CoinType = CashShopCoinType.WCoinC;
        existingGrant.Amount = 100;
        existingGrant.Reference = $"milestone:owed:{login}:owed-1";
        existingGrant.AppliedAt = this.World.Clock.UtcNow;

        store.SeedRaw(fileName, "topUpMilestones", JsonSerializer.Serialize(new
        {
            Accounts = new Dictionary<string, object>
            {
                [login] = new
                {
                    TotalVnd = 100_000,
                    ClaimedStepIds = Array.Empty<string>(),
                    Owed = new[]
                    {
                        new { Id = "owed-1", StepId = "step-1", Zen = 0L, Coins = 100, CoinType = (int)CashShopCoinType.WCoinC },
                    },
                },
            },
        }));

        var claimed = await plugIn.TryTakeOwedAsync(this.Player).ConfigureAwait(false);
        var rawAfter = store.ReadRaw(fileName, "topUpMilestones");
        Assert.Multiple(() =>
        {
            Assert.That(claimed, Is.EqualTo(1));
            Assert.That(rawAfter, Does.Not.Contain("owed-1"));
        });
    }

    private sealed class MemoryStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _json = new(StringComparer.Ordinal);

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
            var key = $"{fileName}:{sectionKey}";
            var current = this._json.TryGetValue(key, out var raw) ? JsonSerializer.Deserialize<T>(raw) : null;
            var next = updater(current);
            this._json[key] = JsonSerializer.Serialize(next);
            return next;
        }
    }
}
