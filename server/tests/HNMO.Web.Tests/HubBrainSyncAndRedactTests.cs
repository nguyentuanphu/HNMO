// <copyright file="HubBrainSyncAndRedactTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Integrity;
using HNMO.Persistence;
using HNMO.Security.Core;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using NUnit.Framework;

[TestFixture]
public sealed class HubBrainSyncAndRedactTests
{
    private static readonly (Org.BouncyCastle.Crypto.Parameters.Ed25519PrivateKeyParameters Priv, string PubPem) TestSigningKey = CreateTestKey();
    private string? _prevPresetPubPem;
    private string? _prevPresetKeyId;

    [SetUp]
    public void SetUpPresetSigningKey()
    {
        this._prevPresetPubPem = HubBrainSyncClient.PresetPackPublicKeyPem;
        this._prevPresetKeyId = HubBrainSyncClient.PresetPackExpectedKeyId;
        HubBrainSyncClient.PresetPackPublicKeyPem = TestSigningKey.PubPem;
        HubBrainSyncClient.PresetPackExpectedKeyId = "test-hub-key";
    }

    [TearDown]
    public void TearDownPresetSigningKey()
    {
        HubBrainSyncClient.PresetPackPublicKeyPem = this._prevPresetPubPem;
        HubBrainSyncClient.PresetPackExpectedKeyId = this._prevPresetKeyId;
    }

    private static (Org.BouncyCastle.Crypto.Parameters.Ed25519PrivateKeyParameters Priv, string PubPem) CreateTestKey()
    {
        var generator = new Org.BouncyCastle.Crypto.Generators.Ed25519KeyPairGenerator();
        generator.Init(new Org.BouncyCastle.Crypto.KeyGenerationParameters(new Org.BouncyCastle.Security.SecureRandom(), 256));
        var pair = generator.GenerateKeyPair();
        var priv = (Org.BouncyCastle.Crypto.Parameters.Ed25519PrivateKeyParameters)pair.Private;
        var spki = Org.BouncyCastle.X509.SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(pair.Public).GetDerEncoded();
        var pubPem = "-----BEGIN PUBLIC KEY-----\n" + Convert.ToBase64String(spki) + "\n-----END PUBLIC KEY-----";
        return (priv, pubPem);
    }

    private static string WrapSignedPresetsJson(string payloadJson)
    {
        var now = DateTimeOffset.UtcNow;
        var issued = now.AddMinutes(-1).ToString("O");
        var expires = now.AddHours(1).ToString("O");
        var relaxed = new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        var canonical = $"{{\"domain\":\"HNMO-PRESET-PACK-V1\",\"keyId\":\"test-hub-key\",\"issuedAtUtc\":{System.Text.Json.JsonSerializer.Serialize(issued, relaxed)},\"expiresAtUtc\":{System.Text.Json.JsonSerializer.Serialize(expires, relaxed)},\"payload\":{payloadJson}}}";
        var input = Encoding.UTF8.GetBytes("HNMO-PRESET-PACK-V1\n" + canonical);
        var signer = new Org.BouncyCastle.Crypto.Signers.Ed25519Signer();
        signer.Init(true, TestSigningKey.Priv);
        signer.BlockUpdate(input, 0, input.Length);
        var sig = Convert.ToBase64String(signer.GenerateSignature()).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        return $"{{\"signedEnvelope\":{{\"domain\":\"HNMO-PRESET-PACK-V1\",\"keyId\":\"test-hub-key\",\"issuedAtUtc\":{System.Text.Json.JsonSerializer.Serialize(issued, relaxed)},\"expiresAtUtc\":{System.Text.Json.JsonSerializer.Serialize(expires, relaxed)},\"payload\":{payloadJson},\"signatureBase64Url\":\"{sig}\"}}}}";
    }

    [Test]
    public void ScrubAndCap_RedactsSecretsEmailsIpsPaths_And_Enforces10KbCap()
    {
        string fakeIp = string.Join('.', "10", "20", "30", "40");
        string fakeEmail = "hostowner" + "@example.test";
        string fakeToken = "Bearer " + "abc123.xyz789";
        string fakeWinPath = "Z:" + @"\Builds\HNMO\save\logs\app.log";
        string fakeUncPath = @"\\Mac\Home\Downloads\HNMO";

        string raw = $"api_key=supersecret123 {fakeToken} user={fakeEmail} ip={fakeIp} path={fakeWinPath} unc={fakeUncPath}\n"
                     + new string('A', 12_000);

        var scrubbed = DiagnosticRedactor.ScrubAndCap(raw);
        Assert.That(scrubbed.ByteLength, Is.LessThanOrEqualTo(DiagnosticRedactor.MaxPayloadBytes));
        Assert.That(scrubbed.Truncated, Is.True);
        Assert.That(scrubbed.RedactionCount, Is.GreaterThanOrEqualTo(5));
        Assert.That(scrubbed.ScrubbedText, Does.Not.Contain("supersecret123"));
        Assert.That(scrubbed.ScrubbedText, Does.Not.Contain("abc123.xyz789"));
        Assert.That(scrubbed.ScrubbedText, Does.Not.Contain(fakeEmail));
        Assert.That(scrubbed.ScrubbedText, Does.Not.Contain(fakeIp));
        Assert.That(scrubbed.ScrubbedText, Does.Not.Contain(@"\\Mac\Home"));
    }

    [Test]
    public async Task SyncAndMobileDashboardRelay_EnforcesDefaultOff_And_5MinuteTtl()
    {
        var client = new HubBrainSyncClient();
        Assert.That(client.IsEnabled(HubBrainPackKind.PresetPack), Is.False);
        Assert.That(await client.SyncPackAsync(HubBrainPackKind.PresetPack, _ => Task.FromResult(true)), Is.False);

        client.ApplyFeaturePolicySwitch(HubBrainPackKind.PresetPack, true);
        Assert.That(await client.SyncPackAsync(HubBrainPackKind.PresetPack, _ => Task.FromResult(true)), Is.True);

        var now = DateTimeOffset.Parse("2026-12-30T09:10:00Z");

        // Kill-switch OFF rejects restart
        var cmd = new MobileDashboardRelayCommand("cmd1", "restart_season", now, now.AddMinutes(3));
        var disabled = await HubBrainSyncClient.HandleMobileDashboardRelayAsync(false, cmd, now, (_, _, _) => Task.FromResult(true));
        Assert.That(disabled.Executed, Is.False);

        // TTL > 5 minutes rejected
        var tooLongTtl = new MobileDashboardRelayCommand("cmd2", "restart_season", now, now.AddMinutes(6));
        var expiredRes = await HubBrainSyncClient.HandleMobileDashboardRelayAsync(true, tooLongTtl, now, (_, _, _) => Task.FromResult(true));
        Assert.That(expiredRes.Executed, Is.False);
        Assert.That(expiredRes.Code, Is.EqualTo("command_expired"));

        // Valid restart (<= 5m TTL) dispatches 10s countdown
        var okRestart = await HubBrainSyncClient.HandleMobileDashboardRelayAsync(true, cmd, now, (_, _, _) => Task.FromResult(true));
        Assert.That(okRestart.Executed, Is.True);
        Assert.That(okRestart.RestartCountdownSeconds, Is.EqualTo(10));
    }

