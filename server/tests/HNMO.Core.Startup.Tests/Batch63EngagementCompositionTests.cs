// <copyright file="Batch63EngagementCompositionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Engagement;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests fail-closed signed policy loading and session identity composition for <see cref="EngagementPlugIn"/>.</summary>
[TestFixture]
internal sealed class Batch63EngagementCompositionTests
{
    private string _tempDir = string.Empty;

    /// <summary>Creates an isolated temporary directory per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-b63-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Deletes temporary test files.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>When env vars are unset, policy verifier stays fail-closed with zero warnings and session identity provider is wired.</summary>
    [Test]
    public void UnsetEnvVarsStayFailClosedWithZeroWarnings()
    {
        var engagement = new EngagementPlugIn();
        var logger = new RecordingLogger();

        EngagementHostComposition.Configure(engagement, logger, _ => null);

        Assert.Multiple(() =>
        {
            Assert.That(engagement.PolicyVerifier, Is.SameAs(DisabledEngagementPolicyVerifier.Instance));
            Assert.That(engagement.SessionIdentityProvider, Is.Not.Null);
            Assert.That(logger.Warnings, Is.Empty);
        });
    }

    /// <summary>A valid ECDSA-signed policy and PEM public key configure <see cref="SignedEngagementPolicyVerifier"/>.</summary>
    [Test]
    public void ValidEcdsaSignedPolicyConfiguresVerifier()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var now = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(new EngagementPolicyPayload(
            HostId: "host-01",
            AllowedRealms: ["s6"],
            EngagementOptIn: true,
            DailyQuestsOptIn: true,
            WeeklyRankingsOptIn: true,
            ParentKillSwitch: false,
            DailyQuestsKillSwitch: false,
            WeeklyRankingsKillSwitch: false,
            CommercialGateEnabled: false,
            ExpiresAtUtc: new DateTimeOffset(now.AddHours(1), TimeSpan.Zero),
            Nonce: "nonce-b63"));
        var signatureBytes = ecdsa.SignData(payloadBytes, HashAlgorithmName.SHA256);

        var policyPath = Path.Combine(this._tempDir, "policy.json");
        var sigPath = policyPath + ".sig";
        var keyPath = Path.Combine(this._tempDir, "public.pem");
        File.WriteAllBytes(policyPath, payloadBytes);
        File.WriteAllBytes(sigPath, signatureBytes);
        File.WriteAllText(keyPath, ecdsa.ExportSubjectPublicKeyInfoPem());

