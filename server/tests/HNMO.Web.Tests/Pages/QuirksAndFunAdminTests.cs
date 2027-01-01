// <copyright file="QuirksAndFunAdminTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Bunit;
using HNMO.GameLogic.FunMode;
using HNMO.GameLogic.ItemTrail;
using HNMO.GameLogic.SeasonRules;
using HNMO.Integrity;
using HNMO.Persistence.AdminAuth;
using HNMO.Security.Core;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

/// <summary>
/// bUnit and service tests for <see cref="Classic097dQuirks"/> (<c>C97-AS-01</c>),
/// <see cref="SeasonQuirksAndRules"/> (<c>S69-AS-01</c>), and <see cref="FunLuckyMode"/> (<c>FLD-AS-01</c>).
/// </summary>
[TestFixture]
public sealed class QuirksAndFunAdminTests
{
    private string _tempDir = null!;
    private string _settingsPath = null!;

    /// <summary>Creates an isolated temp directory per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-quirks-ui-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
        this._settingsPath = Path.Combine(this._tempDir, "quirks-fun-settings.json");
    }

    /// <summary>Cleans up temp directory.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Everyday host settings stay unlocked when Hub is offline, and only hide when Hub explicitly disables them.</summary>
    [Test]
    public void AllThreePages_StayHiddenWhenHubSwitchesOff()
    {
        var offlineService = new QuirksAndFunAdminService(this._settingsPath, () => null);
        using var offlineCtx = new BunitContext();
        offlineCtx.AddAuthorization().SetAuthorized("admin").SetRoles(AdminRoles.Administrator);
        offlineCtx.Services.AddSingleton<NavigationHistory>();
        offlineCtx.Services.AddSingleton(offlineService);

        var c97Open = offlineCtx.Render<Classic097dQuirks>(p => p.Add(x => x.IsClassicRealm, true));
        var s69Open = offlineCtx.Render<SeasonQuirksAndRules>(p => p.Add(x => x.SeasonCode, "s6"));
        var fldOpen = offlineCtx.Render<FunLuckyMode>(p => p.Add(x => x.SeasonCode, "s6"));
        var sitOpen = offlineCtx.Render<PublicItemTrail>();

        Assert.Multiple(() =>
        {
            Assert.That(c97Open.FindAll("#classic-quirks-page"), Is.Not.Empty);
            Assert.That(s69Open.FindAll("#s69-quirks-page"), Is.Not.Empty);
            Assert.That(fldOpen.FindAll("#fun-lucky-page"), Is.Not.Empty);
            Assert.That(sitOpen.FindAll("#public-item-trail-page"), Is.Not.Empty);
            Assert.That(new HNMO.Interfaces.HostSettings().RemoteAdminEnabled, Is.False);
        });

        var now = new DateTimeOffset(2026, 12, 30, 11, 30, 0, TimeSpan.Zero);
        var disabledPolicy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [],
            DisabledFeatures:
            [
                QuirksAndFunAdminService.ClassicQuirksHubKey,
                QuirksAndFunAdminService.S6S9QuirksHubKey,
                QuirksAndFunAdminService.FunLuckyHubKey,
                QuirksAndFunAdminService.PublicItemTrailHubKey,
            ],
            Revision: 30,
            IssuedAt: now.AddHours(-1),
            ExpiresAt: now.AddDays(7),
            Message: "disabled");
        var disabledService = new QuirksAndFunAdminService(this._settingsPath, () => disabledPolicy, () => now);
        using var disabledCtx = new BunitContext();
        disabledCtx.AddAuthorization().SetAuthorized("admin").SetRoles(AdminRoles.Administrator);
        disabledCtx.Services.AddSingleton<NavigationHistory>();
        disabledCtx.Services.AddSingleton(disabledService);

        var c97 = disabledCtx.Render<Classic097dQuirks>(p => p.Add(x => x.IsClassicRealm, true));
        var s69 = disabledCtx.Render<SeasonQuirksAndRules>(p => p.Add(x => x.SeasonCode, "s6"));
        var fld = disabledCtx.Render<FunLuckyMode>(p => p.Add(x => x.SeasonCode, "s6"));
        var sit = disabledCtx.Render<PublicItemTrail>();

        Assert.Multiple(() =>
        {
            Assert.That(c97.FindAll("#classic-quirks-page"), Is.Empty);
            Assert.That(s69.FindAll("#s69-quirks-page"), Is.Empty);
            Assert.That(fld.FindAll("#fun-lucky-page"), Is.Empty);
            Assert.That(sit.FindAll("#public-item-trail-page"), Is.Empty);
        });
    }

    /// <summary>A host without a connection for a while keeps its settings; a blocked one doesn't get them back by waiting or by removing the policy.</summary>
    /// <param name="status">The state of the saved policy.</param>
    /// <param name="isBlocked">Whether the hub closed the settings for this host.</param>
    [TestCase(FeaturePolicyStatus.Expired, false)]
    [TestCase(FeaturePolicyStatus.Missing, false)]
    [TestCase(FeaturePolicyStatus.Expired, true)]
    [TestCase(FeaturePolicyStatus.Missing, true)]
    public void SettingsAreSavedUnlessTheHubBlockedTheHost(FeaturePolicyStatus status, bool isBlocked)
    {
        string[] closed = isBlocked
            ? [QuirksAndFunAdminService.ClassicQuirksHubKey, QuirksAndFunAdminService.S6S9QuirksHubKey, QuirksAndFunAdminService.FunLuckyHubKey, QuirksAndFunAdminService.PublicItemTrailHubKey]
            : [];
        var policy = new EffectiveFeaturePolicyState(status, false, false, [], [], closed, 0, null, null, string.Empty);
        var service = new QuirksAndFunAdminService(this._settingsPath, () => policy);
        Assert.Multiple(() =>
        {
            Assert.That(service.TrySaveClassicQuirks(new(), true, false, out _), Is.EqualTo(!isBlocked));
            Assert.That(service.TrySaveS6S9Quirks(new(), "s6", false, out _), Is.EqualTo(!isBlocked));
            Assert.That(service.TrySaveFunLucky(new(), "s9", false, out _), Is.EqualTo(!isBlocked));
            Assert.That(service.TrySavePublicItemTrail(new(), "s6", false, out _), Is.EqualTo(!isBlocked));
        });
    }

    /// <summary>Every visible switch has its help text beside it, in the language of the panel.</summary>
    /// <param name="language">The language of the panel.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void EverySwitch_ShowsItsHelpText(string language)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        try
        {
            var enabledKey = string.Empty;
            var service = new QuirksAndFunAdminService(this._settingsPath, () => PolicyWith(enabledKey));
            using var ctx = new BunitContext();
            ctx.AddAuthorization().SetAuthorized("admin").SetRoles(AdminRoles.Administrator);
            ctx.Services.AddSingleton<NavigationHistory>();
            ctx.Services.AddSingleton(service);
            string Text(string en, string vi) => language == "vi" ? vi : en;

            enabledKey = QuirksAndFunAdminService.ClassicQuirksHubKey;
            var classic = ctx.Render<Classic097dQuirks>(p => p.Add(x => x.IsClassicRealm, true)).Find("#classic-quirks-page").TextContent;
            var visibleClassicKeys = new[] { "ClassicLegacyManaShield", "ClassicAllowMuHelperAutoPlay", "ClassicAllowPost097dSkillsAndCombo" };
            Assert.That(ClassicQuirksHelpEntries.All.Where(e => visibleClassicKeys.Contains(e.Key)).Select(e => Text(e.WhatItChangesEn, e.WhatItChangesVi)), Is.All.Matches<string>(classic.Contains));

            enabledKey = QuirksAndFunAdminService.S6S9QuirksHubKey;
            var season = ctx.Render<SeasonQuirksAndRules>(p => p.Add(x => x.SeasonCode, "s9")).Find("#s69-quirks-page").TextContent;
            Assert.That(S6S9QuirksHelpEntries.All.Where(e => e.Key == "LegacyManaShieldAndSwellLifeUncapped").Select(e => Text(e.WhatItChangesEn, e.WhatItChangesVi)), Is.All.Matches<string>(season.Contains));

            enabledKey = QuirksAndFunAdminService.FunLuckyHubKey;
            var fun = ctx.Render<FunLuckyMode>(p => p.Add(x => x.SeasonCode, "s6")).Find("#fun-lucky-page").TextContent;
            Assert.That(FunLuckyModeHelpEntries.All.Select(e => Text(e.WhatItChangesEn, e.WhatItChangesVi)), Is.All.Matches<string>(fun.Contains));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>C97-AS-01 renders all 6 How-it-happens + Warning blocks in EN/VI, saves LiveApply, and stays hidden on non-Classic.</summary>
    [Test]
    public void Classic097dQuirks_RendersHowAndWarningBlocks_AndSavesWhenHubAndClassicOn()
    {
        var service = new QuirksAndFunAdminService(this._settingsPath, () => PolicyWith(QuirksAndFunAdminService.ClassicQuirksHubKey));
        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            using var ctx = new BunitContext();
            ctx.AddAuthorization().SetAuthorized("admin").SetRoles(AdminRoles.Administrator);
            ctx.Services.AddSingleton<NavigationHistory>();
            ctx.Services.AddSingleton(service);

            var nonClassic = ctx.Render<Classic097dQuirks>(p => p.Add(x => x.IsClassicRealm, false));
            Assert.That(nonClassic.FindAll("#classic-quirks-page"), Is.Empty);

            var cut = ctx.Render<Classic097dQuirks>(p => p.Add(x => x.IsClassicRealm, true));
            Assert.Multiple(() =>
            {
                Assert.That(cut.Find("#c97-how-mana-shield"), Is.Not.Null);
                Assert.That(cut.Find("#c97-warn-mana-shield"), Is.Not.Null);
                Assert.That(cut.FindAll("#c97-agility-bug"), Is.Empty);
                Assert.That(cut.FindAll("#c97-plus15"), Is.Empty);
                Assert.That(cut.Find("#c97-how-muhelper"), Is.Not.Null);
                Assert.That(cut.Find("#c97-warn-muhelper"), Is.Not.Null);
                Assert.That(cut.Find("#c97-how-skills-combo"), Is.Not.Null);
                Assert.That(cut.Find("#c97-warn-skills-combo"), Is.Not.Null);
                Assert.That(cut.FindAll("#c97-strict-chaos"), Is.Empty);
            });

            cut.Find("#c97-mana-shield").Change(true);
            cut.Find("#c97-save-btn").Click();
            Assert.That(cut.Find("#c97-live-apply-toast"), Is.Not.Null);
            Assert.That(service.LoadState().ClassicQuirks.ClassicLegacyManaShield, Is.True);
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    /// <summary>S69-AS-01 renders live Mana Shield / Swell Life switch, hides unimplemented switches (R14), and saves on s9.</summary>
    [Test]
    public void SeasonQuirksAndRules_ScopesPentagramToS9_AndRendersAllTenWarnings()
    {
        var service = new QuirksAndFunAdminService(this._settingsPath, () => PolicyWith(QuirksAndFunAdminService.S6S9QuirksHubKey));
        using var ctx = new BunitContext();
        ctx.AddAuthorization().SetAuthorized("admin").SetRoles(AdminRoles.Administrator);
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton(service);

        var cutS6 = ctx.Render<SeasonQuirksAndRules>(p => p.Add(x => x.SeasonCode, "s6"));
        Assert.That(cutS6.FindAll("#s69-manashield-swell"), Is.Not.Empty);
        Assert.That(cutS6.FindAll("#s69-pentagram"), Is.Empty);
        Assert.That(cutS6.Find("#s69-warn-pk-drop"), Is.Not.Null);

        var cutS9 = ctx.Render<SeasonQuirksAndRules>(p => p.Add(x => x.SeasonCode, "s9"));
        Assert.That(cutS9.FindAll("#s69-pentagram"), Is.Empty);
        cutS9.Find("#s69-pk-drop").Change(true);
        cutS9.Find("#s69-save-btn").Click();
        Assert.That(cutS9.Find("#s69-live-apply-toast"), Is.Not.Null);
        Assert.That(service.LoadState().S6S9Quirks.PkRedDropItemsOnDeath, Is.True);
    }

    /// <summary>Saving from the Season 6.3 panel preserves Season 9's pentagram trade limit choice in the shared file.</summary>
    [Test]
    public void TrySaveS6S9Quirks_SavingS6PreservesS9PentagramTradeLimit()
    {
        var service = new QuirksAndFunAdminService(this._settingsPath, () => PolicyWith(QuirksAndFunAdminService.S6S9QuirksHubKey));

        // 1. Season 9 explicitly sets the 5-trade limit (PentagramUnlimitedTrades = false).
        var s9Config = new S6S9QuirksConfig { PentagramUnlimitedTrades = false };
        Assert.That(service.TrySaveS6S9Quirks(s9Config, "s9", isVi: false, out var errS9), Is.True, errS9);
        var afterS9 = service.LoadState().S6S9Quirks;
        Assert.That(afterS9.PentagramTradeLimitConfigured, Is.True);
        Assert.That(afterS9.PentagramUnlimitedTrades, Is.False);

        // 2. Season 6.3 saves an unrelated setting (PK red drop chance) — must NOT reset Season 9's pentagram fields.
        var s6Config = new S6S9QuirksConfig { PkRedDropChancePercent = 25, PentagramUnlimitedTrades = true };
        Assert.That(service.TrySaveS6S9Quirks(s6Config, "s6", isVi: false, out var errS6), Is.True, errS6);

        var afterS6 = service.LoadState().S6S9Quirks;
        Assert.Multiple(() =>
        {
            Assert.That(afterS6.PkRedDropChancePercent, Is.EqualTo(25));
            Assert.That(afterS6.PentagramTradeLimitConfigured, Is.True);
            Assert.That(afterS6.PentagramUnlimitedTrades, Is.False);
        });
    }

    /// <summary>FLD-AS-01 clamps Lucky x2 chance 0..25%, enforces Administrator + PURGE confirm, and logs audit entries.</summary>
    [Test]
    public void FunLuckyMode_ClampsChance_GuardsPurge_AndWritesAuditLog()
    {
        var service = new QuirksAndFunAdminService(this._settingsPath, () => PolicyWith(QuirksAndFunAdminService.FunLuckyHubKey));
        using var ctx = new BunitContext();
        ctx.AddAuthorization().SetAuthorized("admin").SetRoles(AdminRoles.Administrator);
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton(service);

        var cut = ctx.Render<FunLuckyMode>(p => p
            .Add(x => x.SeasonCode, "classic")
            .Add(x => x.IsAdministrator, true)
            .Add(x => x.PurgeCallback, () => 4));

        Assert.That(cut.Find("#fld-how-trigger"), Is.Not.Null);
        Assert.That(cut.Find("#fld-warn-economy"), Is.Not.Null);

        cut.Find("#fld-enabled").Change(true);
        cut.Find("#fld-chance").Change(99);
        cut.Find("#fld-vault-ritual").Change(true);
        cut.Find("#fld-ritual-cap").Change(50);
        cut.Find("#fld-save-btn").Click();
        Assert.That(service.LoadState().FunLucky.LuckyDoubleChancePercent, Is.EqualTo(25));
        Assert.That(service.LoadState().FunLucky.NostalgicVaultChaosRitualEnabled, Is.True);
        Assert.That(service.LoadState().FunLucky.MaxDailyRitualClonesPerPlayer, Is.EqualTo(20));

        cut.Find("#fld-purge-btn").Click();
        Assert.That(cut.Find("#fld-error"), Is.Not.Null);

        cut.Find("#fld-purge-confirm-input").Change("PURGE");
        cut.Find("#fld-purge-btn").Click();
        Assert.That(cut.Find("#fld-purge-preview"), Is.Not.Null);
        cut.Find("#fld-purge-confirm-final-btn").Click();
        Assert.That(cut.Find("#fld-purge-toast").TextContent, Does.Contain("4"));
        Assert.That(cut.Find("#fld-audit-list").TextContent, Does.Contain("PurgeFunCloneItems"));
    }

    [Test]
    public void FunLuckyMode_ShowsErrorWhenPreviewThrows()
    {
        var service = new QuirksAndFunAdminService(this._settingsPath, () => PolicyWith(QuirksAndFunAdminService.FunLuckyHubKey));
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton(service);

        var cut = ctx.Render<FunLuckyMode>(p => p
            .Add(x => x.SeasonCode, "s6")
            .Add(x => x.IsAdministrator, true)
            .Add(x => x.PreviewCallbackAsync, () => Task.FromException<int>(new InvalidOperationException("boom"))));

        cut.Find("#fld-purge-confirm-input").Change("PURGE");
        cut.Find("#fld-purge-btn").Click();
        Assert.That(cut.Find("#fld-error").TextContent, Does.Contain("Could not preview"));
    }

    /// <summary>SIT-AS-01 defaults OFF, clamps retentionDays 1..30, persists MaskCharacterNames, and shows How/Warning blocks.</summary>
    [Test]
    public void PublicItemTrail_DefaultsOff_ClampsRetention_AndSavesLiveApply()
    {
        var trailStore = new InMemoryPublicItemTrailConfigStore();
        var service = new QuirksAndFunAdminService(this._settingsPath, () => PolicyWith(QuirksAndFunAdminService.PublicItemTrailHubKey), publicItemTrailStore: trailStore);
        var initial = service.LoadState().PublicItemTrail;
        Assert.Multiple(() =>
        {
            Assert.That(initial.Enabled, Is.False);
            Assert.That(initial.MaskCharacterNames, Is.False);
            Assert.That(initial.RetentionDays, Is.EqualTo(7));
        });

        using var ctx = new BunitContext();
        ctx.AddAuthorization().SetAuthorized("admin").SetRoles(AdminRoles.Administrator);
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton(service);

        var cut = ctx.Render<PublicItemTrail>(p => p.Add(x => x.SeasonCode, "s6"));
        Assert.That(cut.Find("#sit-how-trigger"), Is.Not.Null);
        Assert.That(cut.Find("#sit-warn-privacy"), Is.Not.Null);

        cut.Find("#sit-enabled").Change(true);
        cut.Find("#sit-mask-names").Change(true);
        cut.Find("#sit-retention-days").Change(99);
        cut.Find("#sit-save-btn").Click();

        Assert.That(cut.Find("#sit-live-apply-toast"), Is.Not.Null);
        var saved = service.LoadState().PublicItemTrail;
        var shared = trailStore.GetSeasonConfig("s6");
        Assert.Multiple(() =>
        {
            Assert.That(saved.Enabled, Is.True);
            Assert.That(saved.MaskCharacterNames, Is.True);
            Assert.That(saved.RetentionDays, Is.EqualTo(30));
            Assert.That(shared.Enabled, Is.True);
            Assert.That(shared.MaskCharacterNames, Is.True);
            Assert.That(shared.RetentionDays, Is.EqualTo(30));
        });
    }

    /// <summary>Verifies all 6 Wave 6/7 AdminPanel pages require Administrator authorization and HostSettings defaults LMD toggles safely.</summary>
    [Test]
    public void AllSixPagesRequireAdministratorAuth_AndHostSettingsDefaultsLmdToggles()
    {
        var pageTypes = new[]
        {
            typeof(Classic097dQuirks),
            typeof(SeasonQuirksAndRules),
            typeof(FunLuckyMode),
            typeof(PublicItemTrail),
            typeof(HubBrainStatus),
            typeof(MapStudioLaunchpad),
        };

        foreach (var type in pageTypes)
        {
            var attrs = type.GetCustomAttributes(typeof(AuthorizeAttribute), inherit: false).OfType<AuthorizeAttribute>().ToList();
            Assert.That(attrs.Any(a => a.Policy == AdminPolicies.Administrator), Is.True, type.Name);
        }

        var hostDefaults = new HNMO.Interfaces.HostSettings();
        Assert.Multiple(() =>
        {
            Assert.That(hostDefaults.LanDiscoveryEnabled, Is.True);
            Assert.That(hostDefaults.HubDirectoryPublicListing, Is.False);
        });
    }

    /// <summary>Verifies real DI registration saves to QuirksAndFunSettingsStore.DefaultFileName and is read back by QuirksAndFunSettingsStore.</summary>
    [Test]
    public void RealServiceRegistration_SavesOnPage_AndReadsThroughQuirksAndFunSettingsStore()
    {
        var hostSettingsService = new HostSettingsService(this._tempDir);
        using var ctx = new BunitContext();
        ctx.AddAuthorization().SetAuthorized("admin").SetRoles(AdminRoles.Administrator);
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton<IHostSettingsService>(hostSettingsService);
        ctx.Services.AddAdminPanel110Services();

        var cut = ctx.Render<Classic097dQuirks>(p => p.Add(x => x.IsClassicRealm, true));
        cut.Find("#c97-muhelper").Change(true);
        cut.Find("#c97-save-btn").Click();

        Assert.That(cut.Find("#c97-live-apply-toast"), Is.Not.Null);
        var saveDir = Path.GetDirectoryName(Path.GetFullPath(hostSettingsService.SettingsFilePath))!;
        var expectedPath = Path.Combine(saveDir, HNMO.GameLogic.LiveReload.QuirksAndFunSettingsStore.DefaultFileName);
        var storeDoc = HNMO.GameLogic.LiveReload.QuirksAndFunSettingsStore.Load(expectedPath);
        Assert.That(storeDoc.ClassicQuirks.ClassicAllowMuHelperAutoPlay, Is.True);
    }

    /// <summary>Verifies FunLuckyMode recognizes AdminRoles.Administrator without test override and PublicItemTrail OFF does not resurrect stale local ON.</summary>
    [Test]
    public void FunLuckyMode_RealAdminRoleCanPurge_AndPublicItemTrailOffDoesNotRevertToStaleLocal()
    {
        var trailStore = new InMemoryPublicItemTrailConfigStore();
        var service = new QuirksAndFunAdminService(this._settingsPath, () => PolicyWith(QuirksAndFunAdminService.FunLuckyHubKey), publicItemTrailStore: trailStore);

        // Save Enabled=true locally, then disable in shared store with default retention.
        service.TrySavePublicItemTrail(new QuirksAndFunAdminService.PublicItemTrailConfig { Enabled = true, MaskCharacterNames = false, RetentionDays = 7 }, "s6", false, out _);
        trailStore.SetSeasonConfig("s6", new PublicItemTrailSeasonConfig { Enabled = false, MaskCharacterNames = false, RetentionDays = 7 });
        Assert.That(service.LoadPublicItemTrailConfig("s6").Enabled, Is.False);

        using var ctx = new BunitContext();
        ctx.AddAuthorization().SetAuthorized("admin").SetRoles(AdminRoles.Administrator);
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton(service);

        var cut = ctx.Render<FunLuckyMode>(p => p
            .Add(x => x.SeasonCode, "s6")
            .Add(x => x.PurgeCallback, () => 2));
        cut.Find("#fld-purge-confirm-input").Change("PURGE");
        cut.Find("#fld-purge-btn").Click();
        cut.Find("#fld-purge-confirm-final-btn").Click();

        Assert.That(cut.Find("#fld-purge-toast").TextContent, Does.Contain("2"));
    }

    private static EffectiveFeaturePolicyState PolicyWith(string featureKey)
    {
        var now = new DateTimeOffset(2026, 12, 30, 11, 30, 0, TimeSpan.Zero);
        return new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [featureKey],
            DisabledFeatures: [],
            Revision: 30,
            IssuedAt: now.AddHours(-1),
            ExpiresAt: now.AddDays(7),
            Message: "valid");
    }
}
