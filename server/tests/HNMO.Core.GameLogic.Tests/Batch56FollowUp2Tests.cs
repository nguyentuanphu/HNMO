// <copyright file="Batch56FollowUp2Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Collections.Immutable;
using System.Reflection;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;
using Model = HNMO.Persistence.BasicModel;

/// <summary>
/// Real-handler-path regression tests for Batch #56 Follow-up Track 2 (Item 6: guild war and battle soccer score persistence):
/// unknown-outcome retry never double-counts, and a failed second try remains queued until retry succeeds.
/// </summary>
[TestFixture]
internal sealed class Batch56FollowUp2Tests
{
    private readonly Dictionary<string, (Player Player, PlayerViews Views)> _all = [];
    private PlayerWorld _world = null!;
    private IdempotentGuildServerAdapter _guildServer = null!;
    private SoccerGameMap _field = null!;

    /// <summary>Initializes players, guild masters, and the idempotent guild server adapter.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._world = new() { SkillRules = new SkillRules(false) };
        this._guildServer = new IdempotentGuildServerAdapter(this._world.Servers.Guilds);
        this._world.GuildServerOverride = this._guildServer;
        this._all.Clear();

        foreach (var (name, guild) in new[] { ("A", 1u), ("B", 2u), ("b", 2u) })
        {
            var character = this._world.Character();
            character.Name = name;
            var (player, views) = await this._world.EnterAsync(character).ConfigureAwait(false);
            this._all.Add(name, (player, views));
            this._world.Players.Add(player);
            player.GuildStatus = new(guild, char.IsUpper(name[0]) ? GuildPosition.GuildMaster : GuildPosition.NormalMember);
        }