        var vars = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [EngagementHostComposition.PolicyPathVariable] = policyPath,
            [EngagementHostComposition.PolicyPublicKeyPathVariable] = keyPath,
            [EngagementHostComposition.PolicyHostIdVariable] = "host-01",
        };
        var logger = new RecordingLogger();
        var verifier = EngagementHostComposition.LoadPolicyVerifier(logger, k => vars.GetValueOrDefault(k));

        Assert.Multiple(() =>
        {
            Assert.That(verifier, Is.InstanceOf<SignedEngagementPolicyVerifier>());
            Assert.That(verifier.Verify(RealmKind.SeasonSix, EngagementSubsystem.DailyQuestsPass, now).Allowed, Is.True);
            Assert.That(verifier.Verify(RealmKind.Arena, EngagementSubsystem.DailyQuestsPass, now).Allowed, Is.False);
            Assert.That(logger.Warnings, Is.Empty);
        });
    }

    /// <summary>Missing files, corrupt keys, missing host binding, or tampered signatures fail closed with a warning and no exception.</summary>
    /// <param name="scenario">The invalid configuration scenario.</param>
    [TestCase("missing-key-var")]
    [TestCase("missing-host-var")]
    [TestCase("missing-files")]
    [TestCase("corrupt-key")]
    [TestCase("bad-signature")]
    public void InvalidPolicyFailsClosedWithWarning(string scenario)
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(new EngagementPolicyPayload(
            HostId: "host-01",
            AllowedRealms: ["s6"],
            EngagementOptIn: true,
            DailyQuestsOptIn: true,
            WeeklyRankingsOptIn: true,
            ParentKillSwitch: false,
            DailyQuestsKillSwitch: false,
            WeeklyRankingsKillSwitch: false,
            CommercialGateEnabled: false,
            ExpiresAtUtc: new DateTimeOffset(DateTime.UtcNow.AddHours(1), TimeSpan.Zero),
            Nonce: "nonce-b63"));
        var signatureBytes = ecdsa.SignData(payloadBytes, HashAlgorithmName.SHA256);

        var policyPath = Path.Combine(this._tempDir, "policy.json");
        var sigPath = policyPath + ".sig";
        var keyPath = Path.Combine(this._tempDir, "public.pem");
        File.WriteAllBytes(policyPath, payloadBytes);
        File.WriteAllBytes(sigPath, signatureBytes);
        File.WriteAllText(keyPath, ecdsa.ExportSubjectPublicKeyInfoPem());

        var vars = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [EngagementHostComposition.PolicyPathVariable] = policyPath,
            [EngagementHostComposition.PolicyPublicKeyPathVariable] = keyPath,
            [EngagementHostComposition.PolicyHostIdVariable] = "host-01",
        };

        switch (scenario)
        {
            case "missing-key-var":
                vars[EngagementHostComposition.PolicyPublicKeyPathVariable] = null;
                break;
            case "missing-host-var":
                vars[EngagementHostComposition.PolicyHostIdVariable] = null;
                break;
            case "missing-files":
                File.Delete(sigPath);
                break;
            case "corrupt-key":
                File.WriteAllText(keyPath, "NOT-A-VALID-PEM");
                break;
            case "bad-signature":
                payloadBytes[0] ^= 0xFF;
                File.WriteAllBytes(policyPath, payloadBytes);
                break;
        }

        var logger = new RecordingLogger();
        var verifier = EngagementHostComposition.LoadPolicyVerifier(logger, k => vars.GetValueOrDefault(k));

        Assert.Multiple(() =>
        {
            Assert.That(verifier, Is.SameAs(DisabledEngagementPolicyVerifier.Instance));
            Assert.That(logger.Warnings, Is.Not.Empty);
        });
    }

    /// <summary>Session identity resolver extracts IP and machine ID safely, handles nulls, and blocks same-IP PK farming.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SessionIdentityResolverExtractsIpMachineAndBlocksSameIpPkAsync()
    {
        Assert.That(EngagementHostComposition.ResolveSessionIdentity(null), Is.EqualTo(((string?)null, (string?)null)));

        var context = new StubGameContext();
        var killer = new IdentityPlayer(context, "198.51.100.10", "pc-a") { Account = new Model.Account { Id = Guid.NewGuid(), LoginName = "killer" } };
        var sameIpVictim = new IdentityPlayer(context, " 198.51.100.10 ", "pc-b") { Account = new Model.Account { Id = Guid.NewGuid(), LoginName = "victim1" } };
        var otherVictim = new IdentityPlayer(context, "198.51.100.11", "pc-c") { Account = new Model.Account { Id = Guid.NewGuid(), LoginName = "victim2" } };
        await using var _ = killer.ConfigureAwait(false);
        await using var __ = sameIpVictim.ConfigureAwait(false);
        await using var ___ = otherVictim.ConfigureAwait(false);

        Assert.That(EngagementHostComposition.ResolveSessionIdentity(killer), Is.EqualTo(("198.51.100.10", "pc-a")));

        var now = DateTime.UtcNow;
        var payload = JsonSerializer.SerializeToUtf8Bytes(new EngagementPolicyPayload(
            "host-01", ["s6"], true, true, true, false, false, false, false, new DateTimeOffset(now.AddHours(2), TimeSpan.Zero), "n1"));
        var engagement = new EngagementPlugIn
        {
            StateStore = new MemoryStateStore(),
            Configuration = new EngagementConfiguration
            {
                DailyQuestsEnabled = true,
                WeeklyRankingsEnabled = true,
                EnabledRankingCategories = new() { [EngagementRankingCategory.PlayerKills] = true },
                DailyQuests = [new() { Id = "pk", TitleEn = "PK", TitleVi = "PK", Objective = EngagementQuestObjective.PlayerDefeat, TargetCount = 5, PointsReward = 1 }],
            },
        };
        EngagementHostComposition.Configure(engagement, NullLogger.Instance, _ => null);
        engagement.PolicyVerifier = new SignedEngagementPolicyVerifier((_, _) => true, payload, [1], "host-01");

        await engagement.AttackableGotKilledAsync(sameIpVictim, killer).ConfigureAwait(false);
        Assert.That(engagement.BufferedScoreCount, Is.EqualTo(0));

        await engagement.AttackableGotKilledAsync(otherVictim, killer).ConfigureAwait(false);
        Assert.That(engagement.BufferedScoreCount, Is.EqualTo(1));
    }

    private sealed class IdentityPlayer(IGameContext gameContext, string? ipAddress, string? machineId)
        : Player(gameContext, NullViewPlugIns.Instance), IHasIpAddress, IHasClientMachineId
    {
        public string? IpAddress { get; } = ipAddress;

        public string? ClientMachineId { get; } = machineId;
    }

    private sealed class NullViewPlugIns : ICustomPlugInContainer<IViewPlugIn>
    {
        public static NullViewPlugIns Instance { get; } = new();

        public T? GetPlugIn<T>()
            where T : class, IViewPlugIn
            => null;
    }

    private sealed class MemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _sections = new(StringComparer.OrdinalIgnoreCase);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._sections.TryGetValue(sectionKey, out var json) ? JsonSerializer.Deserialize<T>(json) : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            var next = update(this.Read<T>(fileName, sectionKey));
            this._sections[sectionKey] = JsonSerializer.Serialize(next);
            return next;
        }
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                this.Warnings.Add(formatter(state, exception));
            }
        }
    }

    private sealed class StubGameContext : IGameContext
    {
        public Model.GameConfiguration Configuration { get; } = new() { Id = Guid.NewGuid() };

        GameConfiguration IGameContext.Configuration => this.Configuration;

        public IPersistenceContextProvider PersistenceContextProvider { get; } = new InMemoryPersistenceContextProvider();

        public IItemPowerUpFactory ItemPowerUpFactory => null!;

        public PlugInManager PlugInManager { get; } = new(null, NullLoggerFactory.Instance, EmptyServiceProvider.Instance, null);

        public ILoggerFactory LoggerFactory { get; } = NullLoggerFactory.Instance;

        public IClock Clock { get; } = SystemClock.Instance;

        public RealmKind Realm => RealmKind.SeasonSix;

        public ExperienceAward Leveling => null!;

        public ServerExperienceRates ExperienceRates => default;

        public IOutlawRules OutlawRules => null!;

        public DropCatalog DropCatalog => null!;

        public IDropRateSource DropRates => null!;

        public IKillMoney KillMoney => null!;

        public IMoneyDistribution MoneyDistribution => null!;

        public IQuestItemMatcher QuestItemMatcher => null!;

        public SelfDefenseRegister<Player> SelfDefense => null!;

        public IPartyManager PartyManager => null!;

        public DuelRoomManager DuelRoomManager => null!;

        public ITradeSaver TradeSaver => null!;

        public IPlayerRestrictions Restrictions => null!;

        public IItemStatSettings ItemStatSettings => null!;

        public ItemPrices ItemPrices => null!;

        public ICastleSiegeTaxProvider CastleSiegeTaxes => null!;

        public IRateTuning RateTuning => null!;

        public ICharacterRules CharacterRules => null!;

        public IWarpRules WarpRules => null!;

        public ILoginRules LoginRules => null!;

        public OfflinePlayerManager OfflinePlayerManager => null!;

        public ISharedCoins SharedCoins => null!;

        public ISkillRules SkillRules => null!;

        public IGuildRules GuildRules => null!;

        public IQuestRules QuestRules => null!;

        public IMiniGameRules MiniGameRules => null!;

        public IMiniGameManager MiniGames => null!;

        public IChatRules ChatRules => null!;

        public IDuelRules DuelRules => null!;

        public ValueTask<IReadOnlyList<Player>> GetPlayersAsync() => new([]);

        public ValueTask<GameMap?> GetMapAsync(GameMapDefinition definition) => new((GameMap?)null);

        public ValueTask<GameMap?> GetMapForPlaceAsync(GameMapDefinition definition) => new((GameMap?)null);
    }

    private sealed class EmptyServiceProvider : IServiceProvider
    {
        public static EmptyServiceProvider Instance { get; } = new();

        public object? GetService(Type serviceType) => null;
    }
}
