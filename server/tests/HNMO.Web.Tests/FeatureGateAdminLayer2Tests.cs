// <copyright file="FeatureGateAdminLayer2Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Network.Analyzer;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;
using HNMO.PlugIns;
using HNMO.Security.Core;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
using HNMO.Web.Tests.NetworkAnalyzer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using Moq;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// AdminPanel Layer 2 tests covering <see cref="HubFeaturePolicyAdapter"/>, <see cref="AdminNavAccess"/>,
/// <see cref="NavMenu"/>, <see cref="MainLayout"/> route guard, <see cref="AdminAccessRequirementHandler"/>
/// owner vs delegated access when <c>rbac-audit</c> is off, <see cref="PlugInSettings"/>, <see cref="TestToolsService"/>,
/// <see cref="AdminOperationExecutor"/>, <see cref="RequiresHubFeatureAttribute"/>, and <see cref="GameNameController"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class FeatureGateAdminLayer2Tests
{
    private string? _savedStateFile;
    private string _savedMachineId = string.Empty;
    private string _savedLegacyMachineId = string.Empty;
    private string? _savedHubEnv;
    private bool _previousTestTools;
    private bool _previousHostingEmbedded;
    private CultureInfo? _previousCulture;
    private string? _tempDir;
    private string _pauseStateFile = string.Empty;

    /// <summary>Captures static Hub &amp; AdminPanel environment state into temporary storage.</summary>
    [SetUp]
    public void SetUp()
    {
        this._savedStateFile = DeveloperHub.StateFile;
        this._savedMachineId = DeveloperHub.MachineId;
        this._savedLegacyMachineId = DeveloperHub.LegacyMachineId;
        this._savedHubEnv = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        this._previousTestTools = AdminPanelEnvironment.AreTestToolsAvailable;
        this._previousHostingEmbedded = AdminPanelEnvironment.IsHostingEmbedded;
        this._previousCulture = CultureInfo.CurrentUICulture;

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        DeveloperHub.ResetMemoryState();
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-fg-web-l2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
        DeveloperHub.StateFile = Path.Combine(this._tempDir, "developer-hub.json");
        DeveloperHub.MachineId = "mach-web-layer2";
        DeveloperHub.LegacyMachineId = string.Empty;
        this._pauseStateFile = Path.Combine(this._tempDir, HnmoStateStore.StateFileName);
        HubFeatureGate.HostPauseStatePathOverrideForTests = this._pauseStateFile;
    }

    /// <summary>Restores static state and removes temp files.</summary>
    [TearDown]
    public void TearDown()
    {
        HubFeatureGate.HostPauseStatePathOverrideForTests = null;
        AdminPanelEnvironment.AreTestToolsAvailable = this._previousTestTools;
        AdminPanelEnvironment.IsHostingEmbedded = this._previousHostingEmbedded;
        if (this._previousCulture is not null)
        {
            CultureInfo.CurrentUICulture = this._previousCulture;
        }

        TestAccountRegistry.RegistryPathForTests = null;
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(null);
        DeveloperHub.ResetMemoryState();
        DeveloperHub.StateFile = this._savedStateFile;
        DeveloperHub.MachineId = this._savedMachineId;
        DeveloperHub.LegacyMachineId = this._savedLegacyMachineId;
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, this._savedHubEnv);

        if (this._tempDir is { Length: > 0 } dir && Directory.Exists(dir))
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// Verifies <see cref="HubFeaturePolicyAdapter.Read"/> trusts verified <see cref="DeveloperHub.EvaluateFeaturePolicy"/>
    /// over spoofed <c>packagesJson</c>, canonicalizes <c>boss-alerts</c>, cascades kills on multi-feature add-ons,
    /// and updates runtime gate notifications on <see cref="HubFeaturePolicyAdapter.SaveHostPauses"/>.
    /// </summary>
    [Test]
    public void HubFeaturePolicyAdapter_VerifiedPolicyWinsOverSpoofedJson_AndMultiFeatureAddonCascades()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var now = DateTimeOffset.UtcNow;

        ApplySignedPolicy(
            priv,
            revision: 1,
            issuedAt: now.AddMinutes(-1),
            expiresAt: now.AddDays(13),
            enforceFeatureGates: true,
            globalDisable: ["ultimate-autoplay:boss-alerts"],
            enabledFeatures: ["payments-vip:bank-topups"],
            disabledFeatures: ["payments-vip:vip"]);

        var spoofedPackagesJson = JsonSerializer.Serialize(new
        {
            enforceFeatureGates = false,
            globalDisable = Array.Empty<string>(),
            disabledFeatures = Array.Empty<string>(),
            enabledFeatures = new[] { "payments-vip:vip" },
            packages = new object[]
            {
                new
                {
                    id = "addon-bundle",
                    kind = "addon",
                    addon = "feature",
                    features = new[] { "payments-vip:bank-topups", "payments-vip:vip" },
                },
                new
                {
                    id = "addon-bank-only",
                    kind = "addon",
                    addon = "feature",
                    features = new[] { "payments-vip:bank-topups" },
                },
            },
        });

        var snapshot = HubFeaturePolicyAdapter.Read(spoofedPackagesJson, this._pauseStateFile);
        Assert.That(snapshot.EnforceFeatureGates, Is.True, "Verified EvaluateFeaturePolicy must win over spoofed packagesJson.");
        Assert.That(snapshot.HubGlobalDisable, Does.Contain("ultimate-autoplay:boss-focus"));
        Assert.That(snapshot.HubHostDisabledFeatures, Does.Contain("payments-vip:vip"));

        var bundlePkg = new HubLicencePackage("addon-bundle", "addon", "Bundle", "Bundle", string.Empty, string.Empty, 0, 0, ["s6"], "month", 30, new Dictionary<string, long> { ["usd"] = 1000 }, false, 1, "feature", Features: ["payments-vip:bank-topups", "payments-vip:vip"]);
        var bankPkg = new HubLicencePackage("addon-bank-only", "addon", "Bank", "Bank", string.Empty, string.Empty, 0, 0, ["s6"], "month", 30, new Dictionary<string, long> { ["usd"] = 500 }, false, 2, "feature", Features: ["payments-vip:bank-topups"]);

        Assert.That(snapshot.ShouldShowAddon(bundlePkg), Is.False, "Multi-feature add-on must hide if any included feature is killed.");
        Assert.That(snapshot.ShouldShowAddon(bankPkg), Is.True, "Add-on whose features remain unkilled stays visible when enforceFeatureGates=true.");

        var changedCount = 0;
        void OnChanged(object? sender, EventArgs args) => changedCount++;
        HubFeatureGate.Default.FeatureAvailabilityChanged += OnChanged;
        try
        {
            var saved = HubFeaturePolicyAdapter.SaveHostPauses(this._pauseStateFile, ["ultimate-autoplay:boss-alerts", "studio-content:npcs"]);
            Assert.That(saved.PauseFeatures, Is.EquivalentTo(new[] { "ultimate-autoplay:boss-focus", "studio-content:npcs" }));
            Assert.That(changedCount, Is.EqualTo(1));
            Assert.That(HubFeatureGate.Default.IsFeatureAllowed("studio-content:npcs"), Is.False);
        }
        finally
        {
            HubFeatureGate.Default.FeatureAvailabilityChanged -= OnChanged;
        }
    }

    /// <summary>
    /// Verifies <see cref="AdminNavAccess"/>, <see cref="NavMenu"/>, and <see cref="MainLayout"/> hide/guard gated
    /// routes while always keeping <c>/</c>, <c>/server-plan</c>, and <c>/account/security</c> open even when <c>rbac-audit</c> is off.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task NavMenu_SearchAccess_And_MainLayout_GateFeaturesWhilePreservingCoreAndRecoveryRoutesAsync()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var now = DateTimeOffset.UtcNow;

        ApplySignedPolicy(
            priv,
            revision: 1,
            issuedAt: now.AddMinutes(-1),
            expiresAt: now.AddDays(13),
            enforceFeatureGates: false,
            disabledFeatures: ["enterprise-security:rbac-audit", "payments-vip:vip", "ultimate-autoplay:plug-in"]);

        var adminPolicies = new HashSet<string>(StringComparer.Ordinal)
        {
            AdminPolicies.Administrator, AdminPolicies.Operator, AdminPolicies.CashShop, AdminPolicies.Viewer,
        };

        Assert.That(AdminNavAccess.CanOpen("vip", adminPolicies), Is.False);
        Assert.That(AdminNavAccess.CanOpen("users", adminPolicies), Is.False);
        Assert.That(AdminNavAccess.CanOpen("team", adminPolicies), Is.False);
        Assert.That(AdminNavAccess.CanOpen("api-keys", adminPolicies), Is.False);
        Assert.That(AdminNavAccess.CanOpen("audit", adminPolicies), Is.False);
        Assert.That(AdminNavAccess.CanOpenUrl("accounts/alice/cash-shop?x=1", adminPolicies), Is.True);
        Assert.That(AdminNavAccess.CanOpen("ultimate-autoplay", adminPolicies), Is.False);
        Assert.That(AdminNavAccess.CanOpen("autoplay", adminPolicies), Is.True, "Autoplay config stays open while parent ultimate-autoplay isn't killed.");

        // Parameterized sub-routes & studio/security routes close when their sub-features turn off:
        var isolatedGate = new HubFeatureGate(
            () => new EffectiveFeaturePolicyState(
                FeaturePolicyStatus.Valid,
                true,
                false,
                [],
                [],
                ["payments-vip:cashshop", "studio-content:world-editor", "studio-content:npcs", "enterprise-security:multi-world"],
                9,
                now.AddMinutes(-1),
                now.AddDays(13),
                string.Empty),
            () => null,
            subscribeToDeveloperHub: false);
        Assert.That(AdminNavAccess.CanOpenUrl("accounts/alice/cash-shop?x=1", adminPolicies, isolatedGate), Is.False);
        Assert.That(AdminNavAccess.CanOpenUrl("world-editor/" + Guid.Empty, adminPolicies, isolatedGate), Is.False);
        Assert.That(AdminNavAccess.CanOpenUrl("merchants/legacy", adminPolicies, isolatedGate), Is.False);
        Assert.That(AdminNavAccess.CanOpen("worlds", adminPolicies, isolatedGate), Is.False);

        // Always open when rbac-audit is off:
        Assert.That(AdminNavAccess.CanOpen(string.Empty, adminPolicies), Is.True);
        Assert.That(AdminNavAccess.CanOpen("server-plan", adminPolicies), Is.True);
        Assert.That(AdminNavAccess.CanOpen("licence", adminPolicies), Is.True);
        Assert.That(AdminNavAccess.CanOpen("account/security", adminPolicies), Is.True);
        Assert.That(AdminNavAccess.CanOpen("host-profile", adminPolicies), Is.True);

        // Search filtering via AdminNavCatalog.Search respects feature gates:
        var vipSearch = AdminNavCatalog.Search("vip", 10, e => AdminNavAccess.IsVisible(e, adminPolicies, true, HNMO.Interfaces.HnmoSeasonInstance.SeasonSix));
        Assert.That(vipSearch.Any(e => e.Route == "vip"), Is.False);

        // NavMenu renders core items and hides gated items, then updates live when un-killed:
        AdminPanelEnvironment.IsHostingEmbedded = true;
        using var navCtx = CreateNavMenuContext();
        var menu = navCtx.Render<NavMenu>();
        menu.WaitForState(() => menu.FindAll("#nav-group-players").Count == 1, TimeSpan.FromSeconds(10));
        await menu.Find("#nav-group-payments-vip").ClickAsync().ConfigureAwait(false);
        await menu.Find("#nav-group-team-access").ClickAsync().ConfigureAwait(false);
        Assert.That(menu.FindAll("a[href='vip']"), Is.Empty);
        Assert.That(menu.FindAll("a[href='users']"), Is.Empty);
        Assert.That(menu.FindAll("a[href='server-plan']"), Has.Count.EqualTo(1));
        Assert.That(menu.FindAll("a[href='account/security']"), Has.Count.EqualTo(1));

        // MainLayout blocks /vip with inline EN/VI guard linking to server-plan, while /account/security & /server-plan render @Body.
        var persistence = new InMemoryPersistenceContextProvider();
        using var layoutCtx = CreateLayoutContext(persistence);
        var nav = layoutCtx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("/vip");
        var vipLayout = layoutCtx.Render<MainLayout>(p => p.Add(x => x.Body, builder =>
        {
            builder.OpenElement(0, "div");
            builder.AddAttribute(1, "id", "protected-body");
            builder.AddContent(2, "SECRET_VIP_BODY");
            builder.CloseElement();
        }));
        Assert.That(vipLayout.FindAll("#feature-gate-route-guard"), Has.Count.EqualTo(1));
        Assert.That(vipLayout.FindAll("#protected-body"), Is.Empty);
        Assert.That(vipLayout.Find("#feature-gate-route-guard a[href='server-plan']"), Is.Not.Null);

        nav.NavigateTo("/account/security");
        var securityLayout = layoutCtx.Render<MainLayout>(p => p.Add(x => x.Body, builder =>
        {
            builder.OpenElement(0, "div");
            builder.AddAttribute(1, "id", "security-body");
            builder.AddContent(2, "2FA_BODY");
            builder.CloseElement();
        }));
        Assert.That(securityLayout.FindAll("#feature-gate-route-guard"), Is.Empty);
        Assert.That(securityLayout.FindAll("#security-body"), Has.Count.EqualTo(1));

        nav.NavigateTo("/server-plan");
        var planLayout = layoutCtx.Render<MainLayout>(p => p.Add(x => x.Body, builder =>
        {
            builder.OpenElement(0, "div");
            builder.AddAttribute(1, "id", "plan-body");
            builder.AddContent(2, "PLAN_BODY");
            builder.CloseElement();
        }));
        Assert.That(planLayout.FindAll("#feature-gate-route-guard"), Is.Empty);
        Assert.That(planLayout.FindAll("#plan-body"), Has.Count.EqualTo(1));

        await Task.CompletedTask;
    }

    /// <summary>Verifies <see cref="AdminAccessRequirementHandler"/> keeps owner <c>Administrator</c> login working when <c>rbac-audit</c> is off while blocking custom delegated permission claims.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task AdminAccessRequirementHandler_WhenRbacAuditOff_KeepsOwnerAdmin_RejectsDelegatedClaimsAsync()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var now = DateTimeOffset.UtcNow;

        var bootstrap = new BootstrapAdminUserProvider(
            Options.Create(new AdminPanelAuthOptions()),
            new PasswordHasher<AdminUser>(),
            new AdminUserSecretProtector(new EphemeralDataProtectionProvider(), NullLogger<AdminUserSecretProtector>.Instance),
            NullLogger<BootstrapAdminUserProvider>.Instance);
        var handler = new AdminAccessRequirementHandler(new AdminUserAvailabilityService(new InMemoryAdminUserRepository(), bootstrap), auditSettings: null);
        var owner = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "owner"), new Claim(ClaimTypes.Role, AdminRoles.Administrator)], "Cookies"));
        var delegatedClaims = AdminPermissionRegistry.CreatePermissionClaims(new Dictionary<string, AdminPermissionLevel>
        {
            [AdminPermissionRegistry.Players] = AdminPermissionLevel.Change,
        }).Prepend(new Claim(ClaimTypes.Name, "staff"));
        var delegated = new ClaimsPrincipal(new ClaimsIdentity(delegatedClaims, "Cookies"));

        // rbac-audit off:
        ApplySignedPolicy(priv, revision: 1, issuedAt: now.AddMinutes(-1), expiresAt: now.AddDays(13), enforceFeatureGates: false, disabledFeatures: ["enterprise-security:rbac-audit"]);

        var ownerCtx = new AuthorizationHandlerContext([new AdminAccessRequirement(AdminRoles.Operator)], owner, null);
        await handler.HandleAsync(ownerCtx).ConfigureAwait(false);
        Assert.That(ownerCtx.HasSucceeded, Is.True, "Owner Administrator must always keep access when rbac-audit is off.");

        var delegatedBlockedCtx = new AuthorizationHandlerContext([new AdminAccessRequirement(AdminRoles.Operator)], delegated, null);
        await handler.HandleAsync(delegatedBlockedCtx).ConfigureAwait(false);
        Assert.That(delegatedBlockedCtx.HasSucceeded, Is.False, "Custom delegated RBAC claims must fail when rbac-audit is off.");

        // rbac-audit restored:
        ApplySignedPolicy(priv, revision: 2, issuedAt: now, expiresAt: now.AddDays(13), enforceFeatureGates: false);
        var delegatedAllowedCtx = new AuthorizationHandlerContext([new AdminAccessRequirement(AdminRoles.Operator)], delegated, null);
        await handler.HandleAsync(delegatedAllowedCtx).ConfigureAwait(false);
        Assert.That(delegatedAllowedCtx.HasSucceeded, Is.True);
    }

    /// <summary>Verifies <see cref="PlugInSettings.ReadActiveAsync"/> suppresses gated plugins while keeping <see cref="PlugInSettings.ReadStoredAsync"/> raw and leaving <see cref="WebsitePlugIn"/> ungated.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task PlugInSettings_ReadActiveRespectsGate_WhileReadStoredRemainsRawAsync()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var now = DateTimeOffset.UtcNow;

        var persistence = new InMemoryPersistenceContextProvider();
        using (var ctx = persistence.CreateNewContext())
        {
            var gameConfig = ctx.CreateNew<BasicModel.GameConfiguration>();
            var vip = ctx.CreateNew<BasicModel.PlugInConfiguration>();
            vip.TypeId = typeof(VipPlugIn).GUID;
            vip.IsActive = true;
            vip.CustomConfiguration = JsonSerializer.Serialize(new VipConfiguration());
            gameConfig.PlugInConfigurations.Add(vip);

            var web = ctx.CreateNew<BasicModel.PlugInConfiguration>();
            web.TypeId = typeof(WebsitePlugIn).GUID;
            web.IsActive = true;
            web.CustomConfiguration = JsonSerializer.Serialize(new WebsiteConfiguration());
            gameConfig.PlugInConfigurations.Add(web);
            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        ApplySignedPolicy(
            priv,
            revision: 1,
            issuedAt: now.AddMinutes(-1),
            expiresAt: now.AddDays(13),
            enforceFeatureGates: false,
            disabledFeatures: ["payments-vip:vip", "whitelabel-classic:whitelabel-client"]);

        Assert.That(await PlugInSettings.ReadActiveAsync<VipConfiguration>(persistence, typeof(VipPlugIn), CancellationToken.None).ConfigureAwait(false), Is.Null);
        var stored = await PlugInSettings.ReadStoredAsync<VipConfiguration>(persistence, typeof(VipPlugIn), CancellationToken.None).ConfigureAwait(false);
        Assert.That(stored.Exists, Is.True);
        Assert.That(stored.IsActive, Is.True, "ReadStoredAsync must stay raw so persisted config rows remain editable.");
        Assert.That(await PlugInSettings.ReadActiveAsync<WebsiteConfiguration>(persistence, typeof(WebsitePlugIn), CancellationToken.None).ConfigureAwait(false), Is.Not.Null, "WebsitePlugIn is not gated by whitelabel-client.");
    }

    /// <summary>Verifies <see cref="TestToolsService"/> rejects usage when <c>scale-bots:test-bots</c> turns off and stops running simulated bots live.</summary>
    [Test]
    public void TestToolsService_GatedOnTestBots_AndStopsBotsLiveOnRevoke()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var now = DateTimeOffset.UtcNow;

        AdminPanelEnvironment.AreTestToolsAvailable = true;
        var registry = Path.Combine(this._tempDir!, "test-reg.json");
        TestAccountRegistry.RegistryPathForTests = () => registry;
        using var service = new TestToolsService(new InMemoryPersistenceContextProvider(), new GameConfiguration(), registry);

        Assert.That(service.StartBots(5, [0], TestBotBehaviour.Wander, startBackgroundTimer: false), Is.EqualTo(5));
        Assert.That(service.ActiveBotCount, Is.EqualTo(5));

        ApplySignedPolicy(priv, revision: 1, issuedAt: now.AddMinutes(-1), expiresAt: now.AddDays(13), enforceFeatureGates: false, disabledFeatures: ["scale-bots:test-bots"]);

        Assert.That(service.ActiveBotCount, Is.EqualTo(0), "Active test bots must stop live when scale-bots:test-bots is disabled.");
        Assert.Catch<InvalidOperationException>(() => service.StartBots(2, [0], TestBotBehaviour.Idle, startBackgroundTimer: false));
        Assert.CatchAsync<InvalidOperationException>(() => service.CreateTestAccountsAsync("qa", 1, TestAccountPreset.Lv1Empty));
    }

    /// <summary>Verifies <see cref="AdminOperationExecutor"/> blocks feature-gated operations while preserving <c>world_ensure_default</c>.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task AdminOperationExecutor_EnforcesFeatureGate_AndSparesWorldEnsureDefaultAsync()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var now = DateTimeOffset.UtcNow;

        ApplySignedPolicy(
            priv,
            revision: 1,
            issuedAt: now.AddMinutes(-1),
            expiresAt: now.AddDays(13),
            enforceFeatureGates: false,
            disabledFeatures: ["enterprise-security:multi-world", "payments-vip:vip"]);

        var caller = new Mock<IAdminOperationContext>();
        caller.Setup(c => c.GetActorAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AdminActor("host", "admin", "panel", [AdminRoles.Administrator]));
        var audit = new InMemoryAdminAuditRepository();
        var executor = new AdminOperationExecutor(caller.Object, audit, new AdminWriteSettings { ReadOnly = false }, NullLogger<AdminOperationExecutor>.Instance, new AdminAuditSettings());

        var ex = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await executor.ExecuteAsync(AdminRoles.Administrator, "world_upsert", new { }, _ => ValueTask.FromResult(1), CancellationToken.None).ConfigureAwait(false));
        Assert.That(ex!.Kind, Is.EqualTo(AdminOperationErrorKind.Forbidden));

        Assert.ThrowsAsync<AdminOperationException>(async () =>
            await executor.ExecuteAsync(AdminRoles.Administrator, "vip_grant", new { }, _ => ValueTask.FromResult(1), CancellationToken.None).ConfigureAwait(false));

        var ensured = await executor.ExecuteAsync(AdminRoles.Administrator, "world_ensure_default", new { }, _ => ValueTask.FromResult(42), CancellationToken.None).ConfigureAwait(false);
        Assert.That(ensured, Is.EqualTo(42));
    }

    /// <summary>Verifies <see cref="RequiresHubFeatureAttribute"/> on controllers and live branding fallback on <see cref="GameNameController"/>.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task Controllers_EnforceRequiresHubFeature_And_GameNameBypassesCacheWhenDisabledAsync()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var now = DateTimeOffset.UtcNow;

        // Verify attribute wiring across all 8 non-overlapping controllers:
        AssertControllerFeature(typeof(TopUpController), "payments-vip:bank-topups", allowDisabledGet: true);
        AssertControllerFeature(typeof(WebsiteArenaController), "studio-content:arena", allowDisabledGet: true);
        AssertControllerFeature(typeof(WebsiteCatchupController), "studio-content:rules-balance", allowDisabledGet: true);
        AssertControllerFeature(typeof(WebsiteItemsController), "studio-content:item-defs", allowDisabledGet: true);
        AssertControllerFeature(typeof(WebsiteLeftoversController), "studio-content:rules-balance", allowDisabledGet: true);
        AssertControllerFeature(typeof(WebsiteMountsController), "studio-content:mounts", allowDisabledGet: true);
        AssertControllerFeature(typeof(WebsiteSeasonPlanController), "studio-content:rules-balance", allowDisabledGet: true);
        AssertControllerFeature(typeof(WorldEditorController), "studio-content:world-editor", allowDisabledGet: false);

        // Verify filter execution behavior for GET degraded JSON vs POST 403 feature-disabled:
        ApplySignedPolicy(
            priv,
            revision: 1,
            issuedAt: now.AddMinutes(-1),
            expiresAt: now.AddDays(13),
            enforceFeatureGates: false,
            disabledFeatures: ["payments-vip:bank-topups", "studio-content:world-editor", "whitelabel-classic:whitelabel-client"]);

        var getAttr = new RequiresHubFeatureAttribute("payments-vip:bank-topups", allowDisabledJsonOnAnonymousGet: true);
        var getHttp = new DefaultHttpContext();
        getHttp.Request.Method = HttpMethods.Get;
        var getCtx = new ActionExecutingContext(new ActionContext(getHttp, new Microsoft.AspNetCore.Routing.RouteData(), new ActionDescriptor()), [], new Dictionary<string, object?>(), new object());
        await getAttr.OnActionExecutionAsync(getCtx, () => throw new InvalidOperationException("Should not execute.")).ConfigureAwait(false);
        Assert.That(getCtx.Result, Is.InstanceOf<JsonResult>());
        using (var anonDoc = JsonDocument.Parse(JsonSerializer.Serialize(((JsonResult)getCtx.Result!).Value)))
        {
            Assert.That(anonDoc.RootElement.GetProperty("v").GetInt32(), Is.EqualTo(1));
            Assert.That(anonDoc.RootElement.GetProperty("enabled").GetBoolean(), Is.False);
            Assert.That(anonDoc.RootElement.GetProperty("feature").GetString(), Is.EqualTo("payments-vip:bank-topups"));
        }

        var postCtxHttp = new DefaultHttpContext();
        postCtxHttp.Request.Method = HttpMethods.Post;
        var postCtx = new ActionExecutingContext(new ActionContext(postCtxHttp, new Microsoft.AspNetCore.Routing.RouteData(), new ActionDescriptor()), [], new Dictionary<string, object?>(), new object());
        var adminAttr = new RequiresHubFeatureAttribute("studio-content:world-editor");
        await adminAttr.OnActionExecutionAsync(postCtx, () => throw new InvalidOperationException("Should not execute.")).ConfigureAwait(false);
        Assert.That(postCtx.Result, Is.InstanceOf<ObjectResult>());
        Assert.That(((ObjectResult)postCtx.Result!).StatusCode, Is.EqualTo((int)HttpStatusCode.Forbidden));

        // GameNameController falls back immediately to default name & empty links even if DB has custom branding:
        var persistence = new InMemoryPersistenceContextProvider();
        using (var setup = persistence.CreateNewContext())
        {
            var gameConfig = setup.CreateNew<BasicModel.GameConfiguration>();
            var cfg = setup.CreateNew<BasicModel.PlugInConfiguration>();
            cfg.TypeId = typeof(GameNamePlugIn).GUID;
            cfg.IsActive = true;
            cfg.CustomConfiguration = JsonSerializer.Serialize(new GameNameConfiguration
            {
                Name = "Custom MU",
                ZaloLink = "https://zalo.me/test",
                DiscordLink = "https://discord.gg/test",
                FacebookLink = "https://facebook.com/test",
            });
            gameConfig.PlugInConfigurations.Add(cfg);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var controller = new GameNameController(persistence)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        var result = await controller.GetGameNameAsync().ConfigureAwait(false) as JsonResult;
        Assert.That(result, Is.Not.Null);
        var json = JsonSerializer.Serialize(result!.Value);
        using var doc = JsonDocument.Parse(json);
        Assert.That(doc.RootElement.GetProperty("name").GetString(), Is.EqualTo(GameNameConfiguration.DefaultName));
        Assert.That(doc.RootElement.GetProperty("links").GetProperty("discord").GetString(), Is.EqualTo(string.Empty));
    }

    /// <summary>
    /// Verifies Hub unreachability, corrupt/tampered/expired policy errors, full 7-group kills, and unlinked fail-open fallback
    /// never lock the Host <c>Administrator</c> out of AdminPanel authorization, navigation, <c>/</c>, <c>/server-plan</c>,
    /// <c>/account/security</c>, or core host-control routes.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task AdminPanel_NeverLocksHostOut_AcrossHubUnreachablePolicyErrorsAndFullFeatureKillAsync()
    {
        AdminPanelEnvironment.IsHostingEmbedded = true;
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example.test");
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var now = DateTimeOffset.UtcNow;

        var bootstrap = new BootstrapAdminUserProvider(
            Options.Create(new AdminPanelAuthOptions()),
            new PasswordHasher<AdminUser>(),
            new AdminUserSecretProtector(new EphemeralDataProtectionProvider(), NullLogger<AdminUserSecretProtector>.Instance),
            NullLogger<BootstrapAdminUserProvider>.Instance);
        var handler = new AdminAccessRequirementHandler(new AdminUserAvailabilityService(new InMemoryAdminUserRepository(), bootstrap), auditSettings: null);
        var owner = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "owner"), new Claim(ClaimTypes.Role, AdminRoles.Administrator)], "Cookies"));
        var delegatedClaims = AdminPermissionRegistry.CreatePermissionClaims(new Dictionary<string, AdminPermissionLevel>
        {
            [AdminPermissionRegistry.Players] = AdminPermissionLevel.Change,
        }).Prepend(new Claim(ClaimTypes.Name, "staff"));
        var delegated = new ClaimsPrincipal(new ClaimsIdentity(delegatedClaims, "Cookies"));
        var adminPolicies = new HashSet<string>(StringComparer.Ordinal)
        {
            AdminPolicies.Administrator, AdminPolicies.Operator, AdminPolicies.CashShop, AdminPolicies.Viewer,
        };
        var persistence = new InMemoryPersistenceContextProvider();

        async Task AssertHostAccessIntactAsync(string regimeLabel, bool expectRbacAllowed, bool expectVipAllowed)
        {
            foreach (var role in new string?[] { null, AdminRoles.Administrator, AdminRoles.Operator, AdminRoles.CashShop, AdminRoles.Viewer })
            {
                var ownerCtx = new AuthorizationHandlerContext([new AdminAccessRequirement(role)], owner, null);
                await handler.HandleAsync(ownerCtx).ConfigureAwait(false);
                Assert.That(ownerCtx.HasSucceeded, Is.True, $"{regimeLabel}: Host Administrator must pass role={role ?? "<any>"}.");
            }

            var delegatedCtx = new AuthorizationHandlerContext([new AdminAccessRequirement(AdminRoles.Operator)], delegated, null);
            await handler.HandleAsync(delegatedCtx).ConfigureAwait(false);
            Assert.That(delegatedCtx.HasSucceeded, Is.EqualTo(expectRbacAllowed), $"{regimeLabel}: delegated operator mismatch.");

            foreach (var recoveryRoute in new[] { "", "host", "server-plan", "licence", "account/security", "login", "access-denied", "error", "server-control", "host-settings", "seasons", "host-profile", "plugins" })
            {
                Assert.That(HubFeatureGate.Default.IsRouteAllowed(recoveryRoute), Is.True, $"{regimeLabel}: HubFeatureGate blocked '{recoveryRoute}'.");
                Assert.That(AdminNavAccess.CanOpen(recoveryRoute, adminPolicies), Is.True, $"{regimeLabel}: AdminNavAccess blocked '{recoveryRoute}'.");
            }

            Assert.That(HubFeatureGate.Default.IsRouteAllowed("vip"), Is.EqualTo(expectVipAllowed), $"{regimeLabel}: /vip route expectation mismatch.");
            Assert.That(HubFeatureGate.Default.IsRouteAllowed("bots"), Is.EqualTo(expectVipAllowed), $"{regimeLabel}: /bots route expectation mismatch.");

            using (var navCtx = CreateNavMenuContext())
            {
                var menu = navCtx.Render<NavMenu>();
                menu.WaitForState(
                    () => menu.FindAll("#nav-scope-legend").Count == 1 && menu.FindAll("#nav-group-payments-vip").Count == 1,
                    TimeSpan.FromSeconds(10));
                foreach (var gid in new[] { "connection-server", "payments-vip", "team-access" })
                {
                    if (menu.FindAll($"#nav-group-items-{gid}").Count == 0)
                    {
                        await menu.Find($"#nav-group-{gid}").ClickAsync().ConfigureAwait(false);
                        menu.WaitForState(() => menu.FindAll($"#nav-group-items-{gid}").Count == 1, TimeSpan.FromSeconds(10));
                    }
                }

                Assert.That(menu.FindAll("a[href='server-plan']"), Has.Count.EqualTo(1), $"{regimeLabel}: /server-plan missing from NavMenu.");
                Assert.That(menu.FindAll("a[href='account/security']"), Has.Count.EqualTo(1), $"{regimeLabel}: /account/security missing from NavMenu.");
                Assert.That(menu.FindAll("a[href='server-control']"), Has.Count.EqualTo(1), $"{regimeLabel}: /server-control missing from NavMenu.");
                Assert.That(menu.FindAll("a[href='host-settings']"), Has.Count.EqualTo(1), $"{regimeLabel}: /host-settings missing from NavMenu.");
                Assert.That(menu.FindAll("a[href='vip']"), Has.Count.EqualTo(expectVipAllowed ? 1 : 0), $"{regimeLabel}: /vip nav visibility mismatch.");
            }

            using var layoutCtx = CreateLayoutContext(persistence);
            var nav = layoutCtx.Services.GetRequiredService<NavigationManager>();
            foreach (var safeUrl in new[] { "/", "/server-plan", "/account/security", "/server-control", "/host-settings" })
            {
                nav.NavigateTo(safeUrl);
                var safeLayout = layoutCtx.Render<MainLayout>(p => p.Add(x => x.Body, builder =>
                {
                    builder.OpenElement(0, "div");
                    builder.AddAttribute(1, "id", "host-safe-body");
                    builder.AddContent(2, safeUrl);
                    builder.CloseElement();
                }));
                Assert.That(safeLayout.FindAll("#feature-gate-route-guard"), Is.Empty, $"{regimeLabel}: '{safeUrl}' must never show feature-gate guard.");
                Assert.That(safeLayout.Find("#host-safe-body").TextContent, Is.EqualTo(safeUrl), $"{regimeLabel}: '{safeUrl}' must render body.");
            }

            nav.NavigateTo("/vip");
            var vipLayout = layoutCtx.Render<MainLayout>(p => p.Add(x => x.Body, builder =>
            {
                builder.OpenElement(0, "div");
                builder.AddAttribute(1, "id", "vip-body");
                builder.AddContent(2, "VIP_BODY");
                builder.CloseElement();
            }));
            if (expectVipAllowed)
            {
                Assert.That(vipLayout.FindAll("#feature-gate-route-guard"), Is.Empty, $"{regimeLabel}: /vip must render when default-ON.");
                Assert.That(vipLayout.Find("#vip-body").TextContent, Is.EqualTo("VIP_BODY"));
            }
            else
            {
                Assert.That(vipLayout.FindAll("#vip-body"), Is.Empty, $"{regimeLabel}: /vip body must be blocked when killed.");
                Assert.That(vipLayout.Find("#feature-gate-route-guard a[href='server-plan']"), Is.Not.Null);
            }
        }

        // Regime 1: All 7 feature groups killed + EnforceFeatureGates=true, followed by unreachable Hub outage.
        ApplySignedPolicy(
            priv,
            revision: 100,
            issuedAt: now.AddMinutes(-5),
            expiresAt: now.AddDays(13),
            enforceFeatureGates: true,
            globalDisable: ["payments-vip", "ultimate-autoplay", "enterprise-security", "scale-bots", "studio-content", "whitelabel-classic", "auto-tunnel"]);
        using (var offlineClient = new HttpClient(new ThrowingHttpMessageHandler(() => new HttpRequestException("hub unreachable"))))
        {
            _ = await DeveloperHub.CheckForUpdateAsync("v1", client: offlineClient).ConfigureAwait(false);
        }

        Assert.That(DeveloperHub.EvaluateFeaturePolicy(now.UtcDateTime).Status, Is.EqualTo(FeaturePolicyStatus.Valid));
        await AssertHostAccessIntactAsync("Regime1_HubUnreachable_Full7GroupKill", expectRbacAllowed: false, expectVipAllowed: false).ConfigureAwait(false);

        // Regime 2: Corrupt developer-hub.json (Malformed) keeps EnforceFeatureGates=false while retaining verified kills from Regime 1, and never locks out Host AdminPanel.
        File.WriteAllText(DeveloperHub.StateFile!, "{corrupt-policy-state");
        Assert.That(DeveloperHub.EvaluateFeaturePolicy(now.UtcDateTime).Status, Is.EqualTo(FeaturePolicyStatus.Malformed));
        Assert.That(DeveloperHub.EvaluateFeaturePolicy(now.UtcDateTime).EnforceFeatureGates, Is.False);
        await AssertHostAccessIntactAsync("Regime2_MalformedPolicyFile", expectRbacAllowed: false, expectVipAllowed: false).ConfigureAwait(false);

        // Regime 3: Tampered signature (InvalidSignature) with no verified kills keeps EnforceFeatureGates=false, features open, and Host AdminPanel intact.
        DeveloperHub.ResetMemoryState();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var (otherPriv, _) = CreateEd25519KeyPair();
        var wrongKeyBytes = SignFeaturePolicy(
            otherPriv,
            DeveloperHub.MachineId,
            revision: 101,
            issuedAt: now.AddMinutes(-5),
            expiresAt: now.AddDays(13),
            enforceFeatureGates: false);
        File.WriteAllText(DeveloperHub.StateFile!, new JsonObject
        {
            ["FeaturePolicy"] = JsonNode.Parse(wrongKeyBytes),
            ["FeaturePolicyRevision"] = 101,
        }.ToJsonString());
        Assert.That(DeveloperHub.EvaluateFeaturePolicy(now.UtcDateTime).Status, Is.EqualTo(FeaturePolicyStatus.InvalidSignature));
        Assert.That(DeveloperHub.EvaluateFeaturePolicy(now.UtcDateTime).EnforceFeatureGates, Is.False);
        await AssertHostAccessIntactAsync("Regime3_InvalidSignature", expectRbacAllowed: true, expectVipAllowed: true).ConfigureAwait(false);

        // Regime 4: Expired (>14d window elapsed) gated policy (Expired) drops EnforceFeatureGates=false (no kills) and keeps Host AdminPanel intact.
        DeveloperHub.ResetMemoryState();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        if (File.Exists(DeveloperHub.StateFile!))
        {
            File.Delete(DeveloperHub.StateFile!);
        }

        var expiredIssuedAt = now.AddDays(-10);
        var expiredPolicyBytes = SignFeaturePolicy(
            priv,
            DeveloperHub.MachineId,
            revision: 102,
            issuedAt: expiredIssuedAt,
            expiresAt: now.AddDays(-1),
            enforceFeatureGates: true,
            enabledFeatures: ["enterprise-security:rbac-audit", "payments-vip:vip"]);
        DeveloperHub.RememberFolderLimits(
            new JsonObject { ["featurePolicy"] = JsonNode.Parse(expiredPolicyBytes) },
            expiredIssuedAt.UtcDateTime,
            expiredIssuedAt);
        Assert.That(DeveloperHub.EvaluateFeaturePolicy(now.UtcDateTime).Status, Is.EqualTo(FeaturePolicyStatus.Expired));
        Assert.That(DeveloperHub.EvaluateFeaturePolicy(now.UtcDateTime).EnforceFeatureGates, Is.False);
        await AssertHostAccessIntactAsync("Regime4_ExpiredGatedPolicy", expectRbacAllowed: true, expectVipAllowed: true).ConfigureAwait(false);

        // Regime 5: Unlinked / Hub-off default-ON fallback (Missing) restores full feature access cleanly.
        DeveloperHub.ResetMemoryState();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        if (File.Exists(DeveloperHub.StateFile!))
        {
            File.Delete(DeveloperHub.StateFile!);
        }

        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
        Assert.That(DeveloperHub.EvaluateFeaturePolicy(now.UtcDateTime).Status, Is.EqualTo(FeaturePolicyStatus.Missing));
        await AssertHostAccessIntactAsync("Regime5_UnlinkedDefaultOn", expectRbacAllowed: true, expectVipAllowed: true).ConfigureAwait(false);
    }

    private sealed class ThrowingHttpMessageHandler(Func<Exception> exceptionFactory) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromException<HttpResponseMessage>(exceptionFactory());
    }

    private static void AssertControllerFeature(Type controllerType, string expectedFeature, bool allowDisabledGet)
    {
        var attr = controllerType.GetCustomAttribute<RequiresHubFeatureAttribute>();
        Assert.That(attr, Is.Not.Null, controllerType.Name);
        Assert.That(attr!.FeatureId, Is.EqualTo(expectedFeature), controllerType.Name);
        Assert.That(attr.AllowDisabledJsonOnAnonymousGet, Is.EqualTo(allowDisabledGet), controllerType.Name);
    }

    private static BunitContext CreateNavMenuContext()
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var authorization = context.AddAuthorization();
        authorization.SetAuthorized("admin");
        authorization.SetRoles(AdminRoles.Administrator);
        authorization.SetPolicies([AdminPolicies.Administrator, AdminPolicies.Operator, AdminPolicies.CashShop, AdminPolicies.Viewer]);

        var contextProvider = new Mock<IMigratableDatabaseContextProvider>();
        contextProvider.Setup(p => p.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var configurationContext = new Mock<IConfigurationContext>();
        configurationContext.Setup(c => c.GetDefaultGameConfigurationIdAsync(It.IsAny<CancellationToken>()))
            .Returns(new ValueTask<Guid?>(Guid.NewGuid()));
        contextProvider.Setup(p => p.DatabaseExistsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        contextProvider.Setup(p => p.CreateNewConfigurationContext()).Returns(configurationContext.Object);

        var plugInManager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        context.Services.AddSingleton(contextProvider.Object);
        context.Services.AddSingleton(new SetupService(contextProvider.Object, plugInManager));
        context.Services.AddSingleton(new DataUpdateService(contextProvider.Object, plugInManager));
        context.Services.AddSingleton<NavigationHistory>();
        context.Services.AddSingleton<IPacketCaptureService>(new TestCaptureService());
        return context;
    }

    private static BunitContext CreateLayoutContext(InMemoryPersistenceContextProvider persistence)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddLogging();
        ctx.Services.AddSingleton(Options.Create(new AdminPanelAuthOptions()));
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton(Mock.Of<IToastService>());
        ctx.Services.AddSingleton(Mock.Of<IModalService>());
        ctx.Services.AddSingleton<LoadingOverlayService>();
        ctx.Services.AddSingleton(Mock.Of<IJSRuntime>());
        ctx.Services.AddSingleton<IPersistenceContextProvider>(persistence);
        ctx.Services.AddSingleton(Mock.Of<IMigratableDatabaseContextProvider>());
        ctx.ComponentFactories.AddStub<NavMenu>();
        ctx.ComponentFactories.AddStub<LoginDisplay>();
        ctx.ComponentFactories.AddStub<ConfigurationSearch>();
        ctx.ComponentFactories.AddStub<CreationPanel>();
        ctx.ComponentFactories.AddStub<SeasonSwitcher>();
        ctx.ComponentFactories.AddStub<LanguageSwitch>();
        ctx.ComponentFactories.AddStub<HostClock>();
        ctx.ComponentFactories.AddStub<HostUpdateBanner>();
        ctx.ComponentFactories.AddStub<ToastContainer>();
        ctx.ComponentFactories.AddStub<ModalContainer>();
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(s => s.Servers).Returns(new List<IManageableServer>());
        ctx.Services.AddSingleton(serverProvider.Object);
        ctx.Services.AddSingleton(new PlugInManager([], NullLoggerFactory.Instance, null, null));
        ctx.Services.AddSingleton<IChangeNotificationService>(new ChangeNotificationService());
        ctx.Services.AddSingleton(new HttpClient());

        var authState = Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "admin"), new Claim(ClaimTypes.Role, AdminRoles.Administrator)], "Cookies"))));
        var authProvider = new Mock<AuthenticationStateProvider>();
        authProvider.Setup(p => p.GetAuthenticationStateAsync()).Returns(authState);
        var authService = new Mock<IAuthorizationService>();
        authService.Setup(a => a.AuthorizeAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<object?>(), It.IsAny<string>())).ReturnsAsync(AuthorizationResult.Success());
        ctx.Services.AddSingleton(authProvider.Object);
        ctx.Services.AddSingleton(authService.Object);
        ctx.Services.AddSingleton(new AdminPolicyGuard(authProvider.Object, authService.Object));
        ctx.Services.AddAuthorization();
        ctx.Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        return ctx;
    }

    private static void ApplySignedPolicy(
        Ed25519PrivateKeyParameters priv,
        long revision,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt,
        bool enforceFeatureGates,
        IReadOnlyList<string>? globalDisable = null,
        IReadOnlyList<string>? enabledFeatures = null,
        IReadOnlyList<string>? disabledFeatures = null)
    {
        var json = SignFeaturePolicy(priv, DeveloperHub.MachineId, revision, issuedAt, expiresAt, enforceFeatureGates, globalDisable, enabledFeatures, disabledFeatures);
        DeveloperHub.RememberFolderLimits(new JsonObject { ["featurePolicy"] = JsonNode.Parse(json) }, DateTime.UtcNow, DateTimeOffset.UtcNow);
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

    private static byte[] SignFeaturePolicy(
        Ed25519PrivateKeyParameters priv,
        string machineId,
        long revision,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt,
        bool enforceFeatureGates,
        IReadOnlyList<string>? globalDisable = null,
        IReadOnlyList<string>? enabledFeatures = null,
        IReadOnlyList<string>? disabledFeatures = null)
    {
        var globalList = globalDisable ?? [];
        var enabledList = enabledFeatures ?? [];
        var disabledList = disabledFeatures ?? [];
        var payloadObj = new
        {
            version = 1,
            machine = machineId,
            enforceFeatureGates,
            globalDisable = globalList,
            enabledFeatures = enabledList,
            disabledFeatures = disabledList,
            revision,
            issuedAt = issuedAt.ToString("O"),
            expiresAt = expiresAt.ToString("O"),
        };

        var payloadJson = JsonSerializer.Serialize(payloadObj);
        var payloadBytes = Encoding.UTF8.GetBytes(payloadJson);
        var domainPrefix = FeaturePolicyVerifier.FeaturePolicyDomainPrefix;
        var signingInput = new byte[domainPrefix.Length + payloadBytes.Length];
        domainPrefix.CopyTo(signingInput);
        payloadBytes.CopyTo(signingInput.AsSpan(domainPrefix.Length));

        var signer = new Ed25519Signer();
        signer.Init(true, priv);
        signer.BlockUpdate(signingInput, 0, signingInput.Length);
        var sigB64 = Convert.ToBase64String(signer.GenerateSignature());
        var payloadB64 = Convert.ToBase64String(payloadBytes);

        var envelope = new
        {
            version = 1,
            machine = machineId,
            enforceFeatureGates,
            globalDisable = globalList,
            enabledFeatures = enabledList,
            disabledFeatures = disabledList,
            revision,
            issuedAt = issuedAt.ToString("O"),
            expiresAt = expiresAt.ToString("O"),
            payload = payloadB64,
            signature = sigB64,
        };
        return JsonSerializer.SerializeToUtf8Bytes(envelope);
    }
}
