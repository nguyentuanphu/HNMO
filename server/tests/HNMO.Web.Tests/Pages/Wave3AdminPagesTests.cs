// <copyright file="Wave3AdminPagesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System;
using System.Globalization;
using System.IO;
using Bunit;
using HNMO.Integrity;
using HNMO.Security.Core;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

/// <summary>
/// Unit and component tests for <see cref="CrossHostArenaOptInService"/>, <see cref="CrossHostArenaOptIn"/>,
/// <see cref="CustomServerBrandingService"/>, and <see cref="CustomBrandingEditor"/> (<c>1.1.0</c> Wave 3).
/// </summary>
[TestFixture]
public sealed class Wave3AdminPagesTests
{
    private string _tempDir = null!;
    private string _crossHostPath = null!;
    private string _brandingPath = null!;

    /// <summary>Creates isolated temporary paths per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-wave3-admin-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
        this._crossHostPath = Path.Combine(this._tempDir, "cross-host-arena-opt-in.json");
        this._brandingPath = Path.Combine(this._tempDir, "custom-server-branding.json");
    }

    /// <summary>Cleans up temporary files.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Cross-Host Arena Opt-In is hidden fail-closed when Hub switch is OFF, and blocked when Google is unlinked.</summary>
    [Test]
    public void CrossHostArenaIsHiddenWhenHubOffAndBlockedWhenGoogleUnlinked()
    {
        var hubOff = new CrossHostArenaOptInService(this._crossHostPath, () => false, () => true);
        Assert.That(hubOff.TrySaveOptIn(true, true, out _), Is.False);

        using (var ctx = new BunitContext())
        {
            ctx.Services.AddSingleton<NavigationHistory>();
            ctx.Services.AddSingleton(hubOff);
            var cut = ctx.Render<CrossHostArenaOptIn>(p => p.Add(x => x.OpenInThisReleaseOverride, true));
            Assert.That(cut.FindAll("#cross-host-arena-page"), Is.Empty);
        }

        var unlinked = new CrossHostArenaOptInService(this._crossHostPath, () => true, () => false);
        Assert.That(unlinked.TrySaveOptIn(true, true, out _), Is.False);

        using (var ctx = new BunitContext())
        {
            ctx.Services.AddSingleton<NavigationHistory>();
            ctx.Services.AddSingleton(unlinked);
            var cut = ctx.Render<CrossHostArenaOptIn>(p => p.Add(x => x.OpenInThisReleaseOverride, true));
            Assert.That(cut.Find("#cross-host-google-required"), Is.Not.Null);
            Assert.That(cut.FindAll("#cross-host-disclaimer-box"), Is.Empty);
        }
    }

    /// <summary>Cross-Host Arena stays closed in 1.1.0 even when the Hub switch is ON and Google is linked.</summary>
    [Test]
    public void CrossHostArenaStaysClosedIn110EvenWhenHubIsOnAndGoogleLinked()
    {
        var hubOnAndLinked = new CrossHostArenaOptInService(this._crossHostPath, () => true, () => true);
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton(hubOnAndLinked);
        var cut = ctx.Render<CrossHostArenaOptIn>();
        Assert.That(cut.Find("#cross-host-arena-closed"), Is.Not.Null);
        Assert.That(cut.FindAll("#cross-host-arena-page"), Is.Empty);
    }

    /// <summary>Cross-Host Arena requires 3-point disclaimer checkbox consent and persists version and UTC timestamp.</summary>
    [Test]
    public void CrossHostArenaRequiresDisclaimerConsentAndPersistsVersionAndTimestamp()
    {
        var stamp = new DateTimeOffset(2026, 12, 30, 5, 45, 0, TimeSpan.Zero);
        var service = new CrossHostArenaOptInService(this._crossHostPath, () => true, () => true, () => stamp);

        Assert.That(service.TrySaveOptIn(optIn: true, disclaimerAccepted: false, out var err, isVi: false), Is.False);
        Assert.That(err, Does.Contain("3-point"));

        Assert.That(service.TrySaveOptIn(optIn: true, disclaimerAccepted: true, out var okErr, isVi: true), Is.True);
        Assert.That(okErr, Is.Null);

        var reloaded = new CrossHostArenaOptInService(this._crossHostPath, () => true, () => true, () => stamp);
        var state = reloaded.LoadState();
        Assert.Multiple(() =>
        {
            Assert.That(state.OptedIn, Is.True);
            Assert.That(state.DisclaimerAccepted, Is.True);
            Assert.That(state.DisclaimerVersion, Is.EqualTo(CrossHostArenaOptInService.HostDisclaimerVersion));
            Assert.That(state.DisclaimerAcceptedAtUtc, Is.EqualTo(stamp));
        });

        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            using var ctx = new BunitContext();
            ctx.Services.AddSingleton<NavigationHistory>();
            ctx.Services.AddSingleton(reloaded);
            var cut = ctx.Render<CrossHostArenaOptIn>(p => p.Add(x => x.OpenInThisReleaseOverride, true));
            Assert.That(cut.Find("#cross-host-consent-stamp").TextContent, Does.Contain(CrossHostArenaOptInService.HostDisclaimerVersion));
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    /// <summary>Custom Server Branding Editor shows locked preview when Referral Milestone 1 is inactive and unlocks when active.</summary>
    [Test]
    public void CustomBrandingShowsLockedPreviewWhenLockedAndSavesWhenMilestone1Unlocked()
    {
        var lockedService = new CustomServerBrandingService(this._brandingPath, () => false);
        Assert.That(lockedService.TrySave(new CustomServerBrandingService.CustomServerBrandingSettings { GameName = "Saigon MU" }, out _), Is.False);

        using (var ctx = new BunitContext())
        {
            ctx.Services.AddSingleton<NavigationHistory>();
            ctx.Services.AddSingleton(lockedService);
            var nav = ctx.Services.GetRequiredService<Bunit.TestDoubles.BunitNavigationManager>();
            ctx.Render<CustomBrandingEditor>();
            Assert.That(nav.Uri, Does.EndWith("/brand"));
        }

        var now = new DateTimeOffset(2026, 12, 30, 5, 45, 0, TimeSpan.Zero);
        var validPolicy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [CustomServerBrandingService.ReferralMilestone1FeatureId],
            DisabledFeatures: [],
            Revision: 12,
            IssuedAt: now.AddHours(-1),
            ExpiresAt: now.AddDays(7),
            Message: "valid");

        Assert.That(CustomServerBrandingService.IsMilestone1Unlocked(validPolicy, now), Is.True);

        var unlockedService = new CustomServerBrandingService(this._brandingPath, () => CustomServerBrandingService.IsMilestone1Unlocked(validPolicy, now), () => now);
        Assert.That(unlockedService.TrySave(new CustomServerBrandingService.CustomServerBrandingSettings
        {
            GameName = "Saigon MU",
            LogoUrl = "http://insecure.example/logo.png",
        }, out _), Is.False);

        Assert.That(unlockedService.TrySave(new CustomServerBrandingService.CustomServerBrandingSettings
        {
            GameName = "Saigon MU",
            LogoUrl = "https://cdn.example.com/logo.png",
            IconUrl = "/images/icon.png",
            BackgroundUrl = "https://cdn.example.com/bg.webp",
        }, out var err), Is.True);
        Assert.That(err, Is.Null);

        using (var ctx = new BunitContext())
        {
            var gate = new Moq.Mock<HNMO.GameLogic.IHubFeatureGate>();
            gate.Setup(g => g.IsFeatureAllowed(HostBrandResolver.WhiteLabelFeatureId)).Returns(true);
            gate.SetupGet(g => g.CurrentPolicy).Returns(validPolicy);
            ctx.Services.AddSingleton<NavigationHistory>();
            ctx.Services.AddSingleton(gate.Object);
            ctx.Services.AddSingleton<HNMO.Web.Shared.Components.Toast.IToastService>(new Moq.Mock<HNMO.Web.Shared.Components.Toast.IToastService>().Object);
            ctx.Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<Brand>>(Microsoft.Extensions.Logging.Abstractions.NullLogger<Brand>.Instance);
            ctx.JSInterop.Mode = Bunit.JSRuntimeMode.Loose;
            var cut = ctx.Render<Brand>();
            Assert.That(cut.Find("#brand-icon-input"), Is.Not.Null);
            Assert.That(cut.Find("#brand-bg-input"), Is.Not.Null);
            Assert.That(cut.FindAll("#custom-branding-editor"), Is.Empty);
        }

        // Rejects XSS/HTML chars in GameName
        Assert.That(unlockedService.TrySave(new CustomServerBrandingService.CustomServerBrandingSettings
        {
            GameName = "<script>alert(1)</script>",
        }, out _), Is.False);
    }

    /// <summary>Verifies /api/website/brand-icon and /api/website/brand-background serve saved PNGs, return 404 when locked, and are copied in backups.</summary>
    [Test]
    public void BrandIconAndBackgroundRoutesServeUploadedBytesReturn404WhenLockedAndBackupIncludesThem()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-brand-routes-{Guid.NewGuid():N}");
        var saveDir = Path.Combine(tempDir, "save");
        var backupCopyDir = Path.Combine(tempDir, "backup-copy");
        Directory.CreateDirectory(saveDir);
        try
        {
            var settingsPath = Path.Combine(saveDir, "hnmo-settings.json");
            // Minimal valid 1x1 PNG.
            var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
            var iconName = HNMO.Interfaces.HostBrandLogoProcessor.SaveProcessedSlot(settingsPath, "icon", "host-icon.png", png);
            var bgName = HNMO.Interfaces.HostBrandLogoProcessor.SaveProcessedSlot(settingsPath, "background", "host-background.png", png);

            var settings = new HNMO.Interfaces.HostSettings
            {
                Brand = new HNMO.Interfaces.HostBrandSettings
                {
                    Name = "Sao Mai MU",
                    IconFileName = iconName,
                    IconVersion = "1",
                    BackgroundFileName = bgName,
                    BackgroundVersion = "1",
                },
            };
            HNMO.Interfaces.HostSettingsStore.Save(settingsPath, settings);

            var mockSettings = new Moq.Mock<HNMO.Web.AdminPanel.Services.IHostSettingsService>();
            mockSettings.SetupGet(s => s.SettingsFilePath).Returns(settingsPath);
            mockSettings.Setup(s => s.Load()).Returns(settings);

            var unlockedGate = new Moq.Mock<HNMO.GameLogic.IHubFeatureGate>();
            unlockedGate.Setup(g => g.IsFeatureAllowed(HostBrandResolver.WhiteLabelFeatureId)).Returns(true);
            var controller = new HNMO.Web.AdminPanel.API.WebsiteController(null!, hostSettingsService: mockSettings.Object, featureGate: unlockedGate.Object);

            var iconRes = controller.GetBrandIcon() as Microsoft.AspNetCore.Mvc.FileContentResult;
            Assert.That(iconRes, Is.Not.Null);
            Assert.That(iconRes!.ContentType, Is.EqualTo("image/png"));
            Assert.That(iconRes.FileContents, Is.EqualTo(png));

            var bgRes = controller.GetBrandBackground() as Microsoft.AspNetCore.Mvc.FileContentResult;
            Assert.That(bgRes, Is.Not.Null);
            Assert.That(bgRes!.ContentType, Is.EqualTo("image/png"));
            Assert.That(bgRes.FileContents, Is.EqualTo(png));

            var lockedGate = new Moq.Mock<HNMO.GameLogic.IHubFeatureGate>();
            lockedGate.Setup(g => g.IsFeatureAllowed(HostBrandResolver.WhiteLabelFeatureId)).Returns(false);
            var lockedController = new HNMO.Web.AdminPanel.API.WebsiteController(null!, hostSettingsService: mockSettings.Object, featureGate: lockedGate.Object);
            Assert.That(lockedController.GetBrandIcon(), Is.InstanceOf<Microsoft.AspNetCore.Mvc.NotFoundResult>());
            Assert.That(lockedController.GetBrandBackground(), Is.InstanceOf<Microsoft.AspNetCore.Mvc.NotFoundResult>());

            // Verify backup copies save/brand/* files.
            Directory.CreateDirectory(backupCopyDir);
            HNMO.Interfaces.ControlOperations.CopyBackupFiles(saveDir, backupCopyDir);
            Assert.That(File.Exists(Path.Combine(backupCopyDir, "brand", "host-icon.png")), Is.True);
            Assert.That(File.Exists(Path.Combine(backupCopyDir, "brand", "host-background.png")), Is.True);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>Verifies dirty-form tracking and Discard/Restore on CrossHostArenaOptIn.</summary>
    [Test]
    public void CrossHostArenaDirtyFormGuardAndDiscardRestoreWork()
    {
        var service = new CrossHostArenaOptInService(this._crossHostPath, () => true, () => true);
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton(service);

        var cut = ctx.Render<CrossHostArenaOptIn>(p => p.Add(x => x.OpenInThisReleaseOverride, true));
        Assert.That(cut.FindAll("#cross-host-dirty-badge"), Is.Empty);

        cut.Find("#cross-host-disclaimer-check").Change(true);
        Assert.That(cut.Find("#cross-host-dirty-badge"), Is.Not.Null);

        cut.Find("#cross-host-discard-btn").Click();
        Assert.That(cut.FindAll("#cross-host-dirty-badge"), Is.Empty);
    }

    /// <summary>Verifies saved CustomServerBrandingSettings flow into HostBrandResolver when Milestone 1 is unlocked.</summary>
    [Test]
    public async Task CustomBrandingFlowsIntoHostBrandResolverWhenMilestone1Unlocked()
    {
        var now = DateTimeOffset.UtcNow;
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-custom-brand-flow-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var prevStateFile = HNMO.GameLogic.DeveloperHub.StateFile;
        try
        {
            HNMO.GameLogic.DeveloperHub.StateFile = Path.Combine(tempDir, "developer-hub.json");
            var brandingPath = Path.Combine(tempDir, "custom-server-branding.json");
            var unlockedPolicy = new EffectiveFeaturePolicyState(
                FeaturePolicyStatus.Valid,
                IsVerified: true,
                EnforceFeatureGates: false,
                GlobalDisable: [],
                EnabledFeatures: [HostBrandResolver.WhiteLabelFeatureId, CustomServerBrandingService.ReferralMilestone1FeatureId],
                DisabledFeatures: [],
                Revision: 12,
                IssuedAt: now.AddHours(-1),
                ExpiresAt: now.AddHours(2),
                Message: "valid");

            var service = new CustomServerBrandingService(brandingPath, () => CustomServerBrandingService.IsMilestone1Unlocked(unlockedPolicy, now), () => now);
            Assert.That(service.TrySave(new CustomServerBrandingService.CustomServerBrandingSettings
            {
                GameName = "Hanoi Classic MU",
                LogoUrl = "https://cdn.example.com/hanoi-logo.png",
                IconUrl = "https://cdn.example.com/hanoi-icon.png",
                BackgroundUrl = "https://cdn.example.com/hanoi-bg.jpg",
            }, out _), Is.True);

            var gateUnlocked = new Moq.Mock<HNMO.GameLogic.IHubFeatureGate>();
            gateUnlocked.SetupGet(g => g.CurrentPolicy).Returns(unlockedPolicy);
            gateUnlocked.Setup(g => g.IsFeatureAllowed(HostBrandResolver.WhiteLabelFeatureId)).Returns(true);

            var snap = await HostBrandResolver.LoadAsync(null, null, null, gateUnlocked.Object);
            Assert.That(snap.EffectiveName, Is.EqualTo("Hanoi Classic MU"));
            Assert.That(snap.WebsiteLogoUrl, Is.EqualTo("https://cdn.example.com/hanoi-logo.png"));
            Assert.That(snap.IconUrl, Is.EqualTo("https://cdn.example.com/hanoi-icon.png"));
            Assert.That(snap.BackgroundUrl, Is.EqualTo("https://cdn.example.com/hanoi-bg.jpg"));

            // Single lock rule (whitelabel-classic:whitelabel-client):
            // 1. Referral Milestone 1 absent does NOT lock branding when whitelabel-classic:whitelabel-client is allowed.
            var withoutMilestonePolicy = unlockedPolicy with { EnabledFeatures = [HostBrandResolver.WhiteLabelFeatureId] };
            var gateWithoutMilestone = new Moq.Mock<HNMO.GameLogic.IHubFeatureGate>();
            gateWithoutMilestone.SetupGet(g => g.CurrentPolicy).Returns(withoutMilestonePolicy);
            gateWithoutMilestone.Setup(g => g.IsFeatureAllowed(HostBrandResolver.WhiteLabelFeatureId)).Returns(true);

            var snapWithoutMilestone = await HostBrandResolver.LoadAsync(null, null, null, gateWithoutMilestone.Object);
            Assert.That(snapWithoutMilestone.EffectiveName, Is.EqualTo("Hanoi Classic MU"));
            Assert.That(snapWithoutMilestone.WebsiteLogoUrl, Is.EqualTo("https://cdn.example.com/hanoi-logo.png"));
            Assert.That(snapWithoutMilestone.IconUrl, Is.EqualTo("https://cdn.example.com/hanoi-icon.png"));
            Assert.That(snapWithoutMilestone.BackgroundUrl, Is.EqualTo("https://cdn.example.com/hanoi-bg.jpg"));
            Assert.That(File.Exists(brandingPath), Is.True, "Legacy custom-server-branding.json must be preserved.");

            // 2. When whitelabel-classic:whitelabel-client is disabled (e.g. not linked with Google), logo/icon/background stay locked.
            var gateLocked = new Moq.Mock<HNMO.GameLogic.IHubFeatureGate>();
            gateLocked.SetupGet(g => g.CurrentPolicy).Returns(unlockedPolicy);
            gateLocked.Setup(g => g.IsFeatureAllowed(HostBrandResolver.WhiteLabelFeatureId)).Returns(false);

            var lockedSnap = await HostBrandResolver.LoadAsync(null, null, null, gateLocked.Object);
            Assert.That(lockedSnap.EffectiveName, Is.Not.EqualTo("Hanoi Classic MU"));
            Assert.That(lockedSnap.WebsiteLogoUrl, Is.Empty);
            Assert.That(lockedSnap.IconUrl, Is.Empty);
            Assert.That(lockedSnap.BackgroundUrl, Is.Empty);

            // 3. Existing /brand values always win over legacy custom-server-branding.json.
            var settingsPath = Path.Combine(tempDir, "hnmo-settings.json");
            var hostSettings = new HNMO.Interfaces.HostSettings { Brand = new HNMO.Interfaces.HostBrandSettings { Name = "Sao Mai MU" } };
            var mockSettings = new Moq.Mock<HNMO.Web.AdminPanel.Services.IHostSettingsService>();
            mockSettings.SetupGet(s => s.SettingsFilePath).Returns(settingsPath);
            mockSettings.Setup(s => s.Load()).Returns(hostSettings);

            var mergedSnap = await HostBrandResolver.LoadAsync(mockSettings.Object, null, null, gateWithoutMilestone.Object);
            Assert.That(mergedSnap.EffectiveName, Is.EqualTo("Sao Mai MU"));
            Assert.That(mergedSnap.IconUrl, Is.EqualTo("https://cdn.example.com/hanoi-icon.png"));
            Assert.That(mergedSnap.BackgroundUrl, Is.EqualTo("https://cdn.example.com/hanoi-bg.jpg"));
        }
        finally
        {
            HNMO.GameLogic.DeveloperHub.StateFile = prevStateFile;
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>Verifies file-level validation on load, backslash/control URL rejection, and atomic temp-file writes.</summary>
    [Test]
    public void CustomBrandingValidatesGameNameOnLoadRejectsBackslashAndControlUrlsAndWritesAtomically()
    {
        Assert.That(CustomServerBrandingService.IsSafeAssetUrl("https://cdn.example.com/a\\b.png"), Is.False);
        Assert.That(CustomServerBrandingService.IsSafeAssetUrl("/assets\\logo.png"), Is.False);
        Assert.That(CustomServerBrandingService.IsSafeAssetUrl("https://cdn.example.com/a\nb.png"), Is.False);
        Assert.That(CustomServerBrandingService.IsSafeAssetUrl("/assets/\tlogo.png"), Is.False);
        Assert.That(CustomServerBrandingService.IsSafeAssetUrl("/assets/logo.png"), Is.True);
        Assert.That(CustomServerBrandingService.IsSafeAssetUrl("https://cdn.example.com/logo.png"), Is.True);

        var tempDir = Path.GetDirectoryName(this._brandingPath)!;
        var service = new CustomServerBrandingService(this._brandingPath, () => true);

        // Save writes via temp file and leaves no leftover .tmp-* files.
        Assert.That(service.TrySave(new CustomServerBrandingService.CustomServerBrandingSettings
        {
            GameName = "Sao Mai MU",
            LogoUrl = "https://cdn.example.com/logo.png",
        }, out _), Is.True);
        Assert.That(Directory.GetFiles(tempDir, "*.tmp-*"), Is.Empty);
        Assert.That(service.LoadSettings().GameName, Is.EqualTo("Sao Mai MU"));

        // Tampered values on disk are cleared when loaded.
        foreach (var badName in new[] { "AB", new string('X', 41), "<script>MU</script>", "Bad\nName", "Bad\u0007Name" })
        {
            var json = System.Text.Json.JsonSerializer.Serialize(new { gameName = badName, logoUrl = "https://cdn.example.com/logo.png" });
            File.WriteAllText(this._brandingPath, json);
            Assert.That(service.LoadSettings().GameName, Is.Empty, $"Expected '{badName}' to be cleared on load.");
        }
    }

    private sealed class StubCrossHostHandler : System.Net.Http.HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        public string StandingsJson { get; set; } = "{\"standings\":[{\"serverName\":\"Valiant S6\",\"serverCode\":\"valiant\",\"season\":\"s6\",\"weekKey\":\"2027-W01\",\"matches\":12,\"wins\":8,\"draws\":2,\"score\":26}]}";

        protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request, System.Threading.CancellationToken cancellationToken)
        {
            this.Requests.Add($"{request.Method} {request.RequestUri?.PathAndQuery}");
            if (request.Method == System.Net.Http.HttpMethod.Get)
            {
                return Task.FromResult(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
                {
                    Content = new System.Net.Http.StringContent(this.StandingsJson, System.Text.Encoding.UTF8, "application/json"),
                });
            }

            return Task.FromResult(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new System.Net.Http.StringContent("{\"ok\":true}", System.Text.Encoding.UTF8, "application/json"),
            });
        }
    }

    /// <summary>Verifies Cross-Host weekly preview sanitization, first-send confirmation, and ON vs OFF HTTP gating.</summary>
    [Test]
    public async Task CrossHostArena_WeeklyPreview_SanitizesAccountName_And_SeparatesOnVsOff()
    {
        var handler = new StubCrossHostHandler();
        using var httpClient = new System.Net.Http.HttpClient(handler);
        var now = new DateTimeOffset(2027, 1, 1, 4, 0, 0, TimeSpan.Zero);

        // 1. Account name and email are stripped from serverName.
        var offService = new CrossHostArenaOptInService(this._crossHostPath, () => false, () => true, () => now, () => "https://hub.example", httpClient);
        var preview = offService.BuildWeeklyPreview("valiant", "ValiantMU - host@example.com (myacct)", "s6", 10, 7, 1, 22, accountName: "myacct");
        Assert.That(preview.ServerName, Does.Not.Contain("myacct").IgnoreCase);
        Assert.That(preview.ServerName, Does.Not.Contain("@"));
        Assert.That(preview.PayloadJson, Does.Contain("\"displayOnly\": true"));

        // 2. OFF gate makes 0 HTTP calls on both submit and fetch.
        var offSubmit = await offService.SubmitWeeklyResultAsync(preview, previewConfirmed: true);
        var offTable = await offService.FetchWeeklyStandingsAsync();
        Assert.That(offSubmit.Ok, Is.False);
        Assert.That(offTable, Is.Empty);
        Assert.That(handler.Requests, Is.Empty);

        // 3. ON + opted-in requires first-preview confirmation before sending.
        var onService = new CrossHostArenaOptInService(this._crossHostPath, () => true, () => true, () => now, () => "https://hub.example", httpClient);
        Assert.That(onService.TrySaveOptIn(true, true, out _), Is.True);
        var unconfirmed = await onService.SubmitWeeklyResultAsync(preview, previewConfirmed: false);
        Assert.That(unconfirmed.Ok, Is.False);
        Assert.That(unconfirmed.Code, Is.EqualTo("preview_confirmation_required"));
        Assert.That(handler.Requests, Is.Empty);

        // 4. Confirmed first send posts once and fetches standings.
        var sent = await onService.SubmitWeeklyResultAsync(preview, previewConfirmed: true);
        Assert.That(sent.Ok, Is.True);
        Assert.That(handler.Requests, Has.Count.EqualTo(1));
        Assert.That(handler.Requests[0], Is.EqualTo("POST /api/cross-host-arena/weekly"));

        var standings = await onService.FetchWeeklyStandingsAsync();
        Assert.That(standings, Has.Count.EqualTo(1));
        Assert.That(standings[0].ServerName, Is.EqualTo("Valiant S6"));
    }

    /// <summary>Verifies real stored ArenaRanking matches populate multi-realm previews and zero-match realms stay unsendable.</summary>
    [Test]
    public async Task CrossHostArena_ReadsRealStoredArenaMatchesPerRealm_AndBlocksZeroMatches()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-arena-real-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var now = new DateTimeOffset(2027, 7, 1, 4, 0, 0, TimeSpan.Zero); // Sydney winter (+10)
            var s6Store = HNMO.GameLogic.PlugIns.Arena.ArenaStore.Open(Path.Combine(tempDir, "arena-s6.json"));
            var classicStore = HNMO.GameLogic.PlugIns.Arena.ArenaStore.Open(Path.Combine(tempDir, "arena-classic.json"));

            // Record 2 real duels in s6Store this Sydney week; leave classicStore empty (0 matches).
            s6Store.Mutate(d =>
            {
                HNMO.GameLogic.PlugIns.Arena.ArenaRanking.Record(d, ("acc1", "KnightA", "DK"), ("acc2", "WizB", "DW"), now.UtcDateTime);
                HNMO.GameLogic.PlugIns.Arena.ArenaRanking.Record(d, ("acc1", "KnightA", "DK"), ("acc3", "ElfC", "FE"), now.UtcDateTime);
                return (true, 0);
            });

            var handler = new StubCrossHostHandler();
            using var httpClient = new System.Net.Http.HttpClient(handler);
            var service = new CrossHostArenaOptInService(this._crossHostPath, () => true, () => true, () => now, () => "https://hub.example", httpClient);
            Assert.That(service.TrySaveOptIn(true, true, out _), Is.True);

            var previews = service.BuildWeeklyPreviewsFromRealms(
            [
                new CrossHostArenaOptInService.CrossHostRealmArenaSource(1, "Valiant Season 6 #1", "s6", s6Store),
                new CrossHostArenaOptInService.CrossHostRealmArenaSource(3, "Valiant Season 6 #2", "s6", s6Store),
                new CrossHostArenaOptInService.CrossHostRealmArenaSource(2, "Valiant Classic", "classic", classicStore),
            ],
            brandName: "Valiant myacct",
            accountName: "myacct");

            // Q1: two game servers of the same season deduplicate into one entry per season.
            Assert.That(previews, Has.Count.EqualTo(2));
            Assert.That(previews[0].Season, Is.EqualTo("s6"));
            Assert.That(previews[0].ServerCode, Is.EqualTo("s6"));
            Assert.That(previews[0].Matches, Is.EqualTo(2));
            Assert.That(previews[0].Wins, Is.EqualTo(2));
            Assert.That(previews[0].Score, Is.EqualTo(6));
            Assert.That(previews[0].ServerName, Does.Not.Contain("myacct").IgnoreCase);

            Assert.That(previews[1].Season, Is.EqualTo("classic"));
            Assert.That(previews[1].Matches, Is.EqualTo(0));

            // Zero-match realm refuses submission with 0 HTTP calls.
            var emptySend = await service.SubmitWeeklyResultAsync(previews[1], previewConfirmed: true);
            Assert.That(emptySend.Ok, Is.False);
            Assert.That(emptySend.Code, Is.EqualTo("no_matches"));
            Assert.That(handler.Requests, Is.Empty);

            // Real-match realm succeeds.
            var realSend = await service.SubmitWeeklyResultAsync(previews[0], previewConfirmed: true);
            Assert.That(realSend.Ok, Is.True);
            Assert.That(handler.Requests, Has.Count.EqualTo(1));

            // Per-season state & same-week update: immediate resend for s6 hits cooldown,
            // while s9 is NOT blocked by s6's cooldown or week key.
            var cooldownS6 = await service.SubmitWeeklyResultAsync(previews[0], previewConfirmed: true);
            Assert.That(cooldownS6.Ok, Is.False);
            Assert.That(cooldownS6.Code, Is.EqualTo("cooldown"));

            // Q2: shared AdminPanel with 0 IGameServer instances falls back to per-season HnmoStateStore on disk.
            var saveRoot = new HNMO.GameLogic.PlugIns.HnmoSaveFolder(Path.Combine(tempDir, "shared-save"), [tempDir], tempDir);
            var s9StatePath = HNMO.GameLogic.PlugIns.HnmoStateStore.ResolveStateFilePath(
                HNMO.GameLogic.PlugIns.HnmoStateStore.StateFileName,
                saveRoot,
                HNMO.Interfaces.HnmoSeasonInstance.SeasonNine)!;
            var s9Store = HNMO.GameLogic.PlugIns.Arena.ArenaStore.Open(s9StatePath);
            s9Store.Mutate(d =>
            {
                HNMO.GameLogic.PlugIns.Arena.ArenaRanking.Record(d, ("acc4", "MageD", "SM"), ("acc5", "BladeE", "MG"), now.UtcDateTime);
                return (true, 0);
            });

            var envPreviews = service.BuildWeeklyPreviewsFromEnvironment(servers: null, saveFolder: saveRoot, brandName: "Valiant", accountName: "myacct");
            Assert.That(envPreviews, Has.Count.EqualTo(1));
            Assert.That(envPreviews[0].Season, Is.EqualTo("s9"));
            Assert.That(envPreviews[0].Matches, Is.EqualTo(1));

            // s9 sends immediately even though s6 just sent at `now`.
            var s9Send = await service.SubmitWeeklyResultAsync(envPreviews[0], previewConfirmed: true);
            Assert.That(s9Send.Ok, Is.True);
            Assert.That(handler.Requests, Has.Count.EqualTo(2));

            // After 1 hour, re-sending s6 updates the Hub row for the same week.
            var later = now.AddHours(1).AddMinutes(1);
            var laterService = new CrossHostArenaOptInService(this._crossHostPath, () => true, () => true, () => later, () => "https://hub.example", httpClient);
            var updatedS6 = await laterService.SubmitWeeklyResultAsync(previews[0], previewConfirmed: true);
            Assert.That(updatedS6.Ok, Is.True);
            Assert.That(handler.Requests, Has.Count.EqualTo(3));

            // Legacy saved JSON file (only lastSentWeekKey / lastSentAtUtc) still loads cleanly.
            var legacyPath = Path.Combine(tempDir, "legacy-opt-in.json");
            File.WriteAllText(legacyPath, "{\"optedIn\":true,\"disclaimerAccepted\":true,\"firstPreviewConfirmed\":true,\"lastSentWeekKey\":\"2027-W26\",\"lastSentAtUtc\":\"2027-07-01T04:00:00+00:00\"}");
            var legacyService = new CrossHostArenaOptInService(legacyPath, () => true, () => true, () => now, () => "https://hub.example", httpClient);
            Assert.That(legacyService.LoadViewModel().State.OptedIn, Is.True);
            Assert.That(legacyService.LoadViewModel().State.LastSentWeekKey, Is.EqualTo("2027-W26"));

            // Q3: reading via shared AdminPanel sees new matches written by another process and never writes to the file.
            var bytesBefore = File.ReadAllBytes(s9StatePath);
            var mtimeBefore = File.GetLastWriteTimeUtc(s9StatePath);
            var readOnlyPreviews1 = laterService.BuildWeeklyPreviewsFromEnvironment(servers: null, saveFolder: saveRoot, brandName: "Valiant", accountName: "myacct");
            Assert.That(readOnlyPreviews1[0].Matches, Is.EqualTo(1));
            Assert.That(File.ReadAllBytes(s9StatePath), Is.EqualTo(bytesBefore));
            Assert.That(File.GetLastWriteTimeUtc(s9StatePath), Is.EqualTo(mtimeBefore));

            // External writer adds a second match.
            var externalWriter = HNMO.GameLogic.PlugIns.Arena.ArenaStore.Open(s9StatePath);
            externalWriter.Mutate(d =>
            {
                HNMO.GameLogic.PlugIns.Arena.ArenaRanking.Record(d, ("acc4", "MageD", "SM"), ("acc6", "ElfF", "FE"), now.UtcDateTime);
                return (true, 0);
            });
            var bytesAfterExternal = File.ReadAllBytes(s9StatePath);
            var mtimeAfterExternal = File.GetLastWriteTimeUtc(s9StatePath);

            // Refresh sees the new match and still never writes.
            var readOnlyPreviews2 = laterService.BuildWeeklyPreviewsFromEnvironment(servers: null, saveFolder: saveRoot, brandName: "Valiant", accountName: "myacct");
            Assert.That(readOnlyPreviews2[0].Matches, Is.EqualTo(2));
            Assert.That(File.ReadAllBytes(s9StatePath), Is.EqualTo(bytesAfterExternal));
            Assert.That(File.GetLastWriteTimeUtc(s9StatePath), Is.EqualTo(mtimeAfterExternal));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
