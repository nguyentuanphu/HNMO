// <copyright file="Batch57FollowUpGuildWarStartupTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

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

        var gameServers = new Dictionary<int, IGameServer>();
        var guildServer = new HNMO.GuildServer.GuildServer(
            new HNMO.GuildServer.GuildChangeToGameServerPublisher(gameServers),
            world.PersistenceContextProvider,
            NullLogger<HNMO.GuildServer.GuildServer>.Instance);
        var created = await guildServer.CreateGuildAsync("GuildSeven", "MasterSeven", Guid.NewGuid(), new byte[32], 6).ConfigureAwait(false);
        Assert.That(created, Is.True);
        var guildId = await guildServer.GetGuildIdByNameAsync("GuildSeven").ConfigureAwait(false);
        Assert.That(guildId, Is.GreaterThan(0u));

        var stateStore = new JsonStateStore();
        var pendingMatchId = Guid.CreateVersion7();
        new GuildWarPendingVictoryStore(stateStore, HnmoSaveFolder.DefaultStateFileName).Upsert(new PendingGuildWarVictory
        {
            OperationId = pendingMatchId,
            GuildId = guildId,
            Amount = 1,
            RecordedUtc = DateTime.UtcNow,
        });

        var others = OtherServers.Create();
        var registrations = new GameServerRegistrations(NullLoggerFactory.Instance);
        var factory = new GameServerFactory(
            guildServer,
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
            Assert.That(GuildWarPendingVictoryStore.GetPendingCount(guildServer), Is.EqualTo(1), "Factory must load persisted pending victories.");

            await server.StartAsync().ConfigureAwait(false);
            var guildAfterStart = await guildServer.GetGuildAsync(guildId).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(GuildWarPendingVictoryStore.GetPendingCount(guildServer), Is.Zero, "StartAsync must flush persisted pending victories.");
                Assert.That(guildAfterStart, Is.Not.Null);
                Assert.That(guildAfterStart!.Score, Is.EqualTo(1));
                Assert.That(new GuildWarPendingVictoryStore(stateStore, HnmoSaveFolder.DefaultStateFileName).ReadAll(), Is.Empty);
            });

            // Replaying flush or the same operation ID must not double-count.
            var extra = await GuildWarPendingVictoryStore.FlushPendingAsync(guildServer, NullLogger.Instance).ConfigureAwait(false);
            await guildServer.IncreaseGuildScoreAsync(guildId, 1, pendingMatchId).ConfigureAwait(false);
            var guildAfterReplay = await guildServer.GetGuildAsync(guildId).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(extra, Is.Zero);
                Assert.That(guildAfterReplay, Is.Not.Null);
                Assert.That(guildAfterReplay!.Score, Is.EqualTo(1));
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
}
