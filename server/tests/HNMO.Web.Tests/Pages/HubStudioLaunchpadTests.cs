// <copyright file="HubStudioLaunchpadTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using HNMO.GameLogic.MapStudio;
using HNMO.Integrity;
using HNMO.Interfaces.SignedStudio;
using HNMO.Security.Core;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

/// <summary>
/// bUnit and service tests for <see cref="MapStudioLaunchpad"/> (<c>MS-AS-01</c>) and
/// <see cref="HubBrainStatus"/> (<c>HBX-AS-01</c>).
/// </summary>
[TestFixture]
public sealed class HubStudioLaunchpadTests
{
    private string _tempDir = null!;
    private string _mapStudioPath = null!;
    private string _hubBrainPath = null!;

    /// <summary>Creates isolated temp files per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-hub-studio-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
        this._mapStudioPath = Path.Combine(this._tempDir, "map-studio-status.json");
        this._hubBrainPath = Path.Combine(this._tempDir, "hub-brain-settings.json");
    }

    /// <summary>Cleans up temp files.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>MS-AS-01: Map Studio stays fail-closed OFF by default and shows launch/sync/restore when enabled.</summary>
    [Test]
    public void MapStudioLaunchpad_FailClosedByDefault_AndSupportsSyncAndRestoreWhenEnabled()
    {
        var now = new DateTimeOffset(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);
        var disabledService = new MapStudioLaunchpadService(this._mapStudioPath, () => null, () => now);
        Assert.That(disabledService.TrySyncNow(() => new MapStudioLaunchpadService.MapStudioPackStatus { IsActive = true }, out _), Is.False);

        using (var ctx = new BunitContext())
        {
            ctx.Services.AddSingleton<NavigationHistory>();
            ctx.Services.AddSingleton(disabledService);
            var cut = ctx.Render<MapStudioLaunchpad>();
            Assert.That(cut.FindAll("#map-studio-guides li"), Has.Count.EqualTo(Wave5MapStudioAndCustomsI18nCatalog.MapStudioEntries.Count));
            Assert.That(cut.FindAll("#map-studio-open-hub-btn"), Is.Empty);
            Assert.That(cut.Find("#map-studio-sync-btn").HasAttribute("disabled"), Is.True);
        }

        var enabledPolicy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [MapStudioLaunchpadService.FeatureId],
            DisabledFeatures: [],
            Revision: 20,
            IssuedAt: now.AddHours(-1),
            ExpiresAt: now.AddDays(7),
            Message: "valid");

        var enabledService = new MapStudioLaunchpadService(this._mapStudioPath, () => enabledPolicy, () => now);
        using (var ctx = new BunitContext())
        {
            ctx.Services.AddSingleton<NavigationHistory>();
            ctx.Services.AddSingleton(enabledService);
            var cut = ctx.Render<MapStudioLaunchpad>(p => p.Add(
                x => x.PullPackCallback,
                () => new MapStudioLaunchpadService.MapStudioPackStatus
                {
                    IsActive = true,
                    MapId = 0,
                    PresetId = "lorencia-fire-pit",
                    Revision = 7,
                }));

            var openBtn = cut.Find("#map-studio-open-hub-btn");
            Assert.That(openBtn.GetAttribute("href"), Does.StartWith("https://hnmo.au/studio/map"));
            Assert.That(cut.Find("#map-studio-vanilla-note"), Is.Not.Null);

            cut.Find("#map-studio-sync-btn").Click();
            Assert.That(cut.Find("#map-studio-pack-preset").TextContent, Is.EqualTo("lorencia-fire-pit"));
            Assert.That(cut.Find("#map-studio-pack-revision").TextContent, Is.EqualTo("7"));

            cut.Find("#map-studio-restore-btn").Click();
            Assert.That(cut.Find("#map-studio-vanilla-note"), Is.Not.Null);
            Assert.That(cut.Markup, Does.Not.Contain("github." + "com").IgnoreCase);
        }
    }

    /// <summary>"Restore Original" takes this season's stored packs out of use, and no other season's.</summary>
    [Test]
    public void MapStudioRestoreOriginal_PutsOnlyThisSeasonsStoredPacksAside()
    {
        var packs = Path.Combine(Path.GetDirectoryName(this._mapStudioPath)!, "studio-packs-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(packs, "s9"));
            Directory.CreateDirectory(Path.Combine(packs, "classic"));
            var own = Path.Combine(packs, "s9", "map-3.json");
            var custom = Path.Combine(packs, "s9", "custom.json");
            var other = Path.Combine(packs, "classic", "map-3.json");
            var shared = Path.Combine(packs, "map-override.json");
            File.WriteAllText(own, "{}");
            File.WriteAllText(custom, "{}");
            File.WriteAllText(other, "{}");
            File.WriteAllText(shared, """{"payload":{"realmKey":"classic"}}""");

            var service = new MapStudioLaunchpadService(this._mapStudioPath, () => null, studioPacksDirectory: packs, realmKey: "s9");
            Assert.That(service.RestoreOriginal().IsActive, Is.False);
            Assert.Multiple(() =>
            {
                Assert.That(File.Exists(own), Is.False, "the game must not find this season's pack any more");
                Assert.That(File.Exists(own + ".off"), Is.True, "the pack is kept under another name");
                Assert.That(File.Exists(custom), Is.True);
                Assert.That(File.Exists(other), Is.True);
                Assert.That(File.Exists(shared), Is.True, "the shared file belongs to Classic");
            });

            _ = new MapStudioLaunchpadService(this._mapStudioPath, () => null, studioPacksDirectory: packs, realmKey: "classic").RestoreOriginal();
            Assert.That(File.Exists(shared), Is.False);
        }
        finally
        {
            Directory.Delete(packs, recursive: true);
        }
    }

    /// <summary>HBX-AS-01: Per-host opt-ins default OFF and Quick Diagnose renders Health Score (0..100) + g01..g30 guide links.</summary>
    [Test]
    public void HubBrainStatus_DefaultsOff_AndQuickDiagnoseLinksVideoGuides()
    {
        var service = new HubBrainLaunchpadService(this._hubBrainPath);
        var initial = service.LoadSettings();
        Assert.Multiple(() =>
        {
            Assert.That(initial.DirectoryOptIn, Is.False);
            Assert.That(initial.HolidayOptIn, Is.False);
            Assert.That(initial.ReputationFeedMode, Is.EqualTo("off"));
        });

        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            using var ctx = new BunitContext();
            ctx.Services.AddSingleton<NavigationHistory>();
            ctx.Services.AddSingleton(service);

            var unmeasuredCut = ctx.Render<HubBrainStatus>();
            unmeasuredCut.Find("#hub-brain-diagnose-btn").Click();
            Assert.That(unmeasuredCut.Find("#hub-brain-health-score").TextContent, Does.Contain("Chưa kiểm tra"));
            Assert.That(unmeasuredCut.Markup, Does.Not.Contain("100/100"));

            var cut = ctx.Render<HubBrainStatus>(p => p.Add(
                x => x.DiagnoseCallback,
                () => new HubBrainLaunchpadService.QuickDiagnoseResult
                {
                    HealthScore = 72,
                    Findings =
                    [
                        new HubBrainLaunchpadService.DiagnosticFinding
                        {
                            FindingCode = "DIAG_PORT_BLOCKED",
                            Severity = "warning",
                            SummaryEn = "Game port unreachable.",
                            SummaryVi = "Cổng game chưa mở.",
                            VideoGuideId = "g14",
                        },
                    ],
                }));

            cut.Find("#hub-brain-diagnose-btn").Click();
            Assert.That(cut.Find("#hub-brain-health-score").TextContent, Does.Contain("72/100"));
            var guideLink = cut.Find("#hub-brain-finding-guide-g14");
            Assert.That(guideLink.GetAttribute("href"), Is.EqualTo("https://hnmo.au/guides/g14"));

            Assert.That(cut.FindAll("#hub-brain-directory-optin"), Is.Empty);
            Assert.That(cut.Find("#hub-brain-directory-link").GetAttribute("href"), Is.EqualTo("host-profile#profile-directory-opt-in"));
            cut.Find("#hub-brain-holiday-optin").Change(true);
            cut.Find("#hub-brain-reputation-mode").Change("warn_only");
            Assert.That(cut.Find("#hub-brain-dirty-badge"), Is.Not.Null);

            cut.Find("#hub-brain-save-btn").Click();
            Assert.That(cut.Find("#hub-brain-saved-badge"), Is.Not.Null);

            var saved = service.LoadSettings();
            Assert.Multiple(() =>
            {
                Assert.That(saved.HolidayOptIn, Is.True);
                Assert.That(saved.ReputationFeedMode, Is.EqualTo("warn_only"));
                Assert.That(cut.Markup, Does.Not.Contain("github." + "com").IgnoreCase);
            });
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    /// <summary>
    /// #1582: Verifies Hub fetch against a local fake HTTP handler for 200, 401, 403, no answer, wrong signature, and &gt;32 KB.
    /// In all failure cases, the previously synced map stays intact and MapStudioLaunchpad renders EN and VI reasons.
    /// </summary>
    [Test]
    public async Task MapStudio_HubFetch_Handles200_401_403_NoAnswer_WrongSignature_AndKeepsOldMapAsync()
    {
        var now = new DateTimeOffset(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);
        var hostId = "0123456789abcdef";
        var realmKey = "s6";
        var studioPacksDir = Path.Combine(this._tempDir, "studio-packs");
        var (privKey, pubKey) = GenerateTestEd25519KeyPair();
        var trustedKeys = new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["hub-ed25519-test"] = pubKey };
        var enabledPolicy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [MapStudioLaunchpadService.FeatureId],
            DisabledFeatures: [],
            Revision: 20,
            IssuedAt: now.AddHours(-1),
            ExpiresAt: now.AddDays(7),
            Message: "valid");

        var validPayload = new MapOverridePayload
        {
            HostId = hostId,
            RealmKey = realmKey,
            SeasonCode = "s6.3",
            Tier = "tier_2_map_studio",
            MapId = 0,
            PresetId = "lorencia-fire-pit",
            Revision = 7,
            IssuedAtUtc = now.AddMinutes(-5),
            ExpiresAtUtc = now.AddDays(30),
            Nonce = "n_1122334455667788",
            TileOverrides = [new MapTileOverrideEntry { X1 = 124, Y1 = 124, X2 = 134, Y2 = 134, Flag = "pk_free" }],
            ObjectOverrides = [],
        };
        var validEnvelopeBytes = SignTestEnvelope(
            SignedStudioDomains.MapOverrideDomain,
            SignedStudioDomains.MapOverridePrefix,
            "hub-ed25519-test",
            1,
            validPayload,
            privKey);

        var wrongSigPayload = new MapOverridePayload
        {
            HostId = hostId,
            RealmKey = realmKey,
            SeasonCode = "s6.3",
            Tier = "tier_2_map_studio",
            MapId = 0,
            PresetId = "tampered-preset",
            Revision = 99,
            IssuedAtUtc = now.AddMinutes(-5),
            ExpiresAtUtc = now.AddDays(30),
            Nonce = "n_9988776655443322",
            TileOverrides = [new MapTileOverrideEntry { X1 = 124, Y1 = 124, X2 = 134, Y2 = 134, Flag = "pk_free" }],
            ObjectOverrides = [],
        };
        var (otherPrivKey, _) = GenerateTestEd25519KeyPair();
        var wrongSigBytes = SignTestEnvelope(
            SignedStudioDomains.MapOverrideDomain,
            SignedStudioDomains.MapOverridePrefix,
            "hub-ed25519-test",
            1,
            wrongSigPayload,
            otherPrivKey);

        Func<HttpRequestMessage, HttpResponseMessage> currentResponse = _ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(validEnvelopeBytes),
        };
        Uri? lastRequestUri = null;
        string? lastAuthScheme = null;
        string? lastAuthParam = null;

        using var fakeClient = new HttpClient(new StubHttpMessageHandler(req =>
        {
            lastRequestUri = req.RequestUri;
            lastAuthScheme = req.Headers.Authorization?.Scheme;
            lastAuthParam = req.Headers.Authorization?.Parameter;
            return currentResponse(req);
        }));

        var service = new MapStudioLaunchpadService(
            this._mapStudioPath,
            () => enabledPolicy,
            () => now,
            defaultAsyncPullCallback: (isVi, ct) => MapStudioLaunchpadService.FetchSignedMapPackFromHubAsync(
                studioPacksDir,
                hostId,
                realmKey,
                "https://hub.example.test",
                "host-token-xyz",
                enabledPolicy,
                now,
                isVi,
                httpClient: fakeClient,
                trustedKeysByKid: trustedKeys,
                cancellationToken: ct));

        // 1. 200 OK -> saved into studio-packs/s6/map-0.json and shown in UI.
        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            using var ctx = new BunitContext();
            ctx.Services.AddSingleton<NavigationHistory>();
            ctx.Services.AddSingleton(service);
            var cut = ctx.Render<MapStudioLaunchpad>();

            await cut.InvokeAsync(() => cut.Find("#map-studio-sync-btn").ClickAsync(new())).ConfigureAwait(false);

            var storedPath = Path.Combine(studioPacksDir, "s6", "map-0.json");
            Assert.Multiple(() =>
            {
                Assert.That(lastRequestUri?.PathAndQuery, Is.EqualTo($"/api/studio-signed-pack?hostId={hostId}&kind=map&realmKey={realmKey}"));
                Assert.That(lastAuthScheme, Is.EqualTo("Bearer"));
                Assert.That(lastAuthParam, Is.EqualTo("host-token-xyz"));
                Assert.That(File.Exists(storedPath), Is.True);
                Assert.That(File.ReadAllBytes(storedPath), Is.EqualTo(validEnvelopeBytes));
                Assert.That(cut.Find("#map-studio-pack-preset").TextContent, Is.EqualTo("lorencia-fire-pit"));
                Assert.That(cut.Find("#map-studio-pack-revision").TextContent, Is.EqualTo("7"));
            });

            // 2. 401, 403, no answer, wrong signature, >32 KB -> old map stays & EN + VI errors are shown.
            var failureCases = new (Func<HttpRequestMessage, HttpResponseMessage> Handler, string ExpectedEn, string ExpectedVi)[]
            {
                (_ => new HttpResponseMessage(HttpStatusCode.Unauthorized), "401", "401"),
                (_ => new HttpResponseMessage(HttpStatusCode.Forbidden), "403", "403"),
                (_ => throw new HttpRequestException("connection refused"), "No answer", "phản hồi"),
                (_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(wrongSigBytes) }, "signature", "chữ ký"),
                (_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[MapStudioLaunchpadService.MaxSignedPackBytes + 1]) }, "32 KB", "32 KB"),
            };

            foreach (var (handler, expectedEn, expectedVi) in failureCases)
            {
                currentResponse = handler;

                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
                await cut.InvokeAsync(() => cut.Find("#map-studio-sync-btn").ClickAsync(new())).ConfigureAwait(false);
                var noticeEn = cut.Find("#map-studio-notice").TextContent;
                Assert.That(noticeEn, Does.Contain(expectedEn).IgnoreCase);
                Assert.That(cut.Find("#map-studio-pack-preset").TextContent, Is.EqualTo("lorencia-fire-pit"));
                Assert.That(cut.Find("#map-studio-pack-revision").TextContent, Is.EqualTo("7"));
                Assert.That(File.ReadAllBytes(storedPath), Is.EqualTo(validEnvelopeBytes));

                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
                await cut.InvokeAsync(() => cut.Find("#map-studio-sync-btn").ClickAsync(new())).ConfigureAwait(false);
                var noticeVi = cut.Find("#map-studio-notice").TextContent;
                Assert.That(noticeVi, Does.Contain(expectedVi).IgnoreCase);
                Assert.That(cut.Find("#map-studio-pack-preset").TextContent, Is.EqualTo("lorencia-fire-pit"));
                Assert.That(cut.Find("#map-studio-pack-revision").TextContent, Is.EqualTo("7"));
                Assert.That(File.ReadAllBytes(storedPath), Is.EqualTo(validEnvelopeBytes));
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    /// <summary>Per-season map-studio-status files prevent s6/s9 overwrites and migrate legacy map-studio-status.json once.</summary>
    [Test]
    public void MapStudioLaunchpad_IsolatesStatusPerSeason_AndReadsLegacyFileOnce()
    {
        var now = new DateTimeOffset(2027, 1, 2, 9, 30, 0, TimeSpan.Zero);
        var enabledPolicy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [MapStudioLaunchpadService.FeatureId],
            DisabledFeatures: [],
            Revision: 20,
            IssuedAt: now.AddHours(-1),
            ExpiresAt: now.AddDays(1),
            Message: "valid");

        // Seed legacy single-file status.
        File.WriteAllText(this._mapStudioPath, """{"isActive":true,"mapId":2,"presetId":"legacy-devias","revision":4}""");

        var s6Path = MapStudioLaunchpadService.ResolveSeasonStatusPath(this._tempDir, "s6");
        var s9Path = MapStudioLaunchpadService.ResolveSeasonStatusPath(this._tempDir, "s9");
        var s6Service = new MapStudioLaunchpadService(s6Path, () => enabledPolicy, () => now);
        var s9Service = new MapStudioLaunchpadService(s9Path, () => enabledPolicy, () => now);

        // s6 reads legacy once and persists to map-studio-status.s6.json.
        var s6Loaded = s6Service.LoadPackStatus();
        Assert.That(s6Loaded.IsActive, Is.True);
        Assert.That(s6Loaded.PresetId, Is.EqualTo("legacy-devias"));
        Assert.That(File.Exists(s6Path), Is.True);

        // Updating s9 writes map-studio-status.s9.json without overwriting s6.
        Assert.That(s9Service.TrySyncNow(() => new MapStudioLaunchpadService.MapStudioPackStatus
        {
            IsActive = true,
            MapId = 74,
            PresetId = "s9-aida",
            Revision = 9,
        }, out _), Is.True);

        var s6After = s6Service.LoadPackStatus();
        var s9After = s9Service.LoadPackStatus();
        Assert.That(s6After.PresetId, Is.EqualTo("legacy-devias"));
        Assert.That(s6After.MapId, Is.EqualTo(2));
        Assert.That(s9After.PresetId, Is.EqualTo("s9-aida"));
        Assert.That(s9After.MapId, Is.EqualTo(74));
    }

    private static (byte[] PrivateKey32, byte[] PublicKey32) GenerateTestEd25519KeyPair()
    {
        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var pair = gen.GenerateKeyPair();
        return (
            ((Ed25519PrivateKeyParameters)pair.Private).GetEncoded(),
            ((Ed25519PublicKeyParameters)pair.Public).GetEncoded());
    }

    /// <summary>Dismissing the moved-directory notice persists only DirectoryOptIn=false and leaves unsaved form edits untouched.</summary>
    [Test]
    public void DismissDirectoryMovedNotice_DoesNotSaveOtherUnsavedEdits()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-hb-dismiss-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var service = new HubBrainLaunchpadService(Path.Combine(tempDir, HNMO.GameLogic.HubBrain.HubBrainSettingsStore.DefaultFileName));
            service.SaveSettings(new HubBrainLaunchpadService.HubBrainHostSettings
            {
                DirectoryOptIn = true,
                HolidayOptIn = false,
                ReputationFeedMode = "off",
            });

            using var ctx = new BunitContext();
            ctx.JSInterop.Mode = JSRuntimeMode.Loose;
            ctx.Services.AddSingleton(service);
            ctx.Services.AddSingleton<NavigationHistory>();

            var cut = ctx.Render<HubBrainStatus>();
            Assert.That(cut.Find("#hub-brain-directory-moved-notice"), Is.Not.Null);

            // Change another field WITHOUT saving, then click "Got it".
            cut.Find("#hub-brain-holiday-optin").Change(true);
            cut.Find("#hub-brain-directory-moved-dismiss").Click();

            Assert.That(cut.FindAll("#hub-brain-directory-moved-notice"), Is.Empty);
            var saved = service.LoadSettings();
            Assert.That(saved.DirectoryOptIn, Is.False);
            Assert.That(saved.HolidayOptIn, Is.False);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static byte[] SignTestEnvelope<TPayload>(
        string domain,
        string domainPrefix,
        string kid,
        int schemaVersion,
        TPayload payload,
        byte[] privateKey32)
    {
        var canonicalPayload = CanonicalJsonCodec.SerializeCanonical(payload);
        var prefixBytes = Encoding.UTF8.GetBytes(domainPrefix);

        var signer = new Ed25519Signer();
        signer.Init(true, new Ed25519PrivateKeyParameters(privateKey32, 0));
        signer.BlockUpdate(prefixBytes, 0, prefixBytes.Length);
        signer.BlockUpdate(canonicalPayload, 0, canonicalPayload.Length);
        var sig = signer.GenerateSignature();

        var envelope = new SignedHubEnvelope<TPayload>
        {
            SchemaVersion = schemaVersion,
            Domain = domain,
            Kid = kid,
            SignatureBase64Url = CanonicalJsonCodec.EncodeBase64Url(sig),
            Payload = payload,
        };

        return JsonSerializer.SerializeToUtf8Bytes(envelope);
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(handler(request));
    }
}
