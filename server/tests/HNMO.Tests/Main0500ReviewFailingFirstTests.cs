// <copyright file="Main0500ReviewFailingFirstTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.Views.Login;
using HNMO.GameServer;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.PlugIns;
using HNMO.Persistence;
using HNMO.Security.Core;
using HNMO.Startup;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

/// <summary>
/// Failing-first regression tests for Main 05:00Z / 05:10Z security hardening findings.
/// </summary>
[TestFixture]
public class Main0500ReviewFailingFirstTests
{
    /// <summary>Verifies FileMismatch keeps running capped and reports modified telemetry even with OnMismatch=refuse.</summary>
    [Test]
    public void StartupIntegrityGate_FileMismatch_EvenWhenOnMismatchRefuse_KeepsRunningAndMarksModified()
    {
        var result = new IntegrityResult(
            IntegrityStatus.FileMismatch,
            "Build verification detected modified or missing files: HNMO.Startup.dll.",
            ["HNMO.Startup.dll"]);

        var decision = StartupIntegrityGate.Evaluate(
            result,
            onMismatchConfig: "refuse",
            requireSigned: false,
            buildStampValid: true);

        Assert.That(decision.Allowed, Is.True);
        Assert.That(decision.TelemetryStatus, Is.EqualTo("modified"));
        Assert.That(decision.RefusalReason, Is.Null);
    }

