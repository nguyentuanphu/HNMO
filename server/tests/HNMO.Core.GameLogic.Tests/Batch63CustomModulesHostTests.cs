// <copyright file="Batch63CustomModulesHostTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.IO;
using System.Security.Cryptography;
using HNMO.GameLogic.CustomModules;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Engagement;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Tests.Players;
using Microsoft.Extensions.Logging;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Batch #63 host-composition loading of signed custom module bundles and live EngagementPlugIn PvM points wiring.</summary>
[TestFixture]
internal sealed class Batch63CustomModulesHostTests
{
    private const string HostId = "host-b63-01";
    private const string Tier = "supporter";

    private string _tempDir = string.Empty;

    /// <summary>Creates an isolated temp directory per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-b63-cm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Deletes the isolated temp directory.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>When env vars are unset, loader performs zero disk I/O and keeps all five modules off.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UnsetEnvironmentVariablesKeepAllFiveModulesOffAsync()
    {
        var world = new PlayerWorld();
        await using var context = new GameContext(world.Configuration, world.PersistenceContextProvider, world.PlugInManager, world, RealmKind.SeasonSix, world.Clock);
        var logger = new RecordingLogger();

        var result = CustomModuleHostLoader.TryLoadFromEnvironment(context, logger, static _ => null);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.Null);
            Assert.That(context.CustomModules.Current, Is.SameAs(CustomModuleSnapshot.Empty));
            Assert.That(context.CustomModules.PvmPointsProvider, Is.Not.Null);
            Assert.That(logger.Warnings, Is.Empty);
        });
    }

    /// <summary>Valid signed envelope, detached signature, and ECDSA P-256 public key PEM load cleanly via CustomModuleHostLoader.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ValidSignedEnvelopeAndPublicKeyLoadCleanlyAsync()
    {
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var clock = new ManualClock();
        var world = new PlayerWorld();
        await using var context = new GameContext(world.Configuration, world.PersistenceContextProvider, world.PlugInManager, world, RealmKind.SeasonNine, clock);

        var (envPath, sigPath, pubPath) = this.WriteSignedPack(signer, RealmKind.SeasonNine, clock.UtcNow, HostId, Tier);
        var logger = new RecordingLogger();
        var envVars = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [CustomModuleHostLoader.EnvelopePathVariable] = envPath,
            [CustomModuleHostLoader.SignaturePathVariable] = sigPath,
            [CustomModuleHostLoader.PublicKeyPathVariable] = pubPath,
            [CustomModuleHostLoader.HostIdVariable] = HostId,
            [CustomModuleHostLoader.SeasonKeyVariable] = "s9",
            [CustomModuleHostLoader.TierVariable] = Tier,
        };

        var loaded = CustomModuleHostLoader.TryLoadFromEnvironment(context, logger, key => envVars.GetValueOrDefault(key));

        Assert.Multiple(() =>
        {
            Assert.That(loaded, Is.Not.Null);
            Assert.That(loaded!.IsValid, Is.True);
            Assert.That(context.CustomModules.Current.IsLoaded, Is.True);
            Assert.That(context.CustomModules.Current.Revision, Is.EqualTo(1));
            Assert.That(context.CustomModules.Current.HostId, Is.EqualTo(HostId));
            Assert.That(context.CustomModules.Current.EffectiveSwitches, Is.EqualTo(CustomModuleSwitches.AllOff), "Local host switches default to all off.");
            Assert.That(logger.Warnings, Is.Empty);
        });

        // Subsequent hot-reload on the returned manager must succeed with no disposed ECDsa handle.
        var (envPath2, sigPath2, _) = this.WriteSignedPack(signer, RealmKind.SeasonNine, clock.UtcNow, HostId, Tier, revision: 2);
        var reloaded = context.CustomModules.ReloadFromFiles(envPath2, sigPath2);
        Assert.Multiple(() =>
        {
            Assert.That(reloaded.IsValid, Is.True);
            Assert.That(context.CustomModules.Current.Revision, Is.EqualTo(2));
        });
    }

    /// <summary>Missing file, tampered envelope, wrong public key, and bad host ID fail closed with EN/VI warnings and preserve all-off default.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FailuresFailClosedWithBilingualWarningAndPreserveDefaultAsync()
    {
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var wrongKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var clock = new ManualClock();
        var world = new PlayerWorld();
        var (envPath, sigPath, pubPath) = this.WriteSignedPack(signer, RealmKind.SeasonSix, clock.UtcNow, HostId, Tier);
        var wrongPubPath = Path.Combine(this._tempDir, "wrong.pub.pem");
        File.WriteAllText(wrongPubPath, wrongKey.ExportSubjectPublicKeyInfoPem());

        // 1) Missing envelope file.
        await using (var ctx = new GameContext(world.Configuration, world.PersistenceContextProvider, world.PlugInManager, world, RealmKind.SeasonSix, clock))
        {
            var logger = new RecordingLogger();
            var res = CustomModuleHostLoader.TryLoadFromFiles(ctx, Path.Combine(this._tempDir, "missing.json"), sigPath, pubPath, HostId, logger: logger);
            AssertFailClosed(ctx, res, logger);
        }

        // 2) Wrong public key.
        await using (var ctx = new GameContext(world.Configuration, world.PersistenceContextProvider, world.PlugInManager, world, RealmKind.SeasonSix, clock))
        {
            var logger = new RecordingLogger();
            var res = CustomModuleHostLoader.TryLoadFromFiles(ctx, envPath, sigPath, wrongPubPath, HostId, logger: logger);
            AssertFailClosed(ctx, res, logger);
        }

        // 3) Bad host ID.
        await using (var ctx = new GameContext(world.Configuration, world.PersistenceContextProvider, world.PlugInManager, world, RealmKind.SeasonSix, clock))
        {
            var logger = new RecordingLogger();
            var res = CustomModuleHostLoader.TryLoadFromFiles(ctx, envPath, sigPath, pubPath, "different-host", logger: logger);
            AssertFailClosed(ctx, res, logger);
        }

        // 4) Tampered envelope bytes.
        var tamperedPath = Path.Combine(this._tempDir, "tampered.json");
        var bytes = File.ReadAllBytes(envPath);
        bytes[0] = (byte)(bytes[0] == ' ' ? '{' : ' ');
        File.WriteAllBytes(tamperedPath, bytes);
        await using (var ctx = new GameContext(world.Configuration, world.PersistenceContextProvider, world.PlugInManager, world, RealmKind.SeasonSix, clock))
        {
            var logger = new RecordingLogger();
            var res = CustomModuleHostLoader.TryLoadFromFiles(ctx, tamperedPath, sigPath, pubPath, HostId, logger: logger);
            AssertFailClosed(ctx, res, logger);
        }

        // 5) Partial env vars (missing public key path).
        await using (var ctx = new GameContext(world.Configuration, world.PersistenceContextProvider, world.PlugInManager, world, RealmKind.SeasonSix, clock))
        {
            var logger = new RecordingLogger();
            var res = CustomModuleHostLoader.TryLoadFromEnvironment(ctx, logger, k => k == CustomModuleHostLoader.EnvelopePathVariable ? envPath : null);
            AssertFailClosed(ctx, res!, logger);
        }
    }

    /// <summary>Wired PvmPointsProvider returns 0 when engagement is missing/disabled and returns live season points when enabled.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PvmPointsProviderReturnsZeroWhenDisabledAndLivePointsWhenEnabledAsync()
    {
        var world = new PlayerWorld();
        await using var context = new GameContext(world.Configuration, world.PersistenceContextProvider, world.PlugInManager, world, RealmKind.SeasonSix, world.Clock);
        var (player, _) = await world.EnterAsync(world.Character()).ConfigureAwait(false);
        await using var _ = player.ConfigureAwait(false);
        player.Account = new Model.Account { Id = Guid.NewGuid(), LoginName = "pvm_hero" };

        context.CustomModules.PvmPointsProvider = CustomModuleHostLoader.CreateEngagementPointsProvider(context);

        // No EngagementPlugIn registered -> 0.
        Assert.That(context.CustomModules.GetPvmPoints(player), Is.Zero);

        // Register disabled EngagementPlugIn -> 0.
        var store = new InMemoryStateStore();
        var engagement = new EngagementPlugIn
        {
            StateStore = store,
            Configuration = new EngagementConfiguration { DailyQuestsEnabled = false, SeasonKey = "s1", FileName = "eng.json" },
        };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(engagement);
        Assert.That(context.CustomModules.GetPvmPoints(player), Is.Zero);

        // Seed live season points for this account and enable engagement -> returns live points.
        var accountHash = EngagementHashing.HashAccount("pvm_hero", engagement.AccountHashSalt);
        var pointsKey = $"s6:s1:{accountHash}";
        store.Update<EngagementStoreState>("eng.json", EngagementPlugIn.SectionKey, _ =>
        {
            var s = new EngagementStoreState();
            s.SeasonPoints[pointsKey] = 420;
            return s;
        });

        engagement.Configuration.DailyQuestsEnabled = true;
        Assert.That(context.CustomModules.GetPvmPoints(player), Is.EqualTo(420));
    }

    private static void AssertFailClosed(GameContext ctx, CustomModuleValidationResult res, RecordingLogger logger)
    {
        Assert.Multiple(() =>
        {
            Assert.That(res.IsValid, Is.False);
            Assert.That(res.ReasonEn, Is.Not.Empty);
            Assert.That(res.ReasonVi, Is.Not.Empty);
            Assert.That(ctx.CustomModules.Current, Is.SameAs(CustomModuleSnapshot.Empty));
            Assert.That(logger.Warnings, Has.Count.EqualTo(1));
        });
    }

    private (string EnvelopePath, string SignaturePath, string PublicKeyPath) WriteSignedPack(
        ECDsa signer,
        RealmKind realm,
        DateTime nowUtc,
        string hostId,
        string tier,
        long revision = 1)
    {
        var data = new CustomModulePackData
        {
            Titles = [new CustomTitleDefinition { Id = "t1", NameEn = "Champion", NameVi = "Vô Địch", ColorHex = "#FFD700" }],
        };
        var switches = new CustomModuleSwitches { TitlesAndCrestGlow = true };
        var env = new CustomModuleEnvelope
        {
            HostId = hostId,
            SeasonKey = SeasonRegistry.ToFeatureSeasonKey(realm),
            SeasonCode = SeasonRegistry.Get(realm).Key,
            Tier = tier,
            Revision = revision,
            IssuedAtUtc = nowUtc.AddMinutes(-1),
            ExpiresAtUtc = nowUtc.AddHours(1),
            Nonce = Guid.NewGuid().ToString("N"),
            IntegrityHashSha256 = CustomModuleBundleManager.ComputeDataHash(data),
            ModuleSwitches = switches,
            PolicySwitches = switches,
            Data = data,
        };
        var bytes = CustomModuleBundleManager.SerializeEnvelope(env);
        var sig = signer.SignData(bytes, HashAlgorithmName.SHA256);

        var envPath = Path.Combine(this._tempDir, "bundle.json");
        var sigPath = Path.Combine(this._tempDir, "bundle.sig");
        var pubPath = Path.Combine(this._tempDir, "bundle.pub.pem");
        File.WriteAllBytes(envPath, bytes);
        File.WriteAllBytes(sigPath, sig);
        File.WriteAllText(pubPath, signer.ExportSubjectPublicKeyInfoPem());
        return (envPath, sigPath, pubPath);
    }

    private sealed class InMemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _sections = new(StringComparer.Ordinal);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._sections.TryGetValue($"{fileName}|{sectionKey}", out var json)
                ? System.Text.Json.JsonSerializer.Deserialize<T>(json)
                : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            var next = update(this.Read<T>(fileName, sectionKey));
            this._sections[$"{fileName}|{sectionKey}"] = System.Text.Json.JsonSerializer.Serialize(next);
            return next;
        }
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                this.Warnings.Add(formatter(state, exception));
            }
        }
    }
}
