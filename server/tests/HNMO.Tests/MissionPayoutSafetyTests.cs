// <copyright file="MissionPayoutSafetyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.Persistence;

/// <summary>
/// Safety tests for <see cref="MissionsPlugIn"/> payouts: concurrent double-claims, crash recovery after DB commit
/// before JSON save, and refused coin-grant database writes keeping rewards waiting in <c>Owed</c>.
/// </summary>
[TestFixture]
public sealed class MissionPayoutSafetyTests
{
    /// <summary>Two concurrent claims for the same completed mission give Zen exactly once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ClaimMission_TwoConcurrentClicks_GivesOnceAsync()
    {
        var (player, plugIn, characterId, _) = await CreateFixtureAsync().ConfigureAwait(false);
        var now = DateTime.UtcNow;
        plugIn.GetEngine().AddProgress(characterId.ToString(), MissionKind.KillMonsters, 1, null, now);
        var commitCount = 0;
        plugIn.CommitForTests = (_, _) =>
        {
            Interlocked.Increment(ref commitCount);
            return ValueTask.FromResult<AssetCommitStatus?>(AssetCommitStatus.Committed);
        };

        var results = await Task.WhenAll(
            Task.Run(() => plugIn.ClaimMissionAsync(player, "daily-kill").AsTask()),
            Task.Run(() => plugIn.ClaimMissionAsync(player, "daily-kill").AsTask())).ConfigureAwait(false);

        Assert.That(results.Count(r => r == MissionClaimResult.Ok), Is.EqualTo(1));
        Assert.That(commitCount, Is.EqualTo(1));
        Assert.That(player.Money, Is.EqualTo(5000));
    }

    /// <summary>If the DB commit proof already exists (stop before JSON save), retrying does not give Zen again.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ClaimMission_StopAfterDbCommitBeforeJsonSave_GivesNothingMoreAsync()
    {
        var (player, plugIn, characterId, _) = await CreateFixtureAsync().ConfigureAwait(false);
        var now = DateTime.UtcNow;
        var engine = plugIn.GetEngine();
        var cid = characterId.ToString();
        engine.AddProgress(cid, MissionKind.KillMonsters, 1, null, now);
        var dayKey = engine.Clock.DayKey(now);
        var reference = $"mission:{cid}:{dayKey}:daily-kill";
        var operationId = EscrowContractsPlugIn.DeterministicOperationId($"mission:{reference}");

        var proof = player.PersistenceContext.CreateNew<AssetOperation>();
        proof.Id = operationId;
        proof.AccountId = player.Account!.GetId();
        proof.Kind = "mission-reward";
        proof.PayloadHash = "hash";
        proof.Source = "game";
        proof.Detail = "{}";
        proof.CreatedAt = now;
        await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);

        plugIn.CommitForTests = (_, _) => throw new AssertionException("Commit should be skipped when AssetOperation proof already exists.");

        var result = await plugIn.ClaimMissionAsync(player, "daily-kill").ConfigureAwait(false);

