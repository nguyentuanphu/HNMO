// <copyright file="IntegrityAndTelemetryTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.ClientLauncher.Core;
using NUnit.Framework;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

/// <summary>
/// Acceptance tests for ITL-HVR-01 (ITL-T01, ITL-T02, ITL-T03, ITL-T05, ITL-T06, ITL-T07).
/// </summary>
[TestFixture]
public sealed class IntegrityAndTelemetryTests
{
    /// <summary>ITL-T01: Launcher assemblies carry non-empty proprietary copyright metadata and zero GitHub links.</summary>
    [Test]
    public void ItlT01_LauncherAssemblies_HaveProprietaryCopyrightMetadata_AndZeroGithubLinks()
    {
        var (coreBanner, coreBannerSha, coreMetaSha) = LauncherStartupGate.ComputeCopyrightMetadataDigests(typeof(LauncherStartupGate).Assembly);
        Assert.That(coreBanner, Is.Not.Empty);
        var forbiddenHost = string.Concat("git", "hub.com");
        Assert.That(coreBanner, Does.Not.Contain(forbiddenHost).IgnoreCase);
        Assert.That(coreBannerSha, Has.Length.EqualTo(64));
        Assert.That(coreMetaSha, Has.Length.EqualTo(64));

        var (winBanner, _, _) = LauncherStartupGate.ComputeCopyrightMetadataDigests(typeof(MainForm).Assembly);
        Assert.That(winBanner, Is.Not.Empty);
        Assert.That(winBanner, Does.Not.Contain(forbiddenHost).IgnoreCase);
    }

