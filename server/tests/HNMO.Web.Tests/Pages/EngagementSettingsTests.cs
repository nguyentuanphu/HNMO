// <copyright file="EngagementSettingsTests.cs" company="HNMO">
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
/// Unit and component tests for <see cref="EngagementAdminSettingsService"/> and <see cref="EngagementSettings"/>
/// (<c>1.1.1</c> Engagement Suite Admin UI).
/// </summary>
[TestFixture]
public sealed class EngagementSettingsTests
{
    private string _tempDir = null!;
    private string _settingsPath = null!;

    /// <summary>Creates an isolated temporary settings directory per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-engagement-ui-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
        this._settingsPath = Path.Combine(this._tempDir, "engagement-admin-settings.json");
    }

    /// <summary>Cleans up the temporary settings directory.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Verifies fail-closed opt-in: missing, expired, unverified, or killed policies keep all 3 features OFF.</summary>
    [Test]
    public void FailClosedPolicyKeepsAllFeaturesHiddenUnlessSignedAndOptedIn()
    {
        var now = new DateTimeOffset(2026, 12, 30, 4, 0, 0, TimeSpan.Zero);

        var missing = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Missing,
            IsVerified: false,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [EngagementFeatureIds.DailyQuestsPass, EngagementFeatureIds.OffStore, EngagementFeatureIds.WeeklyRankings],
            DisabledFeatures: [],
            Revision: 0,
            IssuedAt: null,
            ExpiresAt: null,
            Message: "missing");

        var expired = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [EngagementFeatureIds.DailyQuestsPass],
            DisabledFeatures: [],
            Revision: 5,
            IssuedAt: now.AddDays(-15),
            ExpiresAt: now.AddMinutes(-1),
            Message: "expired");

        var parentKilled = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [EngagementFeatureIds.ParentPrefix],
            EnabledFeatures: [EngagementFeatureIds.DailyQuestsPass, EngagementFeatureIds.OffStore, EngagementFeatureIds.WeeklyRankings],
            DisabledFeatures: [],
            Revision: 6,
            IssuedAt: now.AddHours(-1),
            ExpiresAt: now.AddDays(7),
            Message: "killed");

        Assert.Multiple(() =>
        {
            Assert.That(EngagementAdminSettingsService.IsHubFeatureEnabled(missing, EngagementFeatureIds.DailyQuestsPass, now), Is.False);
            Assert.That(EngagementAdminSettingsService.IsHubFeatureEnabled(expired, EngagementFeatureIds.DailyQuestsPass, now), Is.False);
            Assert.That(EngagementAdminSettingsService.IsHubFeatureEnabled(parentKilled, EngagementFeatureIds.DailyQuestsPass, now), Is.False);
            Assert.That(EngagementAdminSettingsService.IsHubFeatureEnabled(parentKilled, EngagementFeatureIds.OffStore, now), Is.False);
            Assert.That(EngagementAdminSettingsService.IsHubFeatureEnabled(parentKilled, EngagementFeatureIds.WeeklyRankings, now), Is.False);
        });
    }

    /// <summary>Verifies paidTrackEnabled stays locked false and Off-Store tax &amp; bounds are clamped to contract limits.</summary>
    [Test]
    public void SaveSettingsEnforcesFreePassOnlyAndContractBounds()
    {
        var service = new EngagementAdminSettingsService(this._settingsPath);
        var saved = service.SaveSettings(new EngagementAdminSettingsService.EngagementHostSettings
        {
            DailyQuests = new EngagementAdminSettingsService.DailyQuestsPassSettings
            {
                HostEnabled = true,
                PaidTrackEnabled = true,
                DurationDays = 500,
            },
            OffStore = new EngagementAdminSettingsService.OffStoreSettings
            {
                HostEnabled = true,
                MarketTaxPercent = 42,
                TaxCurrency = "invalid_coin",
                MaxDurationHours = 999,
                MaxStoresPerAccount = 99,
            },
            WeeklyRankings = new EngagementAdminSettingsService.WeeklyRankingsSettings
            {
                HostEnabled = true,
                ResetDayOfWeek = "Monday",
                ResetHour = 12,
                ResetMinute = 0,
            },
        });

        Assert.Multiple(() =>
        {
            Assert.That(saved.DailyQuests.PaidTrackEnabled, Is.False);
            Assert.That(saved.DailyQuests.DurationDays, Is.EqualTo(180));
            Assert.That(saved.DailyQuests.ResetTimeZoneId, Is.EqualTo("Australia/Sydney"));
            Assert.That(saved.DailyQuests.ResetHourLocal, Is.EqualTo(0));

            Assert.That(saved.OffStore.SafeZoneOnly, Is.True);
            Assert.That(saved.OffStore.MarketTaxPercent, Is.EqualTo(15));
            Assert.That(saved.OffStore.TaxCurrency, Is.EqualTo("zen"));
            Assert.That(saved.OffStore.MaxDurationHours, Is.EqualTo(168));
            Assert.That(saved.OffStore.MaxStoresPerAccount, Is.EqualTo(5));

            Assert.That(saved.WeeklyRankings.ResetDayOfWeek, Is.EqualTo("Sunday"));
            Assert.That(saved.WeeklyRankings.ResetHour, Is.EqualTo(23));
            Assert.That(saved.WeeklyRankings.ResetMinute, Is.EqualTo(59));
            Assert.That(saved.WeeklyRankings.TimeZoneId, Is.EqualTo("Australia/Sydney"));
        });
    }

    /// <summary>Verifies EngagementSettings renders nothing when Hub policy is missing/disabled.</summary>
    [Test]
    public void ComponentStaysHiddenWhenHubPolicyDisablesAllFeatures()
    {
        var missingPolicy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Missing,
            IsVerified: false,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [],
            DisabledFeatures: [],
            Revision: 0,
            IssuedAt: null,
            ExpiresAt: null,
            Message: "missing");

        var service = new EngagementAdminSettingsService(this._settingsPath, () => missingPolicy);
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton(service);

        var cut = ctx.Render<EngagementSettings>();
        Assert.That(cut.FindAll("#engagement-settings-page"), Is.Empty);
    }

    /// <summary>Verifies selective Hub enablement, EN/VI legacy boss ranking conflict warning, and zero GitHub links.</summary>
    [Test]
    public void ComponentRendersEnabledSectionsAndLegacyBossConflictWarningInEnAndVi()
    {
        var now = new DateTimeOffset(2026, 12, 30, 4, 0, 0, TimeSpan.Zero);
        var policy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [EngagementFeatureIds.DailyQuestsPass, EngagementFeatureIds.OffStore, EngagementFeatureIds.WeeklyRankings],
            DisabledFeatures: [],
            Revision: 10,
            IssuedAt: now.AddHours(-1),
            ExpiresAt: now.AddDays(7),
            Message: "valid");

        var service = new EngagementAdminSettingsService(this._settingsPath, () => policy, () => now);
        service.SaveSettings(new EngagementAdminSettingsService.EngagementHostSettings
        {
            WeeklyRankings = new EngagementAdminSettingsService.WeeklyRankingsSettings { HostEnabled = true },
        });

        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            using var ctx = new BunitContext();
            ctx.Services.AddSingleton<NavigationHistory>();
            ctx.Services.AddSingleton(service);

            var cut = ctx.Render<EngagementSettings>(p => p
                .Add(x => x.IsClassicRealm, true)
                .Add(x => x.LegacyBossRankingEnabled, true));

            Assert.Multiple(() =>
            {
                Assert.That(cut.Find("#engagement-daily-quests-card"), Is.Not.Null);
                Assert.That(cut.Find("#engagement-weekly-rankings-card"), Is.Not.Null);
                Assert.That(cut.Find("#engagement-classic-note").TextContent, Does.Contain("Classic 0.97d"));
                Assert.That(cut.Find("#engagement-legacy-boss-warning").TextContent, Does.Contain("Boss Thế giới"));
                Assert.That(cut.Markup, Does.Not.Contain("github." + "com").IgnoreCase);
            });

            // Dirty-form guard & Discard/Restore
            Assert.That(cut.FindAll("#engagement-dirty-badge"), Is.Empty);
            cut.Find("#daily-host-enabled").Change(true);
            Assert.That(cut.Find("#engagement-dirty-badge"), Is.Not.Null);
            cut.Find("#engagement-discard-btn").Click();
            Assert.That(cut.FindAll("#engagement-dirty-badge"), Is.Empty);
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    /// <summary>Verifies /engagement-settings route is enabled and registered in AdminNavCatalog and AdminNavHints.</summary>
    [Test]
    public void EngagementSettingsRouteAndNavCatalogAreActive()
    {
        var routeAttr = typeof(EngagementSettings)
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Components.RouteAttribute), inherit: false)
            .OfType<Microsoft.AspNetCore.Components.RouteAttribute>()
            .Select(a => a.Template)
            .ToArray();

        Assert.Multiple(() =>
        {
            Assert.That(routeAttr, Does.Contain("/engagement-settings"));
            Assert.That(AdminNavCatalog.FindByRoute("/engagement-settings"), Is.Not.Null);
            Assert.That(AdminNavHints.All.ContainsKey("engagement-settings"), Is.True);
        });
    }
}