        Assert.That(result, Is.EqualTo(MissionClaimResult.Ok));
        Assert.That(player.Money, Is.EqualTo(0));
    }

    /// <summary>If the coin database refuses a calendar reward, the grant stays waiting in Owed instead of being dropped.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ClaimCalendar_WhenCoinGrantRefused_KeepsGrantOwedAsync()
    {
        var (player, plugIn, _, login) = await CreateFixtureAsync().ConfigureAwait(false);
        plugIn.GrantCoinsForTests = _ => ValueTask.FromResult(false);

        var result = await plugIn.ClaimCalendarAsync(player).ConfigureAwait(false);

        Assert.That(result, Is.EqualTo(MissionClaimResult.Ok));
        var owed = plugIn.GetEngine().TakeOwed(login, DateTime.UtcNow);
        Assert.That(owed, Has.Count.EqualTo(1));
        Assert.That(owed[0].Amount, Is.EqualTo(25));
    }

    /// <summary>If the coin database refuses an owed grant (e.g. online time coins), ReturnOwed keeps it waiting for retry.</summary>
    [Test]
    public void OnlineTimeGrant_WhenCoinGrantRefused_ReturnOwedKeepsItWaiting()
    {
        var engine = new MissionEngine(
            new MissionsConfiguration
            {
                FileName = string.Empty,
                EarnedDailyCap = 500,
                Missions = [],
            },
            new MissionStore());
        var now = DateTime.UtcNow;
        var grant = new CoinGrant("online_user", CashShopCoinType.GoblinPoints, 40, "Online time", "online:online_user:1");

        Assert.That(engine.ReserveOrOwe(grant, now), Is.True);
        engine.ReturnOwed(grant, now);
        engine.ReturnOwed(grant, now); // idempotent: never duplicates the owed entry

        var retry = engine.TakeOwed("online_user", now);
        Assert.That(retry, Has.Count.EqualTo(1));
        Assert.That(retry[0].Reference, Is.EqualTo(grant.Reference));
        Assert.That(retry[0].Amount, Is.EqualTo(40));
    }

    /// <summary>An unknown commit that actually wrote its DB proof leaves the mission unclaimed; the next click gives nothing more and marks it claimed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ClaimMission_UnknownCommitThatCommitted_SecondClickGivesNothingMoreAsync()
    {
        var (player, plugIn, characterId, _) = await CreateFixtureAsync().ConfigureAwait(false);
        var now = DateTime.UtcNow;
        var cid = characterId.ToString();
        var engine = plugIn.GetEngine();
        engine.AddProgress(cid, MissionKind.KillMonsters, 1, null, now);
        var accountId = player.Account!.GetId();
        var opId = Guid.Empty;
        var moneyBeforeDisconnect = 0;

        plugIn.CommitForTests = async (p, request) =>
        {
            opId = request.OperationId;
            moneyBeforeDisconnect = p.Money;
            var proof = p.PersistenceContext.CreateNew<AssetOperation>();
            proof.Id = request.OperationId;
            proof.AccountId = accountId;
            proof.Kind = request.Kind;
            proof.PayloadHash = request.PayloadHash;
            proof.Source = request.Source;
            proof.Detail = "{}";
            proof.CreatedAt = now;
            await p.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);
            return null;
        };

        var first = await plugIn.ClaimMissionAsync(player, "daily-kill").ConfigureAwait(false);
        Assert.That(first, Is.EqualTo(MissionClaimResult.BagFull));
        Assert.That(moneyBeforeDisconnect, Is.EqualTo(5000));
        Assert.That(player.SavesDisabled, Is.True);

        // Simulate reconnect after lost outcome: fresh player session sharing the same DB context (proof already exists).
        AssetOperationCommitter.ClearUncertain(accountId, opId);
        var reconnected = await PlayerTestHelper.CreatePlayerAsync(player.GameContext, characterId).ConfigureAwait(false);
        reconnected.Account = player.Account;

        plugIn.CommitForTests = (_, _) => throw new AssertionException("Second click must not commit again when proof exists.");
        var second = await plugIn.ClaimMissionAsync(reconnected, "daily-kill").ConfigureAwait(false);
        Assert.That(second, Is.EqualTo(MissionClaimResult.Ok));
        Assert.That(reconnected.Money, Is.EqualTo(0));
    }

    /// <summary>An unknown commit that did NOT write to the DB leaves the mission unclaimed; the next click delivers it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ClaimMission_UnknownCommitThatDidNotCommit_SecondClickGivesItAsync()
    {
        var (player, plugIn, characterId, _) = await CreateFixtureAsync().ConfigureAwait(false);
        var now = DateTime.UtcNow;
        var cid = characterId.ToString();
        var engine = plugIn.GetEngine();
        engine.AddProgress(cid, MissionKind.KillMonsters, 1, null, now);
        var accountId = player.Account!.GetId();
        var opId = Guid.Empty;

        plugIn.CommitForTests = (_, request) =>
        {
            opId = request.OperationId;
            return ValueTask.FromResult<AssetCommitStatus?>(null);
        };

        var first = await plugIn.ClaimMissionAsync(player, "daily-kill").ConfigureAwait(false);
        Assert.That(first, Is.EqualTo(MissionClaimResult.BagFull));

        // Simulate reconnect from clean DB (nothing committed) and retry.
        AssetOperationCommitter.ClearUncertain(accountId, opId);
        var reconnected = await PlayerTestHelper.CreatePlayerAsync(player.GameContext, characterId).ConfigureAwait(false);
        reconnected.Account = player.Account;
        plugIn.CommitForTests = (_, _) => ValueTask.FromResult<AssetCommitStatus?>(AssetCommitStatus.Committed);

        var second = await plugIn.ClaimMissionAsync(reconnected, "daily-kill").ConfigureAwait(false);
        Assert.That(second, Is.EqualTo(MissionClaimResult.Ok));
        Assert.That(reconnected.Money, Is.EqualTo(5000));
    }

    /// <summary>Refusing an unreserved mission/streak coin grant keeps it owed without lowering EarnedToday (daily cap).</summary>
    [Test]
    public void ReturnOwed_WhenNotReserved_DoesNotLowerEarnedToday()
    {
        var engine = new MissionEngine(
            new MissionsConfiguration
            {
                FileName = string.Empty,
                EarnedDailyCap = 100,
                Missions = [],
            },
            new MissionStore());
        var now = DateTime.UtcNow;
        Assert.That(engine.ReserveOrOwe(new CoinGrant("cap_user", CashShopCoinType.GoblinPoints, 80, "Online", "online:cap:1"), now), Is.True);

        var missionGrant = new CoinGrant("cap_user", CashShopCoinType.GoblinPoints, 50, "Mission", "mission:cap:1");
        engine.ReturnOwed(missionGrant, now, wasReserved: false);

        // EarnedToday must still be 80, so another 30-coin reserved grant does NOT fit under the 100 cap.
        Assert.That(engine.ReserveOrOwe(new CoinGrant("cap_user", CashShopCoinType.GoblinPoints, 30, "Online", "online:cap:2"), now), Is.False);
    }

    private static async Task<(Player Player, MissionsPlugIn PlugIn, Guid CharacterId, string Login)> CreateFixtureAsync()
    {
        var characterId = Guid.NewGuid();
        var login = "mission_" + Guid.NewGuid().ToString("N")[..8];
        var context = GameContextTestHelper.CreateGameContext([]);
        var player = await PlayerTestHelper.CreatePlayerAsync(context, characterId).ConfigureAwait(false);
        player.Account = new HNMO.Persistence.BasicModel.Account { LoginName = login };
        var plugIn = new MissionsPlugIn
        {
            Configuration = new MissionsConfiguration
            {
                FileName = string.Empty,
                EarnedDailyCap = 500,
                LoginCalendar = new LoginCalendarConfiguration
                {
                    Enabled = true,
                    CoinType = CashShopCoinType.GoblinPoints,
                    DefaultCoins = 25,
                },
                Missions =
                [
                    new MissionDefinition
                    {
                        Id = "daily-kill",
                        Period = MissionPeriod.Daily,
                        Kind = MissionKind.KillMonsters,
                        Target = 1,
                        TitleEn = "Daily Kill",
                        Reward = new MissionReward { Zen = 5000 },
                    },
                ],
            },
        };
        return (player, plugIn, characterId, login);
    }
}
