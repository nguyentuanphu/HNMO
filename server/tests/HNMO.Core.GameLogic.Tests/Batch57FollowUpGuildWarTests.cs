// <copyright file="Batch57FollowUpGuildWarTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Collections.Immutable;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.GuildWar;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameServer;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>
/// Regression tests for durable pending guild war / battle soccer victories across restarts and periodic timer retries.
/// </summary>
[TestFixture]
internal sealed class Batch57FollowUpGuildWarTests
{
    /// <summary>
    /// A failed guild war victory persists to <see cref="IHnmoStateStore"/> under <see cref="GuildWarPendingVictoryStore.SectionKey"/>,
    /// survives a simulated restart, retries on the <see cref="GameServerContext"/> periodic timer, preserves its original match ID,
    /// and never double-counts when retried again.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FailedVictorySurvivesRestartAndPeriodicTimerRetriesOnceWithOriginalMatchIdAsync()
    {
        var stateStore = new JsonStateStore();

        // Server run 1: guild war victory fails both initial attempts and is persisted to state store.
        var world1 = new PlayerWorld { SkillRules = new SkillRules(false) };
        var guildServer1 = new IdempotentGuildServerAdapter(world1.Servers.Guilds) { FailAttemptsThrough = 2 };
        world1.GuildServerOverride = guildServer1;
        GuildWarPendingVictoryStore.ConfigureFor(guildServer1, new GuildWarPendingVictoryStore(stateStore, HnmoSaveFolder.DefaultStateFileName), world1.Logger);

        var players1 = await EnterWarPlayersAsync(world1).ConfigureAwait(false);
        try
        {
            await WinNormalWarAsync(world1, players1["A"], players1["B"], players1["b"]).ConfigureAwait(false);
            Assert.That(() => guildServer1.AttemptCount, Is.EqualTo(2).After(2000, 10));
            Assert.That(() => GuildWarPendingVictoryStore.GetPendingCount(guildServer1), Is.EqualTo(1).After(2000, 10));
        }
        finally
        {
            foreach (var player in players1.Values)
            {
                await player.DisposeAsync().ConfigureAwait(false);
            }
        }

        var persistedAfterCrash = new GuildWarPendingVictoryStore(stateStore, HnmoSaveFolder.DefaultStateFileName).ReadAll();
        Assert.That(persistedAfterCrash, Has.Exactly(1).Items);
        var originalOperationId = persistedAfterCrash[0].OperationId;
        Assert.Multiple(() =>
        {
            Assert.That(originalOperationId, Is.Not.EqualTo(Guid.Empty));
            Assert.That(persistedAfterCrash[0].GuildId, Is.EqualTo(2u));
            Assert.That(persistedAfterCrash[0].Amount, Is.EqualTo(1));
        });

        // Server run 2 (simulated restart): fresh guild server, fresh GameServerContext with ManualClock, same persistent state store.
        var world2 = new PlayerWorld { SkillRules = new SkillRules(false) };
        var clock2 = new ManualClock();
        var guildServer2 = new IdempotentGuildServerAdapter(world2.Servers.Guilds) { FailAttemptsThrough = 1 };
        GuildWarPendingVictoryStore.ConfigureFor(guildServer2, new GuildWarPendingVictoryStore(stateStore, HnmoSaveFolder.DefaultStateFileName), world2.Logger);
        Assert.That(GuildWarPendingVictoryStore.GetPendingCount(guildServer2), Is.EqualTo(1));

        var serverDef = new Model.GameServerDefinition
        {
            Id = Guid.NewGuid(),
            ServerID = 6,
            Description = "Six",
            ExperienceRate = 1,
            GameConfiguration = world2.Configuration,
            ServerConfiguration = new Model.GameServerConfiguration { Id = Guid.NewGuid(), MaximumPlayers = 10 },
        };

        await using var context2 = new GameServerContext(
            serverDef,
            guildServer2,
            world2.Servers.Events,
            world2.Servers.Logins,
            world2.Servers.Friends,
            world2.PersistenceContextProvider,
            mapInitializer: null,
            world2,
            world2.PlugInManager,
            clock: clock2);

        context2.ResumePeriodicTasks();
        var retryMs = GuildWarPendingVictoryStore.DefaultRetryInterval.TotalMilliseconds;
        Assert.That(() => clock2.IsWaiting(retryMs), Is.True.After(2000, 10));

        // Tick 1 fails -> victory stays queued in memory and in the state store.
        clock2.Advance(retryMs);
        Assert.That(() => guildServer2.AttemptCount, Is.EqualTo(1).After(2000, 10));
        Assert.Multiple(() =>
        {
            Assert.That(guildServer2.GetScore(2u), Is.Zero);
            Assert.That(GuildWarPendingVictoryStore.GetPendingCount(guildServer2), Is.EqualTo(1));
            Assert.That(new GuildWarPendingVictoryStore(stateStore, HnmoSaveFolder.DefaultStateFileName).ReadAll(), Has.Exactly(1).Items);
        });

        // Tick 2 succeeds -> exact original MatchId applied, queue and state store cleared.
        Assert.That(() => clock2.IsWaiting(retryMs), Is.True.After(2000, 10));
        clock2.Advance(retryMs);
        Assert.That(() => GuildWarPendingVictoryStore.GetPendingCount(guildServer2), Is.Zero.After(2000, 10));
        Assert.Multiple(() =>
        {
            Assert.That(guildServer2.AttemptCount, Is.EqualTo(2));
            Assert.That(guildServer2.GetScore(2u), Is.EqualTo(1));
            Assert.That(guildServer2.RecordedOperationIds, Is.All.EqualTo(originalOperationId));
            Assert.That(new GuildWarPendingVictoryStore(stateStore, HnmoSaveFolder.DefaultStateFileName).ReadAll(), Is.Empty);
        });

        // Subsequent timer tick and explicit flush never double-count.
        Assert.That(() => clock2.IsWaiting(retryMs), Is.True.After(2000, 10));
        clock2.Advance(retryMs);
        var extraFlushed = await GuildWarPendingVictoryStore.FlushPendingAsync(guildServer2, world2.Logger).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(extraFlushed, Is.Zero);
            Assert.That(guildServer2.GetScore(2u), Is.EqualTo(1));
            Assert.That(guildServer2.RecordedOperationIds.Distinct().Count(), Is.EqualTo(1));
        });
    }

    private static async Task<Dictionary<string, Player>> EnterWarPlayersAsync(PlayerWorld world)
    {
        var players = new Dictionary<string, Player>(StringComparer.Ordinal);
        foreach (var (name, guild) in new[] { ("A", 1u), ("B", 2u), ("b", 2u) })
        {
            var character = world.Character();
            character.Name = name;
            var (player, _) = await world.EnterAsync(character).ConfigureAwait(false);
            players.Add(name, player);
            world.Players.Add(player);
            player.GuildStatus = new(guild, char.IsUpper(name[0]) ? GuildPosition.GuildMaster : GuildPosition.NormalMember);
        }

        world.Servers.Answers["GetGuildIdByNameAsync"] = args => args[0] switch { "Lions" => 1u, "Bears" => 2u, _ => 0u };
        world.Servers.Answers["GetGuildAsync"] = args => new Guild { Name = args[0] switch { 1u => "Lions", _ => "Bears" } };
        world.PlugInManager.RegisterPlugIn<IAttackableGotKilledPlugIn, GuildWarKillScorePlugIn>();
        return players;
    }

    private static async Task WinNormalWarAsync(PlayerWorld world, Player masterA, Player masterB, Player memberB)
    {
        await new GuildWarRequestAction().RequestWarAsync(masterA, "Bears").ConfigureAwait(false);
        await new GuildWarAnswerAction().ProcessAnswerAsync(masterB, true).ConfigureAwait(false);

        var killed = world.PlugInManager.GetPlugInPoint<IAttackableGotKilledPlugIn>()!;
        for (var i = 0; i < 10; i++)
        {
            await killed.AttackableGotKilledAsync(masterA, masterB).ConfigureAwait(false);
        }
    }

    private sealed class JsonStateStore : IHnmoStateStore
    {
        private static readonly JsonSerializerOptions Options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
        };

        private readonly Lock _lock = new();
        private readonly Dictionary<(string File, string Section), string> _raw = [];

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
        {
            lock (this._lock)
            {
                var key = (fileName ?? string.Empty, sectionKey);
                return this._raw.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json, Options) : null;
            }
        }

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutator)
            where T : class
        {
            lock (this._lock)
            {
                var key = (fileName ?? string.Empty, sectionKey);
                var existing = this._raw.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json, Options) : null;
                var next = mutator(existing);
                this._raw[key] = JsonSerializer.Serialize(next, Options);
                return next;
            }
        }
    }

    private sealed class IdempotentGuildServerAdapter(IGuildServer inner) : IGuildServer, IIdempotentGuildScoreServer
    {
        private readonly Lock _gate = new();
        private readonly Dictionary<uint, int> _scores = [];
        private readonly HashSet<Guid> _appliedOps = [];

        public int FailAttemptsThrough { get; set; }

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
                if (attempt <= this.FailAttemptsThrough)
                {
                    throw new InvalidOperationException($"Simulated guild score failure on attempt {attempt}.");
                }

                if (this._appliedOps.Add(operationId))
                {
                    this._scores[guildId] = this._scores.GetValueOrDefault(guildId) + amount;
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
