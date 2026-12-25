// <copyright file="FeatureGateWebSwitchesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Security.Core;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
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
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using Moq;
using NUnit.Framework;
using Account = HNMO.DataModel.Entities.Account;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// AdminPanel and web bridge tests for the 4 newly wired switches (<c>payments-vip:stripe</c>,
/// <c>whitelabel-classic:classic</c>, <c>whitelabel-classic:auto-tunnel</c>, <c>enterprise-security:shield</c>),
/// remaining admin route switches (<c>map-editor</c>, <c>terrain-editor</c>, <c>custom-ranks</c>,
/// <c>vault-chaos</c>, <c>duplicate-freeze</c>, <c>banned-words</c>), and 4-realm <see cref="HubFeaturePolicyAdapter"/>
/// host-wide vs per-realm pause isolation.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class FeatureGateWebSwitchesTests
{
    private CultureInfo? _savedCulture;
    private string? _savedHubStateFile;
    private string? _tempDir;

    /// <summary>Initializes isolated temp paths and English culture.</summary>
    [SetUp]
    public void SetUp()
    {
        this._savedCulture = CultureInfo.CurrentUICulture;
        this._savedHubStateFile = DeveloperHub.StateFile;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-fg-websw-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
        DeveloperHub.ResetMemoryState();
        DeveloperHub.StateFile = Path.Combine(this._tempDir, HubFolderLimits.StateFileName);
    }

    /// <summary>Cleans up temp paths and static state.</summary>
    [TearDown]
    public void TearDown()
    {
        HostProfile.StateFilePathForTests = null;
        if (this._savedCulture is not null)
        {
            CultureInfo.CurrentUICulture = this._savedCulture;
        }

        DeveloperHub.ResetMemoryState();
        DeveloperHub.StateFile = this._savedHubStateFile;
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
    /// Verifies <c>payments-vip:stripe</c> toggles Stripe checkout, catalogue flag, and webhook ON/OFF cleanly
    /// while leaving <c>payments-vip:bank-topups</c> test orders working independently.
    /// </summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task PaymentsVipStripe_GatesStripeCheckoutAndWebhook_WhileBankTopUpsRemainActiveAsync()
    {
        var pausePath = Path.Combine(this._tempDir!, HnmoStateStore.StateFileName);
        var state = HnmoStateStore.OpenShared(pausePath)!;
        HnmoPlayerStateRowStoreRegistry.RegisterBackend(state.FilePath, new InMemoryHnmoPlayerStateRowBackend());

        var keys = new WebsiteStripeTestSettings(state, new EphemeralDataProtectionProvider());
        keys.Save(true, "https://example.test", "sk_test_" + "stripe", "whsec_" + "stripe");

        var package = new TestCoinPackage("starter", "Starter Pack", "Gói Tân Thủ", 50_000, 100, CashShopCoinType.WCoinC);
        var store = new WebsiteTestTopUpStore(state, new AdminAuditSettings { IsDemo = true });
        store.SaveSettings(new TestTopUpSettings(true, 3, [package]));

        var persistence = new InMemoryPersistenceContextProvider();
        var game = new GameConfiguration();
        using (var setup = persistence.CreateNewPlayerContext(game))
        {
            var account = setup.CreateNew<Account>();
            account.LoginName = "alice";
            account.PasswordHash = BCrypt.Net.BCrypt.HashPassword("secret", 4);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var configs = new Mock<IDataSource<GameConfiguration>>();
        configs.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(game);
        var confirmation = new WebsiteTestBankConfirmation(store, persistence, configs.Object, new CashShopCoinService(persistence, configs.Object));

        var stripeAllowed = true;
        var pausedGate = new HubFeatureGate(_ => AllowAllFree(), () => pausePath, subscribeToDeveloperHub: false);
        var dynamicGate = new HubFeatureGate(
            _ => new EffectiveFeaturePolicyState(
                FeaturePolicyStatus.Valid,
                true,
                false,
                stripeAllowed ? [] : ["payments-vip:stripe"],
                [],
                [],
                1,
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow.AddDays(13),
                string.Empty),
            () => pausePath,
            subscribeToDeveloperHub: false);

        var httpFactory = new Mock<IHttpClientFactory>();
        httpFactory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(new StubStripeOkHandler()));

        var checkout = new WebsiteStripeTestCheckout(store, keys, confirmation, httpFactory.Object, dynamicGate);
        var services = new ServiceCollection();
        services.AddSingleton(store);
        services.AddSingleton(keys);
        services.AddSingleton(checkout);
        services.AddSingleton<IHubFeatureGate>(dynamicGate);
        var provider = services.BuildServiceProvider();

        var controller = new WebsiteTestTopUpController(provider, persistence, configs.Object)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { RequestServices = provider },
            },
        };

        // Baseline ON: stripe Enabled = true; bank & stripe both listed.
        Assert.That(checkout.Enabled, Is.True);
        var onCatalogue = ((OkObjectResult)controller.Catalogue()).Value!;
        using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(onCatalogue)))
        {
            Assert.That(doc.RootElement.GetProperty("bank").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("stripe").GetBoolean(), Is.True);
        }

        // Disable ONLY payments-vip:stripe -> Stripe Checkout, CreateAsync("stripe"), and StripeWebhookAsync fail closed,
        // while Catalogue bank=true and CreateAsync("bank") stay functional.
        stripeAllowed = false;
        Assert.That(pausedGate.IsFeatureAllowed("payments-vip:stripe"), Is.True);
        Assert.That(checkout.Enabled, Is.False);

        var offCatalogue = ((OkObjectResult)controller.Catalogue()).Value!;
        using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(offCatalogue)))
        {
            Assert.That(doc.RootElement.GetProperty("bank").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("stripe").GetBoolean(), Is.False);
            Assert.That(doc.RootElement.GetProperty("enabled").GetBoolean(), Is.True);
        }

        var stripeOrderResult = await controller.CreateAsync(new TestTopUpOrderRequest(package.Id, Guid.NewGuid(), "alice", "secret", "stripe")).ConfigureAwait(false) as ObjectResult;
        Assert.That(stripeOrderResult, Is.Not.Null);
        Assert.That(stripeOrderResult!.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
        using (var errDoc = JsonDocument.Parse(JsonSerializer.Serialize(stripeOrderResult.Value)))
        {
            Assert.That(errDoc.RootElement.GetProperty("error").GetString(), Is.EqualTo("feature-disabled"));
            Assert.That(errDoc.RootElement.GetProperty("feature").GetString(), Is.EqualTo("payments-vip:stripe"));
        }

        controller.HttpContext.Request.Headers["Stripe-Signature"] = "t=1,v1=deadbeef";
        controller.HttpContext.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes("{}"));
        var webhookResult = await controller.StripeWebhookAsync().ConfigureAwait(false) as ObjectResult;
        Assert.That(webhookResult?.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
        Assert.That(await checkout.HandleWebhookAsync(Encoding.UTF8.GetBytes("{}"), "t=1,v1=deadbeef", CancellationToken.None).ConfigureAwait(false), Is.EqualTo(403));

        // Bank top-up order still succeeds while only Stripe is disabled!
        var bankOrderResult = await controller.CreateAsync(new TestTopUpOrderRequest(package.Id, Guid.NewGuid(), "alice", "secret", "bank")).ConfigureAwait(false) as OkObjectResult;
        Assert.That(bankOrderResult, Is.Not.Null);

        // Turn Stripe back ON -> CreateAsync & Webhook succeed again.
        stripeAllowed = true;
        Assert.That(checkout.Enabled, Is.True);
        var accountEntity = await persistence.CreateNewPlayerContext(game).GetAccountByLoginNameAsync("alice").ConfigureAwait(false);
        var stripeOrder = store.TryCreate(accountEntity!.GetId(), Guid.NewGuid(), package.Id, "stripe", stripeEnabled: true)!;
        Assert.That((await checkout.CreateAsync(stripeOrder, CancellationToken.None).ConfigureAwait(false))?.Host, Is.EqualTo("checkout.stripe.com"));
    }

    /// <summary>
    /// Verifies <c>whitelabel-classic:classic</c> gates <see cref="CashShopCatalogCheck.IsClassicModeAllowed"/> and
    /// <see cref="CashShopCatalogCheck.IsClassic097dAllowed"/> cleanly while keeping 0.97d catalog item validation intact.
    /// </summary>
    [Test]
    public void ClassicSwitch_GatesClassicModeAndAllowsCatalogVersionSafetyCheck()
    {
        var gameConfig = new BasicModel.GameConfiguration();
        var lorencia = new BasicModel.GameMapDefinition { Number = 0, Name = "Lorencia", IsActive = true, IntroducedIn = GameVersion.Version097d };
        gameConfig.Maps.Add(lorencia);

        var gateOn = new HubFeatureGate(_ => AllowAllFree(), () => null, () => [], subscribeToDeveloperHub: false);
        var gateOff = new HubFeatureGate(_ => AllowAllFree(), () => null, () => ["whitelabel-classic:classic"], subscribeToDeveloperHub: false);

        Assert.That(CashShopCatalogCheck.IsClassic097dConfiguration(gameConfig), Is.True);
        Assert.That(CashShopCatalogCheck.IsClassicModeAllowed(gateOn), Is.True);
        Assert.That(CashShopCatalogCheck.IsClassic097dAllowed(gameConfig, gateOn), Is.True);

        Assert.That(CashShopCatalogCheck.IsClassicModeAllowed(gateOff), Is.False);
        Assert.That(CashShopCatalogCheck.IsClassic097dAllowed(gameConfig, gateOff), Is.False);
        Assert.That(CashShopCatalogCheck.IsClassic097dConfiguration(gameConfig), Is.True, "Version safety check stays active even when Classic add-on toggles off.");
    }

    /// <summary>
    /// Verifies <c>whitelabel-classic:auto-tunnel</c> disables tunnel input and saving on <see cref="HostProfile"/>
    /// with an inline EN/VI notice linking <c>server-plan</c>, falls back QR/play URL to LAN/public address,
    /// and never locks the Host out of <see cref="HostProfile"/>.
    /// </summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task HostProfile_AutoTunnelDisabled_DisablesTunnelOverride_NeverLocksHostProfileAsync()
    {
        var stateFile = Path.Combine(this._tempDir!, "host-phone-state.json");
        HostProfile.StateFilePathForTests = () => stateFile;
        HnmoStateStore.OpenShared(stateFile)!.WriteSection(
            "hostPhoneReach",
            new { TunnelUrl = "https://play.example.trycloudflare.com", PublicDirectoryOptIn = false, PublicDirectoryLabel = "" },
            JsonSerializerOptions.Default);

        var gate = new HubFeatureGate(_ => AllowAllFree(), () => stateFile, subscribeToDeveloperHub: false);
        gate.SetHostPausedFeatures(["whitelabel-classic:auto-tunnel"], stateFile);

        using var bunit = CreateHostProfileContext(gate);
        var page = bunit.Render<HostProfile>();
        page.WaitForState(() => page.FindAll("#profile-phone-reach").Count == 1, TimeSpan.FromSeconds(10));

        Assert.That(page.Find("#profile-tunnel-url").HasAttribute("disabled"), Is.True);
        Assert.That(page.Find("#profile-tunnel-disabled-note").TextContent, Does.Contain("Paused by you (Server settings).").And.Not.Contain("Turned off by HNMO for safety.").And.Not.Contain("whitelabel-classic:auto-tunnel"));
        Assert.That(page.Find("#profile-tunnel-disabled-note a[href='host-settings#settings-paused-features']"), Is.Not.Null);
        Assert.That(page.Find("#profile-phone-url").GetAttribute("value"), Does.StartWith("http://play.example.com"), "Falls back cleanly to publicAddress when tunnel disabled.");
        Assert.That(page.Find("#profile-phone-save"), Is.Not.Null, "Core HostProfile remains open cleanly.");

        // Attempt to save tunnel URL via form click when disabled -> blocked with error message.
        await page.Find("#profile-phone-save").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()).ConfigureAwait(false);
        Assert.That(page.Find("#profile-phone-error").TextContent, Does.Contain("Paused by you (Server settings).").And.Not.Contain("Turned off by HNMO for safety.").And.Not.Contain("whitelabel-classic:auto-tunnel"));

        // Hub safety disable shows distinct "Turned off by HNMO for safety." wording and links to server-plan.
        var hubKilledGate = new HubFeatureGate(
            _ => new EffectiveFeaturePolicyState(
                FeaturePolicyStatus.Valid,
                true,
                false,
                ["whitelabel-classic:auto-tunnel"],
                [],
                [],
                1,
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow.AddDays(13),
                string.Empty),
            () => stateFile,
            subscribeToDeveloperHub: false);
        using var hubKilledCtx = CreateHostProfileContext(hubKilledGate);
        var hubKilledPage = hubKilledCtx.Render<HostProfile>();
        hubKilledPage.WaitForState(() => hubKilledPage.FindAll("#profile-tunnel-disabled-note").Count == 1, TimeSpan.FromSeconds(10));
        Assert.That(hubKilledPage.Find("#profile-tunnel-disabled-note").TextContent, Does.Contain("Turned off by HNMO for safety.").And.Not.Contain("Paused by you"));
        Assert.That(hubKilledPage.Find("#profile-tunnel-disabled-note a[href='server-plan']"), Is.Not.Null);
        await hubKilledPage.Find("#profile-phone-save").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()).ConfigureAwait(false);
        Assert.That(hubKilledPage.Find("#profile-phone-error").TextContent, Does.Contain("Turned off by HNMO for safety.").And.Not.Contain("Paused by you"));

        // Lift local pause -> tunnel input unlocks and play URL switches back to tunnel URL.
        gate.SetHostPausedFeatures([], stateFile);
        page.WaitForState(() => !page.Find("#profile-tunnel-url").HasAttribute("disabled"), TimeSpan.FromSeconds(5));
        Assert.That(page.Find("#profile-phone-url").GetAttribute("value"), Is.EqualTo("https://play.example.trycloudflare.com/"));
    }

    /// <summary>
    /// Verifies remaining AdminPanel routes (<c>map-editor</c>, <c>terrain-editor</c>, <c>custom-ranks</c>,
    /// <c>vault-chaos</c>, <c>duplicate-freeze</c>, <c>banned-words</c>, <c>stripe</c>) hide in nav and render
    /// the inline <c>#feature-gate-route-guard</c> when OFF, then restore cleanly when ON, and verifies per-realm
    /// <see cref="HubFeaturePolicyAdapter"/> isolation across <c>s6</c>, <c>s9</c>, <c>classic</c>, <c>arena</c>.
    /// </summary>
    /// <param name="featureId">Feature ID.</param>
    /// <param name="route">AdminPanel route.</param>
    [TestCase("studio-content:map-editor", "map-editor")]
    [TestCase("studio-content:terrain-editor", "terrain-editor")]
    [TestCase("studio-content:custom-ranks", "custom-ranks")]
    [TestCase("studio-content:vault-chaos", "vault-chaos-rewards")]
    [TestCase("enterprise-security:duplicate-freeze", "duplicate-items")]
    [TestCase("enterprise-security:banned-words", "banned-words")]
    [TestCase("payments-vip:stripe", "stripe")]
    public void RemainingAdminRoutes_ToggleOffAndOn_AcrossNavAccessAndMainLayout(string featureId, string route)
    {
        var previousTestTools = AdminPanelEnvironment.AreTestToolsAvailable;
        if (string.Equals(route, "stripe", StringComparison.OrdinalIgnoreCase))
        {
            AdminPanelEnvironment.AreTestToolsAvailable = true;
        }

        try
        {
            var policies = new HashSet<string>(StringComparer.Ordinal)
            {
                AdminPolicies.Administrator, AdminPolicies.Operator, AdminPolicies.CashShop, AdminPolicies.Viewer,
            };
            var paused = true;
            var gate = new HubFeatureGate(_ => AllowAllFree(), () => null, () => paused ? [featureId] : [], subscribeToDeveloperHub: false);

            Assert.That(AdminNavAccess.CanOpen(route, policies, gate), Is.False);
            Assert.That(AdminNavAccess.CanOpenUrl(route, policies, gate), Is.False);

            using var layoutCtx = CreateMainLayoutContext(gate);
            var nav = layoutCtx.Services.GetRequiredService<NavigationManager>();
            nav.NavigateTo("/" + route);
            var blocked = layoutCtx.Render<MainLayout>(p => p.Add(x => x.Body, builder =>
            {
                builder.OpenElement(0, "div");
                builder.AddAttribute(1, "id", "target-body");
                builder.AddContent(2, "PAGE_BODY");
                builder.CloseElement();
            }));
            Assert.That(blocked.FindAll("#feature-gate-route-guard"), Has.Count.EqualTo(1));
            Assert.That(blocked.FindAll("#target-body"), Is.Empty);

            paused = false;
            Assert.That(AdminNavAccess.CanOpen(route, policies, gate), Is.True);
            var allowed = layoutCtx.Render<MainLayout>(p => p.Add(x => x.Body, builder =>
            {
                builder.OpenElement(0, "div");
                builder.AddAttribute(1, "id", "target-body");
                builder.AddContent(2, "PAGE_BODY");
                builder.CloseElement();
            }));
            Assert.That(allowed.FindAll("#feature-gate-route-guard"), Is.Empty);
            Assert.That(allowed.Find("#target-body").TextContent, Is.EqualTo("PAGE_BODY"));
        }
        finally
        {
            AdminPanelEnvironment.AreTestToolsAvailable = previousTestTools;
        }
    }

    /// <summary>
    /// Verifies <see cref="HubFeaturePolicyAdapter"/> host-wide vs per-realm pause isolation across
    /// <c>s6</c>, <c>s9</c>, <c>classic</c>, and <c>arena</c>.
    /// </summary>
    [Test]
    public void HubFeaturePolicyAdapter_IsolatesPerRealmPausesAcross4Realms()
    {
        var pausePath = Path.Combine(this._tempDir!, HnmoStateStore.StateFileName);
        HubFeaturePolicyAdapter.SaveHostPauses(pausePath, ["studio-content:npcs"]);
        HubFeaturePolicyAdapter.SaveHostPausesForRealm(pausePath, "arena", ["payments-vip:vip"]);
        HubFeaturePolicyAdapter.SaveHostPausesForRealm(pausePath, "classic", ["whitelabel-classic:classic"]);

        var s6 = HubFeaturePolicyAdapter.ReadForRealm(null, pausePath, "s6");
        var s9 = HubFeaturePolicyAdapter.ReadForRealm(null, pausePath, "s9");
        var classic = HubFeaturePolicyAdapter.ReadForRealm(null, pausePath, "classic");
        var arena = HubFeaturePolicyAdapter.ReadForRealm(null, pausePath, "arena");

        Assert.That(s6.IsFeatureAllowed("studio-content:npcs"), Is.False);
        Assert.That(s9.IsFeatureAllowed("studio-content:npcs"), Is.False);
        Assert.That(classic.IsFeatureAllowed("studio-content:npcs"), Is.False);
        Assert.That(arena.IsFeatureAllowed("studio-content:npcs"), Is.False);

        Assert.That(arena.IsFeatureAllowed("payments-vip:vip"), Is.False);
        Assert.That(s6.IsFeatureAllowed("payments-vip:vip"), Is.True);
        Assert.That(s9.IsFeatureAllowed("payments-vip:vip"), Is.True);
        Assert.That(classic.IsFeatureAllowed("payments-vip:vip"), Is.True);

        Assert.That(classic.IsFeatureAllowed("whitelabel-classic:classic"), Is.False);
        Assert.That(s6.IsFeatureAllowed("whitelabel-classic:classic"), Is.True);
    }

    /// <summary>
    /// Verifies <see cref="AccountGuessGuard.InvokeWithBodyLimitAsync"/> enforces <c>enterprise-security:shield</c>
    /// lockouts ONLY when enabled while always keeping the HTTP <c>413</c> max-body-size safety floor active.
    /// </summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task AccountGuessGuard_RespectsShieldSwitch_WhileAlwaysEnforcingBodySizeFloorAsync()
    {
        var guard = new AccountGuessGuard(TimeProvider.System);
        var shieldEnabled = false;

        // 1. Even with Shield OFF, oversized >64 KB portal body is ALWAYS refused with 413 PayloadTooLarge (safety floor).
        var oversized = new DefaultHttpContext();
        oversized.Request.Method = HttpMethods.Post;
        oversized.Request.Path = "/portal/account/overview";
        oversized.Request.ContentType = "application/json";
        oversized.Request.ContentLength = 70_000;
        oversized.Request.Body = new MemoryStream(new byte[70_000]);
        await AccountGuessGuard.InvokeWithBodyLimitAsync(oversized, () => Task.CompletedTask, guard: guard, isShieldEnabled: () => shieldEnabled).ConfigureAwait(false);
        Assert.That(oversized.Response.StatusCode, Is.EqualTo(StatusCodes.Status413PayloadTooLarge));

        // 2. With Shield OFF, wrong password attempts pass cleanly to downstream endpoint without adding lockouts.
        var payload = Encoding.UTF8.GetBytes("{\"loginName\":\"alice\",\"password\":\"bad\"}");
        for (var i = 0; i < 12; i++)
        {
            var ctx = new DefaultHttpContext();
            ctx.Request.Method = HttpMethods.Post;
            ctx.Request.Path = "/portal/account/overview";
            ctx.Request.ContentType = "application/json";
            ctx.Request.ContentLength = payload.Length;
            ctx.Request.Body = new MemoryStream(payload);
            await AccountGuessGuard.InvokeWithBodyLimitAsync(
                ctx,
                () =>
                {
                    ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                },
                guard: guard,
                isShieldEnabled: () => shieldEnabled).ConfigureAwait(false);
            Assert.That(ctx.Response.StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));
        }

        // 3. Turn Shield ON -> 10 failures lock out the 11th request with 429!
        shieldEnabled = true;
        for (var i = 0; i < AccountGuessGuard.MaximumFailures; i++)
        {
            var ctx = new DefaultHttpContext();
            ctx.Request.Method = HttpMethods.Post;
            ctx.Request.Path = "/portal/account/overview";
            ctx.Request.ContentType = "application/json";
            ctx.Request.ContentLength = payload.Length;
            ctx.Request.Body = new MemoryStream(payload);
            await AccountGuessGuard.InvokeWithBodyLimitAsync(
                ctx,
                () =>
                {
                    ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                },
                guard: guard,
                isShieldEnabled: () => shieldEnabled).ConfigureAwait(false);
        }

        var blockedCtx = new DefaultHttpContext();
        blockedCtx.Request.Method = HttpMethods.Post;
        blockedCtx.Request.Path = "/portal/account/overview";
        blockedCtx.Request.ContentType = "application/json";
        blockedCtx.Request.ContentLength = payload.Length;
        blockedCtx.Request.Body = new MemoryStream(payload);
        blockedCtx.Response.Body = new MemoryStream();
        await AccountGuessGuard.InvokeWithBodyLimitAsync(blockedCtx, () => Task.CompletedTask, guard: guard, isShieldEnabled: () => shieldEnabled).ConfigureAwait(false);
        Assert.That(blockedCtx.Response.StatusCode, Is.EqualTo(StatusCodes.Status429TooManyRequests));
    }

    internal static EffectiveFeaturePolicyState AllowAllFree() => new(
        FeaturePolicyStatus.Missing,
        false,
        false,
        [],
        [],
        [],
        0,
        null,
        null,
        string.Empty);

    internal static BunitContext CreateHostProfileContext(IHubFeatureGate gate)
    {
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = setup.CreateNew<GameConfiguration>();
            var plugin = setup.CreateNew<PlugInConfiguration>();
            plugin.TypeId = typeof(GameNamePlugIn).GUID;
            plugin.IsActive = true;
            plugin.CustomConfiguration = JsonSerializer.Serialize(new GameNameConfiguration { Name = "Test MU" });
            config.PlugInConfigurations.Add(plugin);
            setup.SaveChangesAsync().GetAwaiter().GetResult();
        }

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var writes = new PluginWriteOperations(provider, source.Object, new PlugInManager([], NullLoggerFactory.Instance, null, null), AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });

        var settings = new Mock<IHostSettingsService>();
        settings.Setup(s => s.Load()).Returns(new HostSettings { PublicAddress = "play.example.com", GameAddress = "public", GameAddressRefreshSeconds = 300 });

        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var services = ctx.Services;
        services.AddLogging();
        services.AddDataProtection();
        services.AddSingleton<IPersistenceContextProvider>(provider);
        services.AddSingleton(writes);
        services.AddSingleton(settings.Object);
        services.AddSingleton(Mock.Of<IToastService>());
        var users = new InMemoryAdminUserRepository();
        services.AddSingleton<IAdminUserRepository>(users);
        services.AddSingleton(Options.Create(new AdminPanelAuthOptions()));
        services.AddSingleton<AdminUserSecretProtector>();
        services.AddSingleton<IPasswordHasher<AdminUser>, BCryptPasswordHasher>();
        services.AddSingleton<BootstrapAdminUserProvider>();
        services.AddScoped<AdminUserStore>();
        services.AddScoped<IUserStore<AdminUser>>(p => p.GetRequiredService<AdminUserStore>());
        services.AddIdentityCore<AdminUser>().AddDefaultTokenProviders();
        services.AddScoped<CurrentAdminUserService>();
        var auth = ctx.AddAuthorization();
        auth.SetAuthorized("admin");
        auth.SetRoles(AdminRoles.Administrator);
        auth.SetPolicies(AdminPolicies.Administrator);
        services.AddScoped<AdminPolicyGuard>();
        services.AddSingleton(gate);
        ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        ctx.ComponentFactories.AddStub<PageHelp>();
        ctx.Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        return ctx;
    }

    private static BunitContext CreateMainLayoutContext(IHubFeatureGate gate)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var auth = context.AddAuthorization();
        auth.SetAuthorized("admin");
        auth.SetRoles(AdminRoles.Administrator);
        auth.SetPolicies(AdminPolicies.Administrator);
        context.Services.AddLogging();
        context.Services.AddSingleton(Options.Create(new AdminPanelAuthOptions { RequireTwoFactor = false }));
        context.Services.AddSingleton<NavigationHistory>();
        context.Services.AddSingleton(Mock.Of<IToastService>());
        context.Services.AddSingleton(Mock.Of<IModalService>());
        context.Services.AddSingleton<LoadingOverlayService>();
        context.Services.AddSingleton(Mock.Of<IJSRuntime>());
        context.Services.AddSingleton<IPersistenceContextProvider>(new InMemoryPersistenceContextProvider());
        context.Services.AddSingleton(Mock.Of<IMigratableDatabaseContextProvider>());
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(s => s.Servers).Returns(new List<IManageableServer>());
        context.Services.AddSingleton(serverProvider.Object);
        context.Services.AddSingleton(new PlugInManager([], NullLoggerFactory.Instance, null, null));
        context.Services.AddSingleton<IChangeNotificationService>(new ChangeNotificationService());
        context.Services.AddSingleton(new HttpClient());
        context.Services.AddSingleton<AdminNavigationPreferences>();
        context.Services.AddSingleton(gate);
        context.ComponentFactories.AddStub<NavMenu>();
        context.ComponentFactories.AddStub<SeasonSwitcher>();
        context.ComponentFactories.AddStub<ConfigurationSearch>();
        context.ComponentFactories.AddStub<LanguageSwitch>();
        context.ComponentFactories.AddStub<LoginDisplay>();
        context.ComponentFactories.AddStub<CreationPanel>();
        context.ComponentFactories.AddStub<HostClock>();
        context.ComponentFactories.AddStub<ThemeSelector>();
        context.ComponentFactories.AddStub<BreadcrumbNavigation>();
        context.ComponentFactories.AddStub<HostUpdateBanner>();
        context.ComponentFactories.AddStub<GoogleNoticeBanner>();
        context.ComponentFactories.AddStub<ToastContainer>();
        context.ComponentFactories.AddStub<ModalContainer>();
        context.ComponentFactories.AddStub<ModalLoadingIndicator>();
        context.ComponentFactories.AddStub<PageHelp>();
        context.Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        return context;
    }

    private sealed class StubStripeOkHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"id\":\"cs_test_FeatureGate\",\"url\":\"https://checkout.stripe.com/c/pay/cs_test_FeatureGate\",\"livemode\":false}"),
            });
    }
}
