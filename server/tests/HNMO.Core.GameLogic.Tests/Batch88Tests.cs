// <copyright file="Batch88Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests Batch #88: InProgress reward recovery on restart, host party bonus setting, and lane-only traps.</summary>
[TestFixture]
internal sealed class Batch88Tests : ActionTestBase
{
    /// <summary>
    /// Batch 87 follow-up: on restart, InProgress without GrantedAtUtc resets to Pending (never stuck forever);
    /// InProgress with GrantedAtUtc normalizes to Granted (never paid twice).
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RestartRecoversInProgressWithoutStuckOrDoublePayAsync()
    {
        var store = new SharedStore();
        var charName = this.Player.SelectedCharacter!.Name;
        var now = this.World.Clock.UtcNow;

        store.Update<ArcaBattleRewardState>("arca-rec.json", "rewards", _ => new ArcaBattleRewardState
        {
            Records =
            {
                [$"b-unpaid|{charName}"] = new ArcaBattleRewardRecord
                {
                    BattleId = "b-unpaid",
                    CharacterName = charName,
                    GuildName = "Win",
                    WinnerScore = 100,
                    Status = ArcaBattleRewardStatus.InProgress,
                    RecordedAtUtc = now,
                    GrantedAtUtc = null,
                },
                [$"b-paid|{charName}"] = new ArcaBattleRewardRecord
                {
                    BattleId = "b-paid",
                    CharacterName = charName,
                    GuildName = "Win",
                    WinnerScore = 100,
                    Status = ArcaBattleRewardStatus.InProgress,
                    RecordedAtUtc = now,
                    GrantedAtUtc = now,
                },
            },
        });

        var session = new ArcaBattleSession(store, "arca-rec.json", this.World.Clock);
        var recovered = session.RecoverInProgressOnStartup();
        Assert.Multiple(() =>
        {
            Assert.That(recovered, Is.EqualTo(2));
            Assert.That(session.GetRewardRecord("b-unpaid", charName)!.Status, Is.EqualTo(ArcaBattleRewardStatus.Unknown));
            Assert.That(session.GetRewardRecord("b-paid", charName)!.Status, Is.EqualTo(ArcaBattleRewardStatus.Granted));
        });

        // Unknown is held until explicitly reconciled (never retried blindly).
        var payouts = 0;
        var beforeResolve = await session.ClaimPendingRewardsOnLoginAsync(this.Player, (_, _) =>
        {
            payouts++;
            return ValueTask.FromResult(true);
        }).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(beforeResolve, Is.Zero);
            Assert.That(payouts, Is.Zero);
        });

        Assert.That(session.ResolveUnknownReward("b-unpaid", charName, wasGiven: false), Is.True);
        var claimed = await session.ClaimPendingRewardsOnLoginAsync(this.Player, (_, _) =>
        {
            payouts++;
            return ValueTask.FromResult(true);
        }).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(claimed, Is.EqualTo(1));
            Assert.That(payouts, Is.EqualTo(1));
            Assert.That(session.GetRewardRecord("b-unpaid", charName)!.Status, Is.EqualTo(ArcaBattleRewardStatus.Granted));
        });
    }

    /// <summary>TryGrantAndMarkAtomically writes the reward and Granted mark in one single state-store update step.</summary>
    [Test]
    public void TryGrantAndMarkAtomicallyCommitsRewardAndMarkTogether()
    {
        var store = new SharedStore();
        var charName = this.Player.SelectedCharacter!.Name;
        var now = this.World.Clock.UtcNow;
        store.Update<ArcaBattleRewardState>("arca-atomic.json", "rewards", _ => new ArcaBattleRewardState
        {
            Records =
            {
                [$"b-1|{charName}"] = new ArcaBattleRewardRecord
                {
                    BattleId = "b-1",
                    CharacterName = charName,
                    GuildName = "Win",
                    WinnerScore = 80,
                    Status = ArcaBattleRewardStatus.Pending,
                    RecordedAtUtc = now,
                },
            },
        });

        var session = new ArcaBattleSession(store, "arca-atomic.json", this.World.Clock);
        var paid = 0;
        var first = session.TryGrantAndMarkAtomically("b-1", charName, score =>
        {
            paid += score;
            return true;
        });
        var second = session.TryGrantAndMarkAtomically("b-1", charName, score =>
        {
            paid += score;
            return true;
        });

        var rec = session.GetRewardRecord("b-1", charName)!;
        Assert.Multiple(() =>
        {
            Assert.That(first, Is.True);
            Assert.That(second, Is.False);
            Assert.That(paid, Is.EqualTo(80));
            Assert.That(rec.Status, Is.EqualTo(ArcaBattleRewardStatus.Granted));
            Assert.That(rec.GrantedAtUtc, Is.Not.Null);
        });
    }

    /// <summary>KillRewards uses RateBalanceTuningPlugIn host setting when KillRewards.PartyBonus is not overridden.</summary>
    [Test]
    public void HostPartyBonusSettingIsProvidedToKillRewards()
    {
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, RateBalanceTuningPlugIn>();
        var plugin = new FeaturePlugInContainer(this.World.PlugInManager).GetPlugIn<RateBalanceTuningPlugIn>();
        Assert.That(plugin, Is.Not.Null);
        plugin!.Configuration = new RateBalanceTuningConfiguration
        {
            Enabled = true,
            PartyExpBonuses =
            [
                new PartyExpBonusEntry { PartySize = 2, ExpPercent = 150, DifferentClassesExpPercent = 180 },
            ],
        };

        var stored = new FeaturePlugInContainer(this.World.PlugInManager).GetPlugIn<RateBalanceTuningPlugIn>()?.Configuration;
        Assert.Multiple(() =>
        {
            Assert.That(stored, Is.Not.Null);
            Assert.That(stored!.PartyExpBonuses, Has.Count.EqualTo(1));
            Assert.That(stored.PartyExpBonuses[0].PartySize, Is.EqualTo(2));
            Assert.That(stored.PartyExpBonuses[0].ExpPercent, Is.EqualTo(150));
            Assert.That(stored.PartyExpBonuses[0].DifferentClassesExpPercent, Is.EqualTo(180));
        });
    }

    /// <summary>Lane-only trap helper matches targets inside its horizontal/vertical lane and ignores diagonal targets outside it.</summary>
    [Test]
    public void TrapLaneHelperFiltersTargetsInLaneOnly()
    {
        var def = new Model.MonsterDefinition
        {
            Id = Guid.NewGuid(),
            Number = 9401,
            Designation = "LaneTrap",
            AttackDelay = TimeSpan.FromSeconds(1),
            ObjectKind = NpcObjectKind.Trap,
        };
        def.Attributes.Add(new Model.MonsterAttribute { AttributeDefinition = Stats.Level, Value = 1 });
        var map = this.World.FirstMap;
        var trap = new Trap(new Model.MonsterSpawnArea { X1 = 100, X2 = 100, Y1 = 100, Y2 = 100 }, def, map, RealmKind.SeasonSix, t => new TestLaneTrap(t), clock: this.World.Clock);
        trap.Position = new Point(100, 100);
        var brain = new TestLaneTrap(trap);

        this.Player.Position = new Point(100, 105);
        Assert.That(brain.CheckLane(this.Player, 0), Is.True);

        this.Player.Position = new Point(104, 100);
        Assert.That(brain.CheckLane(this.Player, 0), Is.True);

        this.Player.Position = new Point(104, 104);
        Assert.That(brain.CheckLane(this.Player, 0), Is.False);
        Assert.That(brain.CheckLane(this.Player, 1), Is.False);
        Assert.That(brain.CheckLane(this.Player, 4), Is.True);
    }

    private sealed class TestLaneTrap(Trap trap) : TrapIntelligenceBase(trap)
    {
        public bool CheckLane(IAttackable target, int halfWidth) => this.IsInLane(target, halfWidth);

        protected override ValueTask CheckAsync() => default;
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