        this._world.Servers.Answers["GetGuildIdByNameAsync"] = args => args[0] switch { "Lions" => 1u, "Bears" => 2u, _ => 0u };
        this._world.Servers.Answers["GetGuildAsync"] = args => new Guild { Name = args[0] switch { 1u => "Lions", _ => "Bears" } };
        this._world.PlugInManager.RegisterPlugIn<IAttackableGotKilledPlugIn, GuildWarKillScorePlugIn>();
    }

    /// <summary>Disposes all test players.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        foreach (var (player, _) in this._all.Values)
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Item 6 (Normal Guild War): When the first score save commits and throws an unknown-outcome exception,
    /// the retry carries the same operation ID so the guild score is increased by 1, not 2.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item6_NormalWarRetryAfterUnknownCommitDoesNotDoubleCountAsync()
    {
        this._guildServer.Behavior = _ => SaveBehavior.CommitThenThrow;

        await this.WinNormalWarAsync().ConfigureAwait(false);

        Assert.That(() => this._guildServer.AttemptCount, Is.EqualTo(2).After(2000, 10));
        Assert.Multiple(() =>
        {
            Assert.That(this._guildServer.GetScore(2u), Is.EqualTo(1));
            Assert.That(this._guildServer.RecordedOperationIds.Distinct().Count(), Is.EqualTo(1));
            Assert.That(GetPendingVictoryCount(this._guildServer), Is.Zero);
        });
    }

    /// <summary>
    /// Item 6 (Battle Soccer): When the first score save commits and throws an unknown-outcome exception,
    /// the retry carries the same operation ID so the guild score is increased by 1, not 2.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item6_BattleSoccerRetryAfterUnknownCommitDoesNotDoubleCountAsync()
    {
        this.AddField();
        this._guildServer.Behavior = _ => SaveBehavior.CommitThenThrow;

        await this.WinSoccerMatchAsync().ConfigureAwait(false);

        Assert.That(() => this._guildServer.AttemptCount, Is.EqualTo(2).After(2000, 10));
        Assert.Multiple(() =>
        {
            Assert.That(this._guildServer.GetScore(2u), Is.EqualTo(1));
            Assert.That(this._guildServer.RecordedOperationIds.Distinct().Count(), Is.EqualTo(1));
            Assert.That(GetPendingVictoryCount(this._guildServer), Is.Zero);
        });
    }

    /// <summary>
    /// Item 6 (Normal Guild War): When both initial attempts fail, the victory remains queued (not forgotten),
    /// stays queued if a subsequent flush also fails, and increases score by 1 once a later retry succeeds.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item6_NormalWarFailedSecondTryRemainsQueuedUntilFlushSucceedsAsync()
    {
        this._guildServer.Behavior = attempt => attempt <= 3 ? SaveBehavior.FailBeforeCommit : SaveBehavior.Succeed;

        await this.WinNormalWarAsync().ConfigureAwait(false);

        Assert.That(() => this._guildServer.AttemptCount, Is.EqualTo(2).After(2000, 10));
        Assert.That(() => GetPendingVictoryCount(this._guildServer), Is.EqualTo(1).After(2000, 10));
        Assert.That(this._guildServer.GetScore(2u), Is.Zero);

        // Attempt 3 fails -> MUST stay queued, not dropped!
        var flushedOnFailure = await FlushPendingVictoriesAsync(this._guildServer, this._world.Logger).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(flushedOnFailure, Is.Zero);
            Assert.That(GetPendingVictoryCount(this._guildServer), Is.EqualTo(1));
            Assert.That(this._guildServer.GetScore(2u), Is.Zero);
        });

        // Attempt 4 succeeds -> score becomes 1 and queue clears.
        var flushedOnSuccess = await FlushPendingVictoriesAsync(this._guildServer, this._world.Logger).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(flushedOnSuccess, Is.EqualTo(1));
            Assert.That(GetPendingVictoryCount(this._guildServer), Is.Zero);
            Assert.That(this._guildServer.GetScore(2u), Is.EqualTo(1));
            Assert.That(this._guildServer.RecordedOperationIds.Distinct().Count(), Is.EqualTo(1));
        });
    }

    /// <summary>
    /// Item 6 (Battle Soccer): When both initial attempts fail, the pending victory stays queued and is flushed automatically
    /// when the next match victory succeeds, yielding score 2 (one per match) and an empty queue.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item6_BattleSoccerFailedSecondTryIsFlushedByNextVictoryAsync()
    {
        this.AddField();
        this._guildServer.Behavior = attempt => attempt <= 2 ? SaveBehavior.FailBeforeCommit : SaveBehavior.Succeed;

        await this.WinSoccerMatchAsync().ConfigureAwait(false);
        Assert.That(() => GetPendingVictoryCount(this._guildServer), Is.EqualTo(1).After(2000, 10));
        Assert.That(this._guildServer.GetScore(2u), Is.Zero);

        await this.ArriveAsync("A", "B").ConfigureAwait(false);
        Assert.That(() => this._field.IsBattleOngoing, Is.False.After(2000, 10));

        await this.WinSoccerMatchAsync().ConfigureAwait(false);

        Assert.That(() => this._guildServer.GetScore(2u), Is.EqualTo(2).After(2000, 10));
        Assert.Multiple(() =>
        {
            Assert.That(GetPendingVictoryCount(this._guildServer), Is.Zero);
            Assert.That(this._guildServer.RecordedOperationIds.Distinct().Count(), Is.EqualTo(2));
        });
    }

    /// <summary>
    /// Item 5: Leaving an alliance through the real <see cref="GuildRelationshipChangeAction"/> forwards to the guild server's
    /// single-transaction <see cref="IGuildServer.RemoveAllianceAsync"/> path.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item5_LeaveAllianceActionRoutesThroughGuildServerRemoveAllianceAsync()
    {
        this._world.Servers.Answers["RemoveAllianceAsync"] = _ => true;
        this._world.Servers.TakeLog();

        await new GuildRelationshipChangeAction().RequestLeaveAllianceAsync(this["A"]).ConfigureAwait(false);

        Assert.That(this._world.Servers.TakeLog(), Is.EqualTo(new[] { "RemoveAllianceAsync 1" }));
    }

    private static int GetPendingVictoryCount(IGuildServer guildServer)
    {
        var type = typeof(Player).Assembly.GetType("HNMO.GameLogic.GuildWar.GuildWarMatch", throwOnError: true)!;
        var method = type.GetMethod("GetPendingVictoryCount", BindingFlags.NonPublic | BindingFlags.Static)!;
        return (int)method.Invoke(null, [guildServer])!;
    }

    private static ValueTask<int> FlushPendingVictoriesAsync(IGuildServer guildServer, ILogger logger)
    {
        var type = typeof(Player).Assembly.GetType("HNMO.GameLogic.GuildWar.GuildWarMatch", throwOnError: true)!;
        var method = type.GetMethod("FlushPendingVictoriesAsync", BindingFlags.NonPublic | BindingFlags.Static)!;
        return (ValueTask<int>)method.Invoke(null, [guildServer, logger])!;
    }

    private Player this[string name] => this._all[name].Player;

    private async Task WinNormalWarAsync()
    {
        await new GuildWarRequestAction().RequestWarAsync(this["A"], "Bears").ConfigureAwait(false);
        await new GuildWarAnswerAction().ProcessAnswerAsync(this["B"], true).ConfigureAwait(false);

        var killed = this._world.PlugInManager.GetPlugInPoint<IAttackableGotKilledPlugIn>()!;
        for (var i = 0; i < 10; i++)
        {
            await killed.AttackableGotKilledAsync(this["A"], this["B"]).ConfigureAwait(false);
        }
    }

    private async Task WinSoccerMatchAsync()
    {
        await new GuildWarRequestAction().RequestBattleSoccerAsync(this["A"], "Bears").ConfigureAwait(false);
        await new GuildWarAnswerAction().ProcessAnswerAsync(this["B"], true).ConfigureAwait(false);
        await this.ArriveAsync("A", "B").ConfigureAwait(false);
        Assert.That(() => this._field.GetObjects().OfType<HNMO.GameLogic.NPC.SoccerBall>().Count(), Is.EqualTo(1).After(2000, 5));

        for (var g = 0; g < 5; g++)
        {
            var ball = this._field.GetObjects().OfType<HNMO.GameLogic.NPC.SoccerBall>().Single();
            await this["A"].MoveAsync(new(70, 70)).ConfigureAwait(false);
            for (var i = 1; i <= 8; i++)
            {
                await ball.TakeHitAsync(default, this["A"]).ConfigureAwait(false);
            }
        }
    }

    private void AddField()
    {
        var terrain = new byte[3 + (256 * 256)];
        var definition = new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = 6, TerrainData = terrain, ExpMultiplier = 1 };
        var zone = new Model.BattleZoneDefinition
        {
            Id = Guid.NewGuid(),
            Type = BattleType.Soccer,
            Ground = Area(60, 60, 100, 80),
            LeftGoal = Area(60, 68, 64, 72),
            RightGoal = Area(96, 68, 100, 72),
            LeftTeamSpawnPointX = 65,
            LeftTeamSpawnPointY = 70,
            RightTeamSpawnPointX = 95,
            RightTeamSpawnPointY = 71,
        };
        definition.BattleZone = zone;
        definition.ExitGates.Add(new Model.ExitGate { Id = Guid.NewGuid(), Map = definition, X1 = 120, X2 = 120, Y1 = 120, Y2 = 120, IsSpawnGate = true });
        var ball = HNMO.GameLogic.Tests.NPC.MonsterAttributeTests.CreateDefinition((Stats.MaximumHealth, 1));
        ball.ObjectKind = NpcObjectKind.SoccerBall;
        this._world.Configuration.Monsters.Add(ball);
        this._world.Configuration.Maps.Add(definition);
        this._field = new(definition, zone, logger: this._world.Logger);
        this._world.AddMap(this._field);

        static Model.Rectangle Area(byte x1, byte y1, byte x2, byte y2) => new() { Id = Guid.NewGuid(), X1 = x1, Y1 = y1, X2 = x2, Y2 = y2 };
    }

    private async Task ArriveAsync(params string[] names)
    {
        foreach (var name in names)
        {
            Assert.That(() => this[name].PlayerState.CurrentState, Is.EqualTo(PlayerState.ChangingMap).After(2000, 5), name);
            await this[name].ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        }
    }

    private enum SaveBehavior
    {
        Succeed,
        FailBeforeCommit,
        CommitThenThrow,
    }

    private sealed class IdempotentGuildServerAdapter(IGuildServer inner) : IGuildServer, IIdempotentGuildScoreServer
    {
        private readonly System.Threading.Lock _gate = new();
        private readonly Dictionary<uint, int> _scores = [];
        private readonly HashSet<Guid> _appliedOps = [];

        public Func<int, SaveBehavior> Behavior { get; set; } = _ => SaveBehavior.Succeed;

        public int AttemptCount { get; private set; }

        public List<Guid> RecordedOperationIds { get; } = [];

        public int GetScore(uint guildId)
        {
            lock (this._gate)
            {
                return this._scores.GetValueOrDefault(guildId);
            }
        }

        public ValueTask IncreaseGuildScoreAsync(uint guildId, int amount, Guid operationId)
        {
            lock (this._gate)
            {
                var attempt = ++this.AttemptCount;
                this.RecordedOperationIds.Add(operationId);
                var behavior = this.Behavior(attempt);

                if (behavior == SaveBehavior.FailBeforeCommit)
                {
                    throw new InvalidOperationException($"Simulated pre-commit failure on attempt {attempt}.");
                }

                if (this._appliedOps.Add(operationId))
                {
                    this._scores[guildId] = this._scores.GetValueOrDefault(guildId) + amount;
                }

                if (behavior == SaveBehavior.CommitThenThrow && attempt == 1)
                {
                    throw new TimeoutException("Simulated unknown commit outcome after persistence.");
                }
            }

            return default;
        }

        public ValueTask IncreaseGuildScoreAsync(uint guildId, int amount) => inner.IncreaseGuildScoreAsync(guildId, amount);

        public ValueTask<bool> GuildExistsAsync(string guildName) => inner.GuildExistsAsync(guildName);

        public ValueTask<Guild?> GetGuildAsync(uint guildId) => inner.GetGuildAsync(guildId);

        public ValueTask<uint> GetGuildIdAsync(Guid persistentGuildId) => inner.GetGuildIdAsync(persistentGuildId);

        public ValueTask<Guid?> GetPersistentGuildIdAsync(uint guildId) => inner.GetPersistentGuildIdAsync(guildId);

        public ValueTask<Guid?> GetPersistentGuildIdByNameAsync(string guildName) => inner.GetPersistentGuildIdByNameAsync(guildName);

        public ValueTask<string?> GetPersistentGuildNameAsync(Guid persistentGuildId) => inner.GetPersistentGuildNameAsync(persistentGuildId);

        public ValueTask<IReadOnlyDictionary<Guid, string>> GetPersistentGuildNamesAsync(IReadOnlyCollection<Guid> persistentGuildIds) => inner.GetPersistentGuildNamesAsync(persistentGuildIds);

        public ValueTask<Guid?> GetPersistentAllianceMasterGuildIdAsync(uint guildId) => inner.GetPersistentAllianceMasterGuildIdAsync(guildId);

        public ValueTask<uint> GetGuildIdByNameAsync(string guildName) => inner.GetGuildIdByNameAsync(guildName);

        public ValueTask<bool> CreateGuildAsync(string name, string masterName, Guid masterId, byte[] logo, byte serverId) => inner.CreateGuildAsync(name, masterName, masterId, logo, serverId);

        public ValueTask<bool> CreateGuildMemberAsync(uint guildId, Guid characterId, string characterName, GuildPosition role, byte serverId) => inner.CreateGuildMemberAsync(guildId, characterId, characterName, role, serverId);

        public ValueTask ChangeGuildMemberPositionAsync(uint guildId, Guid characterId, GuildPosition role) => inner.ChangeGuildMemberPositionAsync(guildId, characterId, role);

        public ValueTask<bool> ChangeGuildMemberPositionByNameAsync(uint guildId, string characterName, GuildPosition role, int masterTotalLevel) => inner.ChangeGuildMemberPositionByNameAsync(guildId, characterName, role, masterTotalLevel);

        public ValueTask PlayerEnteredGameAsync(Guid characterId, string characterName, byte serverId) => inner.PlayerEnteredGameAsync(characterId, characterName, serverId);

        public ValueTask GuildMemberLeftGameAsync(uint guildId, Guid guildMemberId, byte serverId) => inner.GuildMemberLeftGameAsync(guildId, guildMemberId, serverId);

        public ValueTask<IImmutableList<GuildListEntry>> GetGuildListAsync(uint guildId) => inner.GetGuildListAsync(guildId);

        public ValueTask KickMemberAsync(uint guildId, string playerName) => inner.KickMemberAsync(guildId, playerName);

        public ValueTask<GuildPosition> GetGuildPositionAsync(Guid characterId) => inner.GetGuildPositionAsync(characterId);

        public ValueTask<AllianceCreationResult> CreateAllianceAsync(uint masterGuildId, uint targetGuildId) => inner.CreateAllianceAsync(masterGuildId, targetGuildId);

        public ValueTask<bool> RemoveAllianceAsync(uint targetGuildId) => inner.RemoveAllianceAsync(targetGuildId);

        public ValueTask<IImmutableList<AllianceGuildEntry>> GetAllianceGuildsAsync(uint guildId) => inner.GetAllianceGuildsAsync(guildId);

        public ValueTask<bool> IsAllianceMasterAsync(uint guildId) => inner.IsAllianceMasterAsync(guildId);

        public ValueTask<bool> SetHostilityAsync(uint guildIdA, uint guildIdB, bool create) => inner.SetHostilityAsync(guildIdA, guildIdB, create);

        public ValueTask<GuildRelationship> GetGuildRelationshipAsync(uint guild1, uint guild2) => inner.GetGuildRelationshipAsync(guild1, guild2);
    }
}
