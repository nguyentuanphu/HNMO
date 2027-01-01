// <copyright file="Batch58DuplicateItemDetectorStartupTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Net;
using System.Text.Json;
using HNMO.GameLogic;
using HNMO.GameLogic.AntiDupe;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.Interfaces;
using HNMO.Network;
using Microsoft.Extensions.Logging.Abstractions;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Verifies <see cref="GameServerFactory"/> wires <see cref="DuplicateItemDetector"/> onto each created game context.</summary>
[TestFixture]
internal sealed class Batch58DuplicateItemDetectorStartupTests : IIpAddressResolver
{
    /// <summary>Creating a game server wires a state-store-backed detector and loads persisted frozen IDs immediately.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GameServerFactoryWiresDuplicateItemDetectorAndLoadsFrozenStateAsync()
    {
        var world = new PlayerWorld();
        world.Configuration.ItemPriceDefinitions.Add(new Model.ItemPriceDefinition { Id = Guid.NewGuid() });
        world.Configuration.ItemStatProfiles.Add(new Model.ItemStatProfile { Id = Guid.NewGuid(), Name = HNMO.DataModel.Configuration.Items.ItemStatProfile.DefaultName });

        var frozenSerial = Guid.NewGuid();
        var stateStore = new JsonStateStore();
        stateStore.Update<DuplicateItemState>(HnmoSaveFolder.DefaultStateFileName, DuplicateItemDetector.SectionKey, _ => new DuplicateItemState
        {
            FrozenOriginIds = [frozenSerial],
            Cases =
            {
                [frozenSerial] = new DuplicateItemCase
                {
                    OriginId = frozenSerial,
                    FoundAtUtc = DateTime.UtcNow,
                    Copies =
                    [
                        new DuplicateItemCopy { Location = "Bag", Owner = "alice", Name = "Sword", Level = 9 },
                        new DuplicateItemCopy { Location = "Vault", Owner = "bob", Name = "Sword", Level = 9 },
                    ],
                },
            },
        });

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
            AlternativePublishedPort = 4714,
            Client = new Model.GameClientDefinition { Id = Guid.NewGuid(), Season = 6, Episode = 3 },
        });

        var server = (HNMO.GameServer.GameServer)factory.Create(definition);
        await using (server.ConfigureAwait(false))
        {
            var detector = DuplicateItemDetector.ForContext(server.Context);
            Assert.That(detector, Is.Not.Null);
            Assert.Multiple(() =>
            {
                Assert.That(detector!.Options.FreezeDuplicates, Is.True);
                Assert.That(detector.Options.ScanIntervalMinutes, Is.EqualTo(60));
                Assert.That(detector.Options.InitialDelayMinutes, Is.EqualTo(2));
                Assert.That(detector.IsFrozen(frozenSerial), Is.True);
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
