// <copyright file="Batch56FollowUp1StartupTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Net;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Arena;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ExtraEventPrizes;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Verifies <see cref="GameServerFactory"/> wires MiniGameRefundStore, ExtraEventPrizesPlugIn, Arena startup refunds, and Arena pending match result flush.</summary>
[TestFixture]
internal sealed class Batch56FollowUp1StartupTests : IIpAddressResolver
{
    /// <summary>Creating a game server wires refund and extra-prize stores and recovers pending Arena purchases and match results.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GameServerFactoryWiresRefundsExtraPrizesAndArenaRecoveryAsync()
    {
        var world = new PlayerWorld();
        world.Configuration.ItemPriceDefinitions.Add(new Model.ItemPriceDefinition { Id = Guid.NewGuid() });
        world.Configuration.ItemStatProfiles.Add(new Model.ItemStatProfile { Id = Guid.NewGuid(), Name = HNMO.DataModel.Configuration.Items.ItemStatProfile.DefaultName });

        var stateStore = new JsonStateStore();
        var refundStore = new MiniGameRefundStore(stateStore, HnmoSaveFolder.DefaultStateFileName, processToken: "startup-proc");
        var extraPrizes = new ExtraEventPrizesPlugIn
        {
            Configuration = new ExtraEventPrizesConfiguration { Enabled = true },
        };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(extraPrizes);

        // Seed an unresolved Arena shop purchase and a persisted pending match result before startup.
        var preRestartRanking = new ArenaRankingStore(stateStore, "../save/arena.json");
        preRestartRanking.AddPoints("BootBuyer", "BootBuyer", 100, "seed", ArenaMode.Duel1v1, "m0", DateTime.UtcNow);
        Assert.That(preRestartRanking.TryReservePurchase("BootBuyer", 40, "bless", DateTime.UtcNow, out _), Is.True);
        preRestartRanking.SavePendingResults(
        [
            new ArenaPendingMatchResult
            {
                MatchId = "boot-match-1",
                Mode = ArenaMode.Duel1v1,
                CompletedUtc = DateTime.UtcNow,
                WinningTeam = ArenaTeam.TeamA,
                Participants =
                [
                    new ArenaPendingParticipantResult { LoginName = "BootWin", CharacterName = "BootWin", Team = ArenaTeam.TeamA, Kills = 3 },
                    new ArenaPendingParticipantResult { LoginName = "BootLose", CharacterName = "BootLose", Team = ArenaTeam.TeamB, Deaths = 3 },
                ],
            },
        ]);

        var arenaService = new ArenaBattleService(stateStore, "../save/arena.json");
        Assert.That(arenaService.PendingResultCount, Is.EqualTo(1));

        var others = OtherServers.Create();
        var registrations = new GameServerRegistrations(NullLoggerFactory.Instance);
        var gameServers = new Dictionary<int, IGameServer>();
        var factory = new GameServerFactory(
            others.Guilds,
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
            arenaBattleService: arenaService,
            stateStore: stateStore,
            miniGameRefundStore: refundStore);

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
            AlternativePublishedPort = 4712,
            Client = new Model.GameClientDefinition { Id = Guid.NewGuid(), Season = 6, Episode = 3 },
        });

        var server = (HNMO.GameServer.GameServer)factory.Create(definition);
        await using (server.ConfigureAwait(false))
        {
            Assert.Multiple(() =>
            {
                Assert.That(MiniGameRefundStore.ForContext(server.Context), Is.SameAs(refundStore));
                Assert.That(extraPrizes.StateStore, Is.SameAs(stateStore));
                Assert.That(extraPrizes.StateFileName, Is.EqualTo(HnmoSaveFolder.DefaultStateFileName));
                Assert.That(arenaService.RankingStore.GetPoints("BootBuyer"), Is.EqualTo(100), "Startup must refund unresolved Arena shop purchase.");
                Assert.That(arenaService.PendingResultCount, Is.Zero, "Startup must flush pending Arena match results.");
                Assert.That(arenaService.RankingStore.GetEntry("BootWin").Wins, Is.EqualTo(1));
                Assert.That(arenaService.RankingStore.GetPoints("BootWin"), Is.EqualTo(25));
                Assert.That(arenaService.RankingStore.GetEntry("BootLose").Losses, Is.EqualTo(1));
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