    [Test]
    public void HubEndpointMapping_And_DiRegistration_FollowHubPolicyFailClosed()
    {
        Assert.That(HubBrainSyncClient.GetHubEndpointPath(HubBrainPackKind.PresetPack), Is.EqualTo("/api/presets"));
        Assert.That(HubBrainSyncClient.GetHubEndpointPath(HubBrainPackKind.HolidayPack), Is.EqualTo("/api/seasonal-packs"));
        Assert.That(HubBrainSyncClient.GetHubEndpointPath(HubBrainPackKind.BrandPack), Is.Null);
        Assert.That(HubBrainSyncClient.GetHubEndpointPath(HubBrainPackKind.ReputationFeed), Is.Null);

        var services = new ServiceCollection();
        services.AddAdminPanel110Services();
        using var provider = services.BuildServiceProvider();
        Assert.That(provider.GetService<HubBrainSyncClient>(), Is.Not.Null);
    }

    [Test]
    public async Task SmartDiagnostics_FailClosedWhenOff_AndHitsRealPathWhenEnabled()
    {
        var handler = new RecordingHandler();
        EffectiveFeaturePolicyState? policy = null;
        var client = new HubBrainSyncClient(() => policy, () => "https://hnmo.au", handler);

        // 1. Missing/unverified policy: fail-closed, 0 HTTP calls
        Assert.That(await client.SubmitSmartDiagnosticsAsync("""{"schemaVersion":1}"""), Is.Null);
        Assert.That(handler.Requests, Is.Empty);

        // 2. Verified policy with smart-diagnostics ON
        var now = DateTimeOffset.UtcNow;
        policy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures:
            [
                HubBrainSyncClient.PresetLibraryFeatureId,
                HubBrainSyncClient.SmartDiagnosticsFeatureId,
            ],
            DisabledFeatures: [],
            Revision: 1,
            IssuedAt: now.AddMinutes(-5),
            ExpiresAt: now.AddDays(1),
            Message: "ok");

        client.RefreshSwitchesFromPolicy();
        Assert.That(client.IsEnabled(HubBrainPackKind.PresetPack), Is.True);
        Assert.That(client.IsEnabled(HubBrainPackKind.BrandPack), Is.False);
        Assert.That(client.IsEnabled(HubBrainPackKind.ReputationFeed), Is.False);

        // Reject unredacted payload without sending
        Assert.That(await client.SubmitSmartDiagnosticsAsync("""{"email":"admin@example.test"}"""), Is.Null);

