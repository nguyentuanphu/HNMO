// <copyright file="HubStudioLaunchpadTests.cs" company="HNMO">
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

        // Verify defaultPullCallback is invoked when component PullPackCallback is not passed.
        var defaultPulledService = new MapStudioLaunchpadService(
            this._mapStudioPath,
            () => enabledPolicy,
            () => now,
            () => new MapStudioLaunchpadService.MapStudioPackStatus
            {
                IsActive = true,
                MapId = 2,
                PresetId = "devias-ice-gate",
                Revision = 12,
            });
        using (var ctx = new BunitContext())
        {
            ctx.Services.AddSingleton<NavigationHistory>();
            ctx.Services.AddSingleton(defaultPulledService);
            var cut = ctx.Render<MapStudioLaunchpad>();
            cut.Find("#map-studio-sync-btn").Click();
            Assert.That(cut.Find("#map-studio-pack-preset").TextContent, Is.EqualTo("devias-ice-gate"));
            Assert.That(cut.Find("#map-studio-pack-revision").TextContent, Is.EqualTo("12"));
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

            cut.Find("#hub-brain-directory-optin").Change(true);
            cut.Find("#hub-brain-holiday-optin").Change(true);
            cut.Find("#hub-brain-reputation-mode").Change("warn_only");
            Assert.That(cut.Find("#hub-brain-dirty-badge"), Is.Not.Null);

            cut.Find("#hub-brain-save-btn").Click();
            Assert.That(cut.Find("#hub-brain-saved-badge"), Is.Not.Null);

            var saved = service.LoadSettings();
            Assert.Multiple(() =>
            {
                Assert.That(saved.DirectoryOptIn, Is.True);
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
}
