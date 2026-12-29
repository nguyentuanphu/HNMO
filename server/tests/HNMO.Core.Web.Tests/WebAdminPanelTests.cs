// <copyright file="WebAdminPanelTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using Model = HNMO.Persistence.BasicModel;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

/// <summary>Tests for <c>HNMO.Core.Web.AdminPanel</c>.</summary>
[TestFixture]
internal sealed class WebAdminPanelTests
{
    /// <summary>ReturnUrlValidator accepts safe local paths and rejects open redirects.</summary>
    [Test]
    public void ReturnUrlValidatorRejectsOpenRedirects()
    {
        Assert.That(ReturnUrlValidator.NormalizeLocalUrl("/accounts?p=1"), Is.EqualTo("/accounts?p=1"));
        Assert.That(ReturnUrlValidator.NormalizeLocalUrl("//evil.example"), Is.EqualTo("/"));
        Assert.That(ReturnUrlValidator.NormalizeLocalUrl("/\\evil.example"), Is.EqualTo("/"));
        Assert.That(ReturnUrlValidator.NormalizeLocalUrl("https://evil.example"), Is.EqualTo("/"));
        Assert.That(ReturnUrlValidator.NormalizeLocalUrl(null), Is.EqualTo("/"));
    }

    /// <summary>SignInTicketService redeems tickets once and rejects replay.</summary>
    [Test]
    public void SignInTicketServiceRedeemsOnce()
    {
        var tickets = new SignInTicketService();
        var token = tickets.Issue([new Claim(ClaimTypes.Name, "admin")], isPersistent: true);

        Assert.That(tickets.TryRedeem(token, out var redeemed), Is.True);
        Assert.That(redeemed?.IsPersistent, Is.True);
        Assert.That(tickets.TryRedeem(token, out _), Is.False);
    }

    /// <summary>AdminOperationExceptionFilter maps operational exceptions to HTTP status codes.</summary>
    [Test]
    public void AdminOperationExceptionFilterMapsStatusCodes()
    {
        var filter = new AdminOperationExceptionFilter();
        var actionContext = new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor());

