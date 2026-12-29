// <copyright file="AdminPanelHostExtensionsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.Discord;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.Initialization.Tests;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Serilog;
using Serilog.Core;
using Serilog.Events;

/// <summary>Integration tests for embedding <c>Web.AdminPanel</c> inside <see cref="RealmHost"/> via <see cref="AdminPanelHostExtensions"/>.</summary>
[TestFixture]
[NonParallelizable]
internal sealed class AdminPanelHostExtensionsTests
{
    private string _folder = string.Empty;

    [SetUp]
    public void SetUp() => this._folder = Directory.CreateTempSubdirectory("hnmo-admin-host-").FullName;

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._folder))
        {
            Directory.Delete(this._folder, recursive: true);
        }
    }

    [Test]
    public void ResolveAdminPortAppliesRealmOffsetOnlyWhenBasePortPositive()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AdminPanelHostExtensions.ResolveAdminPort(0, new RealmProfile("s6")), Is.Null);
            Assert.That(AdminPanelHostExtensions.ResolveAdminPort(-1, new RealmProfile("s6")), Is.Null);
            Assert.That(AdminPanelHostExtensions.ResolveAdminPort(18000, new RealmProfile("s6")), Is.EqualTo(18000));
            Assert.That(AdminPanelHostExtensions.ResolveAdminPort(18000, new RealmProfile("s9")), Is.EqualTo(18001));
            Assert.That(AdminPanelHostExtensions.ResolveAdminPort(18000, new RealmProfile("arena")), Is.EqualTo(18002));
            Assert.That(AdminPanelHostExtensions.ResolveAdminPort(18000, new RealmProfile("classic")), Is.EqualTo(18003));
        });
    }

    [TestCase("s6", 18000)]
    [TestCase("s9", 18001)]
    [TestCase("arena", 18002)]
    [TestCase("classic", 18003)]
    public void AddServicesAfterContainersReadsAdminPanelBasePortPerRealm(string season, int expectedPort)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["AdminPanel:BasePort"] = "18000" })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();

        var extensions = new AdminPanelHostExtensions();
        extensions.AddServicesAfterContainers(services, config, new RealmProfile(season), new StartupOptions([], _ => null));

        using var provider = services.BuildServiceProvider();
        var kestrelOptions = new KestrelServerOptions();
        foreach (var configure in provider.GetServices<IConfigureOptions<KestrelServerOptions>>())
        {
            configure.Configure(kestrelOptions);
        }

        var listenOptionsProp = typeof(KestrelServerOptions).GetProperty("CodeBackedListenOptions", BindingFlags.Instance | BindingFlags.NonPublic);
        var listenOptions = (System.Collections.IEnumerable?)listenOptionsProp?.GetValue(kestrelOptions);
        var endpoints = listenOptions?.Cast<ListenOptions>().Select(o => o.IPEndPoint).ToList() ?? [];

        Assert.That(endpoints, Has.Count.EqualTo(1));
        Assert.That(endpoints[0], Is.EqualTo(new IPEndPoint(IPAddress.Loopback, expectedPort)));
        Assert.That(provider.GetRequiredService<AdminPanelRealmContext>().SeasonKey, Is.EqualTo(season));
        Assert.That(CashShopCatalogCheck.IsClassic097dConfiguration(provider.GetRequiredService<AdminPanelRealmContext>().SeasonKey), Is.EqualTo(season == "classic"));
    }

    [Test]
    public async Task EmbeddedAdminPanelStaysHttpReachableWhenGameServerStartupFailsAsync()
    {
        await File.WriteAllTextAsync(Path.Combine(this._folder, "appsettings.json"), "{}").ConfigureAwait(false);

        var customAudit = new RecordingAuditRepository();
        var gameStartAttempted = false;
        var started = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        var extensions = new TestAdminPanelHostExtensions(
            "http://127.0.0.1:0",
            services => services.AddSingleton<IAdminAuditRepository>(customAudit),
            () =>
            {
                gameStartAttempted = true;
                throw new InvalidOperationException("Simulated game server startup failure.");
            });

        var errors = new StringWriter();
        var host = new RealmHost(extensions)
        {
            SettingsFolder = this._folder,
            Error = errors,
            GetVariable = x => x == "HNMO_SEASON" ? "s6" : null,
            Started = services =>
            {
                Assert.That(services.GetRequiredService<IAdminAuditRepository>(), Is.SameAs(customAudit));
                var addresses = services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses;
                var address = addresses?.FirstOrDefault(a => a.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException("Kestrel did not bind an HTTP address.");
                started.TrySetResult(address);
            },
        };

        var run = host.RunAsync(["-demo", "-autostart", "-resolveIP:loopback"], cts.Token);
        var completed = await Task.WhenAny(started.Task, run).WaitAsync(cts.Token).ConfigureAwait(false);
        if (completed == run)
        {
            Assert.Fail($"RealmHost exited early with code {await run.ConfigureAwait(false)}. Error: {errors}\nLogs:\n{string.Join(Environment.NewLine, extensions.Logs)}");
        }

        var baseUrl = await started.Task.ConfigureAwait(false);

        Assert.That(extensions.BuiltHost, Is.InstanceOf<WebApplication>());
        Assert.That(gameStartAttempted, Is.True);

        using var handler = new HttpClientHandler { AllowAutoRedirect = false };
        using var http = new HttpClient(handler) { BaseAddress = new Uri(baseUrl) };

        using var healthResponse = await http.GetAsync(AdminPanelHostExtensions.HealthEndpointPath, cts.Token).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(healthResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(healthResponse.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/json"));
        });
        using var healthJson = JsonDocument.Parse(await healthResponse.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false));
        Assert.That(healthJson.RootElement.GetProperty("status").GetString(), Is.EqualTo("ok"));

        using var loginResponse = await http.GetAsync("/login", cts.Token).ConfigureAwait(false);
        Assert.That(loginResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        using var disconnectNoKey = await http.PostAsync("/api/players/test/disconnect", null, cts.Token).ConfigureAwait(false);
        Assert.That(disconnectNoKey.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

        using var disconnectInvalidKeyReq = new HttpRequestMessage(HttpMethod.Post, "/api/players/test/disconnect");
        disconnectInvalidKeyReq.Headers.Add(ApiKeyAuthenticationDefaults.HeaderName, "invalid-key");
        using var disconnectInvalidKey = await http.SendAsync(disconnectInvalidKeyReq, cts.Token).ConfigureAwait(false);
        Assert.That(disconnectInvalidKey.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

        using var disconnectInvalidBearerReq = new HttpRequestMessage(HttpMethod.Post, "/api/players/test/disconnect");
        disconnectInvalidBearerReq.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "invalid-key");
        using var disconnectInvalidBearer = await http.SendAsync(disconnectInvalidBearerReq, cts.Token).ConfigureAwait(false);
        Assert.That(disconnectInvalidBearer.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

        using var cashShopNoAuth = await http.PostAsync("/api/cash-shop/test/grant", null, cts.Token).ConfigureAwait(false);
        using var accountsNoAuth = await http.GetAsync("/api/accounts/by-email?email=test@example.com", cts.Token).ConfigureAwait(false);
        using var charactersNoAuth = await http.GetAsync("/api/characters/test", cts.Token).ConfigureAwait(false);
        using var backupNoAuth = await http.GetAsync("/admin/backup/full", cts.Token).ConfigureAwait(false);
        using var statusNoAuth = await http.GetAsync("/api/status", cts.Token).ConfigureAwait(false);
        using var isOnlineNoAuth = await http.GetAsync("/api/is-online/alice", cts.Token).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(cashShopNoAuth.StatusCode, Is.AnyOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden));
            Assert.That(accountsNoAuth.StatusCode, Is.AnyOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden));
            Assert.That(charactersNoAuth.StatusCode, Is.AnyOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden));
            Assert.That(backupNoAuth.StatusCode, Is.AnyOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden));
            Assert.That(statusNoAuth.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(isOnlineNoAuth.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        });

        await cts.CancelAsync().ConfigureAwait(false);
        Assert.That(await run.ConfigureAwait(false), Is.Zero);
    }

    [Test]
    public async Task AuthenticatedApiKeyRbacAndDiscordCoexistenceEndToEndAsync()
    {
        await File.WriteAllTextAsync(Path.Combine(this._folder, "appsettings.json"), "{}").ConfigureAwait(false);

        var (viewerKey, viewerHash, _) = ApiKeyRegistry.GenerateKey();
        var (operatorKey, operatorHash, _) = ApiKeyRegistry.GenerateKey();
        var apiKeys = new ApiKeyRegistry();
        apiKeys.Register(Guid.NewGuid(), "viewer-client", viewerHash, [nameof(AdminRole.Viewer)]);
        apiKeys.Register(Guid.NewGuid(), "operator-client", operatorHash, [nameof(AdminRole.Operator)]);

        var loggedIn = new LoggedInAccountService([new LoggedInAccount("alice", "AliceChar", "gs1", 1, 100)]);
        var customAudit = new RecordingAuditRepository();

        var started = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        var extensions = new TestAdminPanelHostExtensions(
            "http://127.0.0.1:0",
            services =>
            {
                services.AddSingleton<IApiKeyRegistry>(apiKeys);
                services.AddSingleton<ILoggedInAccountService>(loggedIn);
                services.AddSingleton<IAdminAuditRepository>(customAudit);
            },
            () => { });

        var errors = new StringWriter();
        var host = new RealmHost(extensions)
        {
            SettingsFolder = this._folder,
            Error = errors,
            GetVariable = x => x == "HNMO_SEASON" ? "s6" : null,
            Started = services =>
            {
                var discord = services.GetRequiredService<DiscordIntegration>();
                Assert.Multiple(() =>
                {
                    Assert.That(services.GetServices<IManageableServer>(), Does.Contain(discord));
                    Assert.That(services.GetServices<IGameEventListener>(), Does.Contain(discord));
                    Assert.That(services.GetRequiredService<IAdminAuditRepository>(), Is.SameAs(customAudit));
                    Assert.That(services.GetRequiredService<ILoggedInAccountService>(), Is.SameAs(loggedIn));
                    Assert.That(services.GetRequiredService<IDiscordConfigurationService>(), Is.Not.Null);
                    Assert.That(services.GetRequiredService<IApiKeyRegistry>(), Is.SameAs(apiKeys));
                    Assert.That(services.GetRequiredService<AdminAuditSettings>().IsDemo, Is.False);
                });

                var addresses = services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses;
                var address = addresses?.FirstOrDefault(a => a.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException("Kestrel did not bind an HTTP address.");
                started.TrySetResult(address);
            },
        };

        var run = host.RunAsync(["-demo", "-autostart", "-resolveIP:loopback"], cts.Token);
        var completed = await Task.WhenAny(started.Task, run).WaitAsync(cts.Token).ConfigureAwait(false);
        if (completed == run)
        {
            Assert.Fail($"RealmHost exited early with code {await run.ConfigureAwait(false)}. Error: {errors}\nLogs:\n{string.Join(Environment.NewLine, extensions.Logs)}");
        }

        var baseUrl = await started.Task.ConfigureAwait(false);
        using var handler = new HttpClientHandler { AllowAutoRedirect = false };
        using var http = new HttpClient(handler) { BaseAddress = new Uri(baseUrl) };

        using var noKey = await http.PostAsync("/api/players/alice/disconnect", null, cts.Token).ConfigureAwait(false);
        Assert.That(noKey.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

        using var viewerReq = new HttpRequestMessage(HttpMethod.Post, "/api/players/alice/disconnect");
        viewerReq.Headers.Add(ApiKeyAuthenticationDefaults.HeaderName, viewerKey);
        using var viewerResp = await http.SendAsync(viewerReq, cts.Token).ConfigureAwait(false);
        Assert.That(viewerResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

        using var opReq1 = new HttpRequestMessage(HttpMethod.Post, "/api/players/alice/disconnect");
        opReq1.Headers.Add(ApiKeyAuthenticationDefaults.HeaderName, operatorKey);
        using var opResp1 = await http.SendAsync(opReq1, cts.Token).ConfigureAwait(false);
        Assert.That(opResp1.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        using var opReq2 = new HttpRequestMessage(HttpMethod.Post, "/api/players/alice/disconnect");
        opReq2.Headers.Add(ApiKeyAuthenticationDefaults.HeaderName, operatorKey);
        using var opResp2 = await http.SendAsync(opReq2, cts.Token).ConfigureAwait(false);
        Assert.That(opResp2.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

        using var backupNoAuth = await http.GetAsync("/admin/backup/full", cts.Token).ConfigureAwait(false);
        using var charsNoAuth = await http.GetAsync("/api/characters/test", cts.Token).ConfigureAwait(false);
        using var backupWithOpKeyReq = new HttpRequestMessage(HttpMethod.Get, "/admin/backup/full");
        backupWithOpKeyReq.Headers.Add(ApiKeyAuthenticationDefaults.HeaderName, operatorKey);
        using var backupWithOpKey = await http.SendAsync(backupWithOpKeyReq, cts.Token).ConfigureAwait(false);
        using var statusWithViewerReq = new HttpRequestMessage(HttpMethod.Get, "/api/status");
        statusWithViewerReq.Headers.Add(ApiKeyAuthenticationDefaults.HeaderName, viewerKey);
        using var statusWithViewer = await http.SendAsync(statusWithViewerReq, cts.Token).ConfigureAwait(false);
        using var isOnlineWithViewerReq = new HttpRequestMessage(HttpMethod.Get, "/api/is-online/alice");
        isOnlineWithViewerReq.Headers.Add(ApiKeyAuthenticationDefaults.HeaderName, viewerKey);
        using var isOnlineWithViewer = await http.SendAsync(isOnlineWithViewerReq, cts.Token).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(backupNoAuth.StatusCode, Is.AnyOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden));
            Assert.That(charsNoAuth.StatusCode, Is.AnyOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden));
            Assert.That(backupWithOpKey.StatusCode, Is.AnyOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden));
            Assert.That(statusWithViewer.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(isOnlineWithViewer.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        });

        await cts.CancelAsync().ConfigureAwait(false);
        Assert.That(await run.ConfigureAwait(false), Is.Zero);
    }

    [Test]
    public async Task AuthCompleteFormJsonPrefixAndPrincipalRevalidationEndToEndAsync()
    {
        await File.WriteAllTextAsync(Path.Combine(this._folder, "appsettings.json"), "{}").ConfigureAwait(false);

        var users = new AdminUserStore();
        var tickets = new SignInTicketService();
        var started = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        var extensions = new TestAdminPanelHostExtensions(
            "http://127.0.0.1:0",
            services =>
            {
                services.AddSingleton<IAdminUserStore>(users);
                services.AddSingleton(tickets);
            },
            () => { });

        var errors = new StringWriter();
        var host = new RealmHost(extensions)
        {
            SettingsFolder = this._folder,
            Error = errors,
            GetVariable = x => x == "HNMO_SEASON" ? "s6" : null,
            Started = services =>
            {
                var addresses = services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses;
                var address = addresses?.FirstOrDefault(a => a.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException("Kestrel did not bind an HTTP address.");
                started.TrySetResult(address);
            },
        };

        var run = host.RunAsync(["-demo", "-autostart", "-resolveIP:loopback"], cts.Token);
        var completed = await Task.WhenAny(started.Task, run).WaitAsync(cts.Token).ConfigureAwait(false);
        if (completed == run)
        {
            Assert.Fail($"RealmHost exited early with code {await run.ConfigureAwait(false)}. Error: {errors}\nLogs:\n{string.Join(Environment.NewLine, extensions.Logs)}");
        }

        var baseUrl = await started.Task.ConfigureAwait(false);
        var cookies = new CookieContainer();
        using var handler = new HttpClientHandler { AllowAutoRedirect = false, CookieContainer = cookies };
        using var http = new HttpClient(handler) { BaseAddress = new Uri(baseUrl) };

        // 1. Trusted prefix header (both unstripped and stripped by loopback bridge) blocks setup when no admin user exists; /accounts does not redirect to /accounts/login.
        using var prefixBlockedReq = new HttpRequestMessage(HttpMethod.Get, "/myadmin/login");
        prefixBlockedReq.Headers.Add(WebsitePrefixMiddleware.TrustedPrefixHeaderName, "/myadmin");
        using var prefixBlockedResp = await http.SendAsync(prefixBlockedReq, cts.Token).ConfigureAwait(false);
        Assert.That(prefixBlockedResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

        using var strippedBlockedReq = new HttpRequestMessage(HttpMethod.Get, "/login");
        strippedBlockedReq.Headers.Add(WebsitePrefixMiddleware.TrustedPrefixHeaderName, "/myadmin");
        using var strippedBlockedResp = await http.SendAsync(strippedBlockedReq, cts.Token).ConfigureAwait(false);
        Assert.That(strippedBlockedResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

        using var accountsUnauth = await http.GetAsync("/accounts", cts.Token).ConfigureAwait(false);
        Assert.That(accountsUnauth.Headers.Location?.OriginalString ?? string.Empty, Does.Not.Contain("/accounts/login"));

        // Create a local admin without 2FA.
        var admin = new AdminUser
        {
            Id = Guid.NewGuid(),
            LoginName = "localadmin",
            NormalizedLoginName = "LOCALADMIN",
            PasswordHash = BCryptPasswordHasher.HashPassword("secret"),
            Role = nameof(AdminRole.Administrator),
            SecurityStamp = "stamp-a",
            IsTwoFactorEnabled = false,
            IsDisabled = false,
        };
        await users.SaveAsync(admin, cts.Token).ConfigureAwait(false);

        // 2. Trusted prefix works (unstripped and stripped loopback forwarding); PathBase redirects preserve /myadmin; remote ticket without amr=mfa is rejected with 401.
        using var prefixLoginReq = new HttpRequestMessage(HttpMethod.Get, "/myadmin/login");
        prefixLoginReq.Headers.Add(WebsitePrefixMiddleware.TrustedPrefixHeaderName, "/myadmin");
        using var prefixLoginResp = await http.SendAsync(prefixLoginReq, cts.Token).ConfigureAwait(false);
        Assert.That(prefixLoginResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        using var strippedLoginReq = new HttpRequestMessage(HttpMethod.Get, "/login");
        strippedLoginReq.Headers.Add(WebsitePrefixMiddleware.TrustedPrefixHeaderName, "/myadmin");
        using var strippedLoginResp = await http.SendAsync(strippedLoginReq, cts.Token).ConfigureAwait(false);
        Assert.That(strippedLoginResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        using var strippedAccountsReq = new HttpRequestMessage(HttpMethod.Get, "/accounts");
        strippedAccountsReq.Headers.Add(WebsitePrefixMiddleware.TrustedPrefixHeaderName, "/myadmin");
        using var strippedAccountsResp = await http.SendAsync(strippedAccountsReq, cts.Token).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            var location = strippedAccountsResp.Headers.Location?.PathAndQuery ?? string.Empty;
            Assert.That(location, Does.StartWith("/myadmin/login"));
            Assert.That(location, Does.Contain("ReturnUrl=%2Fmyadmin%2Faccounts"));
        });

        var remoteMfaTicket = tickets.Issue(AdminLoginService.CreateClaims(admin, "pwd", "mfa"), isPersistent: false);
        using var strippedCompleteReq = new HttpRequestMessage(HttpMethod.Post, "/auth/complete")
        {
            Content = new FormUrlEncodedContent([new KeyValuePair<string, string>("ticket", remoteMfaTicket)]),
        };
        strippedCompleteReq.Headers.Add(WebsitePrefixMiddleware.TrustedPrefixHeaderName, "/myadmin");
        using var strippedCompleteResp = await http.SendAsync(strippedCompleteReq, cts.Token).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(strippedCompleteResp.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            Assert.That(strippedCompleteResp.Headers.Location?.OriginalString, Is.EqualTo("/myadmin/"));
        });

        var remoteTicket = tickets.Issue(AdminLoginService.CreateClaims(admin, "pwd"), isPersistent: false);
        using var remoteCompleteReq = new HttpRequestMessage(HttpMethod.Post, "/myadmin/auth/complete")
        {
            Content = new FormUrlEncodedContent([new KeyValuePair<string, string>("ticket", remoteTicket)]),
        };
        remoteCompleteReq.Headers.Add(WebsitePrefixMiddleware.TrustedPrefixHeaderName, "/myadmin");
        using var remoteCompleteResp = await http.SendAsync(remoteCompleteReq, cts.Token).ConfigureAwait(false);
        Assert.That(remoteCompleteResp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

        // 3. Unsupported content type returns 415.
        using var badTypeResp = await http.PostAsync("/auth/complete", new StringContent("ticket=abc", System.Text.Encoding.UTF8, "text/plain"), cts.Token).ConfigureAwait(false);
        Assert.That(badTypeResp.StatusCode, Is.EqualTo(HttpStatusCode.UnsupportedMediaType));

        // 4. JSON POST /auth/complete succeeds (204, not 415).
        var jsonTicket = tickets.Issue(AdminLoginService.CreateClaims(admin, "pwd"), isPersistent: false);
        using var jsonResp = await http.PostAsync(
            "/auth/complete",
            new StringContent(JsonSerializer.Serialize(new { ticket = jsonTicket }), System.Text.Encoding.UTF8, "application/json"),
            cts.Token).ConfigureAwait(false);
        Assert.That(jsonResp.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        // 5. Form POST /auth/complete on loopback without 2FA succeeds (302 /, not 415 or 401).
        var formCookies = new CookieContainer();
        using var formHandler = new HttpClientHandler { AllowAutoRedirect = false, CookieContainer = formCookies };
        using var formHttp = new HttpClient(formHandler) { BaseAddress = new Uri(baseUrl) };
        var formTicket = tickets.Issue(AdminLoginService.CreateClaims(admin, "pwd"), isPersistent: false);
        using var formResp = await formHttp.PostAsync(
            "/auth/complete",
            new FormUrlEncodedContent([new KeyValuePair<string, string>("ticket", formTicket)]),
            cts.Token).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(formResp.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            Assert.That(formResp.Headers.Location?.OriginalString, Is.EqualTo("/"));
        });

        // 6. Authenticated cookie grants /api/status (200); disabling or changing role revokes immediately (401).
        using var statusOk = await formHttp.GetAsync("/api/status", cts.Token).ConfigureAwait(false);
        Assert.That(statusOk.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        admin.Role = nameof(AdminRole.Viewer);
        await users.SaveAsync(admin, cts.Token).ConfigureAwait(false);
        using var statusRoleChanged = await formHttp.GetAsync("/api/status", cts.Token).ConfigureAwait(false);
        Assert.That(statusRoleChanged.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

        // Restore role and test disable revocation.
        admin.Role = nameof(AdminRole.Administrator);
        await users.SaveAsync(admin, cts.Token).ConfigureAwait(false);
        var formTicket2 = tickets.Issue(AdminLoginService.CreateClaims(admin, "pwd"), isPersistent: false);
        using var formResp2 = await formHttp.PostAsync(
            "/auth/complete",
            new FormUrlEncodedContent([new KeyValuePair<string, string>("ticket", formTicket2)]),
            cts.Token).ConfigureAwait(false);
        Assert.That(formResp2.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        using var statusOk2 = await formHttp.GetAsync("/api/status", cts.Token).ConfigureAwait(false);
        Assert.That(statusOk2.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        admin.IsDisabled = true;
        await users.SaveAsync(admin, cts.Token).ConfigureAwait(false);
        using var statusDisabled = await formHttp.GetAsync("/api/status", cts.Token).ConfigureAwait(false);
        Assert.That(statusDisabled.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

        await cts.CancelAsync().ConfigureAwait(false);
        Assert.That(await run.ConfigureAwait(false), Is.Zero);
    }

    [Test]
    public async Task CookiePathAdminPageAndViewerSetupRefusalEndToEndAsync()
    {
        await File.WriteAllTextAsync(Path.Combine(this._folder, "appsettings.json"), "{}").ConfigureAwait(false);

        var users = new AdminUserStore();
        var tickets = new SignInTicketService();
        var started = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        var extensions = new TestAdminPanelHostExtensions(
            "http://127.0.0.1:0",
            services =>
            {
                services.AddSingleton<IAdminUserStore>(users);
                services.AddSingleton(tickets);
            },
            () => { });

        var errors = new StringWriter();
        var host = new RealmHost(extensions)
        {
            SettingsFolder = this._folder,
            Error = errors,
            GetVariable = x => x == "HNMO_SEASON" ? "s6" : null,
            Started = services =>
            {
                var addresses = services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses;
                var address = addresses?.FirstOrDefault(a => a.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException("Kestrel did not bind an HTTP address.");
                started.TrySetResult(address);
            },
        };

        var run = host.RunAsync(["-demo", "-autostart", "-resolveIP:loopback"], cts.Token);
        var completed = await Task.WhenAny(started.Task, run).WaitAsync(cts.Token).ConfigureAwait(false);
        if (completed == run)
        {
            Assert.Fail($"RealmHost exited early with code {await run.ConfigureAwait(false)}. Error: {errors}\nLogs:\n{string.Join(Environment.NewLine, extensions.Logs)}");
        }

        var baseUrl = await started.Task.ConfigureAwait(false);
        var admin = new AdminUser
        {
            Id = Guid.NewGuid(),
            LoginName = "rootadmin",
            NormalizedLoginName = "ROOTADMIN",
            PasswordHash = BCryptPasswordHasher.HashPassword("StrongPass1!"),
            Role = nameof(AdminRole.Administrator),
            SecurityStamp = "stamp-admin",
        };
        var viewer = new AdminUser
        {
            Id = Guid.NewGuid(),
            LoginName = "readonly",
            NormalizedLoginName = "READONLY",
            PasswordHash = BCryptPasswordHasher.HashPassword("StrongPass1!"),
            Role = nameof(AdminRole.Viewer),
            SecurityStamp = "stamp-viewer",
        };
        await users.SaveAsync(admin, cts.Token).ConfigureAwait(false);
        await users.SaveAsync(viewer, cts.Token).ConfigureAwait(false);

        // 1. Admin signs in: auth cookie Path must be "/", opening /admin-users must return 200 (not bounce to /login).
        var adminCookies = new CookieContainer();
        using var adminHandler = new HttpClientHandler { AllowAutoRedirect = false, CookieContainer = adminCookies };
        using var adminHttp = new HttpClient(adminHandler) { BaseAddress = new Uri(baseUrl) };
        var adminTicket = tickets.Issue(AdminLoginService.CreateClaims(admin, "pwd"), isPersistent: false);
        using var adminSignIn = await adminHttp.PostAsync(
            "/auth/complete",
            new FormUrlEncodedContent([new KeyValuePair<string, string>("ticket", adminTicket)]),
            cts.Token).ConfigureAwait(false);
        Assert.That(adminSignIn.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));

        var setCookie = adminSignIn.Headers.TryGetValues("Set-Cookie", out var cookieHeaders)
            ? string.Join("; ", cookieHeaders)
            : string.Empty;
        Assert.Multiple(() =>
        {
            Assert.That(setCookie, Does.Contain("path=/").IgnoreCase);
            Assert.That(setCookie, Does.Not.Contain("path=/auth").IgnoreCase);
        });

        using var adminPage = await adminHttp.GetAsync("/admin-users", cts.Token).ConfigureAwait(false);
        Assert.That(adminPage.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // 2. Viewer signs in: /setup must return 403 once an admin exists.
        var viewerCookies = new CookieContainer();
        using var viewerHandler = new HttpClientHandler { AllowAutoRedirect = false, CookieContainer = viewerCookies };
        using var viewerHttp = new HttpClient(viewerHandler) { BaseAddress = new Uri(baseUrl) };
        var viewerTicket = tickets.Issue(AdminLoginService.CreateClaims(viewer, "pwd"), isPersistent: false);
        using var viewerSignIn = await viewerHttp.PostAsync(
            "/auth/complete",
            new FormUrlEncodedContent([new KeyValuePair<string, string>("ticket", viewerTicket)]),
            cts.Token).ConfigureAwait(false);
        Assert.That(viewerSignIn.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));

        using var viewerSetup = await viewerHttp.GetAsync("/setup", cts.Token).ConfigureAwait(false);
        Assert.That(viewerSetup.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

        await cts.CancelAsync().ConfigureAwait(false);
        Assert.That(await run.ConfigureAwait(false), Is.Zero);
    }

    [Test]
    public async Task AppBaseHrefRespectsWebsitePrefixEndToEndAsync()
    {
        await File.WriteAllTextAsync(Path.Combine(this._folder, "appsettings.json"), "{}").ConfigureAwait(false);

        var users = new AdminUserStore();
        await users.SaveAsync(
            new AdminUser
            {
                Id = Guid.NewGuid(),
                LoginName = "prefixadmin",
                NormalizedLoginName = "PREFIXADMIN",
                PasswordHash = BCryptPasswordHasher.HashPassword("StrongPass1!"),
                Role = nameof(AdminRole.Administrator),
                SecurityStamp = "stamp-prefix",
            },
            CancellationToken.None).ConfigureAwait(false);

        var started = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var extensions = new TestAdminPanelHostExtensions(
            "http://127.0.0.1:0",
            services => services.AddSingleton<IAdminUserStore>(users),
            () => { });

        var host = new RealmHost(extensions)
        {
            SettingsFolder = this._folder,
            GetVariable = x => x == "HNMO_SEASON" ? "s6" : null,
            Started = services =>
            {
                var addresses = services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses;
                var address = addresses?.FirstOrDefault(a => a.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException("Kestrel did not bind an HTTP address.");
                started.TrySetResult(address);
            },
        };

        var run = host.RunAsync(["-demo", "-autostart", "-resolveIP:loopback"], cts.Token);
        var completed = await Task.WhenAny(started.Task, run).WaitAsync(cts.Token).ConfigureAwait(false);
        if (completed == run)
        {
            Assert.Fail($"RealmHost exited early with code {await run.ConfigureAwait(false)}.");
        }

        var baseUrl = await started.Task.ConfigureAwait(false);
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        using var rootResponse = await http.GetAsync("/login", cts.Token).ConfigureAwait(false);
        var rootHtml = await rootResponse.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
        Assert.That(rootResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(rootHtml, Does.Contain("<base href=\"/\" />"));

        using var prefixRequest = new HttpRequestMessage(HttpMethod.Get, "/myadmin/login");
        prefixRequest.Headers.Add(WebsitePrefixMiddleware.TrustedPrefixHeaderName, "/myadmin");
        using var prefixResponse = await http.SendAsync(prefixRequest, cts.Token).ConfigureAwait(false);
        var prefixHtml = await prefixResponse.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
        Assert.That(prefixResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(prefixHtml, Does.Contain("<base href=\"/myadmin/\" />"));

        await cts.CancelAsync().ConfigureAwait(false);
        Assert.That(await run.ConfigureAwait(false), Is.Zero);
    }

    private sealed class TestAdminPanelHostExtensions(
        string listenUrl,
        Action<IServiceCollection> configureOverrides,
        Action onGameServerStart)
        : AdminPanelHostExtensions(listenUrl, configureOverrides: configureOverrides), ILogEventSink
    {
        public IHost? BuiltHost { get; private set; }

        public List<string> Logs { get; } = [];

        public void Emit(LogEvent logEvent) => this.Logs.Add($"{logEvent.Level}: {logEvent.RenderMessage()} {logEvent.Exception}");

        public override void AddLogTargets(LoggerConfiguration configuration) => configuration.WriteTo.Sink(this);

        public override IGameContent GetContent(string season, IConfiguration configuration) => new PlayableContent();

        public override void AddPlugIns(PlugInManager plugInManager)
        {
        }

        public override void AddServicesBeforeContainers(IServiceCollection services, IConfiguration configuration, RealmProfile realm, StartupOptions options)
        {
            base.AddServicesBeforeContainers(services, configuration, realm, options);
            services.AddSingleton<IReadOnlyCollection<IDataInitializationPlugIn>>(x =>
            {
                var provider = x.GetRequiredService<IPersistenceContextProvider>();
                var content = x.GetRequiredService<IGameContent>();
                var loggerFactory = x.GetRequiredService<ILoggerFactory>();
                var plugIns = x.GetRequiredService<PlugInManager>();
                var season = x.GetRequiredService<RealmProfile>().Season;
                return
                [
                    new TestSeasonSixInitialization(provider, content, loggerFactory) { Realm = season, PlugIns = plugIns },
                    new TestClassicInitialization(provider, content, loggerFactory) { PlugIns = plugIns },
                ];
            });
            services.AddSingleton<IGameServerFactory>(new FailingGameServerFactory(onGameServerStart));
        }

        public override async Task OnDatabaseReadyAsync(IServiceProvider services, CancellationToken cancellationToken)
        {
            using var ctx = services.GetRequiredService<IPersistenceContextProvider>().CreateNewConfigurationContext();
            foreach (var cs in await ctx.GetAsync<ConnectServerDefinition>(cancellationToken).ConfigureAwait(false))
            {
                cs.ClientListenerPort = AllocateFreePort();
            }

            foreach (var chat in await ctx.GetAsync<ChatServerDefinition>(cancellationToken).ConfigureAwait(false))
            {
                foreach (var ep in chat.Endpoints)
                {
                    ep.NetworkPort = AllocateFreePort();
                }
            }

            foreach (var gs in await ctx.GetAsync<GameServerDefinition>(cancellationToken).ConfigureAwait(false))
            {
                foreach (var ep in gs.Endpoints)
                {
                    ep.NetworkPort = AllocateFreePort();
                }
            }

            await ctx.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        public override void ConfigureHost(IHost host)
        {
            this.BuiltHost = host;
            base.ConfigureHost(host);
        }

        private static int AllocateFreePort()
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
    }

    private sealed class FailingGameServerFactory(Action onStart) : IGameServerFactory
    {
        public IGameServer Create(GameServerDefinition definition) => new ThrowingGameServer(definition.ServerID, definition.Description, onStart);
    }

    private sealed class ThrowingGameServer(byte id, string description, Action onStart) : IGameServer
    {
#pragma warning disable CS0067 // Event is required by INotifyPropertyChanged but never raised in this test double.
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
#pragma warning restore CS0067

        public int Id => id;

        public Guid ConfigurationId => Guid.Empty;

        public string Description => description;

        public ServerType Type => ServerType.GameServer;

        public ServerState ServerState => ServerState.Stopped;

        public int MaximumConnections => 10;

        public int CurrentConnections => 0;

        public ValueTask StartAsync()
        {
            onStart();
            return ValueTask.CompletedTask;
        }

        public ValueTask ShutdownAsync() => ValueTask.CompletedTask;

        public Task StartAsync(CancellationToken cancellationToken) => this.StartAsync().AsTask();

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public ValueTask SendGlobalMessageAsync(string message, MessageType messageType) => ValueTask.CompletedTask;

        public ValueTask PlayerAlreadyLoggedInAsync(byte serverId, string loginName) => ValueTask.CompletedTask;

        public ValueTask GuildChatMessageAsync(uint guildId, string sender, string message) => ValueTask.CompletedTask;

        public ValueTask AllianceChatMessageAsync(uint guildId, string sender, string message) => ValueTask.CompletedTask;

        public ValueTask WorldChatMessageAsync(string sender, string message) => ValueTask.CompletedTask;

        public ValueTask<bool> DisconnectPlayerAsync(string playerName) => ValueTask.FromResult(false);

        public ValueTask<bool> DisconnectAccountAsync(string accountName) => ValueTask.FromResult(false);

        public ValueTask<bool> BanPlayerAsync(string playerName) => ValueTask.FromResult(false);

        public ValueTask AssignGuildToPlayerAsync(string characterName, GuildMemberStatus guildStatus) => ValueTask.CompletedTask;

        public ValueTask GuildPlayerKickedAsync(string playerName) => ValueTask.CompletedTask;

        public ValueTask GuildDeletedAsync(uint guildId) => ValueTask.CompletedTask;

        public ValueTask AllianceCreatedAsync(uint masterGuildId, uint memberGuildId) => ValueTask.CompletedTask;

        public ValueTask AllianceDisbandedAsync(uint masterGuildId, uint memberGuildId) => ValueTask.CompletedTask;

        public ValueTask GuildHostilityChangedAsync(uint guildIdA, IReadOnlyList<uint> allianceGuildIdsA, uint guildIdB, IReadOnlyList<uint> allianceGuildIdsB, bool created) => ValueTask.CompletedTask;

        public ValueTask LetterReceivedAsync(LetterHeader letter) => ValueTask.CompletedTask;

        public ValueTask FriendRequestAsync(string requester, string receiver) => ValueTask.CompletedTask;

        public ValueTask FriendOnlineStateChangedAsync(string player, string friend, int serverId) => ValueTask.CompletedTask;

        public ValueTask ChatRoomCreatedAsync(ChatServerAuthenticationInfo playerAuthenticationInfo, string friendName) => ValueTask.CompletedTask;

        public ValueTask InitializeMessengerAsync(MessengerInitializationData initializationData) => ValueTask.CompletedTask;
    }

    private sealed class RecordingAuditRepository : IAdminAuditRepository
    {
        public ValueTask<AdminAuditEntry?> GetAsync(Guid id, CancellationToken cancellationToken) => ValueTask.FromResult<AdminAuditEntry?>(null);

        public ValueTask AddAsync(AdminAuditEntry entry, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask CompleteAsync(Guid id, string status, string? resultJson, string? errorMessage, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask<(IReadOnlyList<AdminAuditEntry> Items, int Total)> ReadAsync(int offset, int limit, CancellationToken cancellationToken)
            => ValueTask.FromResult<(IReadOnlyList<AdminAuditEntry>, int)>(([], 0));
    }

    private sealed class TestSeasonSixInitialization(IPersistenceContextProvider provider, IGameContent content, ILoggerFactory loggerFactory)
        : SeasonSixDataInitialization(provider, content, loggerFactory)
    {
        protected override IReadOnlyList<GameClientProfile> Clients => [.. base.Clients.Select(x => x with { SerialHash = TestContent.SerialHash })];
    }

    private sealed class TestClassicInitialization(IPersistenceContextProvider provider, IGameContent content, ILoggerFactory loggerFactory)
        : ClassicDataInitialization(provider, content, loggerFactory)
    {
        protected override IReadOnlyList<GameClientProfile> Clients => [.. base.Clients.Select(x => x with { SerialHash = TestContent.SerialHash })];
    }
}
