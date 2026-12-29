// <copyright file="SeedAndRealmInvariantsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Globalization;
using System.IO;
using System.Reflection;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Offline contract and invariant tests for seed metadata, updates, and all four realms.</summary>
[TestFixture]
internal sealed class SeedAndRealmInvariantsTests
{
    private static readonly string[] ValidInitializationKeys =
    [
        SeasonSixDataInitialization.Id,
        ClassicDataInitialization.Id,
        "0.95d",
        "0.75",
    ];

    /// <summary>Verifies raw <see cref="IncludedUpdates"/> entries contain no duplicates, match <c>updates.csv</c>, and do not collide with initializer GUIDs.</summary>
    [Test]
    public void IncludedUpdatesMatchCatalogWithoutDuplicatesOrCollisions()
    {
        var rawField = typeof(IncludedUpdates).GetField("Identifiers", BindingFlags.NonPublic | BindingFlags.Static)!;
        var rawTokens = ((string)rawField.GetRawConstantValue()!)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(Guid.Parse)
            .ToList();

        var csvKeys = ReadUpdateCatalogLines()
            .Select(parts => Guid.Parse(parts[0]))
            .ToList();

        var initializerGuids = new[]
        {
            typeof(SeasonSixDataInitialization).GUID,
            typeof(ClassicDataInitialization).GUID,
        };

        Assert.Multiple(() =>
        {
            Assert.That(rawTokens, Has.Count.EqualTo(271));
            Assert.That(rawTokens, Is.Unique);
            Assert.That(rawTokens, Does.Not.Contain(Guid.Empty));
            Assert.That(IncludedUpdates.All, Has.Count.EqualTo(rawTokens.Count));
            Assert.That(IncludedUpdates.All, Is.EquivalentTo(csvKeys));
            Assert.That(IncludedUpdates.All.Intersect(initializerGuids), Is.Empty);
        });
    }

    /// <summary>Verifies the update catalog has valid version keys, unique keys, and closed dependency references across all four initialization keys.</summary>
    [Test]
    public void UpdateCatalogMetadataIsConsistentAcrossAllInitializationKeys()
    {
        var rows = ReadUpdateCatalogLines();
        var keys = rows.Select(r => Guid.Parse(r[0])).ToList();
        var keySet = keys.ToHashSet();

        Assert.Multiple(() =>
        {
            Assert.That(keys, Has.Count.EqualTo(271));
            Assert.That(keys, Is.Unique);
            Assert.That(rows.Select(r => r[1]).Distinct(StringComparer.OrdinalIgnoreCase), Is.SubsetOf(ValidInitializationKeys));
            Assert.That(rows.Select(r => r[1]).Distinct(StringComparer.OrdinalIgnoreCase), Is.SupersetOf(ValidInitializationKeys));

            foreach (var row in rows)
            {
                var key = Guid.Parse(row[0]);
                Assert.That(key, Is.Not.EqualTo(Guid.Empty));
                Assert.That(int.Parse(row[2], CultureInfo.InvariantCulture), Is.GreaterThanOrEqualTo(1));
                Assert.That(bool.TryParse(row[3], out _), Is.True);
                Assert.That(row[4] is "true" or "false" or "isSeasonNine", Is.True);
                Assert.That(DateTimeOffset.TryParse(row[5], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var updatedAt), Is.True);
                Assert.That(updatedAt.Offset, Is.EqualTo(TimeSpan.Zero));

                foreach (var dep in row[6].Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    var depKey = Guid.Parse(dep);
                    Assert.That(keySet.Contains(depKey), Is.True, $"Missing dependency {depKey} for {key}.");
                    Assert.That(depKey, Is.Not.EqualTo(key), $"Self-dependency on {key}.");
                }
            }
        });
    }

    /// <summary>Verifies no concrete <see cref="IConfigurationUpdatePlugIn"/> classes are registered inside the core initialization assembly.</summary>
    [Test]
    public void CoreInitializationAssemblyContainsNoConcreteUpdatePlugIns()
    {
        var discovered = PlugInManager.DiscoverPlugInTypes(typeof(SeasonSixDataInitialization).Assembly)
            .Where(t => typeof(IConfigurationUpdatePlugIn).IsAssignableFrom(t))
            .ToList();

        Assert.That(discovered, Is.Empty);
    }