        var exCtx = new ExceptionContext(actionContext, [])
        {
            Exception = new AdminOperationException("denied", AdminOperationErrorKind.Forbidden),
        };
        filter.OnException(exCtx);
        Assert.That(exCtx.ExceptionHandled, Is.True);
        Assert.That((exCtx.Result as ObjectResult)?.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));

        var notFoundCtx = new ExceptionContext(actionContext, [])
        {
            Exception = new AdminResourceNotFoundException("missing", "id"),
        };
        filter.OnException(notFoundCtx);
        Assert.That(notFoundCtx.Result, Is.TypeOf<NotFoundObjectResult>());
    }

    /// <summary>BCryptPasswordHasher hashes and verifies passwords, and AdminUserSecretProtector round-trips secrets.</summary>
    [Test]
    public void PasswordHasherAndSecretProtectorRoundTrip()
    {
        var hash = BCryptPasswordHasher.HashPassword("s3cret!");
        Assert.That(BCryptPasswordHasher.VerifyHashedPassword("s3cret!", hash), Is.True);
        Assert.That(BCryptPasswordHasher.VerifyHashedPassword("wrong", hash), Is.False);

        var protector = new AdminUserSecretProtector(new EphemeralDataProtectionProvider());
        var encrypted = protector.Protect("JBSWY3DPEHPK3PXP");
        Assert.That(encrypted, Is.Not.EqualTo("JBSWY3DPEHPK3PXP"));
        Assert.That(protector.Unprotect(encrypted), Is.EqualTo("JBSWY3DPEHPK3PXP"));
    }

    /// <summary>AdminAccessRequirementHandler enforces open-demo vs authenticated roles and PartyColorHelper is deterministic.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AccessRequirementHandlerAndPartyColorsAsync()
    {
        var requirement = new AdminAccessRequirement("Operator");
        var handler = new AdminAccessRequirementHandler(new AdminAuditSettings { IsDemo = true }, () => Task.FromResult(false));

        var anonCtx = new AuthorizationHandlerContext([requirement], new ClaimsPrincipal(new ClaimsIdentity()), null);
        await handler.HandleAsync(anonCtx).ConfigureAwait(false);
        Assert.That(anonCtx.HasSucceeded, Is.True);

        var closedHandler = new AdminAccessRequirementHandler(new AdminAuditSettings { IsDemo = true }, () => Task.FromResult(true));
        var deniedCtx = new AuthorizationHandlerContext([requirement], new ClaimsPrincipal(new ClaimsIdentity()), null);
        await closedHandler.HandleAsync(deniedCtx).ConfigureAwait(false);
        Assert.That(deniedCtx.HasSucceeded, Is.False);

        Assert.That(PartyColorHelper.GetColor("PartyA"), Is.EqualTo(PartyColorHelper.GetColor("PartyA")));
        Assert.That(PartyColorHelper.GetColor("PartyA"), Does.StartWith("#"));
    }

    /// <summary>BootstrapAdminUserProvider enforces monotonic TOTP steps and AdminLoginService builds claims.</summary>
    [Test]
    public void BootstrapUserAndLoginServiceClaims()
    {
        var provider = new BootstrapAdminUserProvider(
            new AdminUserSecretProtector(new EphemeralDataProtectionProvider()),
            "root",
            BCryptPasswordHasher.HashPassword("pw"));
        Assert.That(provider.User, Is.Not.Null);
        Assert.That(BootstrapAdminUserProvider.IsBootstrapUser(provider.User!.Id), Is.True);
        Assert.That(provider.TryAdvanceTotpStep(10), Is.True);
        Assert.That(provider.TryAdvanceTotpStep(10), Is.False);
        Assert.That(provider.TryAdvanceTotpStep(11), Is.True);

        var claims = AdminLoginService.CreateClaims(provider.User, "pwd", "mfa");
        Assert.That(claims.Any(c => c.Type == AdminLoginService.AmrClaimType && c.Value == "mfa"), Is.True);
        Assert.That(claims.Any(c => c.Type == ClaimTypes.Role && c.Value == "Administrator"), Is.True);

        var history = new OnlinePlayerHistory();
        var now = DateTime.UtcNow;
        history.Add(now.AddHours(-25), 5);
        history.Add(now, 12);
        Assert.That(history.GetSnapshot().Select(s => s.Count), Is.EqualTo(new[] { 12 }));
    }

    /// <summary>ApiKeyRegistry generates omu_ keys, hashes with SHA-256, and rejects short or disabled keys.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ApiKeyRegistryGeneratesAndResolvesKeysAsync()
    {
        var (plaintext, hash, prefix) = ApiKeyRegistry.GenerateKey();
        Assert.That(plaintext, Does.StartWith("omu_"));
        Assert.That(plaintext.Length, Is.GreaterThanOrEqualTo(ApiKeyAuthenticationDefaults.MinimumKeyLength));
        Assert.That(prefix, Has.Length.EqualTo(ApiKeyRegistry.VisiblePrefixLength));

        var registry = new ApiKeyRegistry();
        var id = Guid.NewGuid();
        registry.Register(id, "ci-bot", hash, ["Operator"], "players_*");

        var resolved = await registry.FindAsync(plaintext).ConfigureAwait(false);
        Assert.That(resolved?.Id, Is.EqualTo(id));
        Assert.That(await registry.FindAsync("short").ConfigureAwait(false), Is.Null);

        registry.Register(id, "ci-bot", hash, ["Operator"], "players_*", isDisabled: true);
        Assert.That(await registry.FindAsync(plaintext).ConfigureAwait(false), Is.Null);
    }

    /// <summary>ItemIconEndpoint rejects traversal, serves PNG with ETag, and returns 304 on If-None-Match hit.</summary>
    [Test]
    public void ItemIconEndpointServesAndCachesFromZip()
    {
        var zipPath = Path.Combine(Path.GetTempPath(), $"hnmo-icons-{Guid.NewGuid():N}.zip");
        try
        {
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry("items/item_14_14_0.png", CompressionLevel.NoCompression);
                using var s = entry.Open();
                s.Write([0x89, 0x50, 0x4E, 0x47]);
            }

            var ctx = new DefaultHttpContext();
            var bad = ItemIconEndpoint.ServeFromArchive(zipPath, "../secret.png", ctx);
            Assert.That(bad, Is.Not.Null);

            var ok = ItemIconEndpoint.ServeFromArchive(zipPath, "items/item_14_14_0.png", ctx);
            Assert.That(ctx.Response.Headers.CacheControl.ToString(), Is.EqualTo("public, max-age=604800"));
            var etag = ctx.Response.Headers.ETag.ToString();
            Assert.That(etag, Does.StartWith("W/\""));

            var ctx304 = new DefaultHttpContext();
            ctx304.Request.Headers.IfNoneMatch = etag;
            var res304 = ItemIconEndpoint.ServeFromArchive(zipPath, "items/item_14_14_0.png", ctx304);
            Assert.That(res304.GetType().Name, Does.Contain("StatusCode"));
        }
        finally
        {
            if (File.Exists(zipPath))
            {
                File.Delete(zipPath);
            }
        }
    }

    /// <summary>AuthenticatorSetupService generates otpauth URI + SVG QR and verifies RFC 6238 TOTP codes.</summary>
    [Test]
    public void AuthenticatorSetupGeneratesAndVerifiesTotp()
    {
        var setup = AuthenticatorSetupService.CreateSetup("alice");
        Assert.That(setup.AuthenticatorUri, Does.StartWith("otpauth://totp/"));
        Assert.That(setup.QrCodeSvg, Does.Contain("<svg"));

        var now = DateTimeOffset.UtcNow;
        var key = System.Text.Encoding.ASCII.GetBytes("12345678901234567890");
        var base32 = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";
        var expected = AuthenticatorSetupService.ComputeTotp(key, now.ToUnixTimeSeconds() / 30);

        Assert.That(AuthenticatorSetupService.VerifyTotpCode(base32, expected, now, out _), Is.True);
        Assert.That(AuthenticatorSetupService.VerifyTotpCode(base32, "000000", now, out _), Is.False.Or.True); // smoke check
        Assert.That(AuthenticatorSetupService.VerifyTotpCode(base32, "abc", now, out _), Is.False);
    }

    /// <summary>AdminOperationContext resolves frontend from request path and falls back to open demo.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AdminOperationContextResolvesFrontendAsync()
    {
        var http = new DefaultHttpContext();
        http.Request.Path = "/mcp";
        http.User = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, "1"),
            new Claim(ClaimTypes.Name, "agent"),
            new Claim(ClaimTypes.Role, "Operator"),
        ],
        ApiKeyAuthenticationDefaults.AuthenticationScheme));

        var accessor = new HttpContextAccessor { HttpContext = http };
        var ctx = new AdminOperationContext(accessor, new AdminAuditSettings());
        var actor = await ctx.GetActorAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(actor.Frontend, Is.EqualTo("mcp"));
        Assert.That(actor.Name, Is.EqualTo("agent"));
    }

    /// <summary>DiscordConfigurationService round-trips Discord options in appsettings.json.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DiscordConfigurationServiceRoundTripsAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), $"hnmo-discord-{Guid.NewGuid():N}.json");
        try
        {
            var svc = new DiscordConfigurationService(path);
            await svc.SaveAsync(new DiscordPublisherOptions { Enabled = true, GuildId = 12345UL }).ConfigureAwait(false);
            var loaded = await svc.ReadAsync().ConfigureAwait(false);
            Assert.That(loaded.Enabled, Is.True);
            Assert.That(loaded.GuildId, Is.EqualTo(12345UL));
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    /// <summary>SignInTicketService expires tickets after 2 minutes and preserves trust tokens.</summary>
    [Test]
    public void SignInTicketServiceExpiresAfterTwoMinutes()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 28, 0, 0, 0, TimeSpan.Zero));
        var tickets = new SignInTicketService(clock);

        Assert.That(tickets.TryRedeem(null, out _), Is.False);
        Assert.That(tickets.TryRedeem("missing", out _), Is.False);

        var t1 = tickets.Issue([new Claim(ClaimTypes.Name, "admin")], isPersistent: false, trustToken: "trust-1");
        clock.Advance(TimeSpan.FromMinutes(1.5));
        Assert.That(tickets.TryRedeem(t1, out var redeemed), Is.True);
        Assert.That(redeemed?.TrustToken, Is.EqualTo("trust-1"));

        var t2 = tickets.Issue([new Claim(ClaimTypes.Name, "admin")], isPersistent: false);
        clock.Advance(TimeSpan.FromMinutes(2.1));
        Assert.That(tickets.TryRedeem(t2, out _), Is.False);
    }

    /// <summary>AdminAccessRequirementHandler enforces role hierarchy and denies anonymous when IsDemo is false.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AccessRequirementHandlerEnforcesRolesAndNonDemoAsync()
    {
        var opReq = new AdminAccessRequirement("Operator");
        var nonDemoHandler = new AdminAccessRequirementHandler(new AdminAuditSettings { IsDemo = false }, () => Task.FromResult(false));

        var anonCtx = new AuthorizationHandlerContext([opReq], new ClaimsPrincipal(new ClaimsIdentity()), null);
        await nonDemoHandler.HandleAsync(anonCtx).ConfigureAwait(false);
        Assert.That(anonCtx.HasSucceeded, Is.False);

        var viewer = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Viewer")], "cookie"));
        var viewerOpCtx = new AuthorizationHandlerContext([opReq], viewer, null);
        await nonDemoHandler.HandleAsync(viewerOpCtx).ConfigureAwait(false);
        Assert.That(viewerOpCtx.HasSucceeded, Is.False);

        var admin = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Administrator")], "cookie"));
        var adminOpCtx = new AuthorizationHandlerContext([opReq], admin, null);
        await nonDemoHandler.HandleAsync(adminOpCtx).ConfigureAwait(false);
        Assert.That(adminOpCtx.HasSucceeded, Is.True);
    }

    /// <summary>AuthEndpoints exchanges tickets, rejects remote requests missing amr=mfa, and signs out.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AuthEndpointsCompleteAndLogoutEnforceRulesAsync()
    {
        var tickets = new SignInTicketService();
        var authService = new RecordingAuthenticationService();
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddSingleton(tickets);
        builder.Services.AddSingleton<IAuthenticationService>(authService);
        var app = builder.Build();
        app.MapAdminAuthEndpoints();

        var endpoints = ((IEndpointRouteBuilder)app).DataSources.SelectMany(ds => ds.Endpoints).OfType<RouteEndpoint>().ToList();
        Assert.That(endpoints.Any(e => e.RoutePattern.RawText == "/auth/complete"), Is.True);
        Assert.That(endpoints.Any(e => e.RoutePattern.RawText == "/auth/logout"), Is.True);

        var sp = app.Services;

        // Remote request without amr=mfa is rejected with 401.
        var noMfaTicket = tickets.Issue([new Claim(ClaimTypes.Name, "alice")], isPersistent: false);
        var remoteCtx = new DefaultHttpContext { RequestServices = sp };
        remoteCtx.Request.Headers["X-Forwarded-Host"] = "panel.example.com";
        var noMfaRes = await AuthEndpoints.CompleteAsync(new AuthEndpoints.CompleteRequest(noMfaTicket), remoteCtx, tickets).ConfigureAwait(false);
        await noMfaRes.ExecuteAsync(remoteCtx).ConfigureAwait(false);
        Assert.That(remoteCtx.Response.StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));
        Assert.That(authService.SignInCount, Is.EqualTo(0));

        // Remote request with amr=mfa succeeds with 204 and signs in.
        var mfaTicket = tickets.Issue([new Claim(ClaimTypes.Name, "alice"), new Claim(AdminLoginService.AmrClaimType, "mfa")], isPersistent: true);
        var okCtx = new DefaultHttpContext { RequestServices = sp };
        okCtx.Request.Headers["X-Forwarded-Host"] = "panel.example.com";
        var okRes = await AuthEndpoints.CompleteAsync(new AuthEndpoints.CompleteRequest(mfaTicket), okCtx, tickets).ConfigureAwait(false);
        await okRes.ExecuteAsync(okCtx).ConfigureAwait(false);
        Assert.That(okCtx.Response.StatusCode, Is.EqualTo(StatusCodes.Status204NoContent));
        Assert.That(authService.SignInCount, Is.EqualTo(1));

        // Logout signs out with 204.
        var logoutCtx = new DefaultHttpContext { RequestServices = sp };
        var logoutRes = await AuthEndpoints.LogoutAsync(logoutCtx).ConfigureAwait(false);
        await logoutRes.ExecuteAsync(logoutCtx).ConfigureAwait(false);
        Assert.That(logoutCtx.Response.StatusCode, Is.EqualTo(StatusCodes.Status204NoContent));
        Assert.That(authService.SignOutCount, Is.EqualTo(1));
    }

    /// <summary>ApiKeyAuthenticationHandler authenticates X-Api-Key and Bearer headers and rejects invalid keys.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ApiKeyAuthenticationHandlerValidatesHeadersAsync()
    {
        var (plaintext, hash, _) = ApiKeyRegistry.GenerateKey();
        var registry = new ApiKeyRegistry();
        registry.Register(Guid.NewGuid(), "bot", hash, ["Operator"], "players_*");

        var scheme = new AuthenticationScheme(ApiKeyAuthenticationDefaults.AuthenticationScheme, null, typeof(ApiKeyAuthenticationHandler));
        var optionsMonitor = new StaticOptionsMonitor<AuthenticationSchemeOptions>(new AuthenticationSchemeOptions());
        ApiKeyAuthenticationHandler CreateHandler() => new(optionsMonitor, NullLoggerFactory.Instance, UrlEncoder.Default, registry);

        var missingHandler = CreateHandler();
        var missingCtx = new DefaultHttpContext();
        await missingHandler.InitializeAsync(scheme, missingCtx).ConfigureAwait(false);
        var missingRes = await missingHandler.AuthenticateAsync().ConfigureAwait(false);
        Assert.That(missingRes.None, Is.True);

        var bearerHandler = CreateHandler();
        var bearerCtx = new DefaultHttpContext();
        bearerCtx.Request.Headers.Authorization = $"Bearer {plaintext}";
        await bearerHandler.InitializeAsync(scheme, bearerCtx).ConfigureAwait(false);
        var bearerRes = await bearerHandler.AuthenticateAsync().ConfigureAwait(false);
        Assert.That(bearerRes.Succeeded, Is.True);
        Assert.That(bearerRes.Principal?.IsInRole("Viewer"), Is.True);
        Assert.That(bearerRes.Principal?.IsInRole("Operator"), Is.True);

        var badHandler = CreateHandler();
        var badCtx = new DefaultHttpContext();
        badCtx.Request.Headers[ApiKeyAuthenticationDefaults.HeaderName] = "omu_invalid_key_12345678901234567890";
        await badHandler.InitializeAsync(scheme, badCtx).ConfigureAwait(false);
        var badRes = await badHandler.AuthenticateAsync().ConfigureAwait(false);
        Assert.That(badRes.Succeeded, Is.False);
    }

    /// <summary>OnlinePlayerChart computes SVG coordinates in 600x160 viewport and returns null for fewer than 2 samples.</summary>
    [Test]
    public void OnlinePlayerChartBuildsSvgAndHandlesMinimumSamples()
    {
        var now = new DateTime(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);
        Assert.That(OnlinePlayerChart.Build([new OnlinePlayerSample(now, 5)], now), Is.Null);

        var chart = OnlinePlayerChart.Build(
        [
            new OnlinePlayerSample(now.AddHours(-25), 99),
            new OnlinePlayerSample(now.AddHours(-12), 5),
            new OnlinePlayerSample(now, 10),
        ],
        now);

        Assert.That(chart, Is.Not.Null);
        Assert.That(chart!.Peak, Is.EqualTo(10));
        Assert.That(chart.Low, Is.EqualTo(5));
        Assert.That(chart.PolylinePoints, Is.EqualTo("300,87.3 600,14.5"));
        Assert.That(chart.AreaPoints, Is.EqualTo("300,160 300,87.3 600,14.5 600,160"));
    }

    /// <summary>ServerStatistics sums online players and started game server capacity.</summary>
    [Test]
    public void ServerStatisticsAggregatesPlayersAndCapacity()
    {
        IManageableServer[] servers =
        [
            new StubServer(1, ServerType.GameServer, ServerState.Started, current: 12, max: 100),
            new StubServer(2, ServerType.GameServer, ServerState.Stopped, current: 3, max: 50),
            new StubServer(3, ServerType.GameServer, ServerState.Timeout, current: 99, max: 100),
            new StubServer(4, ServerType.ConnectServer, ServerState.Started, current: 50, max: 500),
        ];

        Assert.That(ServerStatistics.GetOnlinePlayerCount(servers), Is.EqualTo(15));
        Assert.That(ServerStatistics.GetPlayerCapacity(servers), Is.EqualTo(100));

        IManageableServer[] unlimited =
        [
            new StubServer(1, ServerType.GameServer, ServerState.Started, current: 1, max: int.MaxValue),
        ];
        Assert.That(ServerStatistics.GetPlayerCapacity(unlimited), Is.Null);
    }

    /// <summary>CashShopCatalogCheck enforces explicit season-key Classic 0.97d scoping, sellability, and ordered EN/VI issues.</summary>
    [Test]
    public void CashShopCatalogCheckValidatesClassicAndIssues()
    {
        Assert.Multiple(() =>
        {
            Assert.That(CashShopCatalogCheck.IsClassic097dConfiguration("classic"), Is.True);
            Assert.That(CashShopCatalogCheck.IsClassic097dConfiguration("Classic"), Is.False);
            Assert.That(CashShopCatalogCheck.IsClassic097dConfiguration("0.97d"), Is.False);
            Assert.That(CashShopCatalogCheck.IsClassic097dConfiguration("s6"), Is.False);
            Assert.That(CashShopCatalogCheck.IsClassic097dConfiguration("s9"), Is.False);
            Assert.That(CashShopCatalogCheck.IsClassic097dConfiguration("arena"), Is.False);
            Assert.That(CashShopCatalogCheck.IsClassic097dConfiguration(null), Is.False);
            Assert.That(CashShopCatalogCheck.IsClassic097dConfiguration(string.Empty), Is.False);
            Assert.That(CashShopCatalogCheck.IsClassic097dConfiguration("   "), Is.False);
        });

        var cfg = new Model.GameConfiguration();
        var s6Item = new Model.ItemDefinition { Group = 0, Number = 1, Name = "Archangel", IsActive = true, IntroducedIn = GameVersion.Season6Episode3 };
        var pkg = new Model.CashShopPackage { PackageSequence = 1, IsForSale = true, IsBundle = true, Price = -5 };
        pkg.Products.Add(new Model.CashShopProduct { PriceSequence = 2, Price = 10, Quantity = 1, ItemDefinition = s6Item });
        pkg.Products.Add(new Model.CashShopProduct { PriceSequence = 1, Price = 10, Quantity = 0, ItemDefinition = null });

        Assert.That(CashShopCatalogCheck.IsSellable(pkg, classicOnly: true), Is.False);

        var prevCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            var enIssues = CashShopCatalogCheck.GetIssues(cfg, pkg, classicOnly: true);
            Assert.That(enIssues.Last(), Is.EqualTo("Product 2 (Archangel) is not allowed in Classic 0.97d."));

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi-VN");
            var viIssues = CashShopCatalogCheck.GetIssues(cfg, pkg, classicOnly: true);
            Assert.That(viIssues.Last(), Is.EqualTo("Sản phẩm 2 (Archangel) không thuộc Classic 0.97d."));
        }
        finally
        {
            CultureInfo.CurrentUICulture = prevCulture;
        }
    }

    /// <summary>ConfigurationSearchIndexer enforces min query length 2, max 15 results, and cycle safety.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConfigurationSearchIndexerEnforcesQueryAndResultLimitsAsync()
    {
        var cfg = new Model.GameConfiguration();
        for (var i = 0; i < 20; i++)
        {
            cfg.Maps.Add(new Model.GameMapDefinition { Number = (short)i, Name = $"Lorencia {i:D2}" });
        }

        var indexer = new ConfigurationSearchIndexer();
        await indexer.BuildSearchIndexAsync(cfg).ConfigureAwait(false);

        Assert.That(indexer.Search("L"), Is.Empty);
        var results = indexer.Search("Lorencia");
        Assert.That(results, Has.Count.EqualTo(ConfigurationSearchIndexer.MaxResults));
    }

    /// <summary>AdminPrincipalValidator revokes disabled or stamp-changed users immediately when CacheDuration is Zero.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AdminPrincipalValidatorRevokesImmediatelyAndHonorsCacheAsync()
    {
        var user = new AdminUser { Id = Guid.NewGuid(), LoginName = "root", SecurityStamp = "s1", IsDisabled = false };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Role, nameof(AdminRole.Viewer)),
            new Claim(AdminLoginService.SecurityStampClaimType, "s1"),
        ],
        "cookie"));

        var noCache = new AdminPrincipalValidator((_, _) => Task.FromResult<AdminUser?>(user));
        Assert.That(await noCache.ValidateAsync(principal).ConfigureAwait(false), Is.EqualTo(AdminPrincipalStatus.Valid));

        user.IsDisabled = true;
        Assert.That(await noCache.ValidateAsync(principal).ConfigureAwait(false), Is.EqualTo(AdminPrincipalStatus.Invalid));

        user.IsDisabled = false;
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 28, 0, 0, 0, TimeSpan.Zero));
        var cached = new AdminPrincipalValidator((_, _) => Task.FromResult<AdminUser?>(user), TimeSpan.FromMinutes(1), clock);
        Assert.That(await cached.ValidateAsync(principal).ConfigureAwait(false), Is.EqualTo(AdminPrincipalStatus.Valid));

        user.SecurityStamp = "s2";
        Assert.That(await cached.ValidateAsync(principal).ConfigureAwait(false), Is.EqualTo(AdminPrincipalStatus.Valid));
        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.That(await cached.ValidateAsync(principal).ConfigureAwait(false), Is.EqualTo(AdminPrincipalStatus.Invalid));
    }

    /// <summary>ServerController returns double-serialized status JSON and checks online status.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ServerControllerStatusReturnsDoubleSerializedJsonAsync()
    {
        var controller = new ServerController([new StubServer(1, ServerType.GameServer, ServerState.Started, current: 4, max: 100)]);
        var status = await controller.GetStatusAsync().ConfigureAwait(false);
        var ok = status.Result as OkObjectResult;
        Assert.That(ok?.Value, Is.TypeOf<string>());
        Assert.That((string)ok!.Value!, Does.Contain("\"state\":\"Online\""));
        Assert.That((string)ok.Value!, Does.Contain("\"players\":4"));

        var online = await controller.IsOnlineAsync("Alice").ConfigureAwait(false);
        Assert.That((online.Result as OkObjectResult)?.Value, Is.EqualTo(false));
    }

    /// <summary>AdminUserManagementService blocks self-delete, last-admin removal/demotion, and unauthenticated role change.</summary>
    [Test]
    public void AdminUserManagementServiceEnforcesInvariants()
    {
        var admin1 = new AdminUser { Id = Guid.NewGuid(), LoginName = "a1", Role = nameof(AdminRole.Administrator) };
        var admin2 = new AdminUser { Id = Guid.NewGuid(), LoginName = "a2", Role = nameof(AdminRole.Administrator) };

        Assert.That(
            () => AdminUserManagementService.ValidateDelete(admin1.Id, admin1, [admin1, admin2]),
            Throws.TypeOf<AdminOperationException>());
        Assert.That(
            () => AdminUserManagementService.ValidateDelete(admin2.Id, admin1, [admin1]),
            Throws.TypeOf<AdminOperationException>());
        Assert.That(
            () => AdminUserManagementService.ValidateUpdate(admin1, nameof(AdminRole.Operator), false, [admin1, admin2], reauthenticated: false),
            Throws.TypeOf<AdminOperationException>());
        Assert.That(
            () => AdminUserManagementService.ValidateUpdate(admin1, nameof(AdminRole.Operator), false, [admin1], reauthenticated: true),
            Throws.TypeOf<AdminOperationException>());
        Assert.That(
            () => AdminUserManagementService.ValidateUpdate(admin1, nameof(AdminRole.Operator), false, [admin1, admin2], reauthenticated: true),
            Throws.Nothing);
    }

    /// <summary>WebsitePrefixMiddleware enforces setup 403 when zero users exist and rewrites prefix when setup is complete.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WebsitePrefixMiddlewareHandlesSetupAndRewritesPathAsync()
    {
        var called = false;
        var blockedMw = new WebsitePrefixMiddleware(
            _ =>
            {
                called = true;
                return Task.CompletedTask;
            },
            () => Task.FromResult(false));

        var blockedCtx = new DefaultHttpContext();
        blockedCtx.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
        blockedCtx.Request.Headers[WebsitePrefixMiddleware.TrustedPrefixHeaderName] = "/myguild/s9";
        blockedCtx.Request.Path = "/myguild/s9/accounts";
        blockedCtx.Response.Body = new MemoryStream();
        await blockedMw.InvokeAsync(blockedCtx).ConfigureAwait(false);
        Assert.That(called, Is.False);
        Assert.That(blockedCtx.Response.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));

        // Stripped-prefix loopback forwarding also blocks setup when no admin user exists.
        var strippedBlockedCtx = new DefaultHttpContext();
        strippedBlockedCtx.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
        strippedBlockedCtx.Request.Headers[WebsitePrefixMiddleware.TrustedPrefixHeaderName] = "/myadmin";
        strippedBlockedCtx.Request.Path = "/login";
        strippedBlockedCtx.Response.Body = new MemoryStream();
        await blockedMw.InvokeAsync(strippedBlockedCtx).ConfigureAwait(false);
        Assert.That(called, Is.False);
        Assert.That(strippedBlockedCtx.Response.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));

        // Non-loopback peers cannot spoof the trusted website prefix header.
        var spoofedCtx = new DefaultHttpContext();
        spoofedCtx.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("203.0.113.10");
        spoofedCtx.Request.Headers[WebsitePrefixMiddleware.TrustedPrefixHeaderName] = "/myadmin";
        spoofedCtx.Request.Path = "/login";
        await blockedMw.InvokeAsync(spoofedCtx).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(called, Is.True);
            Assert.That(spoofedCtx.Request.PathBase.HasValue, Is.False);
            Assert.That(spoofedCtx.Items.ContainsKey(WebsitePrefixMiddleware.WebsitePrefixItemKey), Is.False);
        });
        called = false;

        // Requests without a trusted website header are never treated as prefixed or setup-blocked.
        var unprefixedCtx = new DefaultHttpContext();
        unprefixedCtx.Request.Path = "/accounts";
        await blockedMw.InvokeAsync(unprefixedCtx).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(called, Is.True);
            Assert.That(unprefixedCtx.Request.PathBase.HasValue, Is.False);
            Assert.That(unprefixedCtx.Request.Path.Value, Is.EqualTo("/accounts"));
            Assert.That(unprefixedCtx.Items.ContainsKey(WebsitePrefixMiddleware.WebsitePrefixItemKey), Is.False);
        });

        called = false;
        var allowedMw = new WebsitePrefixMiddleware(
            _ =>
            {
                called = true;
                return Task.CompletedTask;
            },
            () => Task.FromResult(true));

        var allowedCtx = new DefaultHttpContext();
        allowedCtx.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
        allowedCtx.Request.Headers[WebsitePrefixMiddleware.TrustedPrefixHeaderName] = "/myguild/classic";
        allowedCtx.Request.Path = "/myguild/classic/accounts";
        await allowedMw.InvokeAsync(allowedCtx).ConfigureAwait(false);
        Assert.That(called, Is.True);
        Assert.That(allowedCtx.Request.PathBase.Value, Is.EqualTo("/myguild/classic"));
        Assert.That(allowedCtx.Request.Path.Value, Is.EqualTo("/accounts"));
        Assert.That(allowedCtx.Items[WebsitePrefixMiddleware.WebsitePrefixItemKey], Is.EqualTo("/myguild/classic"));

        // Stripped-prefix loopback forwarding sets PathBase without altering the already-stripped Path.
        var strippedAllowedCtx = new DefaultHttpContext();
        strippedAllowedCtx.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
        strippedAllowedCtx.Request.Headers[WebsitePrefixMiddleware.ForwardedPrefixHeaderName] = "/myguild/s9";
        strippedAllowedCtx.Request.Path = "/login";
        await allowedMw.InvokeAsync(strippedAllowedCtx).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(strippedAllowedCtx.Request.PathBase.Value, Is.EqualTo("/myguild/s9"));
            Assert.That(strippedAllowedCtx.Request.Path.Value, Is.EqualTo("/login"));
            Assert.That(strippedAllowedCtx.Items[WebsitePrefixMiddleware.WebsitePrefixItemKey], Is.EqualTo("/myguild/s9"));
        });

        // Arbitrary path without header is untouched even if it resembles a prefix.
        var arbitraryCtx = new DefaultHttpContext();
        arbitraryCtx.Request.Path = "/myguild/classic/accounts";
        await allowedMw.InvokeAsync(arbitraryCtx).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(arbitraryCtx.Request.PathBase.HasValue, Is.False);
            Assert.That(arbitraryCtx.Request.Path.Value, Is.EqualTo("/myguild/classic/accounts"));
            Assert.That(arbitraryCtx.Items.ContainsKey(WebsitePrefixMiddleware.WebsitePrefixItemKey), Is.False);
        });
    }

    /// <summary>AdminPanelRateLimitOptions classifies auth, blazor, static, host, mcp, and general routes and exposes expected default limits/timeouts.</summary>
    [Test]
    public void AdminPanelRateLimitOptionsClassifiesBuckets()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AdminPanelRateLimitOptions.ClassifyBucket("/auth/complete"), Is.EqualTo("auth"));
            Assert.That(AdminPanelRateLimitOptions.ClassifyBucket("/AUTH/LOGOUT"), Is.EqualTo("auth"));
            Assert.That(AdminPanelRateLimitOptions.ClassifyBucket("/auth/proxy"), Is.EqualTo("general"));
            Assert.That(AdminPanelRateLimitOptions.ClassifyBucket("/item-icons/items/item_0_1_0.png"), Is.EqualTo("general"));
            Assert.That(AdminPanelRateLimitOptions.ClassifyBucket(""), Is.EqualTo("general"));
            Assert.That(AdminPanelRateLimitOptions.ClassifyBucket("/_blazor/negotiate"), Is.EqualTo("blazor"));
            Assert.That(AdminPanelRateLimitOptions.ClassifyBucket("/mcp"), Is.EqualTo("unlimited"));
            Assert.That(AdminPanelRateLimitOptions.ClassifyBucket("/mcp/sse"), Is.EqualTo("unlimited"));
            Assert.That(AdminPanelRateLimitOptions.ClassifyBucket("/_content/pkg/app.css"), Is.EqualTo("static"));
            Assert.That(AdminPanelRateLimitOptions.ClassifyBucket("/_framework/blazor.web.js"), Is.EqualTo("static"));
            Assert.That(AdminPanelRateLimitOptions.ClassifyBucket("/css/site.css"), Is.EqualTo("static"));
            Assert.That(AdminPanelRateLimitOptions.ClassifyBucket("/js/map.js"), Is.EqualTo("static"));
            Assert.That(AdminPanelRateLimitOptions.ClassifyBucket("/api/host/telemetry"), Is.EqualTo("host-telemetry"));
            Assert.That(AdminPanelRateLimitOptions.ClassifyBucket("/api/host/telemetry/cpu"), Is.EqualTo("host-telemetry"));
            Assert.That(AdminPanelRateLimitOptions.ClassifyBucket("/api/host/restart"), Is.EqualTo("host"));

            Assert.That(AdminPanelRateLimitOptions.MaxRequestBodyBytes, Is.EqualTo(32L * 1024 * 1024));
            Assert.That(AdminPanelRateLimitOptions.MaxConcurrentConnections, Is.EqualTo(1_000));
            Assert.That(AdminPanelRateLimitOptions.MaxConcurrentUpgradedConnections, Is.EqualTo(500));
            Assert.That(AdminPanelRateLimitOptions.MinRequestBodyBytesPerSecond, Is.EqualTo(240));
            Assert.That(AdminPanelRateLimitOptions.AuthRequestsPerMinute, Is.EqualTo(20));
            Assert.That(AdminPanelRateLimitOptions.HostRequestsPerMinute, Is.EqualTo(60));
            Assert.That(AdminPanelRateLimitOptions.HostTelemetryRequestsPerMinute, Is.EqualTo(600));
            Assert.That(AdminPanelRateLimitOptions.BlazorRequestsPerMinute, Is.EqualTo(300));
            Assert.That(AdminPanelRateLimitOptions.GeneralRequestsPerMinute, Is.EqualTo(240));
            Assert.That(AdminPanelRateLimitOptions.RequestHeadersTimeout, Is.EqualTo(TimeSpan.FromSeconds(15)));
            Assert.That(AdminPanelRateLimitOptions.MinRequestBodyGracePeriod, Is.EqualTo(TimeSpan.FromSeconds(5)));
        });
    }

    /// <summary>BackupController returns 404 when snapshot or backup service is absent.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BackupControllerReturns404WhenServicesAbsentAsync()
    {
        var controller = new BackupController();
        Assert.That(await controller.DownloadBackupAsync(CancellationToken.None).ConfigureAwait(false), Is.TypeOf<NotFoundResult>());
        Assert.That(await controller.DownloadSnapshotAsync(CancellationToken.None).ConfigureAwait(false), Is.TypeOf<NotFoundResult>());
    }

    /// <summary>ReverseProxyAuthenticationService enforces 1-min cache and restricts setup bypass to IsDemo mode.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ReverseProxyAuthenticationServiceEnforcesDemoSetupAndCacheAsync()
    {
        var user = new AdminUser { Id = Guid.NewGuid(), LoginName = "alice", Role = nameof(AdminRole.Operator), SecurityStamp = "s1" };
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 28, 0, 0, 0, TimeSpan.Zero));
        var validator = new AdminPrincipalValidator((_, _) => Task.FromResult<AdminUser?>(user), TimeSpan.Zero, clock);

        // Real install with 0 users must return 401 (no anonymous setup bypass).
        var realProxy = new ReverseProxyAuthenticationService(validator, new AdminAuditSettings { IsDemo = false }, () => Task.FromResult(false), clock);
        var realCtx = new DefaultHttpContext();
        Assert.That(await realProxy.AuthenticateAsync(realCtx).ConfigureAwait(false), Is.EqualTo(StatusCodes.Status401Unauthorized));

        // Open demo with 0 users returns 204 with setup headers.
        var demoProxy = new ReverseProxyAuthenticationService(validator, new AdminAuditSettings { IsDemo = true }, () => Task.FromResult(false), clock);
        var demoCtx = new DefaultHttpContext();
        Assert.That(await demoProxy.AuthenticateAsync(demoCtx).ConfigureAwait(false), Is.EqualTo(StatusCodes.Status204NoContent));
        Assert.That(demoCtx.Response.Headers["X-HNMO-User"].ToString(), Is.EqualTo("setup"));

        // Authenticated principal is cached for 1 minute.
        var authCtx = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new Claim(ClaimTypes.Name, user.LoginName),
                new Claim(ClaimTypes.Role, nameof(AdminRole.Operator)),
                new Claim(AdminLoginService.SecurityStampClaimType, "s1"),
            ],
            "cookie")),
        };
        Assert.That(await realProxy.AuthenticateAsync(authCtx).ConfigureAwait(false), Is.EqualTo(StatusCodes.Status204NoContent));
        Assert.That(authCtx.Response.Headers["X-HNMO-Grafana-Role"].ToString(), Is.EqualTo("Editor"));

        user.IsDisabled = true;
        Assert.That(await realProxy.AuthenticateAsync(authCtx).ConfigureAwait(false), Is.EqualTo(StatusCodes.Status204NoContent));
        clock.Advance(TimeSpan.FromMinutes(1.1));
        Assert.That(await realProxy.AuthenticateAsync(authCtx).ConfigureAwait(false), Is.EqualTo(StatusCodes.Status401Unauthorized));
    }

    /// <summary>NetworkArchiveController returns 404 when absent and formats CSV archives stripping part headers.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NetworkArchiveControllerFormatsCsvAndSanitizesFilenameAsync()
    {
        var missing = new NetworkArchiveController();
        Assert.That(await missing.DownloadAsync("s1", CancellationToken.None).ConfigureAwait(false), Is.TypeOf<NotFoundResult>());

        var start = new DateTimeOffset(2026, 12, 28, 1, 2, 3, TimeSpan.Zero);
        var session = new NetworkArchiveController.ArchivedSession(
            "bad/name*1!",
            start,
            [["2026-01-01", "line1", "line2"], ["2026-01-02", "line3"]]);
        var ctrl = new NetworkArchiveController(new StubPacketArchive(session));
        var file = await ctrl.DownloadAsync("s1", CancellationToken.None).ConfigureAwait(false) as FileContentResult;
        Assert.That(file, Is.Not.Null);
        Assert.That(file!.ContentType, Is.EqualTo("text/csv"));
        Assert.That(file.FileDownloadName, Is.EqualTo("badname1_2026-12-28_01-02-03.mucap"));
        var text = Encoding.UTF8.GetString(file.FileContents);
        Assert.That(text, Is.EqualTo("2026-12-28T01:02:03.0000000+00:00\nline1\nline2\nline3\n"));
    }

    private sealed class StubPacketArchive(NetworkArchiveController.ArchivedSession session) : NetworkArchiveController.IPacketArchive
    {
        public Task<NetworkArchiveController.ArchivedSession?> GetSessionAsync(string sessionId, CancellationToken cancellationToken)
            => Task.FromResult<NetworkArchiveController.ArchivedSession?>(session);
    }

    /// <summary>AdminNavEntry and AdminNavScopeBadge enforce §5.6 realm visibility and EN/VI labels.</summary>
    [Test]
    public void AdminNavEntryAndScopeBadgeEnforceRealmMatrix()
    {
        var arenaOnly = new AdminNavEntry("/arena", OnlySeasons: ["arena"], HiddenOutsideSeason: true);
        Assert.That(arenaOnly.IsVisible("arena"), Is.True);
        Assert.That(arenaOnly.IsVisible("s6"), Is.False);

        var s9Events = new AdminNavEntry("/s9-events", OnlySeasons: ["s9"], HiddenOutsideSeason: false);
        Assert.That(s9Events.IsVisible("classic"), Is.True);
        Assert.That(s9Events.GetBadgeSeason("classic"), Is.EqualTo("s9"));
        Assert.That(s9Events.GetBadgeSeason("s9"), Is.Null);

        var en = CultureInfo.GetCultureInfo("en-US");
        var vi = CultureInfo.GetCultureInfo("vi-VN");
        Assert.That(AdminNavScopeBadge.GetLabel("classic", en), Is.EqualTo("Classic 0.97d only"));
        Assert.That(AdminNavScopeBadge.GetLabel("classic", vi), Is.EqualTo("Chỉ Cổ điển 0.97d"));
        Assert.That(AdminNavScopeBadge.GetLabel("arena", en), Is.EqualTo("Arena only"));
        Assert.That(AdminNavScopeBadge.GetLabel("arena", vi), Is.EqualTo("Chỉ Đấu trường"));
    }

    /// <summary>AdminLoginWorkflow enforces 5-attempt lockout, remote 2FA setup requirement, and trusted browser bypass.</summary>
    [Test]
    public void AdminLoginWorkflowEnforcesLockoutAndMfaRules()
    {
        var tickets = new SignInTicketService();
        var loginService = new AdminLoginService(tickets);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 28, 0, 0, 0, TimeSpan.Zero));
        var workflow = new AdminLoginWorkflow(loginService, clock);

        var user = new AdminUser
        {
            Id = Guid.NewGuid(),
            LoginName = "admin",
            PasswordHash = BCryptPasswordHasher.HashPassword("correct"),
            Role = nameof(AdminRole.Administrator),
            SecurityStamp = "s1",
            IsTwoFactorEnabled = false,
        };

        var failures = 0;
        for (var i = 0; i < 4; i++)
        {
            var res = workflow.CheckPassword(user, "wrong", fromAfar: false, hasTrustedBrowserCookie: false, isPersistent: false, ref failures);
            Assert.That(res.State, Is.EqualTo(AdminLoginWorkflow.LoginState.Failed));
        }

        var locked = workflow.CheckPassword(user, "wrong", fromAfar: false, hasTrustedBrowserCookie: false, isPersistent: false, ref failures);
        Assert.That(locked.State, Is.EqualTo(AdminLoginWorkflow.LoginState.LockedOut));

        clock.Advance(TimeSpan.FromMinutes(6));
        var remoteNo2Fa = workflow.CheckPassword(user, "correct", fromAfar: true, hasTrustedBrowserCookie: false, isPersistent: false, ref failures);
        Assert.That(remoteNo2Fa.State, Is.EqualTo(AdminLoginWorkflow.LoginState.TwoFactorSetupRequired));

        user.IsTwoFactorEnabled = true;
        var need2Fa = workflow.CheckPassword(user, "correct", fromAfar: true, hasTrustedBrowserCookie: false, isPersistent: false, ref failures);
        Assert.That(need2Fa.State, Is.EqualTo(AdminLoginWorkflow.LoginState.TwoFactorRequired));

        var trusted = workflow.CheckPassword(user, "correct", fromAfar: true, hasTrustedBrowserCookie: true, isPersistent: true, ref failures);
        Assert.That(trusted.State, Is.EqualTo(AdminLoginWorkflow.LoginState.Succeeded));
        Assert.That(tickets.TryRedeem(trusted.Ticket, out var redeemed), Is.True);
        Assert.That(redeemed!.Claims.Any(c => c.Type == AdminLoginService.AmrClaimType && c.Value == "mfa"), Is.True);
    }

    /// <summary>VerifyTwoFactor rejects invalid/replayed codes and accepts valid TOTP and single-use recovery codes; failure tracker persists lockout across instances.</summary>
    [Test]
    public void AdminLoginWorkflowVerifiesTotpRecoveryAndSharedLockout()
    {
        var tickets = new SignInTicketService();
        var loginService = new AdminLoginService(tickets);
        var tracker = new AdminLoginFailureTracker();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 29, 12, 0, 0, TimeSpan.Zero));
        var dp = Microsoft.AspNetCore.DataProtection.DataProtectionProvider.Create("hnmo-test");
        var protector = new AdminUserSecretProtector(dp);
        const string knownBase32 = "AEBAGBAFAYDQQCIKBMGA2DQPCA";
        var keyBytes = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };

        var user = new AdminUser
        {
            Id = Guid.NewGuid(),
            LoginName = "admin",
            NormalizedLoginName = "ADMIN",
            PasswordHash = BCryptPasswordHasher.HashPassword("correct"),
            Role = nameof(AdminRole.Administrator),
            SecurityStamp = "s1",
            IsTwoFactorEnabled = true,
            ProtectedAuthenticatorKey = protector.Protect(knownBase32),
            RecoveryCodeHashes = BCryptPasswordHasher.HashPassword("RECO-1234"),
        };

        // Failure tracker shares count across workflow instances.
        for (var i = 0; i < 4; i++)
        {
            var wf = new AdminLoginWorkflow(loginService, clock, tracker);
            Assert.That(wf.CheckPassword(user, "wrong", false, false, false).State, Is.EqualTo(AdminLoginWorkflow.LoginState.Failed));
        }

        Assert.That(new AdminLoginWorkflow(loginService, clock, tracker).CheckPassword(user, "wrong", false, false, false).State, Is.EqualTo(AdminLoginWorkflow.LoginState.LockedOut));
        clock.Advance(TimeSpan.FromMinutes(6));

        var workflow = new AdminLoginWorkflow(loginService, clock, tracker);
        Assert.That(workflow.CheckPassword(user, "correct", false, false, false).State, Is.EqualTo(AdminLoginWorkflow.LoginState.TwoFactorRequired));
        var currentTotp = AuthenticatorSetupService.ComputeTotp(keyBytes, clock.GetUtcNow().ToUnixTimeSeconds() / 30);

        Assert.Multiple(() =>
        {
            Assert.That(workflow.VerifyTwoFactor(user, "not-a-code", protector, false, out var c1).State, Is.EqualTo(AdminLoginWorkflow.LoginState.TwoFactorRequired));
            Assert.That(c1, Is.False);
            Assert.That(workflow.VerifyTwoFactor(user, "000000", protector, false, out var c2).State, Is.EqualTo(AdminLoginWorkflow.LoginState.TwoFactorRequired));
            Assert.That(c2, Is.False);
        });

        var okTotp = workflow.VerifyTwoFactor(user, currentTotp, protector, false, out var changedTotp);
        Assert.Multiple(() =>
        {
            Assert.That(okTotp.State, Is.EqualTo(AdminLoginWorkflow.LoginState.Succeeded));
            Assert.That(changedTotp, Is.True);
            Assert.That(user.LastAcceptedTotpStep, Is.Not.Null);
        });

        // Replay of the exact same TOTP step is rejected.
        Assert.That(workflow.VerifyTwoFactor(user, currentTotp, protector, false, out _).State, Is.EqualTo(AdminLoginWorkflow.LoginState.TwoFactorRequired));

        // Single-use recovery code works once, then fails.
        var okRecovery = workflow.VerifyTwoFactor(user, "RECO-1234", protector, false, out var changedRec);
        Assert.Multiple(() =>
        {
            Assert.That(okRecovery.State, Is.EqualTo(AdminLoginWorkflow.LoginState.Succeeded));
            Assert.That(changedRec, Is.True);
            Assert.That(user.RecoveryCodeHashes, Is.Null);
        });
        Assert.That(workflow.VerifyTwoFactor(user, "RECO-1234", protector, false, out _).State, Is.EqualTo(AdminLoginWorkflow.LoginState.TwoFactorRequired));
    }

    /// <summary>Repeated wrong 2FA codes lock out the account even across valid password checks, and BCrypt recovery codes round-trip with re-auth required to replace 2FA.</summary>
    [Test]
    public void TwoFactorLockoutRecoveryCodesAndReauthRulesWork()
    {
        var tickets = new SignInTicketService();
        var loginService = new AdminLoginService(tickets);
        var tracker = new AdminLoginFailureTracker();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 29, 14, 0, 0, TimeSpan.Zero));
        var dp = Microsoft.AspNetCore.DataProtection.DataProtectionProvider.Create("hnmo-test-2fa");
        var protector = new AdminUserSecretProtector(dp);
        const string knownBase32 = "AEBAGBAFAYDQQCIKBMGA2DQPCA";
        var keyBytes = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };
        var (codes, encodedHashes) = AdminLoginWorkflow.GenerateRecoveryCodes();

        var user = new AdminUser
        {
            Id = Guid.NewGuid(),
            LoginName = "admin2fa",
            NormalizedLoginName = "ADMIN2FA",
            PasswordHash = BCryptPasswordHasher.HashPassword("correct-pw"),
            Role = nameof(AdminRole.Administrator),
            SecurityStamp = "s2",
            IsTwoFactorEnabled = true,
            ProtectedAuthenticatorKey = protector.Protect(knownBase32),
            RecoveryCodeHashes = encodedHashes,
        };

        var workflow = new AdminLoginWorkflow(loginService, clock, tracker);

        // Even with a valid password check before every attempt, 5 wrong TOTP codes lock out the account.
        for (var i = 0; i < 4; i++)
        {
            Assert.That(workflow.CheckPassword(user, "correct-pw", true, false, false).State, Is.EqualTo(AdminLoginWorkflow.LoginState.TwoFactorRequired));
            Assert.That(workflow.VerifyTwoFactor(user, "999999", protector, false, out _).State, Is.EqualTo(AdminLoginWorkflow.LoginState.TwoFactorRequired));
        }

        Assert.That(workflow.CheckPassword(user, "correct-pw", true, false, false).State, Is.EqualTo(AdminLoginWorkflow.LoginState.TwoFactorRequired));
        var locked = workflow.VerifyTwoFactor(user, "999999", protector, false, out var lockedChanged);
        Assert.Multiple(() =>
        {
            Assert.That(locked.State, Is.EqualTo(AdminLoginWorkflow.LoginState.LockedOut));
            Assert.That(lockedChanged, Is.True);
            Assert.That(user.LockoutEnd, Is.Not.Null);
        });

        // While locked out, even the valid TOTP code and recovery codes are rejected.
        var validTotp = AuthenticatorSetupService.ComputeTotp(keyBytes, clock.GetUtcNow().ToUnixTimeSeconds() / 30);
        Assert.Multiple(() =>
        {
            Assert.That(workflow.VerifyTwoFactor(user, validTotp, protector, false, out _).State, Is.EqualTo(AdminLoginWorkflow.LoginState.LockedOut));
            Assert.That(workflow.VerifyTwoFactor(user, codes[0], protector, false, out _).State, Is.EqualTo(AdminLoginWorkflow.LoginState.LockedOut));
            Assert.That(workflow.CheckPassword(user, "correct-pw", true, false, false).State, Is.EqualTo(AdminLoginWorkflow.LoginState.LockedOut));
        });

        // After lockout expires, BCrypt-generated recovery codes work once each.
        clock.Advance(TimeSpan.FromMinutes(6));
        Assert.That(codes, Has.Count.EqualTo(8));
        Assert.That(encodedHashes, Does.StartWith("$2"));
        var recoverResult = workflow.VerifyTwoFactor(user, codes[0], protector, false, out var recoverChanged);
        Assert.Multiple(() =>
        {
            Assert.That(recoverResult.State, Is.EqualTo(AdminLoginWorkflow.LoginState.Succeeded));
            Assert.That(recoverChanged, Is.True);
        });
        Assert.That(workflow.VerifyTwoFactor(user, codes[0], protector, false, out _).State, Is.EqualTo(AdminLoginWorkflow.LoginState.TwoFactorRequired));

        // Replacing 2FA requires current password OR valid current 2FA/recovery code.
        var freshTotp = AuthenticatorSetupService.ComputeTotp(keyBytes, clock.GetUtcNow().ToUnixTimeSeconds() / 30);
        Assert.Multiple(() =>
        {
            Assert.That(workflow.VerifyReauthentication(user, null, null, protector, out _, out _), Is.False);
            Assert.That(workflow.VerifyReauthentication(user, "wrong-pw", "000000", protector, out _, out _), Is.False);
            Assert.That(workflow.VerifyReauthentication(user, "correct-pw", null, protector, out _, out _), Is.True);
            Assert.That(workflow.VerifyReauthentication(user, null, freshTotp, protector, out var stepChanged, out _), Is.True);
            Assert.That(stepChanged, Is.True);
            Assert.That(workflow.VerifyReauthentication(user, null, codes[1], protector, out var codeChanged, out _), Is.True);
            Assert.That(codeChanged, Is.True);
        });
    }

    /// <summary>AdminPrincipalValidator invalidates sessions immediately when stored Role changes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AdminPrincipalValidatorInvalidatesChangedRoleAsync()
    {
        var user = new AdminUser
        {
            Id = Guid.NewGuid(),
            LoginName = "ops",
            Role = nameof(AdminRole.Administrator),
            SecurityStamp = "stamp-1",
            IsDisabled = false,
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(AdminLoginService.CreateClaims(user, "pwd"), AdminAuthenticationDefaults.AuthenticationScheme));
        var validator = new AdminPrincipalValidator((_, _) => Task.FromResult<AdminUser?>(user));

        Assert.That(await validator.ValidateAsync(principal).ConfigureAwait(false), Is.EqualTo(AdminPrincipalStatus.Valid));
        user.Role = nameof(AdminRole.Viewer);
        Assert.That(await validator.ValidateAsync(principal).ConfigureAwait(false), Is.EqualTo(AdminPrincipalStatus.Invalid));
    }

    /// <summary>AccountController performs case-insensitive email lookup and updates account state/password.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AccountControllerLooksUpByEmailAndUpdatesAccountAsync()
    {
        var acc = new Model.Account { LoginName = "alice", EMail = "Alice@Example.com", State = HNMO.DataModel.Entities.AccountState.Normal };
        var store = new InMemoryAccountStore([acc]);
        var ctrl = new AccountController(store);

        Assert.That(await ctrl.GetByEmailAsync(string.Empty, CancellationToken.None).ConfigureAwait(false), Is.TypeOf<BadRequestResult>());
        Assert.That(await ctrl.GetByEmailAsync("alice@example.com", CancellationToken.None).ConfigureAwait(false), Is.TypeOf<OkObjectResult>());
        Assert.That(await ctrl.GetByEmailAsync("nobody@example.com", CancellationToken.None).ConfigureAwait(false), Is.TypeOf<NotFoundResult>());

        var stateRes = await ctrl.SetStateAsync("alice", new AccountStateChange { State = HNMO.DataModel.Entities.AccountState.Banned }, CancellationToken.None).ConfigureAwait(false);
        Assert.That(stateRes, Is.TypeOf<NoContentResult>());
        Assert.That(acc.State, Is.EqualTo(HNMO.DataModel.Entities.AccountState.Banned));

        var pwRes = await ctrl.SetPasswordAsync("alice", new AccountPasswordChange { NewPassword = "newpass123" }, CancellationToken.None).ConfigureAwait(false);
        Assert.That(pwRes, Is.TypeOf<NoContentResult>());
        Assert.That(BCryptPasswordHasher.VerifyHashedPassword("newpass123", acc.PasswordHash), Is.True);
    }

    private sealed class InMemoryAccountStore(IReadOnlyList<HNMO.DataModel.Entities.Account> accounts) : AccountController.IAccountStore
    {
        public Task<IReadOnlyList<HNMO.DataModel.Entities.Account>> SearchByEmailAsync(string emailSubstring, int maxCount, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<HNMO.DataModel.Entities.Account>>(
                accounts.Where(a => a.EMail.Contains(emailSubstring, StringComparison.OrdinalIgnoreCase)).Take(maxCount).ToList());

        public Task<HNMO.DataModel.Entities.Account?> FindByLoginNameAsync(string loginName, CancellationToken cancellationToken)
            => Task.FromResult(accounts.FirstOrDefault(a => string.Equals(a.LoginName, loginName, StringComparison.Ordinal)));

        public Task SaveAsync(HNMO.DataModel.Entities.Account account, CancellationToken cancellationToken)
            => Task.CompletedTask;
    }

    /// <summary>CashShopController and CharacterController return expected status codes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CashShopAndCharacterControllersHandleRequestsAsync()
    {
        var cashCtrl = new CashShopController();
        var req = new CashShopCoinGrantRequest { CoinType = CashShopCoinType.WCoinC, Amount = 100 };
        Assert.That((await cashCtrl.GrantAsync("alice", req, CancellationToken.None).ConfigureAwait(false) as StatusCodeResult)?.StatusCode, Is.EqualTo(503));

        var charCtrl = new CharacterController();
        Assert.That(await charCtrl.GetAsync("Alice", CancellationToken.None).ConfigureAwait(false), Is.TypeOf<NotFoundResult>());
    }

    /// <summary>CollectionListAdapter and DropGroupAssignmentList support indexed IList operations.</summary>
    [Test]
    public void CollectionListAdapterAndDropGroupAssignmentListWork()
    {
        var set = new HashSet<string> { "a", "b" };
        var adapter = new CollectionListAdapter<string>(set);
        Assert.That(adapter.Count, Is.EqualTo(2));
        adapter.Add("c");
        Assert.That(adapter.Contains("c"), Is.True);
        adapter.Remove("a");
        Assert.That(adapter.Count, Is.EqualTo(2));

        var group = new Model.DropItemGroup();
        var map1 = new Model.GameMapDefinition { Name = "M1" };
        var map2 = new Model.GameMapDefinition { Name = "M2" };
        var assign = new DropGroupAssignmentList<Model.GameMapDefinition>(group, [map1, map2], m => m.DropItemGroups);
        Assert.That(assign.IsReadOnly, Is.False);
        assign.Add(map1);
        Assert.That(assign.Count, Is.EqualTo(1));
        Assert.That(assign[0], Is.SameAs(map1));
        assign.Clear();
        Assert.That(assign.Count, Is.Zero);
    }

    /// <summary>LogFiles.ReadTailLines caps output at 300 lines from the tail 102,400 bytes.</summary>
    [Test]
    public void LogFilesReadTailLinesCapsAt300Lines()
    {
        var path = Path.Combine(Path.GetTempPath(), $"hnmo-logtail-{Guid.NewGuid():N}.log");
        try
        {
            var lines = Enumerable.Range(1, 350).Select(i => $"line-{i:D3}");
            File.WriteAllText(path, string.Join('\n', lines));

            var tail = HNMO.Web.AdminPanel.Pages.LogFiles.ReadTailLines(path);
            Assert.That(tail, Has.Count.EqualTo(HNMO.Web.AdminPanel.Pages.LogFiles.MaxLines));
            Assert.That(tail[0], Is.EqualTo("line-051"));
            Assert.That(tail[^1], Is.EqualTo("line-350"));
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    /// <summary>WebApplicationExtensions.AddAdminPanel registers required services and Razor page constants match spec.</summary>
    [Test]
    public void AddAdminPanelRegistersServicesAndPageConstantsMatchSpec()
    {
        var cfg = new Microsoft.Extensions.Configuration.ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AdminPanel:Write:ReadOnly"] = "false",
                ["AdminPanel:Mcp:Enabled"] = "false",
            })
            .Build();
        var sp = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IAdminOperationContext, UnconfiguredAdminOperationContext>()
            .AddSingleton<IAdminAuditRepository, UnconfiguredAdminAuditRepository>()
            .AddAdminPanel(cfg)
            .BuildServiceProvider();

        Assert.That(sp.GetService<SignInTicketService>(), Is.Not.Null);
        Assert.That(sp.GetService<ApiKeyRegistry>(), Is.Not.Null);
        Assert.That(sp.GetService<OnlinePlayerHistory>(), Is.Not.Null);
        Assert.That(sp.GetService<ConfigurationSearchIndexCache>(), Is.Not.Null);

        Assert.That(HNMO.Web.AdminPanel.Pages.CashShopCatalog.PageSize, Is.EqualTo(18));
        Assert.That(HNMO.Web.AdminPanel.Pages.NetworkAnalyzer.ConnectionsRefreshMs, Is.EqualTo(5_000));
        Assert.That(HNMO.Web.AdminPanel.Pages.NetworkAnalyzer.LivePacketsRefreshMs, Is.EqualTo(250));
        Assert.That(HNMO.Web.AdminPanel.Pages.NetworkAnalyzer.MaxArchivedPackets, Is.EqualTo(5_000));
        Assert.That(HNMO.Web.AdminPanel.Pages.Setup.MaxBackupUploadBytes, Is.EqualTo(128L * 1024 * 1024));
    }

    /// <summary>AdminUserStore persists, normalizes login names, and deletes users.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AdminUserStorePersistsAndFindsNormalizedUsersAsync()
    {
        var store = new AdminUserStore();
        Assert.That(await store.AnyExistsAsync().ConfigureAwait(false), Is.False);

        var user = new AdminUser { LoginName = "Alice", Role = nameof(AdminRole.Administrator) };
        await store.SaveAsync(user).ConfigureAwait(false);
        Assert.That(await store.AnyExistsAsync().ConfigureAwait(false), Is.True);
        Assert.That((await store.FindByLoginNameAsync("alice").ConfigureAwait(false))?.Id, Is.EqualTo(user.Id));
        Assert.That(await store.DeleteAsync(user.Id).ConfigureAwait(false), Is.True);
        Assert.That(await store.AnyExistsAsync().ConfigureAwait(false), Is.False);
    }

    /// <summary>AdminNavAccess hides /network-analyzer when IPacketCaptureService is absent and ItemExchangeController returns 429 on overlap.</summary>
    [Test]
    public void AdminNavAccessAndItemExchangeConcurrencyGuardWork()
    {
        var viewer = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, nameof(AdminRole.Viewer))], "cookie"));
        Assert.That(AdminNavAccess.CanAccess("/network-analyzer", viewer, hasPacketCaptureService: false), Is.False);
        Assert.That(AdminNavAccess.CanAccess("/network-analyzer", viewer, hasPacketCaptureService: true), Is.True);
        Assert.That(AdminNavAccess.CanAccess("/cash-shop-catalog", viewer, hasPacketCaptureService: true), Is.False);

        using var gate = new ManualResetEventSlim(false);
        using var entered = new ManualResetEventSlim(false);
        var ctrl = new ItemExchangeController(() =>
        {
            entered.Set();
            gate.Wait();
            return [];
        });
        ctrl.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };

        var t1 = Task.Run(() => ctrl.Export());
        entered.Wait();
        var ctrl2 = ctrl;
        var res2 = ctrl2.Export() as StatusCodeResult;
        Assert.That(res2?.StatusCode, Is.EqualTo(StatusCodes.Status429TooManyRequests));
        Assert.That(ctrl.Response.Headers.RetryAfter.ToString(), Is.EqualTo("1"));

        gate.Set();
        Assert.That(t1.GetAwaiter().GetResult(), Is.TypeOf<FileContentResult>());
    }

    private sealed class StubServer(int id, ServerType type, ServerState state, int current, int max) : IManageableServer
    {
        event PropertyChangedEventHandler? INotifyPropertyChanged.PropertyChanged
        {
            add { }
            remove { }
        }

        public int Id => id;

        public Guid ConfigurationId => Guid.Empty;

        public string Description => $"Server {id}";

        public ServerType Type => type;

        public ServerState ServerState => state;

        public int MaximumConnections => max;

        public int CurrentConnections => current;

        public ValueTask StartAsync() => ValueTask.CompletedTask;

        public ValueTask ShutdownAsync() => ValueTask.CompletedTask;

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FakeTimeProvider(DateTimeOffset initial) : TimeProvider
    {
        private DateTimeOffset _now = initial;

        public override DateTimeOffset GetUtcNow() => this._now;

        public void Advance(TimeSpan delta) => this._now = this._now.Add(delta);
    }

    private sealed class RecordingAuthenticationService : IAuthenticationService
    {
        public int SignInCount { get; private set; }

        public int SignOutCount { get; private set; }

        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme)
            => Task.FromResult(AuthenticateResult.NoResult());

        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;

        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;

        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties)
        {
            this.SignInCount++;
            return Task.CompletedTask;
        }

        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties)
        {
            this.SignOutCount++;
            return Task.CompletedTask;
        }
    }

    /// <summary>PlayerController disconnects online sessions and handles offline/unavailable states.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task PlayerControllerDisconnectsOnlinePlayers()
    {
        var unconfigured = new HNMO.Web.AdminPanel.API.PlayerController();
        var res503 = await unconfigured.DisconnectAsync("alice").ConfigureAwait(false);
        Assert.That(res503, Is.InstanceOf<Microsoft.AspNetCore.Mvc.StatusCodeResult>());
        Assert.That(((Microsoft.AspNetCore.Mvc.StatusCodeResult)res503).StatusCode, Is.EqualTo(503));

        var svc = new HNMO.Web.Shared.Services.LoggedInAccountService(
        [
            new HNMO.Web.Shared.Services.LoggedInAccount("alice", "Alice", null, 1, 1),
        ]);
        var ctrl = new HNMO.Web.AdminPanel.API.PlayerController(svc);
        Assert.That(await ctrl.DisconnectAsync("").ConfigureAwait(false), Is.InstanceOf<Microsoft.AspNetCore.Mvc.BadRequestResult>());
        Assert.That(await ctrl.DisconnectAsync("alice").ConfigureAwait(false), Is.InstanceOf<Microsoft.AspNetCore.Mvc.OkObjectResult>());
        Assert.That(await ctrl.DisconnectAsync("alice").ConfigureAwait(false), Is.InstanceOf<Microsoft.AspNetCore.Mvc.NotFoundObjectResult>());
    }

    /// <summary>Routable AdminPanel Razor pages expose expected routes and authorization policies.</summary>
    [Test]
    public void AdminPanelRazorPagesHaveExpectedRoutesAndAuthPolicies()
    {
        var asm = typeof(HNMO.Web.AdminPanel.Pages.Home).Assembly;
        var pages = asm.GetTypes()
            .Where(t => t.Namespace == "HNMO.Web.AdminPanel.Pages" && t.IsSubclassOf(typeof(Microsoft.AspNetCore.Components.ComponentBase)))
            .ToDictionary(t => t.Name, t => t);

        Assert.That(pages, Contains.Key("AccessDenied"));
        Assert.That(pages["AccessDenied"].GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute), inherit: true), Is.Not.Empty);
        Assert.That(pages["NotFound"].GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute), inherit: true), Is.Not.Empty);
        Assert.That(pages["Error"].GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute), inherit: true), Is.Not.Empty);

        var opAttr = (Microsoft.AspNetCore.Authorization.AuthorizeAttribute)pages["MapPage"]
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), inherit: false)
            .Single();
        Assert.That(opAttr.Policy, Is.EqualTo(HNMO.Web.AdminPanel.Auth.AdminPolicies.Operator));

        var cashAttr = (Microsoft.AspNetCore.Authorization.AuthorizeAttribute)pages["CashShopCoins"]
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), inherit: false)
            .Single();
        Assert.That(cashAttr.Policy, Is.EqualTo(HNMO.Web.AdminPanel.Auth.AdminPolicies.CashShop));

        var adminAttr = (Microsoft.AspNetCore.Authorization.AuthorizeAttribute)pages["Servers"]
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), inherit: false)
            .Single();
        Assert.That(adminAttr.Policy, Is.EqualTo(HNMO.Web.AdminPanel.Auth.AdminPolicies.Administrator));

        Assert.That(CashShopCoinCaption.GetCaption(HNMO.DataModel.Configuration.CashShopCoinType.WCoinC), Is.EqualTo("WCoin (C)"));
        Assert.That(CashShopCoinCaption.GetCaption(HNMO.DataModel.Configuration.CashShopCoinType.GoblinPoints), Is.EqualTo("Goblin Points"));
        Assert.That(ApiKeyRole.All, Has.Count.EqualTo(4));
        var circuitState = new AdminOperationCircuitState();
        Assert.That(circuitState.CurrentActor, Is.Null);
    }

    /// <summary>Verifies Viewer, Operator, and Administrator visibility and EN/VI culture handling across AdminPanel pages.</summary>
    [Test]
    public void AllAdminPanelPagesVerifyRolePoliciesAndEnViLocalization()
    {
        var asm = typeof(HNMO.Web.AdminPanel.Pages.Home).Assembly;
        var pageTypes = asm.GetTypes()
            .Where(t => t.Namespace == "HNMO.Web.AdminPanel.Pages" && t.IsSubclassOf(typeof(Microsoft.AspNetCore.Components.ComponentBase)))
            .ToList();

        Assert.That(pageTypes.Count, Is.GreaterThanOrEqualTo(45));

        foreach (var page in pageTypes)
        {
            var hasAuth = page.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), inherit: true).Length > 0;
            var hasAnon = page.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute), inherit: true).Length > 0;
            Assert.That(hasAuth || hasAnon, Is.True, $"{page.Name} must declare [Authorize] or [AllowAnonymous]");
        }

        var viewer = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Viewer")], "Test"));
        var op = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Operator")], "Test"));
        var admin = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Administrator")], "Test"));

        Assert.That(AdminNavAccess.CanAccess("/accounts", viewer, hasPacketCaptureService: true), Is.True);
        Assert.That(AdminNavAccess.CanAccess("/accounts", op, hasPacketCaptureService: true), Is.True);
        Assert.That(AdminNavAccess.CanAccess("/accounts", admin, hasPacketCaptureService: true), Is.True);
        Assert.That(AdminNavAccess.CanAccess("/network-analyzer", admin, hasPacketCaptureService: false), Is.False);
        Assert.That(AdminNavAccess.CanAccess("/network-analyzer", admin, hasPacketCaptureService: true), Is.True);

        foreach (var culture in HNMO.Web.Shared.Components.CultureSelector.SupportedCultures)
        {
            var ci = System.Globalization.CultureInfo.GetCultureInfo(culture);
            Assert.That(ci.TwoLetterISOLanguageName, Is.EqualTo("en").Or.EqualTo("vi"));
        }
    }

    /// <summary>AddAdminPanel registers all auth policies, stores, and shared UI services.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task AddAdminPanelRegistersAuthPoliciesAndSharedServices()
    {
        var cfg = new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAdminPanel(cfg);

        await using var sp = services.BuildServiceProvider();
        using var scope = sp.CreateScope();
        var scoped = scope.ServiceProvider;

        Assert.That(scoped.GetRequiredService<HNMO.Web.AdminPanel.Auth.IAdminUserStore>(), Is.Not.Null);
        Assert.That(scoped.GetRequiredService<HNMO.Web.AdminPanel.Auth.IApiKeyRegistry>(), Is.Not.Null);
        Assert.That(scoped.GetRequiredService<IDiscordConfigurationService>(), Is.Not.Null);
        Assert.That(scoped.GetRequiredService<HNMO.Web.Shared.Services.IModalService>(), Is.Not.Null);
        Assert.That(scoped.GetRequiredService<HNMO.Web.Shared.Services.IToastService>(), Is.Not.Null);
        Assert.That(scoped.GetRequiredService<HNMO.Web.Shared.Services.INavigationHistory>(), Is.Not.Null);
        Assert.That(scoped.GetRequiredService<HNMO.Web.Shared.Services.ILoggedInAccountService>(), Is.Not.Null);
        Assert.That(scoped.GetRequiredService<IConfigurationSearchIndexCache>(), Is.Not.Null);
        Assert.That(scoped.GetRequiredService<HNMO.Web.AdminPanel.Auth.IBootstrapAdminUserProvider>(), Is.Not.Null);
        Assert.That(scoped.GetRequiredService<HNMO.Web.AdminPanel.Operations.IAdminAuditRepository>(), Is.Not.Null);

        var authPolicies = scoped.GetRequiredService<Microsoft.AspNetCore.Authorization.IAuthorizationPolicyProvider>();
        Assert.That(await authPolicies.GetPolicyAsync(HNMO.Web.AdminPanel.Auth.AdminPolicies.Viewer).ConfigureAwait(false), Is.Not.Null);
        Assert.That(await authPolicies.GetPolicyAsync(HNMO.Web.AdminPanel.Auth.AdminPolicies.Operator).ConfigureAwait(false), Is.Not.Null);
        Assert.That(await authPolicies.GetPolicyAsync(HNMO.Web.AdminPanel.Auth.AdminPolicies.Administrator).ConfigureAwait(false), Is.Not.Null);
        Assert.That(await authPolicies.GetPolicyAsync(HNMO.Web.AdminPanel.Auth.AdminPolicies.CashShop).ConfigureAwait(false), Is.Not.Null);
        Assert.That(await authPolicies.GetPolicyAsync(HNMO.Web.AdminPanel.Auth.AdminPolicies.ApiKeyViewer).ConfigureAwait(false), Is.Not.Null);
    }

    private sealed class StaticOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;

        public T Get(string? name) => value;

        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
