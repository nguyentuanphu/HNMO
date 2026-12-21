// <copyright file="FeatureGateWebLayer2Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using Bunit;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Arena;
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
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components;
using HNMO.Web.Shared.Components.Form.Modal;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
using HNMO.Web.Tests.NetworkAnalyzer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using NUnit.Framework;

/// <summary>
/// Unit and bUnit integration tests for Side B Layer 2 AdminPanel and <c>AdminPanel.Operations</c>
/// runtime feature enforcement: <see cref="HubFeaturePolicyAdapter"/>, <see cref="PlugInSettings"/>,
/// <see cref="AdminNavAccess"/>, <see cref="NavMenu"/>, <see cref="ConfigurationSearch"/>,
/// <see cref="MainLayout"/> route guard, <see cref="RequiresHubFeatureAttribute"/>, and <see cref="AdminOperationExecutor"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public class FeatureGateWebLayer2Tests
{
    private CultureInfo? _savedCulture;
    private string? _savedHubStateFile;
    private string _tempDir = string.Empty;

    /// <summary>Sets deterministic EN UI culture and creates an isolated temporary directory.</summary>
    [SetUp]
    public void SetUp()
    {
        this._savedCulture = CultureInfo.CurrentUICulture;
        this._savedHubStateFile = DeveloperHub.StateFile;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-fg-web-l2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
        DeveloperHub.ResetMemoryState();
        DeveloperHub.StateFile = Path.Combine(this._tempDir, "developer-hub.json");
    }

    /// <summary>Restores UI culture and removes temporary files.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._savedCulture!;
        DeveloperHub.ResetMemoryState();
        DeveloperHub.StateFile = this._savedHubStateFile;
        if (Directory.Exists(this._tempDir))
        {
            try
            {
                Directory.Delete(this._tempDir, recursive: true);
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
    /// Verifies <see cref="HubFeaturePolicyAdapter.Read"/> prioritizes authoritative verified or fail-closed
    /// <see cref="EffectiveFeaturePolicyState"/> over spoofed cached <c>packagesJson</c>, canonicalizes
    /// <c>boss-alerts</c> pauses in <see cref="HubFeaturePolicyAdapter.SaveHostPauses"/>, and respects
    /// package <c>Features</c>/<c>IsFeatureDisabled</c>.
    /// </summary>
    [Test]
    public void HubFeaturePolicyAdapter_PrioritizesVerifiedPolicyAndCanonicalizesHostPauses()
    {
        var pausePath = Path.Combine(this._tempDir, HnmoStateStore.StateFileName);
        HubFeaturePolicyAdapter.SaveHostPauses(pausePath, ["ULTIMATE-AUTOPLAY:BOSS-ALERTS", "ultimate-autoplay:boss-focus"]);

        // Even if cached packagesJson claims enforceFeatureGates=false and empty kills, authoritative policy wins.
        const string spoofedPackagesJson = """
            {
              "enforceFeatureGates": false,
              "globalDisable": [],
              "disabledFeatures": [],
              "enabledFeatures": ["payments-vip:vip"],
              "packages": [
                { "id": "addon-vip", "kind": "addon", "addon": "feature", "features": ["payments-vip:vip"] }
              ]
            }
            """;

        var verifiedPolicy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: true,
            GlobalDisable: ["scale-bots"],
            EnabledFeatures: ["payments-vip:bank-topups"],
            DisabledFeatures: ["payments-vip:vip"],
            Revision: 12,
            IssuedAt: DateTimeOffset.UtcNow.AddHours(-1),
            ExpiresAt: DateTimeOffset.UtcNow.AddDays(13),
            Message: string.Empty);

        var snapshot = HubFeaturePolicyAdapter.Read(spoofedPackagesJson, verifiedPolicy, pausePath);
        Assert.That(snapshot.EnforceFeatureGates, Is.True);
        Assert.That(snapshot.HostPausedFeatures, Is.EqualTo(new[] { "ultimate-autoplay:boss-focus" }));
        Assert.That(snapshot.IsFeatureAllowed("payments-vip:vip"), Is.False);
        Assert.That(snapshot.IsFeatureAllowed("scale-bots:ai-bots"), Is.False);
        Assert.That(snapshot.IsFeatureAllowed("ultimate-autoplay:boss-alerts"), Is.False);
        Assert.That(snapshot.IsFeatureAllowed("payments-vip:bank-topups"), Is.True);

        var killedPkg = new HubLicencePackage("addon-vip", "addon", "VIP", "VIP", "VIP", "VIP", 0, 0, [], "month", 30, new Dictionary<string, long>(), false, 1, "feature", 0, ["payments-vip:vip"], IsFeatureDisabled: true);
        Assert.That(snapshot.ShouldShowAddon(killedPkg), Is.False);
    }

    /// <summary>
    /// Verifies <see cref="PlugInSettings.ReadActiveAsync{T}(IPersistenceContextProvider, Type, Func{T}?, IHubFeatureGate?, CancellationToken)"/>
    /// returns <c>null</c> for features disallowed by <see cref="IHubFeatureGate"/> while preserving allowed plug-ins and DB <c>IsActive</c>.
    /// </summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task PlugInSettings_ReturnsNullWhenMappedFeatureIsDisallowedAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using (var setup = provider.CreateNewContext())
        {
            var vip = setup.CreateNew<PlugInConfiguration>();
            vip.TypeId = typeof(VipPlugIn).GUID;
            vip.IsActive = true;

            var arena = setup.CreateNew<PlugInConfiguration>();
            arena.TypeId = typeof(ArenaPlugIn).GUID;
            arena.IsActive = true;

            var gameName = setup.CreateNew<PlugInConfiguration>();
            gameName.TypeId = typeof(GameNamePlugIn).GUID;
            gameName.IsActive = true;
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var gate = new HubFeatureGate(
            _ => AllowAllFree(),
            () => null,
            () => ["payments-vip:vip", "studio-content:arena"],
            subscribeToDeveloperHub: false);

        var vipSettings = await PlugInSettings.ReadActiveAsync(provider, typeof(VipPlugIn), () => new VipConfiguration { Enabled = true }, gate, CancellationToken.None).ConfigureAwait(false);
        var arenaSettings = await PlugInSettings.ReadActiveAsync(provider, typeof(ArenaPlugIn), () => new ArenaConfiguration(), gate, CancellationToken.None).ConfigureAwait(false);
        var gameNameSettings = await PlugInSettings.ReadActiveAsync(provider, typeof(GameNamePlugIn), () => new GameNameConfiguration(), gate, CancellationToken.None).ConfigureAwait(false);

        Assert.That(vipSettings, Is.Null);
        Assert.That(arenaSettings, Is.Null);
        Assert.That(gameNameSettings, Is.Not.Null);
    }

    /// <summary>
    /// Verifies disallowed routes are filtered from <see cref="AdminNavAccess"/>, <see cref="NavMenu"/>, and
    /// <see cref="ConfigurationSearch"/>, while live gate changes refresh <see cref="NavMenu"/>.
    /// </summary>
    [Test]
    public void AdminNavAccess_NavMenu_And_ConfigurationSearch_FilterDisallowedRoutesAndRefreshLive()
    {
        var pausePath = Path.Combine(this._tempDir, HnmoStateStore.StateFileName);
        var gate = new HubFeatureGate(
            _ => AllowAllFree(),
            () => pausePath,
            subscribeToDeveloperHub: false);
        gate.SetHostPausedFeatures(["payments-vip:vip", "studio-content:world-editor", "enterprise-security:anti-cheat"]);

        var allPolicies = new HashSet<string>(StringComparer.Ordinal)
        {
            AdminPolicies.Administrator,
            AdminPolicies.Operator,
            AdminPolicies.CashShop,
            AdminPolicies.Viewer,
        };

        var vipEntry = AdminNavCatalog.FindByRoute("vip")!;
        var profileEntry = AdminNavCatalog.FindByRoute("host-profile")!;
        Assert.That(AdminNavAccess.IsVisible(vipEntry, allPolicies, true, HnmoSeasonInstance.SeasonSix, gate), Is.False);
        Assert.That(AdminNavAccess.IsVisible(profileEntry, allPolicies, true, HnmoSeasonInstance.SeasonSix, gate), Is.True);
        Assert.That(AdminNavAccess.CanOpenUrl("world-editor", allPolicies, gate), Is.False);
        Assert.That(AdminNavAccess.CanOpenUrl("host-profile", allPolicies, gate), Is.True);

        // NavMenu hides "vip" initially, then reveals it live when pauses are lifted.
        using (var navCtx = CreateNavMenuContext(gate))
        {
            var menu = navCtx.Render<NavMenu>();
            menu.WaitForState(() => menu.FindAll("#nav-group-players").Count == 1 && menu.FindAll(".oi-clock").Count == 0, TimeSpan.FromSeconds(15));
            if (menu.Find("#nav-group-profile").GetAttribute("aria-expanded") != "true")
            {
                menu.Find("#nav-group-profile").Click();
            }

            if (menu.Find("#nav-group-world").GetAttribute("aria-expanded") != "true")
            {
                menu.Find("#nav-group-world").Click();
            }

            menu.WaitForState(() => menu.FindAll("a[href='host-profile']").Count > 0, TimeSpan.FromSeconds(5));
            Assert.That(menu.FindAll("a[href='vip']"), Is.Empty);
            Assert.That(menu.FindAll("a[href='world-editor']"), Is.Empty);
            Assert.That(menu.FindAll("a[href='host-profile']"), Is.Not.Empty);

            gate.SetHostPausedFeatures([]);
            menu.WaitForState(() => menu.FindAll("a[href='vip']").Count > 0, TimeSpan.FromSeconds(15));
        }

        // ConfigurationSearch hides "VIP Tiers & Coins" when blocked and offers it once unblocked.
        gate.SetHostPausedFeatures(["payments-vip:vip"]);
        using (var searchCtx = CreateSearchContext(gate))
        {
            var search = searchCtx.Render<ConfigurationSearch>();
            search.WaitForState(() => search.FindAll(".spinner-border").Count == 0, TimeSpan.FromSeconds(5));
            search.Find("#admin-global-search-input").Input("VIP Tiers");
            search.Find("#admin-global-search-input").Focus();
            Assert.That(search.FindAll(".configuration-search__result-caption").Select(e => e.TextContent.Trim()), Has.None.Contains("[Page] VIP Tiers & Coins"));
        }

        gate.SetHostPausedFeatures([]);
        using (var allowedSearchCtx = CreateSearchContext(gate))
        {
            var search = allowedSearchCtx.Render<ConfigurationSearch>();
            search.WaitForState(() => search.FindAll(".spinner-border").Count == 0, TimeSpan.FromSeconds(5));
            search.Find("#admin-global-search-input").Input("VIP Tiers");
            search.Find("#admin-global-search-input").Focus();
            search.WaitForAssertion(() => Assert.That(search.FindAll(".configuration-search__result-caption").Select(e => e.TextContent.Trim()), Does.Contain("[Page] VIP Tiers & Coins")), TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// Verifies <see cref="MainLayout"/> shows the EN/VI <c>#feature-gate-route-guard</c> linking to <c>server-plan</c>
    /// for gated routes when a verified kill-switch is retained, while never blocking core routes.
    /// </summary>
    [Test]
    public void MainLayout_ShowsRouteGuardOnDisabledRoutesAndNeverBlocksCoreRoutes()
    {
        var killedVipGate = new HubFeatureGate(
            _ => new EffectiveFeaturePolicyState(
                FeaturePolicyStatus.InvalidSignature,
                IsVerified: false,
                EnforceFeatureGates: false,
                GlobalDisable: ["payments-vip:vip"],
                EnabledFeatures: [],
                DisabledFeatures: [],
                Revision: 3,
                IssuedAt: null,
                ExpiresAt: null,
                Message: "signature-invalid"),
            () => null,
            () => [],
            subscribeToDeveloperHub: false);

        using var context = CreateMainLayoutContext(killedVipGate);
        var nav = context.Services.GetRequiredService<NavigationManager>();

        RenderFragment body = builder => builder.AddMarkupContent(0, "<div id='page-content-marker'>AllowedBody</div>");
        nav.NavigateTo("http://localhost/vip");
        var blockedLayout = context.Render<MainLayout>(p => p.Add(l => l.Body, body));
        Assert.That(blockedLayout.FindAll("#feature-gate-route-guard"), Has.Count.EqualTo(1));
        Assert.That(blockedLayout.Find("#feature-gate-route-guard a[href='server-plan']"), Is.Not.Null);
        Assert.That(blockedLayout.Find("#feature-gate-route-guard").TextContent, Does.Contain("Turned off by HNMO for safety."));
        Assert.That(blockedLayout.Find("#feature-gate-route-guard").TextContent, Does.Not.Contain("payments-vip:vip").And.Not.Contain("Hub feature policy").And.Not.Contain("local host pause").And.Not.Contain("Paused by you"));
        Assert.That(blockedLayout.FindAll("#page-content-marker"), Is.Empty);

        // Local host pause shows distinct "Paused by you (Server settings)." wording and links to host-settings.
        foreach (var culture in new[] { "en", "vi" })
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            var vi = culture == "vi";
            var pausedVipGate = new HubFeatureGate(
                _ => AllowAllFree(),
                () => null,
                () => ["payments-vip:vip"],
                subscribeToDeveloperHub: false);
            using var pausedCtx = CreateMainLayoutContext(pausedVipGate);
            var pausedNav = pausedCtx.Services.GetRequiredService<NavigationManager>();
            pausedNav.NavigateTo("http://localhost/vip");
            var pausedLayout = pausedCtx.Render<MainLayout>(p => p.Add(l => l.Body, body));
            var guard = pausedLayout.Find("#feature-gate-route-guard");
            Assert.That(guard.TextContent, Does.Contain(vi ? "Bạn đã tạm dừng (Cài đặt máy chủ)." : "Paused by you (Server settings)."));
            Assert.That(guard.TextContent, Does.Not.Contain(vi ? "Đã tạm tắt bởi HNMO vì lý do an toàn." : "Turned off by HNMO for safety."));
            Assert.That(guard.QuerySelector("a[href='host-settings#settings-paused-features']"), Is.Not.Null);
        }

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");

        // Switching to core routes renders the page body without blocking.
        foreach (var safePath in new[] { string.Empty, "server-plan", "licence", "account/security", "host-profile" })
        {
            nav.NavigateTo($"http://localhost/{safePath}");
            var safeLayout = context.Render<MainLayout>(p => p.Add(l => l.Body, body));
            Assert.That(safeLayout.FindAll("#feature-gate-route-guard"), Is.Empty, $"Core route '{safePath}' must never be blocked.");
            Assert.That(safeLayout.FindAll("#page-content-marker"), Has.Count.EqualTo(1), $"Core route '{safePath}' must render body.");
        }
    }

    /// <summary>
    /// Verifies all 18 targeted MVC endpoints carry <see cref="RequiresHubFeatureAttribute"/> and enforces
    /// HTTP 403 <c>{ error: "feature-disabled", feature }</c> (or anonymous GET <c>{ enabled: false }</c> where opted in).
    /// </summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task RequiresHubFeatureAttribute_All18TargetsAnnotatedAndReturn403OrDisabledJsonAsync()
    {
        var classTargets = new (Type ControllerType, string ExpectedFeature, bool ExpectedAnonymousGetJson)[]
        {
            (typeof(TopUpController), "payments-vip:bank-topups", true),
            (typeof(WebsiteTestTopUpController), "payments-vip:test-topup", true),
            (typeof(WebsiteVipController), "payments-vip:vip", false),
            (typeof(CashShopController), "payments-vip:cashshop", false),
            (typeof(WebsiteMarketController), "payments-vip:market", true),
            (typeof(WebsiteEscrowController), "payments-vip:escrow", true),
            (typeof(WebsiteLuckyNumberController), "payments-vip:lucky-number", true),
            (typeof(WebsiteTopUpMilestonesController), "payments-vip:topup-milestones", true),
            (typeof(WebsiteAccountSafetyController), "enterprise-security:account-safety", false),
            (typeof(WebsiteArenaController), "studio-content:arena", true),
            (typeof(WebsiteJewelBankController), "studio-content:rules-balance", true),
            (typeof(WebsiteMountsController), "studio-content:mounts", true),
            (typeof(WebsiteCatchupController), "studio-content:rules-balance", true),
            (typeof(WebsiteSeasonPlanController), "studio-content:rules-balance", true),
            (typeof(WebsiteItemsController), "studio-content:item-defs", true),
            (typeof(WebsiteLeftoversController), "studio-content:rules-balance", true),
            (typeof(WorldEditorController), "studio-content:world-editor", false),
        };

        foreach (var (controllerType, expectedFeature, expectedAnonGet) in classTargets)
        {
            var attr = controllerType.GetCustomAttribute<RequiresHubFeatureAttribute>(inherit: false);
            Assert.That(attr, Is.Not.Null, $"{controllerType.Name} must declare [RequiresHubFeature].");
            Assert.That(attr!.FeatureId, Is.EqualTo(expectedFeature), controllerType.Name);
            Assert.That(attr.AllowDisabledJsonOnAnonymousGet, Is.EqualTo(expectedAnonGet), controllerType.Name);
        }

        // WebsiteTrackerController gates ONLY GetItemAsync, leaving general tracker status/feed open.
        Assert.That(typeof(WebsiteTrackerController).GetCustomAttribute<RequiresHubFeatureAttribute>(inherit: false), Is.Null);
        var getItemAttr = typeof(WebsiteTrackerController).GetMethod(nameof(WebsiteTrackerController.GetItemAsync))!
            .GetCustomAttribute<RequiresHubFeatureAttribute>(inherit: false);
        Assert.That(getItemAttr, Is.Not.Null);
        Assert.That(getItemAttr!.FeatureId, Is.EqualTo("enterprise-security:item-trace"));
        Assert.That(getItemAttr.AllowDisabledJsonOnAnonymousGet, Is.True);
        Assert.That(typeof(WebsiteTrackerController).GetMethod(nameof(WebsiteTrackerController.GetAsync))!.GetCustomAttribute<RequiresHubFeatureAttribute>(), Is.Null);

        // Execute filter against disabled and allowed gates.
        var disabledGate = new HubFeatureGate(_ => AllowAllFree(), () => null, () => ["payments-vip:bank-topups", "studio-content:world-editor"], false);
        var allowedGate = new HubFeatureGate(_ => AllowAllFree(), () => null, () => [], false);

        // 1. Anonymous GET with allowDisabledJsonOnAnonymousGet: true -> 200 { enabled: false }.
        var anonGetCtx = CreateActionExecutingContext("GET", typeof(TopUpController), nameof(TopUpController.InfoAsync), [new AllowAnonymousAttribute()], disabledGate);
        var nextRan = false;
        await typeof(TopUpController).GetCustomAttribute<RequiresHubFeatureAttribute>()!.OnActionExecutionAsync(anonGetCtx, () =>
        {
            nextRan = true;
            return Task.FromResult(new ActionExecutedContext(anonGetCtx, [], anonGetCtx.Controller));
        }).ConfigureAwait(false);
        Assert.That(nextRan, Is.False);
        Assert.That(anonGetCtx.HttpContext.Response.Headers.CacheControl.ToString(), Is.EqualTo("no-store"));
        var anonJson = JsonSerializer.SerializeToElement(((JsonResult)anonGetCtx.Result!).Value);
        Assert.That(anonJson.GetProperty("enabled").GetBoolean(), Is.False);
        Assert.That(anonJson.GetProperty("feature").GetString(), Is.EqualTo("payments-vip:bank-topups"));

        // 2. Anonymous POST webhook -> 403 { error: "feature-disabled", feature }.
        var anonPostCtx = CreateActionExecutingContext("POST", typeof(TopUpController), nameof(TopUpController.InfoAsync), [new AllowAnonymousAttribute()], disabledGate);
        await typeof(TopUpController).GetCustomAttribute<RequiresHubFeatureAttribute>()!.OnActionExecutionAsync(anonPostCtx, () =>
        {
            nextRan = true;
            return Task.FromResult(new ActionExecutedContext(anonPostCtx, [], anonPostCtx.Controller));
        }).ConfigureAwait(false);
        Assert.That(nextRan, Is.False);
        var postResult = (ObjectResult)anonPostCtx.Result!;
        Assert.That(postResult.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
        var postBody = JsonSerializer.SerializeToElement(postResult.Value);
        Assert.That(postBody.GetProperty("error").GetString(), Is.EqualTo("feature-disabled"));
        Assert.That(postBody.GetProperty("feature").GetString(), Is.EqualTo("payments-vip:bank-topups"));

        // 3. [Authorize] GET (WorldEditorController) -> 403 { error: "feature-disabled", feature: "studio-content:world-editor" }.
        var authGetCtx = CreateActionExecutingContext("GET", typeof(WorldEditorController), nameof(WorldEditorController.GetDataFileAsync), [new AuthorizeAttribute(AdminPolicies.Administrator)], disabledGate);
        await typeof(WorldEditorController).GetCustomAttribute<RequiresHubFeatureAttribute>()!.OnActionExecutionAsync(authGetCtx, () =>
        {
            nextRan = true;
            return Task.FromResult(new ActionExecutedContext(authGetCtx, [], authGetCtx.Controller));
        }).ConfigureAwait(false);
        Assert.That(nextRan, Is.False);
        var editorResult = (ObjectResult)authGetCtx.Result!;
        Assert.That(editorResult.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
        var editorBody = JsonSerializer.SerializeToElement(editorResult.Value);
        Assert.That(editorBody.GetProperty("error").GetString(), Is.EqualTo("feature-disabled"));
        Assert.That(editorBody.GetProperty("feature").GetString(), Is.EqualTo("studio-content:world-editor"));

        // 4. Allowed feature invokes next() normally.
        var okCtx = CreateActionExecutingContext("GET", typeof(WorldEditorController), nameof(WorldEditorController.GetDataFileAsync), [new AuthorizeAttribute(AdminPolicies.Administrator)], allowedGate);
        await typeof(WorldEditorController).GetCustomAttribute<RequiresHubFeatureAttribute>()!.OnActionExecutionAsync(okCtx, () =>
        {
            nextRan = true;
            return Task.FromResult(new ActionExecutedContext(okCtx, [], okCtx.Controller));
        }).ConfigureAwait(false);
        Assert.That(nextRan, Is.True);
    }

    /// <summary>
    /// Verifies <see cref="AdminOperationExecutor.ExecuteAsync{T}"/> refuses feature-disabled operations with
    /// <see cref="AdminOperationErrorKind.Forbidden"/> without running the action or creating an audit record,
    /// while leaving unrelated and allowed operations unaffected.
    /// </summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task AdminOperationExecutor_GatesMappedAndCustomDisabledFeaturesAsync()
    {
        var audit = new InMemoryAdminAuditRepository();
        var contextMock = new Mock<IAdminOperationContext>();
        contextMock.Setup(c => c.GetActorAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AdminActor("admin-1", "admin", "panel", [AdminRoles.Administrator]));

        var pausedGate = new HubFeatureGate(_ => AllowAllFree(), () => null, () => ["payments-vip:vip"], false);
        var executor = new AdminOperationExecutor(
            contextMock.Object,
            audit,
            new AdminWriteSettings { ReadOnly = false },
            NullLogger<AdminOperationExecutor>.Instance,
            new AdminAuditSettings(),
            users: null,
            featureGate: pausedGate,
            disabledFeatureLookup: op => op == "custom_blocked_op" ? "studio-content:arena" : null);

        var actionExecuted = false;
        var vipEx = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await executor.ExecuteAsync(
                AdminRoles.Administrator,
                "vip_grant",
                new { account = "a" },
                _ =>
                {
                    actionExecuted = true;
                    return ValueTask.FromResult(true);
                },
                CancellationToken.None).ConfigureAwait(false));
        Assert.That(vipEx!.Kind, Is.EqualTo(AdminOperationErrorKind.Forbidden));
        Assert.That(vipEx.Message, Does.Contain("payments-vip:vip"));
        Assert.That(actionExecuted, Is.False);
        Assert.That((await audit.ReadAsync(0, 10).ConfigureAwait(false)).Items, Is.Empty);

        var customEx = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await executor.ExecuteAsync(
                AdminRoles.Administrator,
                "custom_blocked_op",
                new { },
                _ =>
                {
                    actionExecuted = true;
                    return ValueTask.FromResult(true);
                },
                CancellationToken.None).ConfigureAwait(false));
        Assert.That(customEx!.Kind, Is.EqualTo(AdminOperationErrorKind.Forbidden));
        Assert.That(customEx.Message, Does.Contain("studio-content:arena"));
        Assert.That(actionExecuted, Is.False);

        // Allowed operations continue to execute and audit normally.
        var ok = await executor.ExecuteAsync(
            AdminRoles.Administrator,
            "cashshop_grant",
            new { coins = 10 },
            _ => ValueTask.FromResult(42),
            CancellationToken.None).ConfigureAwait(false);
        Assert.That(ok, Is.EqualTo(42));
        Assert.That((await audit.ReadAsync(0, 10).ConfigureAwait(false)).Items, Has.Count.EqualTo(1));
    }

    private static EffectiveFeaturePolicyState AllowAllFree() => new(
        FeaturePolicyStatus.Missing,
        IsVerified: false,
        EnforceFeatureGates: false,
        GlobalDisable: [],
        EnabledFeatures: [],
        DisabledFeatures: [],
        Revision: 0,
        IssuedAt: null,
        ExpiresAt: null,
        Message: string.Empty);

    private static BunitContext CreateNavMenuContext(IHubFeatureGate gate)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var authorization = context.AddAuthorization();
        authorization.SetAuthorized("admin");
        authorization.SetRoles(AdminRoles.Administrator);
        authorization.SetPolicies(AdminPolicies.Administrator, AdminPolicies.Operator, AdminPolicies.CashShop, AdminPolicies.Viewer);

        var contextProvider = new Mock<IMigratableDatabaseContextProvider>();
        contextProvider.Setup(p => p.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        contextProvider.Setup(p => p.DatabaseExistsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var configurationContext = new Mock<IConfigurationContext>();
        configurationContext.Setup(c => c.GetDefaultGameConfigurationIdAsync(It.IsAny<CancellationToken>()))
            .Returns(new ValueTask<Guid?>(Guid.NewGuid()));
        contextProvider.Setup(p => p.CreateNewConfigurationContext()).Returns(configurationContext.Object);

        var plugInManager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        context.Services.AddSingleton(contextProvider.Object);
        context.Services.AddSingleton(new SetupService(contextProvider.Object, plugInManager));
        context.Services.AddSingleton(new DataUpdateService(contextProvider.Object, plugInManager));
        context.Services.AddSingleton<NavigationHistory>();
        context.Services.AddSingleton<IPacketCaptureService>(new TestCaptureService());
        context.Services.AddSingleton(gate);
        return context;
    }

    private static BunitContext CreateSearchContext(IHubFeatureGate gate)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var authorization = context.AddAuthorization();
        authorization.SetAuthorized("admin");
        authorization.SetPolicies(AdminPolicies.Administrator, AdminPolicies.Operator, AdminPolicies.CashShop, AdminPolicies.Viewer);

        var contextProvider = new Mock<IMigratableDatabaseContextProvider>();
        contextProvider.Setup(p => p.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var setup = new SetupService(contextProvider.Object, new PlugInManager(null, NullLoggerFactory.Instance, null, null));
        context.Services.AddSingleton(setup);
        context.Services.AddSingleton(new ConfigurationSearchIndexCache(
            contextProvider.Object,
            new Mock<IDataSource<HNMO.DataModel.Configuration.GameConfiguration>>().Object,
            NullLogger<ConfigurationSearchIndexCache>.Instance,
            setup));
        context.Services.AddSingleton<NavigationHistory>();
        context.Services.AddSingleton(new AdminPanelSeason(HnmoSeasonInstance.SeasonSix));
        context.Services.AddSingleton(gate);
        context.Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        return context;
    }

    private static BunitContext CreateMainLayoutContext(IHubFeatureGate gate)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var authorization = context.AddAuthorization();
        authorization.SetAuthorized("admin");
        authorization.SetRoles(AdminRoles.Administrator);
        authorization.SetPolicies(AdminPolicies.Administrator);

        context.Services.AddSingleton(Options.Create(new AdminPanelAuthOptions { RequireTwoFactor = false }));
        context.Services.AddSingleton<AdminNavigationPreferences>();
        context.Services.AddSingleton(gate);

        context.ComponentFactories.AddStub<NavMenu>();
        context.ComponentFactories.AddStub<SeasonSwitcher>();
        context.ComponentFactories.AddStub<ConfigurationSearch>();
        context.ComponentFactories.AddStub<LanguageSwitch>();
        context.ComponentFactories.AddStub<HostClock>();
        context.ComponentFactories.AddStub<ThemeSelector>();
        context.ComponentFactories.AddStub<LoginDisplay>();
        context.ComponentFactories.AddStub<BreadcrumbNavigation>();
        context.ComponentFactories.AddStub<ToastContainer>();
        context.ComponentFactories.AddStub<HostUpdateBanner>();
        context.ComponentFactories.AddStub<GoogleNoticeBanner>();
        context.ComponentFactories.AddStub<CreationPanel>();
        context.ComponentFactories.AddStub<ModalLoadingIndicator>();
        context.Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        return context;
    }

    private static ActionExecutingContext CreateActionExecutingContext(
        string httpMethod,
        Type controllerType,
        string actionName,
        IList<object> endpointMetadata,
        IHubFeatureGate gate)
    {
        var services = new ServiceCollection().AddSingleton(gate).BuildServiceProvider();
        var httpContext = new DefaultHttpContext { RequestServices = services };
        httpContext.Request.Method = httpMethod;
        var actionDescriptor = new ControllerActionDescriptor
        {
            ControllerTypeInfo = controllerType.GetTypeInfo(),
            MethodInfo = controllerType.GetMethod(actionName) ?? controllerType.GetMethods().First(),
            EndpointMetadata = endpointMetadata,
        };
        var actionContext = new ActionContext(httpContext, new Microsoft.AspNetCore.Routing.RouteData(), actionDescriptor);
        return new ActionExecutingContext(actionContext, [], new Dictionary<string, object?>(), controller: new object());
    }
}