    /// <summary>Verifies <see cref="DataUpdateService.DetermineAvailableUpdatesAsync"/> produces identical order regardless of registration permutation and respects dependency precedence.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DetermineAvailableUpdatesOrderIsDeterministicAndMonotonicAsync()
    {
        var k1 = new Guid("10000000-0000-0000-0000-000000000001");
        var k2 = new Guid("10000000-0000-0000-0000-000000000002");
        var k3 = new Guid("10000000-0000-0000-0000-000000000003");
        var k4 = new Guid("10000000-0000-0000-0000-000000000004");

        var u1 = new ProbeUpdate(k1, "0.75", 1, new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc), []);
        var u2 = new ProbeUpdate(k2, "0.75", 1, new DateTime(2024, 1, 2, 0, 0, 0, DateTimeKind.Utc), [new(k1)]);
        var u3 = new ProbeUpdate(k3, "0.75", 1, new DateTime(2024, 1, 2, 0, 0, 0, DateTimeKind.Utc), [new(k1)]);
        var u4 = new ProbeUpdate(k4, "0.75", 1, new DateTime(2023, 12, 1, 0, 0, 0, DateTimeKind.Utc), [new(k2), new(k3)]);

        var forward = await DetermineOrderAsync([u1, u2, u3, u4]).ConfigureAwait(false);
        var reversed = await DetermineOrderAsync([u4, u3, u2, u1]).ConfigureAwait(false);
        var shuffled = await DetermineOrderAsync([u3, u1, u4, u2]).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(forward, Is.EqualTo(new[] { k1, k2, k3, k4 }));
            Assert.That(reversed, Is.EqualTo(forward));
            Assert.That(shuffled, Is.EqualTo(forward));
            Assert.That(forward.IndexOf(k1), Is.LessThan(forward.IndexOf(k2)));
            Assert.That(forward.IndexOf(k1), Is.LessThan(forward.IndexOf(k3)));
            Assert.That(forward.IndexOf(k2), Is.LessThan(forward.IndexOf(k4)));
            Assert.That(forward.IndexOf(k3), Is.LessThan(forward.IndexOf(k4)));
        });

        static async Task<List<Guid>> DetermineOrderAsync(IConfigurationUpdatePlugIn[] updates)
        {
            var provider = new InMemoryPersistenceContextProvider();
            using (var context = provider.CreateNewContext())
            {
                context.CreateNew<GameConfiguration>();
                context.CreateNew<ConfigurationUpdateState>().InitializationKey = "0.75";
                await context.SaveChangesAsync().ConfigureAwait(false);
            }

            var plugIns = new PlugInManager(null, NullLoggerFactory.Instance, new ServiceCollection().BuildServiceProvider(), null);
            foreach (var update in updates)
            {
                plugIns.RegisterPlugInAtPlugInPoint(update);
            }

            var service = new DataUpdateService(provider, plugIns);
            return [.. (await service.DetermineAvailableUpdatesAsync().ConfigureAwait(false)).Select(x => x.Key)];
        }
    }

    /// <summary>Verifies <see cref="DataUpdateService.DetermineAvailableUpdatesAsync"/> skips installed versions and ignores uninstalled rows across all four keys.</summary>
    /// <param name="initKey">The initialization key under test.</param>
    /// <returns>The task.</returns>
    [TestCase("0.75")]
    [TestCase("0.95d")]
    [TestCase("0.97d")]
    [TestCase("season6")]
    public async Task DetermineAvailableUpdatesRespectsInstalledVersionPerKeyAsync(string initKey)
    {
        var provider = new InMemoryPersistenceContextProvider();
        var sameVersionKey = Guid.NewGuid();
        var olderVersionKey = Guid.NewGuid();
        var upgradeKey = Guid.NewGuid();
        var uninstalledRowKey = Guid.NewGuid();

        using (var context = provider.CreateNewContext())
        {
            context.CreateNew<GameConfiguration>();
            context.CreateNew<ConfigurationUpdateState>().InitializationKey = initKey;

            var u1 = context.CreateNew<ConfigurationUpdate>();
            (u1.Key, u1.Version, u1.InstalledAt) = (sameVersionKey, 2, DateTime.UnixEpoch);

            var u2 = context.CreateNew<ConfigurationUpdate>();
            (u2.Key, u2.Version, u2.InstalledAt) = (olderVersionKey, 3, DateTime.UnixEpoch);

            var u3 = context.CreateNew<ConfigurationUpdate>();
            (u3.Key, u3.Version, u3.InstalledAt) = (upgradeKey, 1, DateTime.UnixEpoch);

            var u4 = context.CreateNew<ConfigurationUpdate>();
            (u4.Key, u4.Version, u4.InstalledAt) = (uninstalledRowKey, 1, null);

            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var plugIns = new PlugInManager(null, NullLoggerFactory.Instance, new ServiceCollection().BuildServiceProvider(), null);
        plugIns.RegisterPlugInAtPlugInPoint<IConfigurationUpdatePlugIn>(new ProbeUpdate(sameVersionKey, initKey, 2, DateTime.UnixEpoch, []));
        plugIns.RegisterPlugInAtPlugInPoint<IConfigurationUpdatePlugIn>(new ProbeUpdate(olderVersionKey, initKey, 2, DateTime.UnixEpoch, []));
        plugIns.RegisterPlugInAtPlugInPoint<IConfigurationUpdatePlugIn>(new ProbeUpdate(upgradeKey, initKey, 2, DateTime.UnixEpoch.AddDays(1), []));
        plugIns.RegisterPlugInAtPlugInPoint<IConfigurationUpdatePlugIn>(new ProbeUpdate(uninstalledRowKey, initKey, 1, DateTime.UnixEpoch.AddDays(2), []));
        plugIns.RegisterPlugInAtPlugInPoint<IConfigurationUpdatePlugIn>(new ProbeUpdate(Guid.NewGuid(), "other-key", 1, DateTime.UnixEpoch, []));

        var service = new DataUpdateService(provider, plugIns);
        var available = await service.DetermineAvailableUpdatesAsync().ConfigureAwait(false);

        Assert.That(available.Select(x => x.Key), Is.EqualTo(new[] { upgradeKey, uninstalledRowKey }));
    }

    /// <summary>Verifies <see cref="GameClientProfile.SeasonSix"/> and <see cref="GameClientProfile.Classic"/> metadata, hashes, and shared web profile.</summary>
    [Test]
    public void GameClientProfilesSatisfyMetadataAndR0LanguageInvariants()
    {
        var seasonSix = GameClientProfile.SeasonSix;
        var classic = GameClientProfile.Classic;

        Assert.Multiple(() =>
        {
            AssertProfiles(seasonSix);
            AssertProfiles(classic);
            Assert.That(seasonSix.Select(p => p.Number).Contains((short)0x204D), Is.True);
            Assert.That(classic.Select(p => p.Number).Contains((short)0x204D), Is.True);

            var s6Web = seasonSix.Single(p => p.Number == 0x204D);
            var classicWeb = classic.Single(p => p.Number == 0x204D);
            Assert.That(
                (classicWeb.Season, classicWeb.Episode, classicWeb.Version, classicWeb.SerialHash, classicWeb.Language),
                Is.EqualTo((s6Web.Season, s6Web.Episode, s6Web.Version, s6Web.SerialHash, s6Web.Language)));

            Assert.That(
                classic.Single(p => p.Season == 0).SerialHash,
                Is.Not.EqualTo(seasonSix.Single(p => p.Season == 6).SerialHash));
        });

        static void AssertProfiles(IReadOnlyList<GameClientProfile> profiles)
        {
            Assert.That(profiles, Is.Not.Empty);
            Assert.That(profiles.Select(p => p.Number), Is.Unique);
            Assert.That(profiles.Select(p => (p.Season, p.Episode)), Is.Unique);
            Assert.That(profiles.Select(p => p.Version), Is.Unique);
            Assert.That(profiles.Select(p => p.Language), Is.All.EqualTo(ClientLanguage.English));
            Assert.That(profiles.Select(p => p.Description), Has.None.Null.And.None.Empty);
            foreach (var profile in profiles)
            {
                Assert.That(profile.SerialHash, Has.Length.EqualTo(64));
                Assert.That(profile.SerialHash.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f'), Is.True);
            }
        }
    }

    /// <summary>Verifies <see cref="ExperienceFormulas"/> remain non-negative and strictly increasing across all configured realm level caps without overflow.</summary>
    [Test]
    public void ExperienceFormulasAreStrictlyMonotonicAcrossRealmCaps()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ExperienceFormulas.GetNeededExperience(0), Is.Zero);
            Assert.That(ExperienceFormulas.GetNeededExperience(1), Is.Zero);

            var prev = 0L;
            for (long level = 2; level <= 400; level++)
            {
                var current = ExperienceFormulas.GetNeededExperience(level);
                Assert.That(current, Is.GreaterThan(prev), $"Character XP not strictly increasing at level {level}.");
                prev = current;
            }

            var prevMaster = 0L;
            for (long masterLevel = 1; masterLevel <= 330; masterLevel++)
            {
                var currentMaster = checked((505L * masterLevel * masterLevel * masterLevel) + (35278500L * masterLevel) + (228045L * masterLevel * masterLevel));
                Assert.That(currentMaster, Is.GreaterThan(prevMaster), $"Master XP not strictly increasing at level {masterLevel}.");
                prevMaster = currentMaster;
            }
        });
    }

    /// <summary>Verifies cross-realm initialization invariants (unique IDs, non-overlapping ports, rule profiles) across all four realms.</summary>
    /// <param name="realm">The realm name.</param>
    /// <param name="expectedInitKey">Expected <see cref="ConfigurationUpdateState.InitializationKey"/>.</param>
    /// <param name="expectedMaxLevel">Expected maximum character level.</param>
    /// <param name="expectedMaxMasterLevel">Expected maximum master level.</param>
    /// <param name="expectedMasterRate">Expected master experience rate.</param>
    /// <param name="expectedMinMasterMonsterLevel">Expected minimum monster level for master XP.</param>
    /// <returns>The task.</returns>
    [TestCase("s6", "season6", 400, 200, 1f, 95)]
    [TestCase("arena", "season6", 400, 200, 1f, 95)]
    [TestCase("s9", "season6", 400, 330, 1f, 95)]
    [TestCase("classic", "0.97d", 350, 0, 0f, 255)]
    public async Task CrossRealmInitializationMaintainsUniqueIdsAndNonOverlappingPortsAsync(
        string realm,
        string expectedInitKey,
        short expectedMaxLevel,
        short expectedMaxMasterLevel,
        float expectedMasterRate,
        byte expectedMinMasterMonsterLevel)
    {
        var provider = new InMemoryPersistenceContextProvider();
        await InitializeRealmAsync(provider, realm, 2).ConfigureAwait(false);

        using var context = provider.CreateNewContext();
        var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var state = (await context.GetAsync<ConfigurationUpdateState>().ConfigureAwait(false)).Single();
        var clients = (await context.GetAsync<GameClientDefinition>().ConfigureAwait(false)).ToList();
        var connectServers = (await context.GetAsync<ConnectServerDefinition>().ConfigureAwait(false)).ToList();
        var gameServers = (await context.GetAsync<GameServerDefinition>().ConfigureAwait(false)).ToList();
        var chatServer = (await context.GetAsync<ChatServerDefinition>().ConfigureAwait(false)).Single();

        var allIds = new List<Guid>
        {
            config.GetId(),
            state.GetId(),
            chatServer.GetId(),
        };
        allIds.AddRange(clients.Select(x => x.GetId()));
        allIds.AddRange(connectServers.Select(x => x.GetId()));
        allIds.AddRange(gameServers.Select(x => x.GetId()));
        allIds.AddRange(gameServers.SelectMany(x => x.Endpoints).Select(x => x.GetId()));
        allIds.AddRange(chatServer.Endpoints.Select(x => x.GetId()));

        var allPorts = new List<int>();
        allPorts.AddRange(connectServers.Select(x => x.ClientListenerPort));
        allPorts.AddRange(gameServers.SelectMany(x => x.Endpoints).Select(x => x.NetworkPort));
        allPorts.AddRange(chatServer.Endpoints.Select(x => x.NetworkPort));

        Assert.Multiple(() =>
        {
            Assert.That(state.InitializationKey, Is.EqualTo(expectedInitKey));
            Assert.That(config.MaximumLevel, Is.EqualTo(expectedMaxLevel));
            Assert.That(config.MaximumMasterLevel, Is.EqualTo(expectedMaxMasterLevel));
            Assert.That(config.MasterExperienceRate, Is.EqualTo(expectedMasterRate));
            Assert.That(config.MinimumMonsterLevelForMasterExperience, Is.EqualTo(expectedMinMasterMonsterLevel));

            Assert.That(allIds, Is.Unique);
            Assert.That(allIds, Does.Not.Contain(Guid.Empty));
            Assert.That(connectServers.Select(x => x.ServerId), Is.Unique);
            Assert.That(gameServers.Select(x => x.ServerID), Is.Unique);
            Assert.That(allPorts, Is.Unique);
            Assert.That(allPorts.All(p => p is > 0 and <= 65535), Is.True);
        });
    }

    /// <summary>Verifies initializing the same realm twice into isolated stores produces identical deterministic IDs and port assignments.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RealmInitializationIsDeterministicAcrossIsolatedStoresAsync()
    {
        var first = await SnapshotRealmAsync("s9").ConfigureAwait(false);
        var second = await SnapshotRealmAsync("s9").ConfigureAwait(false);
        Assert.That(second, Is.EqualTo(first));
    }

    private static List<string[]> ReadUpdateCatalogLines()
    {
        using var stream = typeof(SeedAndRealmInvariantsTests).Assembly.GetManifestResourceStream("updates.csv")!;
        using var reader = new StreamReader(stream);
        return
        [
            .. reader.ReadToEnd()
                .Split('\n')
                .Select(x => x.TrimEnd('\r'))
                .Where(x => x.Length > 0 && x[0] != '#')
                .Select(x => x.Split(';')),
        ];
    }

    private static Task InitializeRealmAsync(IPersistenceContextProvider provider, string realm, byte serverCount)
    {
        var content = new TestContent();
        DataInitializationBase init = realm == "classic"
            ? new ClassicRealmInit(provider, content, NullLoggerFactory.Instance)
            : new SeasonSixRealmInit(provider, content, NullLoggerFactory.Instance) { Realm = realm };
        init.IpResolver = IpResolverType.Custom;
        init.IpResolverParameter = "192.0.2.1";
        return init.CreateInitialDataAsync(serverCount, false);
    }

    private static async Task<List<string>> SnapshotRealmAsync(string realm)
    {
        var provider = new InMemoryPersistenceContextProvider();
        await InitializeRealmAsync(provider, realm, 2).ConfigureAwait(false);

        using var context = provider.CreateNewContext();
        var entries = new List<string>();
        entries.AddRange((await context.GetAsync<GameClientDefinition>().ConfigureAwait(false)).Select(x => $"client:{x.GetId()}:{x.Season}.{x.Episode}"));
        entries.AddRange((await context.GetAsync<ConnectServerDefinition>().ConfigureAwait(false)).Select(x => $"connect:{x.GetId()}:{x.ServerId}:{x.ClientListenerPort}"));
        entries.AddRange((await context.GetAsync<GameServerDefinition>().ConfigureAwait(false)).Select(x => $"game:{x.GetId()}:{x.ServerID}:{string.Join(',', x.Endpoints.OrderBy(e => e.NetworkPort).Select(e => $"{e.GetId()}@{e.NetworkPort}"))}"));
        entries.AddRange((await context.GetAsync<ChatServerDefinition>().ConfigureAwait(false)).Select(x => $"chat:{x.GetId()}:{x.ServerId}:{string.Join(',', x.Endpoints.OrderBy(e => e.NetworkPort).Select(e => $"{e.GetId()}@{e.NetworkPort}"))}"));
        entries.Sort(StringComparer.Ordinal);
        return entries;
    }

    private sealed class SeasonSixRealmInit(IPersistenceContextProvider contextProvider, IGameContent content, ILoggerFactory loggerFactory)
        : SeasonSixDataInitialization(contextProvider, content, loggerFactory)
    {
        protected override IReadOnlyList<GameClientProfile> Clients => [.. base.Clients.Select(x => x with { SerialHash = TestContent.SerialHash })];
    }

    private sealed class ClassicRealmInit(IPersistenceContextProvider contextProvider, IGameContent content, ILoggerFactory loggerFactory)
        : ClassicDataInitialization(contextProvider, content, loggerFactory)
    {
        protected override IReadOnlyList<GameClientProfile> Clients => [.. base.Clients.Select(x => x with { SerialHash = TestContent.SerialHash })];
    }

    [System.Runtime.InteropServices.Guid("8A34F6D1-5C2E-4E91-9A0B-3B7D5C4E1201")]
    private sealed class ProbeUpdate(
        Guid key,
        string dataInitializationKey,
        int version,
        DateTime updatedAt,
        IReadOnlyCollection<UpdateDependency> dependsOn) : IConfigurationUpdatePlugIn
    {
        public Guid Key => key;

        public string DataInitializationKey => dataInitializationKey;

        public string Name => $"Probe {key:N}";

        public string Description => "Probe";

        public bool IsMandatory => true;

        public DateTime CreatedAt => updatedAt;

        public DateTime UpdatedAt => updatedAt;

        public int Version => version;

        public IEnumerable<UpdateDependency> DependsOn => dependsOn;

        public ValueTask ApplyUpdateAsync(IContext context, GameConfiguration gameConfiguration) => default;
    }
}