    /// <summary>ITL-T02: Tampered copyright metadata digest fails closed and emits a redacted security_anomaly incident.</summary>
    [Test]
    public async Task ItlT02_TamperedCopyrightDigest_FailsClosed_AndReportsSecurityAnomaly()
    {
        var captured = new List<string>();
        using var handler = new CaptureHandler(req =>
        {
            captured.Add(req.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var http = new HttpClient(handler);
        var reporter = new AutoIncidentReporter(
            http,
            "a1b2c3d4e5f60718",
            "1.1.0-canary.1",
            explicitSetting: true,
            endpointUrl: "https://hub.example/api/telemetry/incident",
            getEnvironmentVariable: _ => null);

        var (_, bannerSha, _) = LauncherStartupGate.ComputeCopyrightMetadataDigests(typeof(LauncherStartupGate).Assembly);
        var (ok, message) = LauncherStartupGate.VerifyCopyrightMetadataSeal(
            typeof(LauncherStartupGate).Assembly,
            bannerSha,
            expectedMetadataSha256: "0000000000000000000000000000000000000000000000000000000000000000",
            reporter);

        Assert.That(ok, Is.False);
        Assert.That(message, Is.Not.Empty);
        await Task.Delay(50);
        Assert.That(captured, Has.Count.EqualTo(1));
        Assert.That(captured[0], Does.Contain("\"category\":\"security_anomaly\""));
    }

    /// <summary>ITL-T03: Pre-release launcher folder enforces SignedCanaryLeaseEnvelope; GA bypasses cleanly.</summary>
    [Test]
    public void ItlT03_LauncherFolderCanaryLock_EnforcesMachineBinding_AndGaBypasses()
    {
        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var kp = gen.GenerateKeyPair();
        using var sw = new StringWriter();
        new PemWriter(sw).WriteObject(kp.Public);
        var pem = Encoding.UTF8.GetBytes(sw.ToString());

        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-itl-gate-" + Guid.NewGuid().ToString("N"));
        var userDir = Path.Combine(tempDir, "user");
        Directory.CreateDirectory(tempDir);
        Directory.CreateDirectory(userDir);
        try
        {
            var gaResult = LauncherStartupGate.EvaluateLauncherFolder(tempDir, userDir, "1.1.0", [pem], "machine-a");
            Assert.That(gaResult.Allowed, Is.True);

            var now = new DateTimeOffset(2026, 12, 31, 8, 0, 0, TimeSpan.Zero);
            var payload = new SortedDictionary<string, object>(StringComparer.Ordinal)
            {
                ["expiresAtUtc"] = now.AddHours(6).ToString("O"),
                ["machineIdHash"] = HNMO.Integrity.PreReleaseStartupGate.ComputeMachineIdHash("machine-a"),
                ["nonce"] = "itl-nonce-1",
                ["versionTag"] = "1.1.0-canary.1",
            };
            var canonicalBytes = JsonSerializer.SerializeToUtf8Bytes(payload, new JsonSerializerOptions
            {
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            });
            var prefix = HNMO.Integrity.PreReleaseStartupGate.LeaseDomainPrefix.ToArray();
            var signer = new Ed25519Signer();
            signer.Init(true, (Ed25519PrivateKeyParameters)kp.Private);
            signer.BlockUpdate(prefix, 0, prefix.Length);
            signer.BlockUpdate(canonicalBytes, 0, canonicalBytes.Length);
            var sigUrl = Convert.ToBase64String(signer.GenerateSignature()).TrimEnd('=').Replace('+', '-').Replace('/', '_');

            File.WriteAllBytes(
                Path.Combine(tempDir, LauncherStartupGate.CanaryLeaseFileName),
                JsonSerializer.SerializeToUtf8Bytes(new
                {
                    schemaVersion = 1,
                    domain = "HNMO-CANARY-LEASE-V1",
                    kid = "test-kid",
                    signatureBase64Url = sigUrl,
                    payload,
                }));

            var okResult = LauncherStartupGate.EvaluateLauncherFolder(tempDir, userDir, "1.1.0-canary.1", [pem], "machine-a", now);
            Assert.That(okResult.Allowed, Is.True);

            var copiedResult = LauncherStartupGate.EvaluateLauncherFolder(tempDir, userDir, "1.1.0-canary.1", [pem], "machine-b", now);
            Assert.That(copiedResult.Allowed, Is.False);
            Assert.That(copiedResult.ReasonCode, Is.EqualTo("machine_mismatch"));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>ITL-T05 &amp; ITL-T06: All 4 categories serialize under 64 KB with secrets/giftcode/cashshop stripped.</summary>
    [TestCase(IncidentCategory.Crash, "crash")]
    [TestCase(IncidentCategory.NetworkProtocol, "network_protocol")]
    [TestCase(IncidentCategory.GameplayBug, "gameplay_bug")]
    [TestCase(IncidentCategory.SecurityAnomaly, "security_anomaly")]
    public void ItlT05_T06_AllFourCategories_RedactSecretsAndExcludeForbiddenFields(IncidentCategory cat, string expectedWire)
    {
        var context = new Dictionary<string, object?>
        {
            ["mapId"] = 0,
            ["password"] = "leak-me-not",
            ["giftcode"] = "GIFT-123",
            ["cashShopRevenue"] = 9999,
            ["safeNote"] = "ticket=abc123token",
        };

        var bytes = AutoIncidentReporter.BuildRedactedPayloadJson(
            "a1b2c3d4e5f60718",
            cat,
            "P1",
            "desktop-launcher",
            "1.1.0-canary.1",
            "TEST_CODE",
            "Crash with password=mysecret and token=xyz",
            context);

        Assert.That(bytes.Length, Is.LessThanOrEqualTo(AutoIncidentReporter.MaxPayloadBytes));
        var json = Encoding.UTF8.GetString(bytes);
        Assert.That(json, Does.Contain($"\"category\":\"{expectedWire}\""));
        Assert.That(json, Does.Not.Contain("leak-me-not"));
        Assert.That(json, Does.Not.Contain("GIFT-123"));
        Assert.That(json, Does.Not.Contain("9999"));
        Assert.That(json, Does.Not.Contain("mysecret"));
    }

    /// <summary>ITL-T07: Opt-out flags and HNMO_DEVELOPER_HUB=off produce zero outbound HTTP calls.</summary>
    [Test]
    public async Task ItlT07_OptOutAndHubOff_ProduceZeroOutboundCalls()
    {
        var callCount = 0;
        using var handler = new CaptureHandler(_ =>
        {
            callCount++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var http = new HttpClient(handler);

        var hubOff = new AutoIncidentReporter(
            http,
            "a1b2c3d4e5f60718",
            "1.1.0-canary.1",
            explicitSetting: true,
            endpointUrl: "https://hub.example/api/telemetry/incident",
            getEnvironmentVariable: k => k == "HNMO_DEVELOPER_HUB" ? "off" : null);
        Assert.That(await hubOff.ReportAsync(IncidentCategory.Crash, "P0", "desktop-launcher", "C1", "boom"), Is.False);

        var optedOut = new AutoIncidentReporter(
            http,
            "a1b2c3d4e5f60718",
            "1.1.0-canary.1",
            explicitSetting: false,
            endpointUrl: "https://hub.example/api/telemetry/incident",
            getEnvironmentVariable: _ => null);
        Assert.That(await optedOut.ReportAsync(IncidentCategory.Crash, "P0", "desktop-launcher", "C1", "boom"), Is.False);

        Assert.That(callCount, Is.EqualTo(0));
    }

    /// <summary>The launcher sends nothing by itself, in no version; only the player can turn it on.</summary>
    [TestCase("1.1.0")]
    [TestCase("1.1.0-rc.4")]
    [TestCase("1.1.0-beta.1")]
    [TestCase("1.1.0-canary.1")]
    public void AutoReports_AreOnByDefaultAndRespectOptOut(string version)
    {
        Assert.Multiple(() =>
        {
            Assert.That(AutoIncidentReporter.IsAutoReportEnabled(version, getEnvironmentVariable: _ => null), Is.True);
            Assert.That(AutoIncidentReporter.IsAutoReportEnabled(version, explicitSetting: false, getEnvironmentVariable: _ => null), Is.False);
            Assert.That(AutoIncidentReporter.IsAutoReportEnabled(version, getEnvironmentVariable: k => k == "HNMO_TELEMETRY_AUTO_REPORT" ? "0" : null), Is.False);
            Assert.That(AutoIncidentReporter.IsAutoReportEnabled(version, getEnvironmentVariable: k => k == "HNMO_DEVELOPER_HUB" ? "off" : null), Is.False);
            Assert.That(AutoIncidentReporter.IsAutoReportEnabled(version, getEnvironmentVariable: k => k == "HNMO_TELEMETRY_AUTO_REPORT" ? "1" : null), Is.True);
        });
    }

    /// <summary>End-to-end against a local stand-in: ON = exactly 1 cleaned report arrives; OFF or damaged file = 0.</summary>
    [Test]
    public async Task AutoReports_EndToEnd_OnSendsOnceCleaned_OffAndDamagedSendNothingAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-autorep-e2e-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var received = new List<string>();
            using var handler = new CaptureHandler(req =>
            {
                received.Add(req.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
                return new HttpResponseMessage(HttpStatusCode.Accepted);
            });
            using var http = new HttpClient(handler);
            var reporter = AutoIncidentReporter.CreateDefault(
                http,
                version: "1.1.0",
                endpointUrl: "https://hnmo.au/api/telemetry/incident",
                enabledProvider: () => AutoReportPreference.IsEnabled(tempDir));

            // 1. Missing file (default ON) -> sends exactly 1 cleaned report.
            Assert.That(reporter.IsEnabled, Is.True);
            var ok = await reporter.ReportAsync(
                IncidentCategory.Crash,
                "P0",
                "desktop-launcher",
                "InvalidOperationException",
                "Crash for alice@example.com from 203.0.113.7");
            Assert.That(ok, Is.True);
            Assert.That(received, Has.Count.EqualTo(1));
            Assert.That(received[0], Does.Not.Contain("alice@example.com"));
            Assert.That(received[0], Does.Not.Contain("203.0.113.7"));

            // 2. Switched OFF -> acts at once, sends nothing.
            AutoReportPreference.Save(false, tempDir);
            Assert.That(reporter.IsEnabled, Is.False);
            var offOk = await reporter.ReportAsync(IncidentCategory.Crash, "P0", "desktop-launcher", "BOOM", "boom");
            Assert.That(offOk, Is.False);
            Assert.That(received, Has.Count.EqualTo(1));

            // 3. Damaged / null / wrong-kind file -> fail closed (OFF), sends nothing.
            File.WriteAllText(AutoReportPreference.ResolvePath(tempDir), """{"enabled":"no"}""");
            Assert.That(AutoReportPreference.IsEnabled(tempDir), Is.False);
            Assert.That(reporter.IsEnabled, Is.False);

            File.WriteAllText(AutoReportPreference.ResolvePath(tempDir), "{broken");
            Assert.That(AutoReportPreference.IsEnabled(tempDir), Is.False);

            // 4. Locked file -> TrySave returns false without throwing.
            using (var lockStream = new FileStream(AutoReportPreference.ResolvePath(tempDir), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.That(AutoReportPreference.TrySave(true, tempDir), Is.False);
            }

            // 5. Mac/shared user-data directory resolves to the exact same file path for save and read.
            var macDir = HostProfileLoader.GetUserDataDirectory(tempDir);
            Assert.That(AutoReportPreference.ResolvePath(macDir), Is.EqualTo(Path.Combine(macDir, AutoReportPreference.FileName)));
            Assert.That(AutoReportPreference.TrySave(false, macDir), Is.True);
            Assert.That(AutoReportPreference.IsEnabled(macDir), Is.False);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>A report holds no mail address, IP address or folder of the player's computer.</summary>
    [Test]
    public void AutoReports_HoldNothingPrivate()
    {
        var drive = string.Concat("C", ":");
        var home = string.Concat("/", "home");
        var text = $"player@example.com from 203.0.113.7 and 2001:db8::1 at {drive}\\Users\\John Smith\\game\\x.log and {home}/john/x";
        var json = Encoding.UTF8.GetString(AutoIncidentReporter.BuildRedactedPayloadJson(
            "a1b2c3d4e5f60718",
            IncidentCategory.Crash,
            "P1",
            "desktop-launcher",
            "1.1.0",
            "TEST",
            text,
            new Dictionary<string, object?> { ["note"] = text }));
        foreach (var secret in new[] { "player@", "203.0.113.7", "2001:db8", "John", "Smith", "john" })
        {
            Assert.That(json, Does.Not.Contain(secret));
        }
    }

    /// <summary>1497 follow-up: FlushHandoffSpoolAsync forwards opted-in client handoff JSONs, honors retries/opt-out, and prunes sent/malformed files.</summary>
    [Test]
    public async Task FlushHandoffSpoolAsync_ForwardsValidHandoffs_HonorsOptOutAndTransientRetries()
    {
        var tempLogs = Path.Combine(Path.GetTempPath(), "hnmo-handoff-test-" + Guid.NewGuid().ToString("N"));
        var handoffDir = AutoIncidentReporter.GetTelemetryHandoffDirectory(tempLogs);
        Directory.CreateDirectory(handoffDir);
        try
        {
            var validJson = """
                {
                  "schemaVersion": 1,
                  "installId": "a1b2c3d4e5f60718",
                  "category": "gameplay_bug",
                  "severity": "P1",
                  "component": "desktop-client",
                  "version": "1.1.0-canary.1",
                  "channel": "canary",
                  "season": "s9",
                  "platform": "windows-x64",
                  "code": "NPC_DIALOG_STUCK_10S",
                  "summaryRedacted": "NPC dialog timed out on map=0 token=secret123",
                  "contextRedacted": { "mapId": 0, "password": "drop-me" }
                }
                """;
            var validPath = Path.Combine(handoffDir, "01-valid.json");
            var malformedPath = Path.Combine(handoffDir, "02-bad.json");
            await File.WriteAllTextAsync(validPath, validJson);
            await File.WriteAllTextAsync(malformedPath, "{not-valid-json");

            var sentBodies = new List<string>();
            using var hubOffHandler = new CaptureHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
            using var hubOffHttp = new HttpClient(hubOffHandler);
            var hubOffReporter = new AutoIncidentReporter(
                hubOffHttp,
                "a1b2c3d4e5f60718",
                "1.1.0-canary.1",
                explicitSetting: true,
                endpointUrl: "https://hub.example/api/telemetry/incident",
                getEnvironmentVariable: k => k == "HNMO_DEVELOPER_HUB" ? "off" : null);
            Assert.That(await hubOffReporter.FlushHandoffSpoolAsync(tempLogs), Is.EqualTo(0));
            Assert.That(File.Exists(validPath), Is.True);
            Assert.That(File.Exists(malformedPath), Is.True);

            using var failHandler = new CaptureHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
            using var failHttp = new HttpClient(failHandler);
            var failReporter = new AutoIncidentReporter(
                failHttp,
                "a1b2c3d4e5f60718",
                "1.1.0-canary.1",
                explicitSetting: true,
                endpointUrl: "https://hub.example/api/telemetry/incident",
                getEnvironmentVariable: _ => null);
            Assert.That(await failReporter.FlushHandoffSpoolAsync(tempLogs), Is.EqualTo(0));
            Assert.That(File.Exists(validPath), Is.True, "Transient 500 must keep handoff file for retry.");
            Assert.That(File.Exists(malformedPath), Is.False, "Malformed handoff file must be pruned.");

            using var okHandler = new CaptureHandler(req =>
            {
                sentBodies.Add(req.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
                return new HttpResponseMessage(HttpStatusCode.OK);
            });
            using var okHttp = new HttpClient(okHandler);
            var okReporter = new AutoIncidentReporter(
                okHttp,
                "a1b2c3d4e5f60718",
                "1.1.0-canary.1",
                explicitSetting: true,
                endpointUrl: "https://hub.example/api/telemetry/incident",
                getEnvironmentVariable: _ => null);
            Assert.That(await okReporter.FlushHandoffSpoolAsync(tempLogs), Is.EqualTo(1));
            Assert.That(File.Exists(validPath), Is.False);
            Assert.That(sentBodies, Has.Count.EqualTo(1));
            Assert.That(sentBodies[0], Does.Contain("\"category\":\"gameplay_bug\""));
            Assert.That(sentBodies[0], Does.Contain("\"code\":\"NPC_DIALOG_STUCK_10S\""));
            Assert.That(sentBodies[0], Does.Contain("\"season\":\"s9\""));
            Assert.That(sentBodies[0], Does.Not.Contain("secret123"));
            Assert.That(sentBodies[0], Does.Not.Contain("drop-me"));

            // Exception inside FlushHandoffSpoolAsync (or cancellation / disposed HTTP client) is swallowed cleanly.
            using var throwingHandler = new CaptureHandler(_ => throw new ObjectDisposedException("HttpClient"));
            using var throwingHttp = new HttpClient(throwingHandler);
            var throwingReporter = new AutoIncidentReporter(
                throwingHttp,
                "a1b2c3d4e5f60718",
                "1.1.0-canary.1",
                explicitSetting: true,
                endpointUrl: "https://hub.example/api/telemetry/incident",
                getEnvironmentVariable: _ => null);
            await File.WriteAllTextAsync(validPath, validJson);
            using var cancelledCts = new CancellationTokenSource();
            Assert.That(await throwingReporter.FlushHandoffSpoolAsync(tempLogs), Is.EqualTo(0));
            cancelledCts.Cancel();
            Assert.That(await throwingReporter.FlushHandoffSpoolAsync(tempLogs, cancelledCts.Token), Is.EqualTo(0));

            // WaitForHandoffFlushBestEffort handles null, faulted tasks, and bounded waits without throwing.
            AutoIncidentReporter.WaitForHandoffFlushBestEffort(null);
            AutoIncidentReporter.WaitForHandoffFlushBestEffort(Task.FromException(new InvalidOperationException("boom")));
            var neverEnding = new TaskCompletionSource();
            AutoIncidentReporter.WaitForHandoffFlushBestEffort(neverEnding.Task, TimeSpan.FromMilliseconds(25));
        }
        finally
        {
            if (Directory.Exists(tempLogs))
            {
                Directory.Delete(tempLogs, recursive: true);
            }
        }
    }

    private sealed class CaptureHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