    /// <summary>
    /// Verifies #10a end-to-end: when <see cref="IntegrityStatus.FileMismatch"/> triggers even with
    /// <c>Integrity:OnMismatch=refuse</c>, the server stays online, up to 10 players log in cleanly,
    /// and the 11th real login is refused without any 7-day grace bypass while the 10 active players stay served.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    [NonParallelizable]
    public async Task StartupIntegrityGate_FileMismatch_WithOnMismatchRefuse_Enforces10PlayerCapOn11thRealLoginWhileKeepingServerAliveAsync()
    {
        var previousFile = DeveloperHub.StateFile;
        var previousLicence = DeveloperHub.LicenceFile;
        var (previousMachine, previousLegacy) = (DeveloperHub.MachineId, DeveloperHub.LegacyMachineId);
        var previousIntegrity = DeveloperHub.Integrity;
        DeveloperHub.StateFile = null;
        DeveloperHub.ResetMemoryState();
        LicensedPlayerLimit.Reset();
        LicensedPlayerLimit.ResetVerification();

        DefaultTcpGameServerListener? listener = null;
        GameServerContext? gameContext = null;
        try
        {
            var (priv, pubPem) = CreateEd25519KeyPair();
            var machineId = "mach-10a-cap-test";
            DeveloperHub.MachineId = machineId;
            DeveloperHub.LegacyMachineId = string.Empty;

            var valid120Licence = SignLicenseV2(priv, machineId, DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30), ["s6", "s9", "arena"], maxPlayers: 120);
            var parsedValid = PlayerLicense.Check(valid120Licence, pubPem, machineId, DateOnly.FromDateTime(DateTime.UtcNow));
            Assert.That(parsedValid.IsValid, Is.True);
            Assert.That(parsedValid.MaximumPlayers, Is.EqualTo(120));

            var mismatchResult = new IntegrityResult(
                IntegrityStatus.FileMismatch,
                "Build verification detected modified or missing files: HNMO.Network.dll.",
                ["HNMO.Network.dll"]);
            var gateDecision = StartupIntegrityGate.Evaluate(
                mismatchResult,
                onMismatchConfig: "refuse",
                requireSigned: false,
                buildStampValid: true);
            Assert.That(gateDecision.Allowed, Is.True);
            Assert.That(gateDecision.TelemetryStatus, Is.EqualTo("modified"));
            DeveloperHub.Integrity = gateDecision.TelemetryStatus;

            LicensedPlayerLimit.ConfigureBuildIntegrity(
                () => IntegrityStatus.FileMismatch,
                (bytes, today) => PlayerLicense.Check(bytes, pubPem, machineId, today));
            var appliedCap = LicensedPlayerLimit.ApplyLicence(valid120Licence, DateTime.UtcNow);
            Assert.That(appliedCap, Is.EqualTo(PlayerLicense.DefaultMaximumPlayers));
            Assert.That(LicensedPlayerLimit.Maximum, Is.EqualTo(10));

            var loginServer = new HNMO.LoginServer.LoginServer();
            var playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
            playerContext
                .Setup(c => c.AuthenticateAsync(It.IsAny<string>(), "pw", It.IsAny<CancellationToken>()))
                .ReturnsAsync(AccountState.Normal);
            playerContext
                .Setup(c => c.GetAccountByLoginNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((string loginName, CancellationToken _) => new Persistence.BasicModel.Account { LoginName = loginName });

            gameContext = LoginTestSetup.CreateGameServerContext(
                LoginTestSetup.CreatePersistence(playerContext.Object),
                loginServer,
                maximumPlayers: 1000);

            var probeSocket = new TcpListener(IPAddress.Loopback, 0);
            probeSocket.Start();
            var listenerPort = ((IPEndPoint)probeSocket.LocalEndpoint).Port;
            probeSocket.Stop();

            var resolver = new Mock<IIpAddressResolver>();
            resolver.Setup(r => r.ResolveIPv4Async()).ReturnsAsync(IPAddress.Loopback);
            var endpoint = new Persistence.BasicModel.GameServerEndpoint
            {
                NetworkPort = listenerPort,
                Client = new Persistence.BasicModel.GameClientDefinition { Season = 6, Episode = 3, Language = ClientLanguage.English },
            };
            listener = new DefaultTcpGameServerListener(
                endpoint,
                new ServerInfo(0, "tampered-cap-test", 0, gameContext.ServerConfiguration.MaximumPlayers),
                gameContext,
                new Mock<IGameServerStateObserver>().Object,
                resolver.Object,
                NullLoggerFactory.Instance);
            await listener.StartAsync().ConfigureAwait(false);

            using (var tcpProbe = new TcpClient())
            {
                await tcpProbe.ConnectAsync(IPAddress.Loopback, listenerPort).ConfigureAwait(false);
                Assert.That(tcpProbe.Connected, Is.True);
            }

            var admittedPlayers = new List<LoginTestPlayer>(10);
            for (var i = 0; i < 10; i++)
            {
                var p = new LoginTestPlayer(gameContext);
                await gameContext.AddPlayerAsync(p).ConfigureAwait(false);
                await p.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
                await new LoginAction().LoginAsync(p, $"capplayer{i}", "pw").ConfigureAwait(false);

                Mock.Get(p.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!)
                    .Verify(v => v.ShowLoginResultAsync(LoginResult.Ok), Times.Once);
                Assert.That(p.PlayerState.CurrentState, Is.EqualTo(PlayerState.Authenticated));
                Assert.That(p.Account?.LoginName, Is.EqualTo($"capplayer{i}"));
                admittedPlayers.Add(p);
            }

            Assert.That(LicensedPlayerLimit.Count, Is.EqualTo(10));
            Assert.That(gameContext.LoggedInPlayerCount, Is.EqualTo(10));

            // 11th real login must be refused immediately (no 7-day grace period on a modified build).
            var eleventh = new LoginTestPlayer(gameContext);
            await gameContext.AddPlayerAsync(eleventh).ConfigureAwait(false);
            await eleventh.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            await new LoginAction().LoginAsync(eleventh, "capplayer10", "pw").ConfigureAwait(false);

            Mock.Get(eleventh.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!)
                .Verify(v => v.ShowLoginResultAsync(LoginResult.ServerIsFull), Times.Once);
            Assert.That(eleventh.Account, Is.Null);
            Assert.That(eleventh.PlayerState.CurrentState, Is.EqualTo(PlayerState.LoginScreen));
            Assert.That(LicensedPlayerLimit.Count, Is.EqualTo(10));
            Assert.That(gameContext.LoggedInPlayerCount, Is.EqualTo(10));
            Assert.That(DeveloperHub.ReadState().GraceStartedUtc, Is.Null, "Tampered builds must not receive a 7-day over-limit grace window.");

            // LoginServer registration for the refused 11th account must have been released.
            Assert.That(await loginServer.TryLoginAsync("capplayer10", gameContext.Id).ConfigureAwait(false), Is.True);
            await loginServer.LogOffAsync("capplayer10", gameContext.Id).ConfigureAwait(false);

            // Server must stay up and running for the remaining 10 players and keep accepting TCP connections.
            foreach (var active in admittedPlayers)
            {
                Assert.That(active.PlayerState.CurrentState, Is.EqualTo(PlayerState.Authenticated));
            }

            using (var postRefusalProbe = new TcpClient())
            {
                await postRefusalProbe.ConnectAsync(IPAddress.Loopback, listenerPort).ConfigureAwait(false);
                Assert.That(postRefusalProbe.Connected, Is.True);
            }

            // Disconnecting one of the 10 frees one slot; the next player logs in while a 12th is again refused.
            await admittedPlayers[0].DisconnectAsync().ConfigureAwait(false);
            Assert.That(LicensedPlayerLimit.Count, Is.EqualTo(9));

            await new LoginAction().LoginAsync(eleventh, "capplayer10", "pw").ConfigureAwait(false);
            Mock.Get(eleventh.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!)
                .Verify(v => v.ShowLoginResultAsync(LoginResult.Ok), Times.Once);
            Assert.That(LicensedPlayerLimit.Count, Is.EqualTo(10));

            var twelfth = new LoginTestPlayer(gameContext);
            await gameContext.AddPlayerAsync(twelfth).ConfigureAwait(false);
            await twelfth.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            await new LoginAction().LoginAsync(twelfth, "capplayer11", "pw").ConfigureAwait(false);
            Mock.Get(twelfth.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!)
                .Verify(v => v.ShowLoginResultAsync(LoginResult.ServerIsFull), Times.Once);
            Assert.That(LicensedPlayerLimit.Count, Is.EqualTo(10));
        }
        finally
        {
            listener?.Stop();
            if (gameContext is not null)
            {
                await gameContext.DisposeAsync().ConfigureAwait(false);
            }

            LicensedPlayerLimit.ResetVerification();
            LicensedPlayerLimit.Reset();
            DeveloperHub.LicenceFile = previousLicence;
            (DeveloperHub.MachineId, DeveloperHub.LegacyMachineId) = (previousMachine, previousLegacy);
            DeveloperHub.Integrity = previousIntegrity;
            DeveloperHub.ResetMemoryState();
            DeveloperHub.StateFile = previousFile;
        }
    }

