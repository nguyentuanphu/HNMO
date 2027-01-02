// <copyright file="Batch57FollowUpGuildWarStartupTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Collections.Immutable;
using System.Net;
using System.Text.Json;
using HNMO.GameLogic;
using HNMO.GameLogic.GuildWar;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.Interfaces;
using HNMO.Network;
using Microsoft.Extensions.Logging.Abstractions;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Verifies <see cref="GameServerFactory"/> and <see cref="HNMO.GameServer.GameServer.StartAsync"/> recover persisted guild war victories on startup.</summary>
[TestFixture]
internal sealed class Batch57FollowUpGuildWarStartupTests : IIpAddressResolver
{
    /// <summary>Persisted pending guild war victories are loaded during factory creation and flushed once on server startup.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GameServerFactoryAndStartAsyncFlushPersistedGuildWarVictoryExactlyOnceAsync()
    {
        var world = new PlayerWorld();
        world.Configuration.ItemPriceDefinitions.Add(new Model.ItemPriceDefinition { Id = Guid.NewGuid() });
        world.Configuration.ItemStatProfiles.Add(new Model.ItemStatProfile { Id = Guid.NewGuid(), Name = HNMO.DataModel.Configuration.Items.ItemStatProfile.DefaultName });

        var stateStore = new JsonStateStore();
        var pendingMatchId = Guid.CreateVersion7();
        new GuildWarPendingVictoryStore(stateStore, HnmoSaveFolder.DefaultStateFileName).Upsert(new PendingGuildWarVictory
        {
            OperationId = pendingMatchId,
            GuildId = 7u,
            Amount = 1,
            RecordedUtc = DateTime.UtcNow,
        });

        var others = OtherServers.Create();
        var idempotentGuilds = new IdempotentGuildServerAdapter(others.Guilds);
        var registrations = new GameServerRegistrations(NullLoggerFactory.Instance);
        var gameServers = new Dictionary<int, IGameServer>();
        var factory = new GameServerFactory(
            idempotentGuilds,
            others.Events,
            others.Logins,
            others.Friends,
            world.PersistenceContextProvider,
            world.PlugInManager,
            registrations,
            this,
            new HNMO.GameServer.InProcessMapHostLocator(gameServers),
            new FakeHostSettings(),
            NullLoggerFactory.Instance,
            RealmKind.SeasonSix,
            stateStore: stateStore);

        var definition = new Model.GameServerDefinition
        {
            Id = Guid.NewGuid(),
            ServerID = 6,
            Description = "Six",
            ExperienceRate = 1,
            GameConfiguration = world.Configuration,
            ServerConfiguration = new Model.GameServerConfiguration { Id = Guid.NewGuid(), MaximumPlayers = 10 },
        };
        definition.Endpoints.Add(new Model.GameServerEndpoint
        {
            Id = Guid.NewGuid(),
            NetworkPort = 0,
            AlternativePublishedPort = 4713,
            Client = new Model.GameClientDefinition { Id = Guid.NewGuid(), Season = 6, Episode = 3 },
        });

        var server = (HNMO.GameServer.GameServer)factory.Create(definition);
        await using (server.ConfigureAwait(false))
        {
            Assert.That(GuildWarPendingVictoryStore.GetPendingCount(idempotentGuilds), Is.EqualTo(1), "Factory must load persisted pending victories.");

            await server.StartAsync().ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(GuildWarPendingVictoryStore.GetPendingCount(idempotentGuilds), Is.Zero, "StartAsync must flush persisted pending victories.");
                Assert.That(idempotentGuilds.GetScore(7u), Is.EqualTo(1));
                Assert.That(idempotentGuilds.RecordedOperationIds, Is.EqualTo(new[] { pendingMatchId }));
                Assert.That(new GuildWarPendingVictoryStore(stateStore, HnmoSaveFolder.DefaultStateFileName).ReadAll(), Is.Empty);
            });

            // Replaying flush must not double-count.
            var extra = await GuildWarPendingVictoryStore.FlushPendingAsync(idempotentGuilds, NullLogger.Instance).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(extra, Is.Zero);
                Assert.That(idempotentGuilds.GetScore(7u), Is.EqualTo(1));
                Assert.That(idempotentGuilds.RecordedOperationIds, Has.Exactly(1).Items);
            });
        }
    }

    /// <inheritdoc />
    public ValueTask<IPAddress> ResolveIPv4Async() => ValueTask.FromResult(IPAddress.Loopback);

    private sealed class JsonStateStore : IHnmoStateStore
    {
        private static readonly JsonSerializerOptions Options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
        };

        private readonly Dictionary<(string File, string Section), string> _raw = [];

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
        {
            var key = (fileName ?? string.Empty, sectionKey);
            return this._raw.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json, Options) : null;
        }

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutator)
            where T : class
        {
            var key = (fileName ?? string.Empty, sectionKey);
            var existing = this._raw.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json, Options) : null;
            var next = mutator(existing);
            this._raw[key] = JsonSerializer.Serialize(next, Options);
            return next;
        }
    }

    private sealed class IdempotentGuildServerAdapter(IGuildServer inner) : IGuildServer, IIdempotentGuildScoreServer
    {
        private readonly Dictionary<uint, int> _scores = [];
        private readonly HashSet<Guid> _appliedOps = [];

        public List<Guid> RecordedOperationIds { get; } = [];

        public int GetScore(uint guildId) => this._scores.GetValueOrDefault(guildId);

        public ValueTask IncreaseGuildScoreAsync(uint guildId, int amount, Guid operationId)
        {
            this.RecordedOperationIds.Add(operationId);
            if (this._appliedOps.Add(operationId))
            {
                this._scores[guildId] = this._scores.GetValueOrDefault(guildId) + amount;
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
