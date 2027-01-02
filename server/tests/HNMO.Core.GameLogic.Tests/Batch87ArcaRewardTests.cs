// <copyright file="Batch87ArcaRewardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;
using HNMO.Pathfinding;

/// <summary>Tests Batch #87: durable Arca Battle winner rewards (full bag, offline, failing call, restart, never twice).</summary>
[TestFixture]
internal sealed class Batch87ArcaRewardTests : ActionTestBase
{
    /// <summary>Full bag keeps reward Pending; retry once room is available grants exactly once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FullBagStaysPendingAndPaysOnceWhenRoomOpensAsync()
    {
        var store = new SharedStore();
        var session = new ArcaBattleSession(store, "arca-fullbag.json", this.World.Clock);
        var charName = this.Player.SelectedCharacter!.Name;
        var t0 = this.World.Clock.UtcNow;

        session.OpenRegistration(TimeSpan.FromMinutes(10), "battle-fullbag");
        Assert.That(session.TryRegisterPlayer(this.Player, "WinGuild"), Is.True);
        Assert.That(session.TryStartBattle(t0), Is.True);
        Assert.That(await session.TryEnterBattleMapAsync(this.Player, this.World.FirstMap, new Point(110, 110)).ConfigureAwait(false), Is.True);
        Assert.That(session.Engine.TryCaptureObelisk(1, "WinGuild"), Is.True);
        Assert.That(session.Engine.TryEndBattle(), Is.Not.Null);

        // First attempt: bag is full (returns false).
        var granted1 = await session.TryGrantWinnerRewardsOnceAsync((_, _) => ValueTask.FromResult(false)).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(granted1, Is.Zero);
            Assert.That(session.GetRewardRecord("battle-fullbag", charName)!.Status, Is.EqualTo(ArcaBattleRewardStatus.Pending));
            Assert.That(session.RewardsGranted, Is.False);
        });

        // Second attempt: room is available -> pays once.
        var payouts = 0;
        var granted2 = await session.TryGrantWinnerRewardsOnceAsync((_, _) =>
        {
            payouts++;
            return ValueTask.FromResult(true);
        }).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(granted2, Is.EqualTo(1));
            Assert.That(payouts, Is.EqualTo(1));
            Assert.That(session.GetRewardRecord("battle-fullbag", charName)!.Status, Is.EqualTo(ArcaBattleRewardStatus.Granted));
            Assert.That(session.RewardsGranted, Is.True);
        });

        // Third attempt: never pays twice.
        var granted3 = await session.TryGrantWinnerRewardsOnceAsync((_, _) =>
        {
            payouts++;
            return ValueTask.FromResult(true);
        }).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(granted3, Is.Zero);
            Assert.That(payouts, Is.EqualTo(1));
        });
    }

    /// <summary>An offline registered winner is recorded Pending and claims reward on next login.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OfflineWinnerClaimsOnNextLoginAsync()
    {
        var store = new SharedStore();
        var session = new ArcaBattleSession(store, "arca-offline.json", this.World.Clock);
        var charName = this.Player.SelectedCharacter!.Name;
        var t0 = this.World.Clock.UtcNow;

        session.OpenRegistration(TimeSpan.FromMinutes(10), "battle-offline");
        Assert.That(session.TryRegisterCharacter(charName, "WinGuild"), Is.True);
        Assert.That(session.TryStartBattle(t0), Is.True);
        Assert.That(session.Engine.TryCaptureObelisk(1, "WinGuild"), Is.True);
        Assert.That(session.Engine.TryEndBattle(), Is.Not.Null);

        // Player did not enter / is offline at battle end.
        var atEnd = await session.TryGrantWinnerRewardsOnceAsync((_, _) => ValueTask.FromResult(true)).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(atEnd, Is.Zero);
            Assert.That(session.GetRewardRecord("battle-offline", charName)!.Status, Is.EqualTo(ArcaBattleRewardStatus.Pending));
        });

        // Next login delivers the owed reward once.
        var payouts = 0;
        var onLogin1 = await session.ClaimPendingRewardsOnLoginAsync(this.Player, (_, _) =>
        {
            payouts++;
            return ValueTask.FromResult(true);
        }).ConfigureAwait(false);
        var onLogin2 = await session.ClaimPendingRewardsOnLoginAsync(this.Player, (_, _) =>
        {
            payouts++;
            return ValueTask.FromResult(true);
        }).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(onLogin1, Is.EqualTo(1));
            Assert.That(onLogin2, Is.Zero);
            Assert.That(payouts, Is.EqualTo(1));
        });
    }

    /// <summary>A throwing delivery call becomes Unknown (never blind retry); explicit reconciliation settles it without double payout.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FailingCallStaysPendingAndRetriesOnceAsync()
    {
        var store = new SharedStore();
        var session = new ArcaBattleSession(store, "arca-fail.json", this.World.Clock);
        var charName = this.Player.SelectedCharacter!.Name;
        var t0 = this.World.Clock.UtcNow;

        session.OpenRegistration(TimeSpan.FromMinutes(10), "battle-fail");
        Assert.That(session.TryRegisterPlayer(this.Player, "WinGuild"), Is.True);
        Assert.That(session.TryStartBattle(t0), Is.True);
        Assert.That(await session.TryEnterBattleMapAsync(this.Player, this.World.FirstMap, new Point(112, 112)).ConfigureAwait(false), Is.True);
        Assert.That(session.Engine.TryCaptureObelisk(1, "WinGuild"), Is.True);
        Assert.That(session.Engine.TryEndBattle(), Is.Not.Null);

        var attempts = 0;
        var first = await session.TryGrantWinnerRewardsOnceAsync((_, _) =>
        {
            attempts++;
            throw new InvalidOperationException("error after possible save");
        }).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(first, Is.Zero);
            Assert.That(attempts, Is.EqualTo(1));
            Assert.That(session.GetRewardRecord("battle-fail", charName)!.Status, Is.EqualTo(ArcaBattleRewardStatus.Unknown));
        });

        // Blind retry does NOT run while Unknown.
        var blindRetry = await session.TryGrantWinnerRewardsOnceAsync((_, _) =>
        {
            attempts++;
            return ValueTask.FromResult(true);
        }).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(blindRetry, Is.Zero);
            Assert.That(attempts, Is.EqualTo(1));
        });

        // Explicit reconciliation confirming it was NOT given returns it to Pending so retry delivers once.
        Assert.That(session.ResolveUnknownReward("battle-fail", charName, wasGiven: false), Is.True);
        var second = await session.TryGrantWinnerRewardsOnceAsync((_, _) =>
        {
            attempts++;
            return ValueTask.FromResult(true);
        }).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(second, Is.EqualTo(1));
            Assert.That(attempts, Is.EqualTo(2));
            Assert.That(session.GetRewardRecord("battle-fail", charName)!.Status, Is.EqualTo(ArcaBattleRewardStatus.Granted));
        });
    }

    /// <summary>After a restart (new session instance over the same store), paid players are never paid again.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RestartPreservesPaidStatusAndNeverPaysTwiceAsync()
    {
        var store = new SharedStore();
        var charName = this.Player.SelectedCharacter!.Name;
        var t0 = this.World.Clock.UtcNow;

        var sessionBeforeRestart = new ArcaBattleSession(store, "arca-restart.json", this.World.Clock);
        sessionBeforeRestart.OpenRegistration(TimeSpan.FromMinutes(10), "battle-restart");
        Assert.That(sessionBeforeRestart.TryRegisterPlayer(this.Player, "WinGuild"), Is.True);
        Assert.That(sessionBeforeRestart.TryStartBattle(t0), Is.True);
        Assert.That(await sessionBeforeRestart.TryEnterBattleMapAsync(this.Player, this.World.FirstMap, new Point(115, 115)).ConfigureAwait(false), Is.True);
        Assert.That(sessionBeforeRestart.Engine.TryCaptureObelisk(1, "WinGuild"), Is.True);
        Assert.That(sessionBeforeRestart.Engine.TryEndBattle(), Is.Not.Null);
        Assert.That(await sessionBeforeRestart.TryGrantWinnerRewardsOnceAsync((_, _) => ValueTask.FromResult(true)).ConfigureAwait(false), Is.EqualTo(1));

        // Simulate server restart: brand new session over the same durable store.
        var sessionAfterRestart = new ArcaBattleSession(store, "arca-restart.json", this.World.Clock);
        var paidAgain = await sessionAfterRestart.ClaimPendingRewardsOnLoginAsync(this.Player, (_, _) => ValueTask.FromResult(true)).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(paidAgain, Is.Zero);
            Assert.That(sessionAfterRestart.GetRewardRecord("battle-restart", charName)!.Status, Is.EqualTo(ArcaBattleRewardStatus.Granted));
        });
    }

    private sealed class SharedStore : IHnmoStateStore
    {
        private readonly Dictionary<string, object?> _items = new(StringComparer.Ordinal);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._items.TryGetValue($"{fileName}:{sectionKey}", out var v) ? v as T : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> updater)
            where T : class
        {
            var key = $"{fileName}:{sectionKey}";
            var next = updater(this._items.TryGetValue(key, out var v) ? v as T : null);
            this._items[key] = next;
            return next;
        }
    }
}