    /// <summary>Verifies NativeSecurityBridge cross-checks managed Ed25519 even if a native export returns valid (0).</summary>
    [Test]
    public void NativeSecurityBridge_VerifyEd25519Pem_CrossChecksManagedEd25519EvenWhenNativeReturnsZero()
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
        {
            Assert.Ignore("PE32+ spoof DLL test requires Windows x64.");
        }

        var tempDir = Directory.CreateTempSubdirectory("hnmo-spoof-native-");
        try
        {
            var dllPath = Path.Combine(tempDir.FullName, NativeSecurityBridge.NativeLibraryName);
            File.WriteAllBytes(dllPath, BuildAlwaysPassWin64Ed25519Dll());

            using var bridge = NativeSecurityBridge.Create(dllPath);
            Assert.That(bridge.IsNativeLoaded, Is.True, "Test spoof native library failed to load.");
            Assert.That(bridge.GetAbiVersion(), Is.EqualTo(1));

            var (priv, pubPem) = CreateEd25519KeyPair();
            var payload = "signed-update-manifest-v1"u8.ToArray();
            var validSig = SignRaw(priv, payload);
            var forgedSig = new byte[64];
            Array.Fill(forgedSig, (byte)0x5A);

            Assert.That(bridge.VerifyEd25519Pem(payload, forgedSig, pubPem), Is.False);
            Assert.That(bridge.VerifyEd25519Pem(payload, validSig, pubPem), Is.True);
        }
        finally
        {
            try
            {
                tempDir.Delete(true);
            }
            catch (UnauthorizedAccessException)
            {
                // A loaded library stays loaded until the process ends, and Windows keeps its file as long.
            }
        }
    }

    /// <summary>Verifies FeaturePolicyVerifier rejects replaying the same revision without a newer issuedAt.</summary>
    [Test]
    public void FeaturePolicyVerifier_RejectsSameRevisionReplay_WhenPersistedRevisionAlreadyApplied()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        var now = DateTimeOffset.UtcNow;
        var machineId = "mach-replay-test";
        var policyBytes = SignFeaturePolicy(priv, machineId, revision: 5, issuedAt: now.AddMinutes(-5), expiresAt: now.AddHours(2), enforceFeatureGates: true);

        var initial = FeaturePolicyVerifier.Verify(policyBytes, pubPem, machineId, now, persistedRevision: 0);
        Assert.That(initial.Status, Is.EqualTo(FeaturePolicyStatus.Valid), initial.Message);

        var replay = FeaturePolicyVerifier.Verify(
            policyBytes,
            pubPem,
            machineId,
            now,
            persistedRevision: 5);

        Assert.That(replay.IsValid, Is.False);
        Assert.That(replay.Status, Is.EqualTo(FeaturePolicyStatus.StaleRevision));
    }

    /// <summary>Verifies FeaturePolicyVerifier rejects policies whose issuedAt lies ahead of the local clock.</summary>
    [Test]
    public void FeaturePolicyVerifier_RejectsFutureIssuedAt_WhenClockRolledBack()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        var realNow = new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);
        var machineId = "mach-clock-rollback";
        var policyBytes = SignFeaturePolicy(
            priv,
            machineId,
            revision: 7,
            issuedAt: realNow,
            expiresAt: realNow.AddHours(1),
            enforceFeatureGates: true);

        var validNow = FeaturePolicyVerifier.Verify(policyBytes, pubPem, machineId, realNow.AddMinutes(5), persistedRevision: 0);
        Assert.That(validNow.Status, Is.EqualTo(FeaturePolicyStatus.Valid), validNow.Message);

        var rolledBackClock = realNow.AddDays(-10);
        var rolledBack = FeaturePolicyVerifier.Verify(
            policyBytes,
            pubPem,
            machineId,
            rolledBackClock,
            persistedRevision: 0);

        Assert.That(rolledBack.IsValid, Is.False);
    }

    /// <summary>Verifies NormalizeSeasonKey preserves unknown and classic season tokens instead of mapping to s6.</summary>
    [Test]
    public void SecurityLicenseParser_NormalizeSeasonKey_PreservesUnknownAndClassicInsteadOfMappingToS6()
    {
        Assert.That(SecurityLicenseParser.NormalizeSeasonKey("classic"), Is.EqualTo("classic"));
        Assert.That(SecurityLicenseParser.NormalizeSeasonKey("custom-realm"), Is.EqualTo("custom-realm"));
        Assert.That(SecurityLicenseParser.NormalizeSeasonKey("  "), Is.Not.EqualTo("s6"));
        Assert.That(SecurityLicenseParser.NormalizeSeasonKey(null), Is.Not.EqualTo("s6"));
    }

    /// <summary>Verifies a classic-only licence stays isolated from s6 and vice versa.</summary>
    [Test]
    public void PlayerLicense_ClassicOnlyLicence_DoesNotGrantSeason6AndViceVersa()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        var today = new DateOnly(2026, 6, 15);
        var machineId = "mach-season-isolation";

        var classicLicence = SignLicenseV2(priv, machineId, today.AddDays(30), ["classic"]);
        var classicOnClassic = PlayerLicense.Check(classicLicence, pubPem, machineId, today, season: "classic");
        Assert.That(classicOnClassic.IsValid, Is.True, $"A Classic licence should remain valid for Classic. Message: {classicOnClassic.Message}");

        var classicOnS6 = PlayerLicense.Check(classicLicence, pubPem, machineId, today, season: "s6");
        Assert.That(classicOnS6.IsValid, Is.False, "A Classic licence must never grant S6.");

        var s6Licence = SignLicenseV2(priv, machineId, today.AddDays(30), ["s6"]);
        var s6OnClassic = PlayerLicense.Check(s6Licence, pubPem, machineId, today, season: "classic");
        Assert.That(s6OnClassic.IsValid, Is.False, "An S6 licence must never grant Classic.");
    }

    /// <summary>Verifies missing and expired policies keep free features enabled without interrupting runtime.</summary>
    [Test]
    public void SignedFeaturePolicyEvaluator_MissingAndExpiredPolicies_KeepFreeFeaturesOnAndNeverStopGame()
    {
        var (_, pubPem) = CreateEd25519KeyPair();
        var (priv, policyPubPem) = CreateEd25519KeyPair();
        _ = pubPem;
        var machineId = "mach-safe-fallback";
        var now = new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);

        var missingState = SignedFeaturePolicyEvaluator.EvaluateEffective(null, machineId, now, overridePublicKeyPem: policyPubPem);
        Assert.That(missingState.Status, Is.EqualTo(FeaturePolicyStatus.Missing));
        Assert.That(missingState.EnforceFeatureGates, Is.False);
        Assert.That(missingState.IsFeatureAllowed("bots"), Is.True);
        Assert.That(missingState.IsFeatureAllowed("play.classic"), Is.True);

        var gatingPolicyBytes = SignFeaturePolicy(priv, machineId, revision: 3, issuedAt: now.AddMinutes(-10), expiresAt: now.AddHours(1), enforceFeatureGates: true, globalDisable: ["bots"]);
        var gatingNode = JsonNode.Parse(gatingPolicyBytes);

        var activeState = SignedFeaturePolicyEvaluator.EvaluateEffective(gatingNode, machineId, now, overridePublicKeyPem: policyPubPem);
        Assert.That(activeState.Status, Is.EqualTo(FeaturePolicyStatus.Valid));
        Assert.That(activeState.EnforceFeatureGates, Is.True);
        Assert.That(activeState.IsFeatureAllowed("bots"), Is.False);

        var expiredState = SignedFeaturePolicyEvaluator.EvaluateEffective(gatingNode, machineId, now.AddHours(2), overridePublicKeyPem: policyPubPem);
        Assert.That(expiredState.Status, Is.EqualTo(FeaturePolicyStatus.Expired));
        Assert.That(expiredState.EnforceFeatureGates, Is.False, "Expired policy must never switch features or realms off.");
        Assert.That(expiredState.IsFeatureAllowed("bots"), Is.False, "Expired policy must preserve verified Hub kill-switches.");
        Assert.That(expiredState.IsFeatureAllowed("whitelabel-classic:classic"), Is.True);
        Assert.That(expiredState.IsFeatureAllowed("ultimate-autoplay:offlevel"), Is.True);
        Assert.That(expiredState.EnabledFeatures, Is.Empty, "Expired policy clears unlocked commercial grants.");

        var freeWithKillBytes = SignFeaturePolicy(priv, machineId, revision: 4, issuedAt: now.AddMinutes(-10), expiresAt: now.AddHours(1), enforceFeatureGates: false, globalDisable: ["bots"]);
        var expiredFreeState = SignedFeaturePolicyEvaluator.EvaluateEffective(JsonNode.Parse(freeWithKillBytes), machineId, now.AddHours(2), overridePublicKeyPem: policyPubPem);
        Assert.That(expiredFreeState.Status, Is.EqualTo(FeaturePolicyStatus.Expired));
        Assert.That(expiredFreeState.EnforceFeatureGates, Is.False);
        Assert.That(expiredFreeState.IsFeatureAllowed("bots"), Is.False, "Expired free policy must still enforce Hub kill-switches.");
        Assert.That(expiredFreeState.IsFeatureAllowed("whitelabel-classic:classic"), Is.True, "Expired free policy keeps non-killed free features enabled.");
    }

    /// <summary>Verifies anti-same-revision-replay (allowing fresh issuedAt) and monotonic clock rollback protection in Hub sync.</summary>
    [Test]
    public void SignedFeaturePolicyEvaluator_EnforcesClockHighWaterAndSameRevisionIssuedAtAntiReplay()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        var machineId = "mach-store-anti-replay";
        var t0 = new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);

        var firstPolicy = new JsonObject
        {
            ["featurePolicy"] = JsonNode.Parse(SignFeaturePolicy(priv, machineId, revision: 5, issuedAt: t0, expiresAt: t0.AddHours(1), enforceFeatureGates: true)),
        };

        var acceptedFirst = SignedFeaturePolicyEvaluator.TryProcessHubResponse(
            firstPolicy,
            machineId,
            null,
            t0.AddMinutes(10),
            persistedRevision: 0,
            persistedIssuedAtIso: null,
            persistedClockHighWaterIso: null,
            out var p1,
            out var rev1,
            out var issued1,
            out var hw1,
            out _,
            pubPem);

        Assert.That(acceptedFirst, Is.True);
        Assert.That(p1, Is.Not.Null);
        Assert.That(rev1, Is.EqualTo(5));
        Assert.That(hw1, Is.Not.Null);

        var replayedSameIssuedAt = SignedFeaturePolicyEvaluator.TryProcessHubResponse(
            firstPolicy,
            machineId,
            null,
            t0.AddMinutes(15),
            persistedRevision: rev1,
            persistedIssuedAtIso: issued1,
            persistedClockHighWaterIso: hw1,
            out _,
            out _,
            out _,
            out var hw2,
            out _,
            pubPem);
        Assert.That(replayedSameIssuedAt, Is.False, "Exact same revision+issuedAt replay must be rejected.");

        var freshSameRevision = new JsonObject
        {
            ["featurePolicy"] = JsonNode.Parse(SignFeaturePolicy(priv, machineId, revision: 5, issuedAt: t0.AddMinutes(20), expiresAt: t0.AddHours(2), enforceFeatureGates: true)),
        };
        var acceptedRefresh = SignedFeaturePolicyEvaluator.TryProcessHubResponse(
            freshSameRevision,
            machineId,
            null,
            t0.AddMinutes(21),
            persistedRevision: rev1,
            persistedIssuedAtIso: issued1,
            persistedClockHighWaterIso: hw2 ?? hw1,
            out _,
            out var rev3,
            out var issued3,
            out var hw3,
            out _,
            pubPem);
        Assert.That(acceptedRefresh, Is.True, "Same revision with strictly newer issuedAt from Hub must be accepted.");
        Assert.That(rev3, Is.EqualTo(5));

        // Roll system clock backwards before hw3 and try replaying/accepting firstPolicy (which would look unexpired if clock was accepted).
        var rolledBack = SignedFeaturePolicyEvaluator.TryProcessHubResponse(
            freshSameRevision,
            machineId,
            null,
            t0.AddMinutes(5),
            persistedRevision: rev3,
            persistedIssuedAtIso: issued3,
            persistedClockHighWaterIso: hw3,
            out _,
            out _,
            out _,
            out var hwAfterRollback,
            out _,
            pubPem);
        Assert.That(rolledBack, Is.False);
        Assert.That(hwAfterRollback, Is.Null, "High-water clock must never regress on clock rollback.");

        var evalAtRollback = SignedFeaturePolicyEvaluator.EvaluateEffective(p1, machineId, t0.AddMinutes(5), DateTimeOffset.Parse(hw3!), overridePublicKeyPem: pubPem);
        Assert.That(evalAtRollback.Status, Is.EqualTo(FeaturePolicyStatus.ClockRollback));
        Assert.That(evalAtRollback.EnforceFeatureGates, Is.False, "Clock rollback must never turn feature gates on.");
        Assert.That(evalAtRollback.EnabledFeatures, Is.Empty);
        Assert.That(evalAtRollback.IsFeatureAllowed("whitelabel-classic:classic"), Is.True);
        Assert.That(evalAtRollback.IsFeatureAllowed("ultimate-autoplay:offlevel"), Is.True);
    }

    /// <summary>Verifies a temporary forward OS clock jump never locks out future Hub kill-switches once real time resumes.</summary>
    [Test]
    public void SignedFeaturePolicyEvaluator_ForwardLocalClockJump_DoesNotLockOutSubsequentHubKillSwitch()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        var machineId = "mach-forward-clock-jump";
        var t0 = new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);

        var initialResponse = new JsonObject
        {
            ["featurePolicy"] = JsonNode.Parse(SignFeaturePolicy(priv, machineId, revision: 1, issuedAt: t0, expiresAt: t0.AddDays(14), enforceFeatureGates: false)),
        };
        Assert.That(
            SignedFeaturePolicyEvaluator.TryProcessHubResponse(
                initialResponse,
                machineId,
                null,
                t0,
                persistedRevision: 0,
                persistedIssuedAtIso: null,
                persistedClockHighWaterIso: null,
                out var p1,
                out var rev1,
                out var issued1,
                out var hw1,
                out _,
                pubPem),
            Is.True);

        // Local host clock temporarily jumps +5 days (still within 14d TTL so sync accepts) AND/OR to 2099.
        var spikedWithinTtl = t0.AddDays(5);
        var withinTtlRev2 = new JsonObject
        {
            ["featurePolicy"] = JsonNode.Parse(SignFeaturePolicy(priv, machineId, revision: 2, issuedAt: t0.AddMinutes(5), expiresAt: t0.AddDays(14), enforceFeatureGates: false)),
        };
        Assert.That(
            SignedFeaturePolicyEvaluator.TryProcessHubResponse(
                withinTtlRev2,
                machineId,
                null,
                spikedWithinTtl,
                persistedRevision: rev1,
                persistedIssuedAtIso: issued1,
                persistedClockHighWaterIso: hw1,
                out var pAfterJump,
                out var revAfterJump,
                out var issuedAfterJump,
                out var hwAfterJump,
                out _,
                pubPem),
            Is.True);
        var activePolicy = pAfterJump ?? p1;
        var currentHw = hwAfterJump ?? hw1;
        Assert.That(DateTimeOffset.Parse(currentHw!), Is.LessThan(spikedWithinTtl), "High-water mark must use Hub-trusted time, never untrusted forward local clock.");

        // Real clock resumes (t0 + 1h) and Hub issues rev 3 with globalDisable for payments-vip.
        var t1 = t0.AddHours(1);
        var killSwitchResponse = new JsonObject
        {
            ["featurePolicy"] = JsonNode.Parse(SignFeaturePolicy(priv, machineId, revision: 3, issuedAt: t1, expiresAt: t1.AddDays(14), enforceFeatureGates: false, globalDisable: ["payments-vip"])),
        };
        var acceptedKillSwitch = SignedFeaturePolicyEvaluator.TryProcessHubResponse(
            killSwitchResponse,
            machineId,
            null,
            t1,
            persistedRevision: revAfterJump,
            persistedIssuedAtIso: issuedAfterJump,
            persistedClockHighWaterIso: currentHw,
            out var p2,
            out var rev2,
            out _,
            out var hw2,
            out _,
            pubPem);

        Assert.That(acceptedKillSwitch, Is.True, "Forward local clock jump must never lock out future Hub policies.");
        Assert.That(rev2, Is.EqualTo(3));
        var effective = SignedFeaturePolicyEvaluator.EvaluateEffective(
            p2 ?? activePolicy,
            machineId,
            t1,
            DateTimeOffset.Parse((hw2 ?? currentHw)!),
            overridePublicKeyPem: pubPem);
        Assert.That(effective.IsFeatureAllowed("payments-vip"), Is.False, "Hub globalDisable must still take effect after forward clock jump recovers.");

        // Also recover cleanly if a pre-existing high-water mark was already locked at 2099 before upgrade.
        var jumpedClock = new DateTimeOffset(2099, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var pollutedRecovery = SignedFeaturePolicyEvaluator.TryProcessHubResponse(
            killSwitchResponse,
            machineId,
            null,
            t1,
            persistedRevision: 1,
            persistedIssuedAtIso: t0.ToString("O"),
            persistedClockHighWaterIso: jumpedClock.ToString("O"),
            out var recoveredPolicy,
            out var recoveredRev,
            out _,
            out var recoveredHw,
            out _,
            pubPem);
        Assert.That(pollutedRecovery, Is.True, "Strictly newer signed Hub revision must reset an ahead-of-real-time high-water mark.");
        Assert.That(recoveredRev, Is.EqualTo(3));
        Assert.That(
            SignedFeaturePolicyEvaluator.EvaluateEffective(
                recoveredPolicy,
                machineId,
                t1,
                DateTimeOffset.Parse(recoveredHw!),
                overridePublicKeyPem: pubPem).IsFeatureAllowed("payments-vip"),
            Is.False);
    }

    private static (Ed25519PrivateKeyParameters PrivateKey, byte[] PublicKeyPem) CreateEd25519KeyPair()
    {
        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var kp = gen.GenerateKeyPair();
        using var sw = new StringWriter();
        var pw = new PemWriter(sw);
        pw.WriteObject(SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(kp.Public));
        pw.Writer.Flush();
        return ((Ed25519PrivateKeyParameters)kp.Private, Encoding.UTF8.GetBytes(sw.ToString()));
    }

    private static byte[] SignRaw(Ed25519PrivateKeyParameters priv, byte[] data)
    {
        var signer = new Ed25519Signer();
        signer.Init(true, priv);
        signer.BlockUpdate(data, 0, data.Length);
        return signer.GenerateSignature();
    }

    private static byte[] SignFeaturePolicy(
        Ed25519PrivateKeyParameters priv,
        string machineId,
        long revision,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt,
        bool enforceFeatureGates,
        string[]? globalDisable = null)
    {
        var globalDisableList = globalDisable ?? Array.Empty<string>();
        var payloadObj = new
        {
            version = 1,
            machine = machineId,
            enforceFeatureGates,
            globalDisable = globalDisableList,
            enabledFeatures = new[] { "bots" },
            disabledFeatures = Array.Empty<string>(),
            revision,
            issuedAt = issuedAt.ToString("O"),
            expiresAt = expiresAt.ToString("O"),
        };

        var payloadJson = JsonSerializer.Serialize(payloadObj);
        var payloadB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(payloadJson));
        var domainPrefix = FeaturePolicyVerifier.FeaturePolicyDomainPrefix;
        var payloadBytes = Encoding.UTF8.GetBytes(payloadJson);
        var signingInput = new byte[domainPrefix.Length + payloadBytes.Length];
        domainPrefix.CopyTo(signingInput);
        payloadBytes.CopyTo(signingInput.AsSpan(domainPrefix.Length));
        var sigB64 = Convert.ToBase64String(SignRaw(priv, signingInput));

        var envelope = new
        {
            version = 1,
            machine = machineId,
            enforceFeatureGates,
            globalDisable = globalDisableList,
            enabledFeatures = new[] { "bots" },
            disabledFeatures = Array.Empty<string>(),
            revision,
            issuedAt = issuedAt.ToString("O"),
            expiresAt = expiresAt.ToString("O"),
            payload = payloadB64,
            signature = sigB64,
        };
        return JsonSerializer.SerializeToUtf8Bytes(envelope);
    }

    private static byte[] SignLicenseV2(
        Ed25519PrivateKeyParameters priv,
        string machineId,
        DateOnly expires,
        string[] seasons,
        int maxPlayers = 100)
    {
        var payloadObj = new
        {
            maxPlayers,
            expires = expires.ToString("yyyy-MM-dd"),
            licensee = "Test Host",
            machine = machineId,
            seasons,
            folders = 1,
        };
        var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(payloadObj);
        var payloadB64 = Convert.ToBase64String(payloadBytes);
        var sigB64 = Convert.ToBase64String(SignRaw(priv, payloadBytes));
        return JsonSerializer.SerializeToUtf8Bytes(new { payload = payloadB64, signature = sigB64 });
    }

    private static byte[] BuildAlwaysPassWin64Ed25519Dll()
    {
        var bytes = new byte[0x600];
        var span = bytes.AsSpan();

        // DOS header
        span[0] = (byte)'M';
        span[1] = (byte)'Z';
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x3C..], 0x80);

        // PE signature
        span[0x80] = (byte)'P';
        span[0x81] = (byte)'E';

        // COFF Header (0x84)
        BinaryPrimitives.WriteUInt16LittleEndian(span[0x84..], 0x8664); // AMD64
        BinaryPrimitives.WriteUInt16LittleEndian(span[0x86..], 2);      // 2 sections
        BinaryPrimitives.WriteUInt16LittleEndian(span[0x94..], 0x00F0); // OptionalHeader64 size
        BinaryPrimitives.WriteUInt16LittleEndian(span[0x96..], 0x2022); // EXECUTABLE | LARGE_ADDRESS_AWARE | DLL

        // OptionalHeader64 (0x98)
        BinaryPrimitives.WriteUInt16LittleEndian(span[0x98..], 0x020B); // PE32+
        span[0x9A] = 14;
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x9C..], 0x200);
        BinaryPrimitives.WriteUInt32LittleEndian(span[0xA0..], 0x200);
        BinaryPrimitives.WriteUInt32LittleEndian(span[0xA8..], 0x1000); // EntryPoint
        BinaryPrimitives.WriteUInt32LittleEndian(span[0xAC..], 0x1000); // BaseOfCode
        BinaryPrimitives.WriteUInt64LittleEndian(span[0xB0..], 0x180000000UL);
        BinaryPrimitives.WriteUInt32LittleEndian(span[0xB8..], 0x1000); // SectionAlignment
        BinaryPrimitives.WriteUInt32LittleEndian(span[0xBC..], 0x200);  // FileAlignment
        BinaryPrimitives.WriteUInt16LittleEndian(span[0xC0..], 6);
        BinaryPrimitives.WriteUInt16LittleEndian(span[0xC8..], 6);
        BinaryPrimitives.WriteUInt32LittleEndian(span[0xD0..], 0x3000); // SizeOfImage
        BinaryPrimitives.WriteUInt32LittleEndian(span[0xD4..], 0x200);  // SizeOfHeaders
        BinaryPrimitives.WriteUInt16LittleEndian(span[0xDC..], 3);      // WINDOWS_CUI
        BinaryPrimitives.WriteUInt16LittleEndian(span[0xDE..], 0x0100); // NX_COMPAT
        BinaryPrimitives.WriteUInt64LittleEndian(span[0xE0..], 0x100000);
        BinaryPrimitives.WriteUInt64LittleEndian(span[0xE8..], 0x1000);
        BinaryPrimitives.WriteUInt64LittleEndian(span[0xF0..], 0x100000);
        BinaryPrimitives.WriteUInt64LittleEndian(span[0xF8..], 0x1000);
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x104..], 16);
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x108..], 0x2000); // Export RVA
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x10C..], 0x0120); // Export Size

        // Section 0: .text (0x188)
        Encoding.ASCII.GetBytes(".text", span[0x188..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x190..], 0x20);
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x194..], 0x1000);
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x198..], 0x200);
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x19C..], 0x200);
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x1AC..], 0x60000020);

        // Section 1: .edata (0x1B0)
        Encoding.ASCII.GetBytes(".edata", span[0x1B0..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x1B8..], 0x120);
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x1BC..], 0x2000);
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x1C0..], 0x200);
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x1C4..], 0x400);
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x1D4..], 0x40000040);

        // .text at 0x200
        // DllMain -> mov eax, 1; ret
        span[0x200] = 0xB8;
        span[0x201] = 0x01;
        span[0x205] = 0xC3;

        // hnmo_security_abi_version -> mov eax, 1; ret
        span[0x208] = 0xB8;
        span[0x209] = 0x01;
        span[0x20D] = 0xC3;

        // hnmo_verify_ed25519_pem -> xor eax, eax; ret (always returns 0 = valid)
        span[0x210] = 0x31;
        span[0x211] = 0xC0;
        span[0x212] = 0xC3;

        // .edata at 0x400 (RVA 0x2000); export names must stay sorted in ascending ASCII order.
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x40C..], 0x2060);
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x410..], 1);
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x414..], 5);
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x418..], 5);
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x41C..], 0x2028); // AddressOfFunctions
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x420..], 0x203C); // AddressOfNames
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x424..], 0x2050); // AddressOfNameOrdinals

        BinaryPrimitives.WriteUInt32LittleEndian(span[0x428..], 0x1008); // hnmo_security_abi_version
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x42C..], 0x1010); // hnmo_validate_build_stamp
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x430..], 0x1010); // hnmo_validate_license_json
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x434..], 0x1010); // hnmo_verify_ed25519_pem
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x438..], 0x1010); // hnmo_verify_manifest_v1

        BinaryPrimitives.WriteUInt32LittleEndian(span[0x43C..], 0x2080);
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x440..], 0x20A0);
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x444..], 0x20C0);
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x448..], 0x20E0);
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x44C..], 0x2100);

        BinaryPrimitives.WriteUInt16LittleEndian(span[0x450..], 0);
        BinaryPrimitives.WriteUInt16LittleEndian(span[0x452..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(span[0x454..], 2);
        BinaryPrimitives.WriteUInt16LittleEndian(span[0x456..], 3);
        BinaryPrimitives.WriteUInt16LittleEndian(span[0x458..], 4);

        Encoding.ASCII.GetBytes("HNMO.Security.Native.dll\0", span[0x460..]);
        Encoding.ASCII.GetBytes("hnmo_security_abi_version\0", span[0x480..]);
        Encoding.ASCII.GetBytes("hnmo_validate_build_stamp\0", span[0x4A0..]);
        Encoding.ASCII.GetBytes("hnmo_validate_license_json\0", span[0x4C0..]);
        Encoding.ASCII.GetBytes("hnmo_verify_ed25519_pem\0", span[0x4E0..]);
        Encoding.ASCII.GetBytes("hnmo_verify_manifest_v1\0", span[0x500..]);

        return bytes;
    }
}