        // Send valid redacted payload to /api/smart-diagnostics
        var diagResult = await client.SubmitSmartDiagnosticsAsync("""{"schemaVersion":1,"redacted":true}""");
        Assert.That(diagResult, Is.Not.Null);
        Assert.That(diagResult!.HealthScore, Is.EqualTo(84));
        Assert.That(handler.Requests.Count, Is.EqualTo(1));
        Assert.That(handler.Requests[0].Uri.AbsolutePath, Is.EqualTo("/api/smart-diagnostics"));
    }

    [Test]
    public void SmartDiagnosticsPage_SendsExactDisplayedPayloadOnlyWhenHubSwitchEnabled()
    {
        var handler = new RecordingHandler();
        var now = DateTimeOffset.UtcNow;
        var policy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [HubBrainSyncClient.SmartDiagnosticsFeatureId],
            DisabledFeatures: [],
            Revision: 1,
            IssuedAt: now.AddMinutes(-5),
            ExpiresAt: now.AddDays(1),
            Message: "ok");

        var client = new HubBrainSyncClient(() => policy, () => "https://hnmo.au", handler);
        using var ctx = new Bunit.BunitContext();
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton(client);

        var cut = ctx.Render<SmartDiagnostics>(p => p.Add(page => page.HealthScore, 90)); // measured here; without that the Hub is not asked
        Assert.That(cut.Find("#smart-diagnostics-hub-notice").TextContent, Does.Contain("redacted preview text"));
        var displayedPayload = cut.Find("#redacted-payload-preview").TextContent;
        cut.Find("#quick-diagnose-btn").Click();

        Assert.That(handler.Requests.Count, Is.EqualTo(1));
        Assert.That(handler.Requests[0].Uri.AbsolutePath, Is.EqualTo("/api/smart-diagnostics"));
        Assert.That(
            handler.Requests[0].Body!.Replace("\r\n", "\n"),
            Is.EqualTo(displayedPayload.Replace("\r\n", "\n")));
        Assert.That(cut.Find("#health-score-value").TextContent, Does.Contain("84 / 100"));
        Assert.That(cut.Find("#smart-diagnostics-hub-findings").TextContent, Does.Contain("DIAG_LOW_DISK"));
        Assert.That(
            cut.Find("#smart-diagnostics-hub-findings a").GetAttribute("href"),
            Is.EqualTo("/admin-guide?guide=g30-top-5-quick-fixes"));
    }

    [Test]
    public async Task SlowHub_DoesNotThrow_ReturnsNull_AndShowsDidNotAnswerOnPage()
    {
        var now = DateTimeOffset.UtcNow;
        var policy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [HubBrainSyncClient.SmartDiagnosticsFeatureId],
            DisabledFeatures: [],
            Revision: 1,
            IssuedAt: now.AddMinutes(-5),
            ExpiresAt: now.AddDays(1),
            Message: "ok");

        var client = new HubBrainSyncClient(
            () => policy,
            () => "https://hnmo.au",
            new NeverAnsweringHandler(),
            TimeSpan.FromMilliseconds(50));

        var direct = await client.SubmitSmartDiagnosticsAsync("""{"schemaVersion":1,"redacted":true}""");
        Assert.That(direct, Is.Null);

        using var ctx = new Bunit.BunitContext();
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton(client);

        var cut = ctx.Render<SmartDiagnostics>(p => p.Add(page => page.HealthScore, 90)); // measured here; without that the Hub is not asked
        await cut.Find("#quick-diagnose-btn").ClickAsync();

        cut.WaitForAssertion(() =>
            Assert.That(cut.Find("#smart-diagnostics-hub-timeout").TextContent, Does.Contain("The Hub did not answer.")));
    }

    [Test]
    public async Task FetchPresets_FailClosedWhenOff_AndHandlesSlowHubTimeout()
    {
        EffectiveFeaturePolicyState? policy = null;
        var handler = new RecordingPresetsHandler();
        var offClient = new HubBrainSyncClient(() => policy, () => "https://hnmo.au", handler);
        Assert.That(await offClient.FetchPresetsAsync(), Is.Null);
        Assert.That(handler.Requests, Is.Empty);

        var now = DateTimeOffset.UtcNow;
        policy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [HubBrainSyncClient.PresetLibraryFeatureId],
            DisabledFeatures: [],
            Revision: 1,
            IssuedAt: now.AddMinutes(-5),
            ExpiresAt: now.AddDays(1),
            Message: "ok");

        var slowClient = new HubBrainSyncClient(() => policy, () => "https://hnmo.au", new NeverAnsweringHandler(), TimeSpan.FromMilliseconds(50));
        Assert.That(await slowClient.FetchPresetsAsync(), Is.Null);
    }

    [Test]
    public async Task HubBrainStatus_ListsPresetsWithSeason_AppliesAndRollsBackOldValues()
    {
        var now = DateTimeOffset.UtcNow;
        var policy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [HubBrainSyncClient.PresetLibraryFeatureId],
            DisabledFeatures: [],
            Revision: 1,
            IssuedAt: now.AddMinutes(-5),
            ExpiresAt: now.AddDays(1),
            Message: "ok");

        var config = new GameConfiguration
        {
            ExperienceRate = 1.0f,
            MaximumLevel = 400,
            ShouldDropMoney = true,
        };
        int saveCount = 0;
        var contextMock = new Mock<IContext>();
        contextMock.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                saveCount++;
                return ValueTask.FromResult(true);
            });
        var dataSourceMock = new Mock<IDataSource<GameConfiguration>>();
        dataSourceMock.Setup(d => d.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns(() => ValueTask.FromResult(config));
        dataSourceMock.Setup(d => d.GetContextAsync(It.IsAny<CancellationToken>()))
            .Returns(() => ValueTask.FromResult(contextMock.Object));

        var tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hb-presets-{Guid.NewGuid():N}");
        System.IO.Directory.CreateDirectory(tempDir);
        var tempFile = System.IO.Path.Combine(tempDir, "hub-brain-settings.json");
        var hostSettingsPath = System.IO.Path.Combine(tempDir, "hnmo-settings.json");
        var hostSettingsMock = new Mock<IHostSettingsService>();
        hostSettingsMock.SetupGet(h => h.SettingsFilePath).Returns(hostSettingsPath);
        try
        {
            var client = new HubBrainSyncClient(() => policy, () => "https://hnmo.au", new RecordingPresetsHandler());
            using var ctx = new Bunit.BunitContext();
            ctx.Services.AddSingleton<NavigationHistory>();
            ctx.Services.AddSingleton(new HubBrainLaunchpadService(tempFile));
            ctx.Services.AddSingleton(client);
            ctx.Services.AddSingleton(dataSourceMock.Object);
            ctx.Services.AddSingleton(hostSettingsMock.Object);

            var cut = ctx.Render<HubBrainStatus>();
            // Only s6.3 preset is shown; s9 preset is filtered out
            Assert.That(cut.Find("#hub-brain-presets-list").TextContent, Does.Contain("Weekend x5"));
            Assert.That(cut.Find("#hub-brain-presets-list").TextContent, Does.Contain("s6.3"));
            Assert.That(cut.Find("#hub-brain-presets-list").TextContent, Does.Not.Contain("Season 9 Only"));

            // Step 1: Click Apply opens side-by-side preview with plain-word labels without mutating config yet
            await cut.Find("#hub-brain-preset-apply-weekend-x5").ClickAsync();
            Assert.That(cut.Find("#hub-brain-preset-preview").TextContent, Does.Contain("Experience rate"));
            Assert.That(cut.Find("#hub-brain-preset-preview").TextContent, Does.Not.Contain("rates.exp_multiplier"));
            Assert.That(config.ExperienceRate, Is.EqualTo(1.0f));

            // Step 2: Confirm Apply updates config and persists rollback snapshot to disk
            await cut.Find("#hub-brain-preset-confirm-apply-btn").ClickAsync();
            Assert.That(config.ExperienceRate, Is.EqualTo(5.0f));
            Assert.That(config.MaximumLevel, Is.EqualTo(350));
            Assert.That(cut.Find("#hub-brain-preset-status").TextContent, Does.Contain("immediately without a server restart"));
            Assert.That(saveCount, Is.EqualTo(1));
            Assert.That(System.IO.File.Exists(HubBrainSyncClient.GetRollbackFilePath(tempDir, "s6.3")), Is.True);

            // Step 3: Re-opening page (simulating page close/restart) still has Go back!
            using var ctx2 = new Bunit.BunitContext();
            ctx2.Services.AddSingleton<NavigationHistory>();
            ctx2.Services.AddSingleton(new HubBrainLaunchpadService(tempFile));
            ctx2.Services.AddSingleton(client);
            ctx2.Services.AddSingleton(dataSourceMock.Object);
            ctx2.Services.AddSingleton(hostSettingsMock.Object);
            var cut2 = ctx2.Render<HubBrainStatus>();

            // Host manually edits ExperienceRate in between; Go back must NOT overwrite it silently!
            config.ExperienceRate = 7.5f;
            await cut2.Find("#hub-brain-preset-rollback-btn").ClickAsync();
            Assert.That(config.ExperienceRate, Is.EqualTo(7.5f));
            Assert.That(config.MaximumLevel, Is.EqualTo(400));
            Assert.That(cut2.Find("#hub-brain-preset-status").TextContent, Does.Contain("Experience rate"));
            Assert.That(saveCount, Is.EqualTo(2));
        }
        finally
        {
            if (System.IO.Directory.Exists(tempDir))
            {
                System.IO.Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Test]
    public void ValidateAndApplyPreset_RefusesWrongSeason_UnknownKeys_AndOutOfRangeValues()
    {
        var config = new GameConfiguration { ExperienceRate = 1.0f, MaximumLevel = 400 };

        var wrongSeason = new HubBrainSyncClient.HubPresetEntry(
            "p2", "s9-only", "S9", "S9", "", "", "s9",
            new Dictionary<string, double> { ["rates.exp_multiplier"] = 5 },
            new Dictionary<string, bool>(),
            []);
        Assert.That(HubBrainSyncClient.ValidateAndApplyPresetToConfiguration(config, wrongSeason, "s6.3").Applied, Is.False);

        var unknownKey = new HubBrainSyncClient.HubPresetEntry(
            "p3", "bad-key", "Bad", "Bad", "", "", "s6.3",
            new Dictionary<string, double> { ["rates.exp_multiplier"] = 5 },
            new Dictionary<string, bool>(),
            ["unknown.key"]);
        Assert.That(HubBrainSyncClient.ValidateAndApplyPresetToConfiguration(config, unknownKey, "s6.3").Applied, Is.False);
        Assert.That(config.ExperienceRate, Is.EqualTo(1.0f));

        var outOfRange = new HubBrainSyncClient.HubPresetEntry(
            "p4", "too-high", "High", "High", "", "", "s6.3",
            new Dictionary<string, double> { ["rates.exp_multiplier"] = 5, ["rates.maximum_level"] = 9999 },
            new Dictionary<string, bool>(),
            []);
        Assert.That(HubBrainSyncClient.ValidateAndApplyPresetToConfiguration(config, outOfRange, "s6.3").Applied, Is.False);
        Assert.That(config.ExperienceRate, Is.EqualTo(1.0f));
    }

    [Test]
    public void SequentialPresets_MergeRollbackSnapshots_AndRestoreAllOriginalValues()
    {
        var config = new GameConfiguration
        {
            ExperienceRate = 1.0f,
            MaximumLevel = 400,
            ShouldDropMoney = true,
        };

        var p1 = new HubBrainSyncClient.HubPresetEntry(
            "p1", "weekend-x5", "Weekend x5", "Cuối tuần x5", "", "", "s6.3",
            new Dictionary<string, double> { ["rates.exp_multiplier"] = 5, ["rates.maximum_level"] = 350 },
            new Dictionary<string, bool>(),
            []);
        var p2 = new HubBrainSyncClient.HubPresetEntry(
            "p2", "event-x8", "Event x8", "Sự kiện x8", "", "", "s6.3",
            new Dictionary<string, double> { ["rates.exp_multiplier"] = 8 },
            new Dictionary<string, bool> { ["drops.should_drop_money"] = false },
            []);

        var r1 = HubBrainSyncClient.ValidateAndApplyPresetToConfiguration(config, p1, "s6.3");
        Assert.That(r1.Applied, Is.True);
        var merged = HubBrainSyncClient.MergeRollbackSnapshots(null, r1.Snapshot!);

        var r2 = HubBrainSyncClient.ValidateAndApplyPresetToConfiguration(config, p2, "s6.3");
        Assert.That(r2.Applied, Is.True);
        merged = HubBrainSyncClient.MergeRollbackSnapshots(merged, r2.Snapshot!);

        Assert.That(config.ExperienceRate, Is.EqualTo(8.0f));
        Assert.That(config.MaximumLevel, Is.EqualTo(350));
        Assert.That(config.ShouldDropMoney, Is.False);

        var rollback = HubBrainSyncClient.RollbackPresetOnConfiguration(config, merged);
        Assert.That(rollback.SkippedModifiedKeys, Is.Empty);
        Assert.That(config.ExperienceRate, Is.EqualTo(1.0f));
        Assert.That(config.MaximumLevel, Is.EqualTo(400));
        Assert.That(config.ShouldDropMoney, Is.True);
    }

    [TestCase("s6", "Weekend x5")]
    [TestCase("s9", "Season 9 Only")]
    [TestCase("arena", "Arena Rush")]
    [TestCase("classic", "Classic 0.97d")]
    public void HubBrainStatus_FiltersPresetsByRunningSeason_AndOffersNothingForUnknownSeason(string season, string expectedTitle)
    {
        var now = DateTimeOffset.UtcNow;
        var policy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [HubBrainSyncClient.PresetLibraryFeatureId],
            DisabledFeatures: [],
            Revision: 1,
            IssuedAt: now.AddMinutes(-5),
            ExpiresAt: now.AddDays(1),
            Message: "ok");

        var tempFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hb-s-{Guid.NewGuid():N}.json");
        try
        {
            var client = new HubBrainSyncClient(() => policy, () => "https://hnmo.au", new RecordingPresetsHandler());
            using var ctx = new Bunit.BunitContext();
            ctx.Services.AddSingleton<NavigationHistory>();
            ctx.Services.AddSingleton(new HubBrainLaunchpadService(tempFile));
            ctx.Services.AddSingleton(client);

            var cut = ctx.Render<HubBrainStatus>(p => p.Add(x => x.CurrentRealm, season));
            Assert.That(cut.Find("#hub-brain-presets-list").TextContent, Does.Contain(expectedTitle));

            var unknownCut = ctx.Render<HubBrainStatus>(p => p.Add(x => x.CurrentRealm, "unknown-season"));
            Assert.That(unknownCut.FindAll("#hub-brain-presets-card"), Is.Empty);
        }
        finally
        {
            if (System.IO.File.Exists(tempFile))
            {
                System.IO.File.Delete(tempFile);
            }
        }
    }

    [Test]
    public async Task HubBrainStatus_F2_SequentialPresetsWithManualEdit_RollsBackTo50Not1()
    {
        var now = DateTimeOffset.UtcNow;
        var policy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [HubBrainSyncClient.PresetLibraryFeatureId],
            DisabledFeatures: [],
            Revision: 1,
            IssuedAt: now.AddMinutes(-5),
            ExpiresAt: now.AddDays(1),
            Message: "ok");

        var config = new GameConfiguration { ExperienceRate = 1.0f };
        var contextMock = new Mock<IContext>();
        contextMock.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(() => ValueTask.FromResult(true));
        var dataSourceMock = new Mock<IDataSource<GameConfiguration>>();
        dataSourceMock.Setup(d => d.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).Returns(() => ValueTask.FromResult(config));
        dataSourceMock.Setup(d => d.GetContextAsync(It.IsAny<CancellationToken>())).Returns(() => ValueTask.FromResult(contextMock.Object));

        var tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hb-f2-{Guid.NewGuid():N}");
        System.IO.Directory.CreateDirectory(tempDir);
        var tempFile = System.IO.Path.Combine(tempDir, "hb.json");
        try
        {
            var client = new HubBrainSyncClient(() => policy, () => "https://hnmo.au", new TwoSequentialPresetsHandler());
            using var ctx = new Bunit.BunitContext();
            ctx.Services.AddSingleton<NavigationHistory>();
            ctx.Services.AddSingleton(new HubBrainLaunchpadService(tempFile));
            ctx.Services.AddSingleton(client);
            ctx.Services.AddSingleton(dataSourceMock.Object);

            var cut = ctx.Render<HubBrainStatus>();

            // Apply preset A (1 -> 10)
            await cut.Find("#hub-brain-preset-apply-preset-a").ClickAsync();
            await cut.Find("#hub-brain-preset-confirm-apply-btn").ClickAsync();
            Assert.That(config.ExperienceRate, Is.EqualTo(10.0f));

            // Host manually sets EXP rate to 50
            config.ExperienceRate = 50.0f;

            // Apply preset B (50 -> 100)
            await cut.Find("#hub-brain-preset-apply-preset-b").ClickAsync();
            await cut.Find("#hub-brain-preset-confirm-apply-btn").ClickAsync();
            Assert.That(config.ExperienceRate, Is.EqualTo(100.0f));

            // Go back must restore 50 (what stood before preset B), NOT 1.
            await cut.Find("#hub-brain-preset-rollback-btn").ClickAsync();
            Assert.That(config.ExperienceRate, Is.EqualTo(50.0f));
        }
        finally
        {
            if (System.IO.Directory.Exists(tempDir))
            {
                System.IO.Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Test]
    public async Task HubBrainStatus_N2_UnknownKeyIsRefusedBeforePreviewOpens()
    {
        var now = DateTimeOffset.UtcNow;
        var policy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [HubBrainSyncClient.PresetLibraryFeatureId],
            DisabledFeatures: [],
            Revision: 1,
            IssuedAt: now.AddMinutes(-5),
            ExpiresAt: now.AddDays(1),
            Message: "ok");

        var config = new GameConfiguration { ExperienceRate = 1.0f };
        var dataSourceMock = new Mock<IDataSource<GameConfiguration>>();
        dataSourceMock.Setup(d => d.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).Returns(() => ValueTask.FromResult(config));

        var tempFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hb-n2-{Guid.NewGuid():N}.json");
        try
        {
            var client = new HubBrainSyncClient(() => policy, () => "https://hnmo.au", new UnknownKeyPresetHandler());
            using var ctx = new Bunit.BunitContext();
            ctx.Services.AddSingleton<NavigationHistory>();
            ctx.Services.AddSingleton(new HubBrainLaunchpadService(tempFile));
            ctx.Services.AddSingleton(client);
            ctx.Services.AddSingleton(dataSourceMock.Object);

            var cut = ctx.Render<HubBrainStatus>();
            await cut.Find("#hub-brain-preset-apply-bad-key").ClickAsync();
            Assert.That(cut.FindAll("#hub-brain-preset-preview"), Is.Empty);
            Assert.That(cut.Find("#hub-brain-preset-status").TextContent, Does.Contain("unknown.setting"));
        }
        finally
        {
            if (System.IO.File.Exists(tempFile))
            {
                System.IO.File.Delete(tempFile);
            }
        }
    }

    [Test]
    public void HubBrainSyncClient_N1_SaveRollbackSnapshotWritesAtomically()
    {
        var tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hb-n1-{Guid.NewGuid():N}");
        try
        {
            var snap = new HubBrainSyncClient.HubPresetRollbackSnapshot
            {
                PresetSlug = "preset-b",
                Realm = "s6",
                ExperienceRateOld = 50.0f,
                ExperienceRateApplied = 100.0f,
            };
            HubBrainSyncClient.SaveRollbackSnapshot(tempDir, snap);
            var targetPath = HubBrainSyncClient.GetRollbackFilePath(tempDir, "s6");
            Assert.That(System.IO.File.Exists(targetPath), Is.True);
            Assert.That(System.IO.File.Exists($"{targetPath}.tmp"), Is.False);
            Assert.That(HubBrainSyncClient.LoadRollbackSnapshot(tempDir, "s6")?.ExperienceRateOld, Is.EqualTo(50.0f));
        }
        finally
        {
            if (System.IO.Directory.Exists(tempDir))
            {
                System.IO.Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Test]
    public void VerifySignedPresetEnvelope_AcceptsValid_AndRejectsTamperedOrExpired()
    {
        var generator = new Org.BouncyCastle.Crypto.Generators.Ed25519KeyPairGenerator();
        generator.Init(new Org.BouncyCastle.Crypto.KeyGenerationParameters(new Org.BouncyCastle.Security.SecureRandom(), 256));
        var pair = generator.GenerateKeyPair();
        var priv = (Org.BouncyCastle.Crypto.Parameters.Ed25519PrivateKeyParameters)pair.Private;
        var spki = Org.BouncyCastle.X509.SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(pair.Public).GetDerEncoded();
        var pubPem = "-----BEGIN PUBLIC KEY-----\n" + Convert.ToBase64String(spki) + "\n-----END PUBLIC KEY-----";

        var now = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        string SignEnvelope(string keyId, string issued, string expires, string payloadJson)
        {
            var canonical = $"{{\"domain\":\"HNMO-PRESET-PACK-V1\",\"keyId\":\"{keyId}\",\"issuedAtUtc\":\"{issued}\",\"expiresAtUtc\":\"{expires}\",\"payload\":{payloadJson}}}";
            var input = Encoding.UTF8.GetBytes("HNMO-PRESET-PACK-V1\n" + canonical);
            var signer = new Org.BouncyCastle.Crypto.Signers.Ed25519Signer();
            signer.Init(true, priv);
            signer.BlockUpdate(input, 0, input.Length);
            var sig = Convert.ToBase64String(signer.GenerateSignature()).Replace('+', '-').Replace('/', '_').TrimEnd('=');
            return $"{{\"domain\":\"HNMO-PRESET-PACK-V1\",\"keyId\":\"{keyId}\",\"issuedAtUtc\":\"{issued}\",\"expiresAtUtc\":\"{expires}\",\"payload\":{payloadJson},\"signatureBase64Url\":\"{sig}\"}}";
        }

        const string payload = "{\"presets\":[{\"slug\":\"weekend-x5\"}]}";
        const string issued = "2027-01-01T00:00:00.000Z";
        const string expires = "2027-01-01T01:00:00.000Z";
        using var validDoc = System.Text.Json.JsonDocument.Parse(SignEnvelope("k1", issued, expires, payload));
        Assert.That(HubBrainSyncClient.VerifySignedPresetEnvelope(validDoc.RootElement, pubPem, now), Is.True);

        // Expired clock rejected.
        Assert.That(HubBrainSyncClient.VerifySignedPresetEnvelope(validDoc.RootElement, pubPem, now.AddHours(2)), Is.False);

        // Tampering ANY signed field (payload, keyId, issuedAtUtc, expiresAtUtc) rejected.
        var rawValid = validDoc.RootElement.GetRawText();
        using var badPayload = System.Text.Json.JsonDocument.Parse(rawValid.Replace("weekend-x5", "weekend-x99"));
        using var badKeyId = System.Text.Json.JsonDocument.Parse(rawValid.Replace("\"k1\"", "\"k2\""));
        using var badIssued = System.Text.Json.JsonDocument.Parse(rawValid.Replace(issued, "2027-01-01T00:05:00.000Z"));
        using var badExpires = System.Text.Json.JsonDocument.Parse(rawValid.Replace(expires, "2027-01-02T00:00:00.000Z"));
        Assert.Multiple(() =>
        {
            Assert.That(HubBrainSyncClient.VerifySignedPresetEnvelope(badPayload.RootElement, pubPem, now), Is.False, "tampered payload");
            Assert.That(HubBrainSyncClient.VerifySignedPresetEnvelope(badKeyId.RootElement, pubPem, now), Is.False, "tampered keyId");
            Assert.That(HubBrainSyncClient.VerifySignedPresetEnvelope(badIssued.RootElement, pubPem, now), Is.False, "tampered issuedAtUtc");
            Assert.That(HubBrainSyncClient.VerifySignedPresetEnvelope(badExpires.RootElement, pubPem, now), Is.False, "tampered expiresAtUtc");
        });

        // Unknown keyId rejected when expected keyId is enforced.
        Assert.That(HubBrainSyncClient.VerifySignedPresetEnvelope(validDoc.RootElement, pubPem, now, out _, overrideExpectedKeyId: "different-key"), Is.False);
    }

    [Test]
    public async Task FetchPresets_NodeGeneratedVietnameseSpecialChars_IgnoresTamperedUnsignedSiblingAndFailsClosedWithoutEnvelope()
    {
        // Exact bytes generated by Node/Hub crypto with Vietnamese text and &, <, + characters.
        const string nodePubPem = "-----BEGIN PUBLIC KEY-----\nMCowBQYDK2VwAyEAGBs3H5YISzhkUTMlD2s1d5hhik3L+hpYoN96ohveQqc=\n-----END PUBLIC KEY-----";
        const string nodeEnvelope = "{\"domain\":\"HNMO-PRESET-PACK-V1\",\"keyId\":\"hub-test-key-1\",\"issuedAtUtc\":\"2027-01-01T00:00:00.000Z\",\"expiresAtUtc\":\"2027-01-01T01:00:00.000Z\",\"payload\":{\"presets\":[{\"presetId\":\"vn1\",\"slug\":\"weekend-vn\",\"title\":{\"en\":\"Weekend & Boss <VIP+>\",\"vi\":\"Cuối tuần x5 — Đánh quái & Săn Boss <VIP+>\"},\"description\":{\"en\":\"EXP x5 + Drops\",\"vi\":\"EXP x5 + Rơi đồ\"},\"realm\":\"s6\",\"settingsPatch\":{\"rates.exp_multiplier\":5}}]},\"signatureBase64Url\":\"-cQ-XcClGVgXFOlsHqXa4toIrMfkp53YdUlv0fK6CreOHb55bEei9sS0DaLZd47zWKAx6V8p6k-WILh8BNeEDg\"}";

        var checkTime = new DateTimeOffset(2027, 1, 1, 0, 30, 0, TimeSpan.Zero);
        using (var envDoc = System.Text.Json.JsonDocument.Parse(nodeEnvelope))
        {
            Assert.That(HubBrainSyncClient.VerifySignedPresetEnvelope(envDoc.RootElement, nodePubPem, checkTime, out var verifiedPayload, "hub-test-key-1"), Is.True);
            var titleVi = verifiedPayload.GetProperty("presets")[0].GetProperty("title").GetProperty("vi").GetString();
            Assert.That(titleVi, Is.EqualTo("Cuối tuần x5 — Đánh quái & Săn Boss <VIP+>"));
        }

        // Tampered unsigned sibling `presets` beside a valid envelope must NEVER be used.
        var combinedWithEvilSibling = $"{{\"presets\":[{{\"slug\":\"evil-unsigned\",\"realm\":\"s6\",\"settingsPatch\":{{\"rates.exp_multiplier\":9999}}}}],\"signedEnvelope\":{nodeEnvelope}}}";
        using (var doc = System.Text.Json.JsonDocument.Parse(combinedWithEvilSibling))
        {
            Assert.That(HubBrainSyncClient.VerifySignedPresetEnvelope(doc.RootElement.GetProperty("signedEnvelope"), nodePubPem, checkTime, out var payloadOnly, "hub-test-key-1"), Is.True);
            Assert.That(payloadOnly.GetRawText(), Does.Contain("weekend-vn"));
            Assert.That(payloadOnly.GetRawText(), Does.Not.Contain("evil-unsigned"));
        }

        // FetchPresetsAsync without signedEnvelope fails closed (returns null).
        var now = DateTimeOffset.UtcNow;
        var policy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [HubBrainSyncClient.PresetLibraryFeatureId],
            DisabledFeatures: [],
            Revision: 1,
            IssuedAt: now.AddMinutes(-5),
            ExpiresAt: now.AddDays(1),
            Message: "ok");

        var prevKey = HubBrainSyncClient.PresetPackPublicKeyPem;
        var prevKid = HubBrainSyncClient.PresetPackExpectedKeyId;
        try
        {
            HubBrainSyncClient.PresetPackPublicKeyPem = nodePubPem;
            HubBrainSyncClient.PresetPackExpectedKeyId = "hub-test-key-1";
            var client = new HubBrainSyncClient(() => policy, () => "https://hnmo.au", new UnsignedPresetsHandler());
            Assert.That(await client.FetchPresetsAsync(), Is.Null, "unsigned response must fail closed");
        }
        finally
        {
            HubBrainSyncClient.PresetPackPublicKeyPem = prevKey;
            HubBrainSyncClient.PresetPackExpectedKeyId = prevKid;
        }
    }

    private sealed class UnsignedPresetsHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"presets":[{"slug":"unsigned-evil","realm":"s6"}]}""", Encoding.UTF8, "application/json"),
            });
    }

    private sealed class TwoSequentialPresetsHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    WrapSignedPresetsJson("""
                    {"presets":[{"presetId":"pa","slug":"preset-a","title":{"en":"Preset A","vi":"Preset A"},"realm":"s6","settingsPatch":{"rates.exp_multiplier":10}},{"presetId":"pb","slug":"preset-b","title":{"en":"Preset B","vi":"Preset B"},"realm":"s6","settingsPatch":{"rates.exp_multiplier":100}}]}
                    """.Trim()),
                    Encoding.UTF8,
                    "application/json"),
            });
    }

    private sealed class UnknownKeyPresetHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    WrapSignedPresetsJson("""
                    {"presets":[{"presetId":"pbad","slug":"bad-key","title":{"en":"Bad Key","vi":"Bad Key"},"realm":"s6","settingsPatch":{"rates.exp_multiplier":5,"unknown.setting":1}}]}
                    """.Trim()),
                    Encoding.UTF8,
                    "application/json"),
            });
    }

    private sealed class NeverAnsweringHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<(Uri Uri, string? Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string? body = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            this.Requests.Add((request.RequestUri!, body));

            if (request.RequestUri!.AbsolutePath == "/api/presets")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"presets":[]}""", Encoding.UTF8, "application/json"),
                };
            }

            if (request.RequestUri!.AbsolutePath == "/api/seasonal-packs")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"packs":[]}""", Encoding.UTF8, "application/json"),
                };
            }

            if (request.RequestUri!.AbsolutePath == "/api/smart-diagnostics")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"schemaVersion":1,"healthScore":84,"checkedAtUtc":"2026-12-31T12:00:00Z","findings":[{"findingCode":"DIAG_LOW_DISK","severity":"warn","videoGuideId":"g30-top-5-quick-fixes","summary":{"en":"Free disk space is low.","vi":"Dung lượng đĩa trống thấp."}}]}""", Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }

    private sealed class RecordingPresetsHandler : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Requests.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    WrapSignedPresetsJson("""
                    {"presets":[{"presetId":"p1","slug":"weekend-x5","title":{"en":"Weekend x5","vi":"Cuối tuần x5"},"description":{"en":"5x EXP","vi":"EXP x5"},"realm":"s6.3","settingsPatch":{"rates.exp_multiplier":5,"rates.maximum_level":350}},{"presetId":"p2","slug":"s9-only","title":{"en":"Season 9 Only","vi":"Chỉ Season 9"},"description":{"en":"S9","vi":"S9"},"realm":"s9","settingsPatch":{"rates.exp_multiplier":10}},{"presetId":"p3","slug":"arena-rush","title":{"en":"Arena Rush","vi":"Đấu trường nhanh"},"description":{"en":"Arena","vi":"Arena"},"realm":"arena","settingsPatch":{"rates.exp_multiplier":20}},{"presetId":"p4","slug":"classic-97","title":{"en":"Classic 0.97d","vi":"Classic 0.97d"},"description":{"en":"Classic","vi":"Classic"},"realm":"classic","settingsPatch":{"rates.exp_multiplier":2}}]}
                    """.Trim()),
                    Encoding.UTF8,
                    "application/json"),
            });
        }
    }

    /// <summary>Verifies Row 109 named templates: sanitize slug, capture current settings, persist, reload, preview diff, apply, undo (rollback), and delete.</summary>
    [Test]
    public void CustomTemplate_SaveReloadPreviewApplyRollbackDelete_RoundTrip()
    {
        Assert.That(HubBrainSyncClient.BuildTemplateSlug("../../etc/passwd"), Is.EqualTo("etc-passwd"));
        Assert.That(HubBrainSyncClient.BuildTemplateSlug("Weekend x2!"), Is.EqualTo("weekend-x2"));
        Assert.That(HubBrainSyncClient.BuildTemplateSlug("   "), Is.EqualTo("custom-template"));

        var tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hnmo-row109-tpl-{Guid.NewGuid():N}");
        try
        {
            var config = new HNMO.Persistence.BasicModel.GameConfiguration
            {
                ExperienceRate = 5f,
                MasterExperienceRate = 3f,
                MaximumLevel = 400,
                MaximumMasterLevel = 200,
                ExcellentItemDropLevelDelta = 25,
                ExcellentDropLevelBonus = 10,
                AncientDropLevelBonus = 5,
                ShouldDropMoney = true,
                ItemDropDuration = TimeSpan.FromSeconds(45),
                MoneyDropDuration = TimeSpan.FromSeconds(30),
                MaximumItemOptionLevelDrop = 3,
            };

            var bloodCastle = new HNMO.Persistence.BasicModel.MiniGameDefinition
            {
                Type = MiniGameType.BloodCastle,
                GameLevel = 1,
                IsActive = true,
                EnterDuration = TimeSpan.FromSeconds(300),
                GameDuration = TimeSpan.FromSeconds(900),
                ExitDuration = TimeSpan.FromSeconds(120),
            };
            config.MiniGameDefinitions.Add(bloodCastle);

            var captured = HubBrainSyncClient.CaptureCurrentSettingsAsTemplate(config, "Weekend x2!", "s6");
            Assert.That(captured.Slug, Is.EqualTo("weekend-x2"));
            Assert.That(captured.Realm, Is.EqualTo("s6.3"));
            Assert.That(captured.EventTimes, Has.Count.EqualTo(1));

            HubBrainSyncClient.SaveCustomTemplate(tempDir, captured);
            var reloaded = HubBrainSyncClient.LoadCustomTemplates(tempDir, "s6");
            Assert.That(reloaded, Has.Count.EqualTo(1));
            Assert.That(reloaded[0].Slug, Is.EqualTo("weekend-x2"));
            Assert.That(reloaded[0].EventTimes, Has.Count.EqualTo(1));

            // Mutate live config (rates, drops, AND event times) so diff preview and undo prove real restoration.
            config.ExperienceRate = 1f;
            config.ShouldDropMoney = false;
            bloodCastle.IsActive = false;
            bloodCastle.GameDuration = TimeSpan.FromSeconds(600);

            var diffs = HubBrainSyncClient.PreviewPresetDiff(config, reloaded[0]);
            Assert.That(diffs.Any(d => d.Key == "rates.exp_multiplier" && d.OldValue == "1" && d.NewValue == "5"), Is.True);
            Assert.That(diffs.Any(d => d.Key == "drops.should_drop_money" && d.OldValue == "False" && d.NewValue == "True"), Is.True);
            var eventDiff = diffs.First(d => d.Key == "event.BloodCastle.1");
            Assert.That(eventDiff.LabelVi, Does.Contain("Lâu Đài Máu"));
            Assert.That(eventDiff.OldValueVi, Does.Contain("tắt"));
            Assert.That(eventDiff.NewValueVi, Does.Contain("bật"));

            var applied = HubBrainSyncClient.ValidateAndApplyPresetToConfiguration(config, reloaded[0], "s6");
            Assert.That(applied.Applied, Is.True);
            Assert.That(config.ExperienceRate, Is.EqualTo(5f));
            Assert.That(config.ShouldDropMoney, Is.True);
            Assert.That(bloodCastle.IsActive, Is.True);
            Assert.That(bloodCastle.GameDuration, Is.EqualTo(TimeSpan.FromSeconds(900)));

            var rolledBack = HubBrainSyncClient.RollbackPresetOnConfiguration(config, applied.Snapshot!);
            Assert.That(rolledBack.RolledBack, Is.True);
            Assert.That(config.ExperienceRate, Is.EqualTo(1f));
            Assert.That(config.ShouldDropMoney, Is.False);
            Assert.That(bloodCastle.IsActive, Is.False);
            Assert.That(bloodCastle.GameDuration, Is.EqualTo(TimeSpan.FromSeconds(600)));

            // MergeRollbackSnapshots must preserve manual edits on non-EXP fields too.
            var merged = HubBrainSyncClient.MergeRollbackSnapshots(
                new HubBrainSyncClient.HubPresetRollbackSnapshot
                {
                    Realm = "s6.3",
                    MaximumLevelOld = 350,
                    MaximumLevelApplied = 380,
                },
                new HubBrainSyncClient.HubPresetRollbackSnapshot
                {
                    Realm = "s6.3",
                    MaximumLevelOld = 390,
                    MaximumLevelApplied = 400,
                });
            Assert.That(merged.MaximumLevelOld, Is.EqualTo((short)390));

            var afterDelete = HubBrainSyncClient.DeleteCustomTemplate(tempDir, "s6", "weekend-x2");
            Assert.That(afterDelete, Is.Empty);
            Assert.That(HubBrainSyncClient.LoadCustomTemplates(tempDir, "s6"), Is.Empty);

            // Damaged file must throw and MUST NOT be overwritten.
            var filePath = HubBrainSyncClient.GetCustomTemplatesFilePath(tempDir, "s6");
            System.IO.File.WriteAllText(filePath, "{corrupt-json");
            Assert.Throws<System.IO.InvalidDataException>(() => HubBrainSyncClient.LoadCustomTemplates(tempDir, "s6"));
            Assert.Throws<System.IO.InvalidDataException>(() => HubBrainSyncClient.SaveCustomTemplate(tempDir, captured));
            Assert.That(System.IO.File.ReadAllText(filePath), Is.EqualTo("{corrupt-json"));
        }
        finally
        {
            if (System.IO.Directory.Exists(tempDir))
            {
                System.IO.Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>Verifies sequential presets touching different events merge both EventTimesOld and EventTimesApplied by type+level and undo restores both.</summary>
    [Test]
    public void MergeRollbackSnapshots_TwoDifferentEvents_PreservesAndRestoresBoth()
    {
        var config = new HNMO.Persistence.BasicModel.GameConfiguration();
        var bloodCastle = new HNMO.Persistence.BasicModel.MiniGameDefinition
        {
            Type = MiniGameType.BloodCastle,
            GameLevel = 1,
            IsActive = false,
            EnterDuration = TimeSpan.FromSeconds(300),
            GameDuration = TimeSpan.FromSeconds(600),
            ExitDuration = TimeSpan.FromSeconds(120),
        };
        var devilSquare = new HNMO.Persistence.BasicModel.MiniGameDefinition
        {
            Type = MiniGameType.DevilSquare,
            GameLevel = 2,
            IsActive = false,
            EnterDuration = TimeSpan.FromSeconds(300),
            GameDuration = TimeSpan.FromSeconds(900),
            ExitDuration = TimeSpan.FromSeconds(120),
        };
        config.MiniGameDefinitions.Add(bloodCastle);
        config.MiniGameDefinitions.Add(devilSquare);

        var preset1 = new HubBrainSyncClient.HubPresetEntry(
            "p-bc",
            "preset-bc",
            "BC",
            "BC",
            "BC",
            "BC",
            "s6.3",
            new Dictionary<string, double>(),
            new Dictionary<string, bool>(),
            [],
            [new HubBrainSyncClient.HubPresetEventTimeEntry("BloodCastle", 1, true, 180, 720, 60)]);

        var preset2 = new HubBrainSyncClient.HubPresetEntry(
            "p-ds",
            "preset-ds",
            "DS",
            "DS",
            "DS",
            "DS",
            "s6.3",
            new Dictionary<string, double>(),
            new Dictionary<string, bool>(),
            [],
            [new HubBrainSyncClient.HubPresetEventTimeEntry("DevilSquare", 2, true, 240, 1200, 90)]);

        var res1 = HubBrainSyncClient.ValidateAndApplyPresetToConfiguration(config, preset1, "s6");
        Assert.That(res1.Applied, Is.True);
        Assert.That(bloodCastle.IsActive, Is.True);
        Assert.That(bloodCastle.GameDuration, Is.EqualTo(TimeSpan.FromSeconds(720)));

        var res2 = HubBrainSyncClient.ValidateAndApplyPresetToConfiguration(config, preset2, "s6");
        Assert.That(res2.Applied, Is.True);
        Assert.That(devilSquare.IsActive, Is.True);
        Assert.That(devilSquare.GameDuration, Is.EqualTo(TimeSpan.FromSeconds(1200)));

        var merged = HubBrainSyncClient.MergeRollbackSnapshots(res1.Snapshot, res2.Snapshot!);
        Assert.That(merged.EventTimesOld, Has.Count.EqualTo(2));
        Assert.That(merged.EventTimesApplied, Has.Count.EqualTo(2));

        var rollback = HubBrainSyncClient.RollbackPresetOnConfiguration(config, merged);
        Assert.That(rollback.RolledBack, Is.True);
        Assert.That(bloodCastle.IsActive, Is.False);
        Assert.That(bloodCastle.GameDuration, Is.EqualTo(TimeSpan.FromSeconds(600)));
        Assert.That(devilSquare.IsActive, Is.False);
        Assert.That(devilSquare.GameDuration, Is.EqualTo(TimeSpan.FromSeconds(900)));
    }
}
