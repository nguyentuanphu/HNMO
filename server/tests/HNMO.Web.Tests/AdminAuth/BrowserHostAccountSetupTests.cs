// <copyright file="BrowserHostAccountSetupTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.AdminAuth;

using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using Bunit;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

/// <summary>
/// A4 tests covering AdminPanel's browser loopback host-claim guard, first-run account creation
/// (<c>host-account-ready.json</c>, <c>api-key.txt</c>, brand/GameAddress persistence, auto-signin to <c>/finish-setup</c>),
/// and 1.0.7→1.0.8 upgrade behavior (<c>AnyUserExistsAsync() == true</c> writes marker and redirects to <c>/login</c>).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class BrowserHostAccountSetupTests
{
    private static readonly string Secret = new('a', 64);
    private static readonly string TestHostPass = string.Concat("FirstRun", "-Host-", "Pass123!");

    private string? _previousToken;

    /// <summary>Saves the current host token environment variable.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousToken = Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName);
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, Secret);
    }

    /// <summary>Restores the host token environment variable.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, this._previousToken);
    }

    /// <summary>Verifies <see cref="HostSetupBrowserGuard"/> enforces loopback, same-origin, and fails closed when token is unset.</summary>
    /// <param name="scenario">Guard scenario to verify.</param>
    /// <param name="expected">Expected allow/deny outcome.</param>
    [TestCase("same-origin-post", true)]
    [TestCase("remote-ip", false)]
    [TestCase("public-host", false)]
    [TestCase("forwarded", false)]
    [TestCase("website-prefix", false)]
    [TestCase("evil-origin", false)]
    [TestCase("other-port-origin", false)]
    [TestCase("host-mismatch-origin", false)]
    [TestCase("cross-site-fetch", false)]
    [TestCase("same-site-post-fetch", false)]
    [TestCase("same-site-get-fetch", false)]
    [TestCase("unset-token", false)]
    public void HostSetupBrowserGuardEnforcesLoopbackAndSameOrigin(string scenario, bool expected)
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "http";
        context.Request.Method = HttpMethods.Post;
        context.Connection.RemoteIpAddress = IPAddress.Loopback;
        context.Request.Host = new HostString("127.0.0.1", 8095);
        context.Request.Headers[HostSetupEndpoints.TokenHeaderName] = Secret;
        context.Request.Headers["Origin"] = "http://127.0.0.1:8095";
        context.Request.Headers["Sec-Fetch-Site"] = "same-origin";

        switch (scenario)
        {
            case "remote-ip":
                context.Connection.RemoteIpAddress = IPAddress.Parse("192.168.1.50");
                break;
            case "public-host":
                context.Request.Host = new HostString("play.example.com", 8095);
                break;
            case "forwarded":
                context.Request.Headers["X-Forwarded-For"] = "203.0.113.5";
                break;
            case "website-prefix":
                context.Request.Headers[WebsitePrefixMiddleware.HeaderName] = "/admin-secret01234567";
                break;
            case "evil-origin":
                context.Request.Headers["Origin"] = "https://evil.example";
                break;
            case "other-port-origin":
                context.Request.Headers["Origin"] = "http://127.0.0.1:8080";
                break;
            case "host-mismatch-origin":
                context.Request.Headers["Origin"] = "http://localhost:8095";
                break;
            case "cross-site-fetch":
                context.Request.Headers["Sec-Fetch-Site"] = "cross-site";
                break;
            case "same-site-post-fetch":
                context.Request.Headers["Sec-Fetch-Site"] = "same-site";
                break;
            case "same-site-get-fetch":
                context.Request.Method = HttpMethods.Get;
                context.Request.Headers["Sec-Fetch-Site"] = "same-site";
                break;
            case "unset-token":
                Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, null);
                break;
        }

        Assert.That(HostSetupBrowserGuard.HasValidHostToken(context, allowCookie: false), Is.EqualTo(expected), scenario);
    }

    /// <summary>Verifies full first-run claim → create account → artifacts + auto-signin → <c>/finish-setup</c> flow.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task FirstRunClaimCreatesAccountWritesMarkersSignsInAndRedirectsToFinishSetupAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-a4-browser-setup-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(save);
        var settingsPath = Path.Combine(save, "hnmo-settings.json");

        var users = new InMemoryAdminUserRepository();
        var apiKeys = new InMemoryApiKeyRepository();
        await using var app = await StartHostSetupAppAsync(users, apiKeys, settingsPath).ConfigureAwait(false);
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            var cookies = new CookieContainer();
            using var handler = new HttpClientHandler { CookieContainer = cookies, UseCookies = true, AllowAutoRedirect = false };
            using var client = new HttpClient(handler) { BaseAddress = new Uri(address) };

            // Unauthenticated status call is rejected.
            Assert.That((await client.GetAsync(HostSetupEndpoints.BrowserStatusPath)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

            // Wrong token cannot claim a cookie.
            using (var badClaim = new HttpRequestMessage(HttpMethod.Post, HostSetupEndpoints.BrowserClaimPath))
            {
                badClaim.Headers.Add(HostSetupEndpoints.TokenHeaderName, new string('f', 64));
                var badResp = await client.SendAsync(badClaim);
                Assert.That(badResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
                Assert.That(badResp.Headers.Contains("Set-Cookie"), Is.False);
            }

            // Valid token issues HttpOnly; SameSite=Strict host cookie.
            using (var claim = new HttpRequestMessage(HttpMethod.Post, HostSetupEndpoints.BrowserClaimPath))
            {
                claim.Headers.Add(HostSetupEndpoints.TokenHeaderName, Secret);
                claim.Headers.Add("Origin", address.TrimEnd('/'));
                claim.Headers.Add("Sec-Fetch-Site", "same-origin");
                var claimResp = await client.SendAsync(claim);
                Assert.That(claimResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                var setCookie = string.Join(";", claimResp.Headers.GetValues("Set-Cookie"));
                Assert.That(setCookie, Does.Contain(HostSetupBrowserGuard.HostCookieName + "="));
                Assert.That(setCookie, Does.Contain("httponly").IgnoreCase);
                Assert.That(setCookie, Does.Contain("samesite=strict").IgnoreCase);
            }

            // Status confirms DB ready and first account needed.
            var status = await client.GetFromJsonAsync<JsonElement>(HostSetupEndpoints.BrowserStatusPath);
            Assert.That(status.GetProperty("databaseReady").GetBoolean(), Is.True);
            Assert.That(status.GetProperty("needsFirstAccount").GetBoolean(), Is.True);
            Assert.That(status.GetProperty("hostAccountReady").GetBoolean(), Is.False);

            // Missing X-HNMO-Host-Request CSRF header fails closed.
            using (var noCsrf = await client.PostAsJsonAsync(HostSetupEndpoints.BrowserFirstAccountPath, new { }))
            {
                Assert.That(noCsrf.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            }

            // Invalid brand fails with 400 and does not create user.
            using (var badBrandReq = new HttpRequestMessage(HttpMethod.Post, HostSetupEndpoints.BrowserFirstAccountPath))
            {
                badBrandReq.Headers.Add(HostSetupBrowserGuard.BrowserRequestHeaderName, "1");
                badBrandReq.Headers.Add("Origin", address.TrimEnd('/'));
                badBrandReq.Headers.Add("Sec-Fetch-Site", "same-origin");
                badBrandReq.Content = JsonContent.Create(new
                {
                    name = "admin",
                    email = "host@example.com",
                    password = TestHostPass,
                    confirmation = TestHostPass,
                    disclaimerAccepted = true,
                    brandName = "<script>alert(1)</script>",
                });
                var badBrandResp = await client.SendAsync(badBrandReq);
                Assert.That(badBrandResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            }

            Assert.That(await users.GetCountAsync(), Is.EqualTo(0));

            // Valid creation persists api-key.txt, host-account-ready.json, brand/GameAddress, signs in, redirects to /finish-setup, and never leaks raw websiteKey.
            using (var createReq = new HttpRequestMessage(HttpMethod.Post, HostSetupEndpoints.BrowserFirstAccountPath))
            {
                createReq.Headers.Add(HostSetupBrowserGuard.BrowserRequestHeaderName, "1");
                createReq.Headers.Add("Origin", address.TrimEnd('/'));
                createReq.Headers.Add("Sec-Fetch-Site", "same-origin");
                createReq.Content = JsonContent.Create(new
                {
                    name = "admin",
                    email = "host@example.com",
                    password = TestHostPass,
                    confirmation = TestHostPass,
                    disclaimerAccepted = true,
                    brandName = "A4 Test MU",
                    brandDescription = "First-run test brand",
                    brandAccent = "#d4a64a",
                    gameAddress = "play.example.com",
                    gameAddressRefreshSeconds = 120,
                    language = "en",
                });
                var createResp = await client.SendAsync(createReq);
                Assert.That(createResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                var raw = await createResp.Content.ReadAsStringAsync();
                Assert.That(raw, Does.Not.Contain("websiteKey"), "Raw website API key must never be returned to the browser.");
                using var doc = JsonDocument.Parse(raw);
                Assert.That(doc.RootElement.GetProperty("status").GetString(), Is.EqualTo("Done"));
                Assert.That(doc.RootElement.GetProperty("websiteConnection").GetString(), Is.EqualTo("created"));
                Assert.That(doc.RootElement.GetProperty("brandSaved").GetBoolean(), Is.True);
                Assert.That(doc.RootElement.GetProperty("redirectUrl").GetString(), Is.EqualTo("/finish-setup"));

                var authCookies = string.Join(";", createResp.Headers.GetValues("Set-Cookie"));
                Assert.That(authCookies, Does.Contain(AdminAuthenticationDefaults.CookieName + "="));
            }

            Assert.That(File.Exists(Path.Combine(save, HostAccountReadyMarker.FileName)), Is.True);
            Assert.That(File.Exists(Path.Combine(save, "setup-complete.json")), Is.False, "First-run account creation must never write setup-complete.json.");
            var keyPath = Path.Combine(save, HostAccountReadyMarker.WebsiteApiKeyFileName);
            Assert.That(File.Exists(keyPath), Is.True);
            Assert.That((await File.ReadAllTextAsync(keyPath)).Trim(), Is.Not.Empty);

            var createdAdmin = await users.GetByNormalizedLoginNameAsync("ADMIN");
            Assert.That(createdAdmin, Is.Not.Null);
            var savedSettings = HostSettingsStore.TryLoad(settingsPath);
            Assert.That(savedSettings, Is.Not.Null);
            Assert.That(savedSettings!.HostAdminUserId, Is.EqualTo(createdAdmin!.Id.ToString()), "First host account creation must pin HostAdminUserId.");
            Assert.That(savedSettings.Brand.Name, Is.EqualTo("A4 Test MU"));
            Assert.That(savedSettings.Brand.AccentColor, Is.EqualTo("#d4a64a"));
            Assert.That(savedSettings.GameAddress, Is.EqualTo("play.example.com"));
            Assert.That(savedSettings.GameAddressRefreshSeconds, Is.EqualTo(120));
            Assert.That(savedSettings.HostDisclaimerAcceptedAtUtc, Is.Not.Null);

            // Subsequent status confirms account exists and marker is ready.
            var after = await client.GetFromJsonAsync<JsonElement>(HostSetupEndpoints.BrowserStatusPath);
            Assert.That(after.GetProperty("needsFirstAccount").GetBoolean(), Is.False);
            Assert.That(after.GetProperty("hostAccountReady").GetBoolean(), Is.True);
        }
        finally
        {
            TryDelete(root);
        }
    }

    /// <summary>Verifies 1.0.7→1.0.8 upgrade: when a user already exists without marker, writes marker once and redirects to <c>/login</c>.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ExistingUserWithoutMarkerWritesHostAccountReadyAndRedirectsToLoginAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-a4-upgrade-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(save);
        var settingsPath = Path.Combine(save, "hnmo-settings.json");

        try
        {
            var users = new InMemoryAdminUserRepository();
            await users.AddAsync(new AdminUser
            {
                Id = Guid.NewGuid(),
                LoginName = "existing",
                NormalizedLoginName = "EXISTING",
                Email = "existing@example.com",
                Roles = AdminRoles.Administrator,
                SecurityStamp = Guid.NewGuid().ToString("N"),
            });

            using var ctx = BuildComponentContext(users, settingsPath);
            ctx.Render<CreateHostAccount>();

            var nav = ctx.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();
            Assert.That(nav.Uri, Does.EndWith("/login"));
            Assert.That(File.Exists(Path.Combine(save, HostAccountReadyMarker.FileName)), Is.True);
        }
        finally
        {
            TryDelete(root);
        }
    }

    /// <summary>Verifies that an existing <c>host-account-ready.json</c> fails closed even when the DB is empty.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ExistingReadyMarkerWithEmptyDbFailsClosedAndRedirectsToLoginAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-a4-ready-empty-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(save);
        var settingsPath = Path.Combine(save, "hnmo-settings.json");
        HostAccountReadyMarker.EnsureWrittenIfMissing(save);

        var users = new InMemoryAdminUserRepository();
        var apiKeys = new InMemoryApiKeyRepository();
        await using var app = await StartHostSetupAppAsync(users, apiKeys, settingsPath).ConfigureAwait(false);
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            var cookies = new CookieContainer();
            using var handler = new HttpClientHandler { CookieContainer = cookies, UseCookies = true, AllowAutoRedirect = false };
            using var client = new HttpClient(handler) { BaseAddress = new Uri(address) };

            using (var claim = new HttpRequestMessage(HttpMethod.Post, HostSetupEndpoints.BrowserClaimPath))
            {
                claim.Headers.Add(HostSetupEndpoints.TokenHeaderName, Secret);
                claim.Headers.Add("Origin", address.TrimEnd('/'));
                claim.Headers.Add("Sec-Fetch-Site", "same-origin");
                Assert.That((await client.SendAsync(claim)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
            }

            var status = await client.GetFromJsonAsync<JsonElement>(HostSetupEndpoints.BrowserStatusPath);
            Assert.That(status.GetProperty("hostAccountReady").GetBoolean(), Is.True);
            Assert.That(status.GetProperty("needsFirstAccount").GetBoolean(), Is.False);

            using (var createReq = new HttpRequestMessage(HttpMethod.Post, HostSetupEndpoints.BrowserFirstAccountPath))
            {
                createReq.Headers.Add(HostSetupBrowserGuard.BrowserRequestHeaderName, "1");
                createReq.Headers.Add("Origin", address.TrimEnd('/'));
                createReq.Headers.Add("Sec-Fetch-Site", "same-origin");
                createReq.Content = JsonContent.Create(new
                {
                    name = "attacker",
                    email = "attacker@example.com",
                    password = TestHostPass,
                    confirmation = TestHostPass,
                    disclaimerAccepted = true,
                });
                var resp = await client.SendAsync(createReq);
                Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            }

            Assert.That(await users.GetCountAsync(), Is.EqualTo(0), "Empty DB with existing ready marker must never allow account creation.");

            using var ctx = BuildComponentContext(users, settingsPath);
            var cut = ctx.Render<CreateHostAccount>();
            var nav = ctx.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();
            Assert.That(nav.Uri, Does.EndWith("/login"));
            Assert.That(cut.FindAll("#haForm"), Is.Empty);
        }
        finally
        {
            TryDelete(root);
        }
    }

    /// <summary>Verifies <c>CreateHostAccount</c> and <c>Login</c> never write <c>host-account-ready.json</c> when DB readiness is indeterminate or empty.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task IndeterminateOrEmptyDbNeverWritesHostAccountReadyMarkerAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-a4-no-premature-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(save);
        var settingsPath = Path.Combine(save, "hnmo-settings.json");

        try
        {
            // Indeterminate DB: AnyUserExistsAsync() returns true under contention, but EnsureStorageAsync returns false.
            var blocking = new BlockingAdminUserRepository();
            using (var ctx = BuildComponentContext(blocking, settingsPath))
            {
                var availability = ctx.Services.GetRequiredService<AdminUserAvailabilityService>();
                var firstProbe = availability.AnyUserExistsAsync().AsTask();
                await blocking.ProbeStarted.ConfigureAwait(false);
                Assert.That(await availability.AnyUserExistsAsync().ConfigureAwait(false), Is.True, "Contended AnyUserExistsAsync returns true.");
                blocking.Release();
                _ = await firstProbe.ConfigureAwait(false);

                ctx.Render<Login>();
                ctx.Render<CreateHostAccount>();
                Assert.That(File.Exists(Path.Combine(save, HostAccountReadyMarker.FileName)), Is.False, "Indeterminate DB must never write host-account-ready.json.");
            }

            // Empty ready DB: NeedsFirstAccount is true -> marker must stay absent and form stays visible.
            var empty = new InMemoryAdminUserRepository();
            using (var ctx = BuildComponentContext(empty, settingsPath))
            {
                var createPage = ctx.Render<CreateHostAccount>();
                Assert.That(createPage.FindAll("#haForm"), Has.Count.EqualTo(1));
                ctx.Render<Login>();
                Assert.That(File.Exists(Path.Combine(save, HostAccountReadyMarker.FileName)), Is.False, "Empty DB must never write host-account-ready.json.");
            }
        }
        finally
        {
            TryDelete(root);
        }
    }

    /// <summary>Verifies fresh install renders <c>CreateHostAccount</c> form and <c>Login</c> links to <c>create-host-account</c> (not <c>/control</c>).</summary>
    [Test]
    public void FreshInstallRendersCreateHostAccountAndLoginLinksToIt()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-a4-fresh-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(save);
        var settingsPath = Path.Combine(save, "hnmo-settings.json");

        try
        {
            using var ctx = BuildComponentContext(new InMemoryAdminUserRepository(), settingsPath);
            var createPage = ctx.Render<CreateHostAccount>();
            Assert.That(createPage.FindAll("#haForm"), Has.Count.EqualTo(1));
            Assert.That(createPage.FindAll("#haDisclaimerBox"), Has.Count.EqualTo(1));
            Assert.That(createPage.FindAll("#haHeardFrom"), Has.Count.EqualTo(1));

            var loginPage = ctx.Render<Login>();
            Assert.That(loginPage.Markup, Does.Contain("href=\"create-host-account\""));
            Assert.That(loginPage.Markup, Does.Not.Contain("/control"));
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static BunitContext BuildComponentContext(IAdminUserRepository users, string settingsPath)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.ComponentFactories.AddStub<HNMO.Web.AdminPanel.Components.PageHelp>();
        ctx.Services.AddLogging();
        var dp = new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider();
        var authOptions = Options.Create(new AdminPanelAuthOptions());
        var hasher = new PasswordHasher<AdminUser>();
        var protector = new AdminUserSecretProtector(dp, NullLogger<AdminUserSecretProtector>.Instance);
        var bootstrap = new BootstrapAdminUserProvider(authOptions, hasher, protector, NullLogger<BootstrapAdminUserProvider>.Instance);
        var availability = new AdminUserAvailabilityService(users, bootstrap);
        var httpContext = new DefaultHttpContext();
        httpContext.Connection.RemoteIpAddress = IPAddress.Loopback;
        httpContext.Request.Host = new HostString("127.0.0.1", 8095);
        ctx.Services.AddSingleton<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>(dp);
        ctx.Services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = httpContext });
        ctx.Services.AddSingleton<IAdminUserRepository>(users);
        ctx.Services.AddSingleton<IApiKeyRepository>(new InMemoryApiKeyRepository());
        ctx.Services.AddSingleton(availability);
        ctx.Services.AddSingleton(Mock.Of<IHostSettingsService>(s => s.SettingsFilePath == settingsPath));
        ctx.Services.AddSingleton(authOptions);
        ctx.Services.AddSingleton<IPasswordHasher<AdminUser>>(hasher);
        ctx.Services.AddSingleton(protector);
        ctx.Services.AddSingleton(bootstrap);
        ctx.Services.AddSingleton<AdminPanelSetupMode>();
        ctx.Services.AddScoped<ILookupNormalizer, UpperInvariantLookupNormalizer>();
        ctx.Services.AddScoped<AdminUserStore>();
        ctx.Services.AddScoped<IUserStore<AdminUser>>(sp => sp.GetRequiredService<AdminUserStore>());
        ctx.Services.AddIdentityCore<AdminUser>();
        ctx.Services.AddSingleton<FirstHostAccountService>(sp => new FirstHostAccountService(
            sp.GetRequiredService<IServiceScopeFactory>(),
            users,
            sp.GetRequiredService<AdminUserAvailabilityService>(),
            sp.GetRequiredService<AdminPanelSetupMode>(),
            NullLogger<FirstHostAccountService>.Instance));
        ctx.Services.AddSingleton<SignInTicketService>();
        ctx.Services.AddSingleton<TrustedBrowserService>();
        ctx.Services.AddScoped<AdminLoginService>();
        ctx.Services.AddSingleton<AdminPrincipalValidator>();
        ctx.Services.AddScoped<AdminAuthenticationStateProvider>();
        return ctx;
    }

    private static async Task<WebApplication> StartHostSetupAppAsync(
        InMemoryAdminUserRepository users,
        InMemoryApiKeyRepository apiKeys,
        string settingsPath)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddLogging();
        builder.Services.AddDataProtection();
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, options =>
            {
                options.Cookie.Name = AdminAuthenticationDefaults.CookieName;
            });
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton<IAdminUserRepository>(users);
        builder.Services.AddSingleton<IApiKeyRepository>(apiKeys);
        builder.Services.AddSingleton(Options.Create(new AdminPanelAuthOptions()));
        builder.Services.AddSingleton(Mock.Of<IHostSettingsService>(s => s.SettingsFilePath == settingsPath));
        builder.Services.AddSingleton<IPasswordHasher<AdminUser>, PasswordHasher<AdminUser>>();
        builder.Services.AddSingleton<AdminUserSecretProtector>();
        builder.Services.AddSingleton<BootstrapAdminUserProvider>();
        builder.Services.AddSingleton<AdminUserAvailabilityService>();
        builder.Services.AddSingleton<AdminPanelSetupMode>();
        builder.Services.AddScoped<ILookupNormalizer, UpperInvariantLookupNormalizer>();
        builder.Services.AddScoped<IUserStore<AdminUser>, AdminUserStore>();
        builder.Services.AddIdentityCore<AdminUser>(options =>
            {
                options.Password.RequiredLength = FirstHostAccountService.MinimumPasswordLength;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;
            })
            .AddUserStore<AdminUserStore>();
        builder.Services.AddSingleton<FirstHostAccountService>(sp => new FirstHostAccountService(
            sp.GetRequiredService<IServiceScopeFactory>(),
            users,
            sp.GetRequiredService<AdminUserAvailabilityService>(),
            sp.GetRequiredService<AdminPanelSetupMode>(),
            NullLogger<FirstHostAccountService>.Instance,
            apiKeys: apiKeys));
        builder.Services.AddSingleton<ISetupWizardService>(sp => new SetupWizardService(
            sp,
            NullLogger<SetupWizardService>.Instance,
            new InMemoryHnmoPlayerStateRowBackend()));

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapHostSetupEndpoints();
        await app.StartAsync().ConfigureAwait(false);
        return app;
    }

    private static void TryDelete(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
