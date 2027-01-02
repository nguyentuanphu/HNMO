// <copyright file="BrowserHostAccountSetupTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.AdminAuth;

using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using Bunit;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Security.Core;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.DataProtection;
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
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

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
                    disclaimerVersion = HostAgreement.Version,
                    language = "en",
                    brandName = "<script>alert(1)</script>",
                });
                var badBrandResp = await client.SendAsync(badBrandReq);
                Assert.That(badBrandResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            }

            // Default server name ("HenryN Mu Online") fails with 400 InvalidServerName and does not create user.
            using (var defaultNameReq = new HttpRequestMessage(HttpMethod.Post, HostSetupEndpoints.BrowserFirstAccountPath))
            {
                defaultNameReq.Headers.Add(HostSetupBrowserGuard.BrowserRequestHeaderName, "1");
                defaultNameReq.Headers.Add("Origin", address.TrimEnd('/'));
                defaultNameReq.Headers.Add("Sec-Fetch-Site", "same-origin");
                defaultNameReq.Content = JsonContent.Create(new
                {
                    name = "admin",
                    email = "host@example.com",
                    password = TestHostPass,
                    confirmation = TestHostPass,
                    disclaimerAccepted = true,
                    disclaimerVersion = HostAgreement.Version,
                    language = "en",
                    serverName = "HenryN Mu Online",
                });
                var defaultNameResp = await client.SendAsync(defaultNameReq);
                Assert.That(defaultNameResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
                var payload = await defaultNameResp.Content.ReadFromJsonAsync<JsonElement>();
                Assert.That(payload.GetProperty("status").GetString(), Is.EqualTo("InvalidServerName"));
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
                    disclaimerVersion = HostAgreement.Version,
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
            var acceptance = HostAgreementLog.Read(save).Single();
            Assert.That((acceptance.Via, acceptance.Language, acceptance.AccountName, acceptance.Version), Is.EqualTo((HostAgreementVia.Offline, "en", "admin", HostAgreement.Version)));
            Assert.That(await File.ReadAllTextAsync(HostAgreementLog.PathIn(save)), Does.Not.Contain(TestHostPass).And.Not.Contain("127.0.0.1"));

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

    /// <summary>
    /// The form and the command line make no account without the tick, with another version than the current one, or when
    /// the acceptance can't be written; then the account and its acceptance come together.
    /// </summary>
    /// <param name="commandLine">Whether the command line's endpoint is asked instead of the form's.</param>
    /// <returns>The test task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task NoAccountWithoutARecordedAcceptanceAsync(bool commandLine)
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-agreement-create-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(save);
        try
        {
            var users = new InMemoryAdminUserRepository();
            await using var app = await StartHostSetupAppAsync(users, new InMemoryApiKeyRepository(), Path.Combine(save, "hnmo-settings.json")).ConfigureAwait(false);
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            var origin = address.TrimEnd('/');
            using var handler = new HttpClientHandler { CookieContainer = new CookieContainer(), AllowAutoRedirect = false };
            using var client = new HttpClient(handler) { BaseAddress = new Uri(address) };
            using (var claim = new HttpRequestMessage(HttpMethod.Post, HostSetupEndpoints.BrowserClaimPath))
            {
                claim.Headers.Add(HostSetupEndpoints.TokenHeaderName, Secret);
                claim.Headers.Add("Origin", origin);
                claim.Headers.Add("Sec-Fetch-Site", "same-origin");
                Assert.That((await client.SendAsync(claim)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
            }

            async Task<(HttpStatusCode Code, string Status, string? Message)> CreateAsync(bool accepted, string? version, string language, string name = "admin")
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, commandLine ? HostSetupEndpoints.FirstAccountPath : HostSetupEndpoints.BrowserFirstAccountPath);
                if (commandLine)
                {
                    request.Headers.Add(HostSetupEndpoints.TokenHeaderName, Secret);
                }
                else
                {
                    request.Headers.Add(HostSetupBrowserGuard.BrowserRequestHeaderName, "1");
                    request.Headers.Add("Origin", origin);
                    request.Headers.Add("Sec-Fetch-Site", "same-origin");
                }

                request.Content = JsonContent.Create(new { name, email = "host@example.com", password = TestHostPass, confirmation = TestHostPass, serverName = "Test MU Server", disclaimerAccepted = accepted, disclaimerVersion = version, language, opened = true });
                using var response = await client.SendAsync(request);
                var json = await response.Content.ReadFromJsonAsync<JsonElement>();
                return (response.StatusCode, json.GetProperty("status").GetString()!, json.TryGetProperty("message", out var message) ? message.GetString() : null);
            }

            Assert.That((await CreateAsync(false, HostAgreement.Version, "vi")).Status, Is.EqualTo("DisclaimerRequired"));
            var old = await CreateAsync(true, "2026-12-10", "vi");
            Assert.That((old.Code, old.Status), Is.EqualTo((HttpStatusCode.BadRequest, "DisclaimerOutdated")));
            Assert.That(old.Message, Does.Contain("tải lại trang"));
            Assert.That((await CreateAsync(true, null, "en")).Message, Does.Contain("Reload this page"));

            Directory.CreateDirectory(HostAgreementLog.PathIn(save));
            var unwritable = await CreateAsync(true, HostAgreement.Version, "en");
            Assert.That((unwritable.Code, unwritable.Status), Is.EqualTo((HttpStatusCode.InternalServerError, "AgreementNotSaved")));
            Assert.That(unwritable.Message, Does.Contain("could not be saved"));
            Assert.That(await users.GetCountAsync(), Is.Zero);
            Directory.Delete(HostAgreementLog.PathIn(save));

            // A name that the account store refuses leaves no evidence at all.
            foreach (var name in new[] { "chủ máy", "my server" })
            {
                Assert.That((await CreateAsync(true, HostAgreement.Version, "vi", name)).Status, Is.EqualTo("InvalidName"));
            }

            Assert.That(File.Exists(HostAgreementLog.PathIn(save)), Is.False);
            Assert.That((await CreateAsync(true, HostAgreement.Version, "vi")).Status, Is.EqualTo("Done"));
            Assert.That(await users.GetCountAsync(), Is.EqualTo(1));
            var acceptance = HostAgreementLog.Read(save).Single();
            Assert.That(
                (acceptance.Via, acceptance.Language, acceptance.TextHash),
                Is.EqualTo((commandLine ? HostAgreementVia.CommandLine : HostAgreementVia.Offline, "vi", HostAgreement.Text("vi").Hash)));
            Assert.That(acceptance.IsOpened, Is.EqualTo(!commandLine), "The command line shows the text, but knows nothing of opening it.");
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
                    disclaimerVersion = HostAgreement.Version,
                    language = "en",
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
        var prevHubEnv = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);

        try
        {
            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example.test");
            using var ctx = BuildComponentContext(new InMemoryAdminUserRepository(), settingsPath);
            var createPage = ctx.Render<CreateHostAccount>();
            Assert.That(createPage.FindAll("#haGoogleBtn"), Has.Count.EqualTo(1));
            Assert.That(createPage.Find("#haGoogleBtn").HasAttribute("disabled"), Is.True, "#haGoogleBtn must start disabled on SSR until JS attaches and DB is confirmed ready.");
            Assert.That(createPage.Find("#haGoogleBtn").TextContent, Does.Contain("Continue with Google"));
            Assert.That(createPage.Find("#haOfflineToggle").TextContent, Does.Contain("No internet? Sign up here"));
            Assert.That(createPage.Find("#haOfflineSection").ClassList, Does.Contain("d-none"));
            Assert.That(createPage.Find("#haOfflineSection").GetAttribute("aria-hidden"), Is.EqualTo("true"));
            Assert.That(createPage.Find("#haPasswordSafeNotice").TextContent, Does.Contain("Keep your password safe: it can't be recovered online."));
            Assert.That(createPage.FindAll("#haForm"), Has.Count.EqualTo(1));
            Assert.That(createPage.FindAll("#haName"), Has.Count.EqualTo(1));
            Assert.That(createPage.FindAll("#haPassword"), Has.Count.EqualTo(1));
            Assert.That(createPage.FindAll("#haConfirm"), Has.Count.EqualTo(1));
            Assert.That(createPage.FindAll("#haDisclaimerBox"), Has.Count.EqualTo(1));
            Assert.That(createPage.FindAll("#haOptionalDetails"), Is.Empty);
            Assert.That(createPage.FindAll("#haEmail"), Is.Empty);
            Assert.That(createPage.FindAll("#haHostName"), Is.Empty);
            Assert.That(createPage.FindAll("#haHostContact"), Is.Empty);
            Assert.That(createPage.FindAll("#haHeardFrom"), Is.Empty);
            Assert.That(createPage.FindAll("#cfgSetupGameAddress"), Is.Empty);
            Assert.That(createPage.FindAll("#haBrandName"), Is.Empty);

            var layout = ctx.Render<HNMO.Web.AdminPanel.Components.Layout.LoginLayout>(p => p
                .Add(l => l.Body, (RenderFragment)(builder =>
                {
                    builder.OpenComponent<CreateHostAccount>(0);
                    builder.CloseComponent();
                })));
            Assert.That(layout.FindAll("#hnmo-dev-credit"), Has.Count.EqualTo(1));

            var loginPage = ctx.Render<Login>();
            Assert.That(loginPage.Markup, Does.Contain("href=\"create-host-account\""));
            Assert.That(loginPage.Markup, Does.Not.Contain("/control"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, prevHubEnv);
            TryDelete(root);
        }
    }

    /// <summary>Owner 13:16 rule: minimal offline POST without e-mail or wizard fields creates the first Administrator cleanly.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task MinimalBrowserFirstAccountWithoutEmailSucceedsAndRedirectsToFinishSetupAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-l3-minimal-local-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(save);
        var settingsPath = Path.Combine(save, "hnmo-settings.json");

        var users = new InMemoryAdminUserRepository();
        var apiKeys = new InMemoryApiKeyRepository();
        await using var app = await StartHostSetupAppAsync(users, apiKeys, settingsPath).ConfigureAwait(false);
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            var origin = address.TrimEnd('/');
            var cookies = new CookieContainer();
            using var handler = new HttpClientHandler { CookieContainer = cookies, UseCookies = true, AllowAutoRedirect = false };
            using var client = new HttpClient(handler) { BaseAddress = new Uri(address) };

            using (var claim = new HttpRequestMessage(HttpMethod.Post, HostSetupEndpoints.BrowserClaimPath))
            {
                claim.Headers.Add(HostSetupEndpoints.TokenHeaderName, Secret);
                claim.Headers.Add("Origin", origin);
                claim.Headers.Add("Sec-Fetch-Site", "same-origin");
                Assert.That((await client.SendAsync(claim)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
            }

            using (var createReq = new HttpRequestMessage(HttpMethod.Post, HostSetupEndpoints.BrowserFirstAccountPath))
            {
                createReq.Headers.Add(HostSetupBrowserGuard.BrowserRequestHeaderName, "1");
                createReq.Headers.Add("Origin", origin);
                createReq.Headers.Add("Sec-Fetch-Site", "same-origin");
                createReq.Content = JsonContent.Create(new
                {
                    name = "admin",
                    serverName = "Test MU Server",
                    password = TestHostPass,
                    confirmation = TestHostPass,
                    disclaimerAccepted = true,
                    disclaimerVersion = HostAgreement.Version,
                    language = "en",
                });
                var createResp = await client.SendAsync(createReq);
                Assert.That(createResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                var doc = await createResp.Content.ReadFromJsonAsync<JsonElement>();
                Assert.That(doc.GetProperty("redirectUrl").GetString(), Is.EqualTo("/finish-setup"));
            }

            var createdAdmin = await users.GetByNormalizedLoginNameAsync("ADMIN");
            Assert.That(createdAdmin, Is.Not.Null);
            Assert.That(createdAdmin!.Email, Is.Null);
            Assert.That(File.Exists(Path.Combine(save, HostAccountReadyMarker.FileName)), Is.True);
        }
        finally
        {
            TryDelete(root);
        }
    }

    /// <summary>L3: verifies Google-first UI copy in EN/VI, offline query expansion, and clear Hub refusal messages.</summary>
    [Test]
    public void CreateHostAccountRendersGoogleFirstCopyAndLocalizedRefusalsInEnAndVi()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-l3-ui-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(save);
        var settingsPath = Path.Combine(save, "hnmo-settings.json");
        var previousUi = CultureInfo.CurrentUICulture;
        var prevHubEnv = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);

        try
        {
            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example.test");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            using (var viCtx = BuildComponentContext(new InMemoryAdminUserRepository(), settingsPath))
            {
                viCtx.Services.GetRequiredService<NavigationManager>()
                    .NavigateTo("http://127.0.0.1:8095/create-host-account?error=google-machine-owned");
                var viCut = viCtx.Render<CreateHostAccount>();
                Assert.That(viCut.Find("#haGoogleBtn").TextContent, Does.Contain("Tiếp tục với Google"));
                var agreement = HostAgreement.Text("vi");
                Assert.That(viCut.FindAll("#haDisclaimerBox li").Select(li => li.TextContent), Is.EqualTo(agreement.Points));
                Assert.That(viCut.Find("label[for=haDisclaimerCheck]").TextContent.Trim(), Is.EqualTo(agreement.AcceptSentence));
                Assert.That(viCut.FindAll("input[type=checkbox]"), Has.Count.EqualTo(1), "One tick for both ways.");
                Assert.That(viCut.Find("#haAgreementHint").TextContent, Does.StartWith("Hãy bấm vào tiêu đề"));
                Assert.That(viCut.Find("#haDisclaimerBox summary").TextContent, Does.Contain(agreement.Heading).And.Contain("Bấm để đọc"));
                Assert.That(viCut.Find("#haDisclaimerBox details").HasAttribute("open"), Is.False);
                Assert.That(viCut.FindAll("#haOfflineSection #haPasswordSafeNotice"), Has.Count.EqualTo(1), "The warning belongs to the folded offline part.");
                Assert.That(viCut.Markup.IndexOf("id=\"haDisclaimerCheck\"", StringComparison.Ordinal), Is.LessThan(viCut.Markup.IndexOf("id=\"haGoogleBtn\"", StringComparison.Ordinal)));
                Assert.That(viCut.Find("#haSubmit").TextContent.Trim(), Is.EqualTo("Đồng ý và tạo tài khoản"));
                Assert.That(viCut.Find("#hostAccountCard").GetAttribute("data-disclaimer-language"), Is.EqualTo("vi"));
                Assert.That(viCut.Find("#language-vi").GetAttribute("aria-pressed"), Is.EqualTo("true"));
                viCut.Find("#language-en").Click();
                Assert.That(
                    viCtx.Services.GetRequiredService<NavigationManager>().Uri,
                    Does.EndWith("Culture/Set?culture=en&redirectUri=%2Fcreate-host-account%3Ferror%3Dgoogle-machine-owned"),
                    "The shared switch keeps the message of the page.");
                Assert.That(viCut.Find("#haOfflineToggle").TextContent, Does.Contain("Không có mạng? Đăng ký tại đây"));
                Assert.That(viCut.Find("#haOfflineSection").ClassList, Does.Contain("d-none"));
                Assert.That(viCut.Find("#haPasswordSafeNotice").TextContent, Does.Contain("Hãy giữ kỹ mật khẩu: bạn không thể khôi phục mật khẩu trực tuyến."));
                var viMsg = viCut.Find("#haStatusMsg").TextContent;
                Assert.That(viMsg, Does.Contain("Máy này đã được liên kết với một tài khoản HNMO Hub khác"));
                Assert.That(viMsg, Does.Not.Contain("google-machine-owned"));
            }

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            using (var enCtx = BuildComponentContext(new InMemoryAdminUserRepository(), settingsPath))
            {
                enCtx.Services.GetRequiredService<NavigationManager>()
                    .NavigateTo("http://127.0.0.1:8095/create-host-account?error=account-disabled&offline=1");
                var enCut = enCtx.Render<CreateHostAccount>();
                Assert.That(enCut.Find("#haOfflineSection").ClassList, Does.Not.Contain("d-none"));
                Assert.That(enCut.Find("#haOfflineSection").GetAttribute("aria-hidden"), Is.EqualTo("false"));
                var enMsg = enCut.Find("#haStatusMsg").TextContent;
                Assert.That(enMsg, Does.Contain("This HNMO Hub / Google account is disabled"));
                Assert.That(enMsg, Does.Not.Contain("account-disabled"));
            }

            using (var unavailableCtx = BuildComponentContext(new InMemoryAdminUserRepository(), settingsPath))
            {
                unavailableCtx.Services.GetRequiredService<NavigationManager>()
                    .NavigateTo("http://127.0.0.1:8095/create-host-account?error=google-unavailable");
                var cut = unavailableCtx.Render<CreateHostAccount>();
                Assert.That(cut.Find("#hostAccountCard").GetAttribute("data-disclaimer-version"), Is.EqualTo(HostSettings.CurrentHostDisclaimerVersion));
                Assert.That(cut.Find("#haOfflineSection").ClassList, Does.Not.Contain("d-none"));
                Assert.That(cut.Find("#haOfflineSection").GetAttribute("aria-hidden"), Is.EqualTo("false"));
                Assert.That(cut.Find("#haStatusMsg").TextContent, Does.Contain("offline sign-up"));
            }

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            using (var unavailableViCtx = BuildComponentContext(new InMemoryAdminUserRepository(), settingsPath))
            {
                unavailableViCtx.Services.GetRequiredService<NavigationManager>()
                    .NavigateTo("http://127.0.0.1:8095/create-host-account?error=google-unavailable");
                var viCut = unavailableViCtx.Render<CreateHostAccount>();
                Assert.That(viCut.Find("#haOfflineSection").ClassList, Does.Not.Contain("d-none"));
                Assert.That(viCut.Find("#haOfflineSection").GetAttribute("aria-hidden"), Is.EqualTo("false"));
                Assert.That(viCut.Find("#haStatusMsg").TextContent, Does.Contain("đăng ký ngoại tuyến"));
            }

            var repoRoot = new DirectoryInfo(AppContext.BaseDirectory);
            while (repoRoot is not null && !File.Exists(Path.Combine(repoRoot.FullName, "server", "src", "Web", "AdminPanel", "Scripts", "createHostAccount.ts")))
            {
                repoRoot = repoRoot.Parent;
            }

            Assert.That(repoRoot, Is.Not.Null);
            var razorText = File.ReadAllText(Path.Combine(repoRoot!.FullName, "server", "src", "Web", "AdminPanel", "Pages", "CreateHostAccount.razor"));
            var tsText = File.ReadAllText(Path.Combine(repoRoot.FullName, "server", "src", "Web", "AdminPanel", "Scripts", "createHostAccount.ts"));
            var jsText = File.ReadAllText(Path.Combine(repoRoot.FullName, "server", "src", "Web", "AdminPanel", "wwwroot", "js", "createHostAccount.js"));
            Assert.That(tsText, Does.Not.Contain("2026-12-10"));
            Assert.That(jsText, Does.Not.Contain("2026-12-10"));
            Assert.That(tsText, Does.Not.Contain(HostAgreement.Version), "The version comes from the page that shows the text.");
            Assert.That(jsText, Does.Not.Contain(HostAgreement.Version), "The version comes from the page that shows the text.");

            // Main 14:06 / AN 14:15 / Main 17:42: untrusted-browser card guidance matches EN/VI wording (HNMO window + --create-admin fallback), and zero raw HTTP 4xx/5xx text leaks to users.
            const string expectedEnRefused = "Open this page from the HNMO window (or press O in the HNMO console window, or the HNMO icon next to the clock → Open admin panel). Running without the HNMO window? On Windows run app\\web\\HNMO.exe --create-admin (on Linux/macOS run ./start-hnmo.sh --create-admin) with --server-name, --email, and --language.";
            const string expectedViRefused = "Hãy mở trang này từ cửa sổ HNMO (hoặc nhấn phím O trong cửa sổ console HNMO, hoặc biểu tượng HNMO cạnh đồng hồ → Mở trang quản trị). Nếu chạy không có cửa sổ HNMO: trên Windows chạy app\\web\\HNMO.exe --create-admin (trên Linux/macOS chạy ./start-hnmo.sh --create-admin) kèm --server-name, --email và --language.";

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            using (var enRefusedCtx = BuildComponentContext(new InMemoryAdminUserRepository(), settingsPath))
            {
                var enRefused = enRefusedCtx.Render<CreateHostAccount>();
                Assert.That(enRefused.Find("#haRefusedBox").TextContent, Does.Contain(expectedEnRefused));
                Assert.That(enRefused.Find("#haRefusedBox").ClassList, Does.Contain("d-none"));
            }

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            using (var viRefusedCtx = BuildComponentContext(new InMemoryAdminUserRepository(), settingsPath))
            {
                var viRefused = viRefusedCtx.Render<CreateHostAccount>();
                Assert.That(viRefused.Find("#haRefusedBox").TextContent, Does.Contain(expectedViRefused));
            }

            Assert.That(tsText, Does.Contain(expectedEnRefused.Replace("\\", "\\\\", StringComparison.Ordinal)));
            Assert.That(tsText, Does.Contain(expectedViRefused.Replace("\\", "\\\\", StringComparison.Ordinal)));
            Assert.That(jsText, Does.Contain(expectedEnRefused.Replace("\\", "\\\\", StringComparison.Ordinal)));
            Assert.That(jsText, Does.Contain(expectedViRefused.Replace("\\", "\\\\", StringComparison.Ordinal)));

            var rawHttpPattern = new System.Text.RegularExpressions.Regex(@"HTTP\s+(?:[45]\d\d|\$\{)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            Assert.That(rawHttpPattern.IsMatch(razorText), Is.False, "CreateHostAccount.razor must not contain raw HTTP 4xx/5xx user text.");
            Assert.That(rawHttpPattern.IsMatch(tsText), Is.False, "createHostAccount.ts must not contain raw HTTP 4xx/5xx user text.");
            Assert.That(rawHttpPattern.IsMatch(jsText), Is.False, "createHostAccount.js must not contain raw HTTP 4xx/5xx user text.");
            Assert.That(tsText, Does.Contain("function showRefused()"));
            Assert.That(tsText, Does.Contain("hideEl('haStatusMsg', true);"));
            Assert.That(tsText, Does.Contain("hideEl('haWaitBox', true);"));
            Assert.That(tsText, Does.Contain("hideEl('haGoogleSection', true);"));
            Assert.That(tsText, Does.Contain("hideEl('haOfflineSection', true);"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, prevHubEnv);
            CultureInfo.CurrentUICulture = previousUi;
            TryDelete(root);
        }
    }

    /// <summary>
    /// Verifies honest EN/VI verification error text (never blaming the network), strict reason allow-listing,
    /// and <c>HNMO_DEVELOPER_HUB=off</c> UX (hides Google button, opens offline form, shows turned-off notice).
    /// </summary>
    [Test]
    public void CreateHostAccountShowsHonestVerifyErrorAndHandlesHubDisabled()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-l3-verify-off-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(save);
        var settingsPath = Path.Combine(save, "hnmo-settings.json");
        var previousUi = CultureInfo.CurrentUICulture;
        var prevHubEnv = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);

        try
        {
            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example.test");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            using (var enCtx = BuildComponentContext(new InMemoryAdminUserRepository(), settingsPath))
            {
                enCtx.Services.GetRequiredService<NavigationManager>()
                    .NavigateTo("http://127.0.0.1:8095/create-host-account?error=google-verify-failed&reason=nonce");
                var cut = enCtx.Render<CreateHostAccount>();
                var msg = cut.Find("#haStatusMsg").TextContent;
                Assert.That(msg, Does.Contain("could not be verified"));
                Assert.That(msg, Does.Contain("(code: nonce)"));
                Assert.That(msg, Does.Not.Contain("Could not reach"));
                Assert.That(cut.Find("#haOfflineSection").ClassList, Does.Not.Contain("d-none"));
                Assert.That(cut.Find("#haOfflineSection").GetAttribute("aria-hidden"), Is.EqualTo("false"));
            }

            using (var badReasonCtx = BuildComponentContext(new InMemoryAdminUserRepository(), settingsPath))
            {
                badReasonCtx.Services.GetRequiredService<NavigationManager>()
                    .NavigateTo("http://127.0.0.1:8095/create-host-account?error=google-verify-failed&reason=evil-raw-value");
                var cut = badReasonCtx.Render<CreateHostAccount>();
                var msg = cut.Find("#haStatusMsg").TextContent;
                Assert.That(msg, Does.Contain("(code: claims)"));
                Assert.That(msg, Does.Not.Contain("evil-raw-value"));
            }

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            using (var viCtx = BuildComponentContext(new InMemoryAdminUserRepository(), settingsPath))
            {
                viCtx.Services.GetRequiredService<NavigationManager>()
                    .NavigateTo("http://127.0.0.1:8095/create-host-account?error=google-verify-failed&reason=nonce");
                var cut = viCtx.Render<CreateHostAccount>();
                var msg = cut.Find("#haStatusMsg").TextContent;
                Assert.That(msg, Does.Contain("Không thể xác minh đăng nhập Google"));
                Assert.That(msg, Does.Contain("(mã: nonce)"));
                Assert.That(msg, Does.Not.Contain("Không thể kết nối"));
                Assert.That(cut.Find("#haOfflineSection").ClassList, Does.Not.Contain("d-none"));
            }

            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            using (var offEnCtx = BuildComponentContext(new InMemoryAdminUserRepository(), settingsPath))
            {
                var cut = offEnCtx.Render<CreateHostAccount>();
                Assert.That(cut.FindAll("#haGoogleBtn"), Is.Empty);
                Assert.That(cut.Find("#haGoogleDisabledNotice").TextContent, Does.Contain("Google sign-in is turned off on this computer."));
                Assert.That(cut.FindAll("#haDisclaimerBox"), Has.Count.EqualTo(1));
                Assert.That(cut.FindAll("#haDisclaimerCheck"), Has.Count.EqualTo(1));
                Assert.That(cut.Find("#haOfflineSection").ClassList, Does.Not.Contain("d-none"));
                Assert.That(cut.Find("#haOfflineSection").GetAttribute("aria-hidden"), Is.EqualTo("false"));
            }

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            using (var offViCtx = BuildComponentContext(new InMemoryAdminUserRepository(), settingsPath))
            {
                offViCtx.ComponentFactories.Clear();
                var cut = offViCtx.Render<CreateHostAccount>();
                Assert.That(cut.FindAll("#haGoogleBtn"), Is.Empty);
                Assert.That(cut.Find("#haGoogleDisabledNotice").TextContent, Does.Contain("Đăng nhập Google đang tắt trên máy tính này."));
                Assert.That(cut.FindAll("#haDisclaimerCheck"), Has.Count.EqualTo(1));
                Assert.That(cut.Find("#haOfflineSection").ClassList, Does.Not.Contain("d-none"));
                Assert.That(cut.Find("#page-help .page-help__label").TextContent, Is.EqualTo("Trợ giúp"));
                Assert.That(cut.Find("#page-help .page-help__text").TextContent, Does.Contain("Tạo tài khoản quản trị viên đầu tiên"));
            }

            // One checkbox for Google and offline, without a native required that would block the inline EN/VI prompt.
            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example.test");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            using (var dualCtx = BuildComponentContext(new InMemoryAdminUserRepository(), settingsPath))
            {
                dualCtx.ComponentFactories.Clear();
                var cut = dualCtx.Render<CreateHostAccount>();
                Assert.That(cut.FindAll("#haDisclaimerCheck"), Has.Count.EqualTo(1));
                Assert.That(cut.Find("#haDisclaimerCheck").HasAttribute("required"), Is.False);
                Assert.That(cut.Find("#page-help .page-help__label").TextContent, Is.EqualTo("Help"));
                Assert.That(cut.Find("#page-help .page-help__text").TextContent, Does.Contain("Create the first administrator account"));
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, prevHubEnv);
            CultureInfo.CurrentUICulture = previousUi;
            TryDelete(root);
        }
    }

    /// <summary>
    /// L3: verifies Hub-relay Google first-host start guards (<c>403</c>/<c>409</c>), <c>account-disabled</c>/<c>machine-owned</c>/outage
    /// refusals, and successful passwordless first-host creation (pinned <c>HostAdminUserId</c>, the server's own <c>accountToken</c> kept,
    /// <c>host-account-ready.json</c> + <c>api-key.txt</c>, redirect to <c>/finish-setup</c>, and passwordless unlink guard).
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task GoogleFirstHostRelayEnforcesGuardsMapsRefusalsAndCreatesPasswordlessHostAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-l3-google-first-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(save);
        var settingsPath = Path.Combine(save, "hnmo-settings.json");

        var prevHubEnv = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        var prevStateFile = DeveloperHub.StateFile;
        var prevMachine = DeveloperHub.MachineId;
        var prevLegacyMachine = DeveloperHub.LegacyMachineId;
        var prevFolder = DeveloperHub.FolderCode;

        var fakeHub = new FakeFirstHostHubHandler();
        var users = new InMemoryAdminUserRepository();
        var ext = new InMemoryAdminUserExternalLoginRepository(users);
        var apiKeys = new InMemoryApiKeyRepository();
        var audits = new InMemoryAdminAuditRepository();

        try
        {
            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example.test");
            DeveloperHub.StateFile = Path.Combine(save, HubFolderLimits.StateFileName);
            DeveloperHub.MachineId = HostMachineIdentity.MachineId;
            DeveloperHub.LegacyMachineId = HostMachineIdentity.LegacyMachineId;
            DeveloperHub.FolderCode = FolderIdentity.CodeForSaveDirectory(save);
            DeveloperHub.ResetMemoryState();

            await using var app = await StartHostSetupAppAsync(users, apiKeys, settingsPath, ext, audits, fakeHub).ConfigureAwait(false);
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            var origin = address.TrimEnd('/');
            var cookies = new CookieContainer();
            using var handler = new HttpClientHandler { CookieContainer = cookies, UseCookies = true, AllowAutoRedirect = false };
            using var client = new HttpClient(handler) { BaseAddress = new Uri(address) };

            // 1. Unauthenticated start fails closed (403, 0 Hub calls).
            using (var noTokenResp = await client.PostAsJsonAsync(AdminAuthenticationDefaults.GoogleFirstHostStartEndpointPath, new { disclaimerAccepted = true, disclaimerVersion = HostAgreement.Version, language = "en" }))
            {
                Assert.That(noTokenResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
                Assert.That(fakeHub.StartCalls, Is.EqualTo(0));
            }

            // Claim valid host cookie.
            using (var claim = new HttpRequestMessage(HttpMethod.Post, HostSetupEndpoints.BrowserClaimPath))
            {
                claim.Headers.Add(HostSetupEndpoints.TokenHeaderName, Secret);
                claim.Headers.Add("Origin", origin);
                claim.Headers.Add("Sec-Fetch-Site", "same-origin");
                Assert.That((await client.SendAsync(claim)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
            }

            // Missing X-HNMO-Host-Request CSRF header fails closed (403).
            using (var noCsrf = await client.PostAsJsonAsync(AdminAuthenticationDefaults.GoogleFirstHostStartEndpointPath, new { disclaimerAccepted = true, disclaimerVersion = HostAgreement.Version, language = "en" }))
            {
                Assert.That(noCsrf.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
                Assert.That(fakeHub.StartCalls, Is.EqualTo(0));
            }

            // Helper to start Google first-host setup with valid host cookie + CSRF header.
            async Task<HttpResponseMessage> StartAsync(object body)
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, AdminAuthenticationDefaults.GoogleFirstHostStartEndpointPath);
                req.Headers.Add(HostSetupBrowserGuard.BrowserRequestHeaderName, "1");
                req.Headers.Add("Origin", origin);
                req.Headers.Add("Sec-Fetch-Site", "same-origin");
                req.Content = JsonContent.Create(body);
                return await client.SendAsync(req);
            }

            // The box not ticked, or the page of an older version still open: nothing starts.
            foreach (var (body, expected) in new (object Body, string Status)[]
                     {
                         (new { serverName = "Test MU Server", disclaimerAccepted = false, disclaimerVersion = HostAgreement.Version, language = "en" }, "DisclaimerRequired"),
                         (new { serverName = "Test MU Server", disclaimerAccepted = true, disclaimerVersion = "2026-12-10", language = "en" }, "DisclaimerOutdated"),
                     })
            {
                using var refused = await StartAsync(body);
                Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
                Assert.That((await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString(), Is.EqualTo(expected));
            }

            Assert.That(fakeHub.StartCalls, Is.EqualTo(0));

            // 2. account-disabled refusal from /api/admin-auth/exchange redirects with clear code and creates 0 users.
            fakeHub.ExchangeError = "account-disabled";
            using (var startRes = await StartAsync(new { serverName = "Test MU Server", disclaimerAccepted = true, disclaimerVersion = HostAgreement.Version, language = "en" }))
            {
                Assert.That(startRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                var startDoc = await startRes.Content.ReadFromJsonAsync<JsonElement>();
                var state = ParseQueryValue(startDoc.GetProperty("redirectUrl").GetString()!, "state");
                using var cbRes = await client.GetAsync($"{AdminAuthenticationDefaults.GoogleCallbackEndpointPath}?code=c1&state={Uri.EscapeDataString(state)}");
                Assert.That(cbRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
                Assert.That(cbRes.Headers.Location?.ToString(), Is.EqualTo("/create-host-account?error=google-hub-account-disabled"));
                Assert.That(cbRes.Headers.Contains("Set-Cookie"), Is.True); // correlation cookie cleared only
                Assert.That(string.Join(";", cbRes.Headers.GetValues("Set-Cookie")), Does.Not.Contain(AdminAuthenticationDefaults.CookieName + "=;").And.Not.Contain(AdminAuthenticationDefaults.CookieName + "=Cf"));
            }

            Assert.That(await users.GetCountAsync(), Is.EqualTo(0));
            Assert.That(File.Exists(Path.Combine(save, HostAccountReadyMarker.FileName)), Is.False);

            // 3. machine-owned refusal from /api/admin-auth/exchange redirects cleanly and creates 0 users.
            fakeHub.ExchangeError = "machine-owned";
            using (var startRes = await StartAsync(new { serverName = "Test MU Server", disclaimerAccepted = true, disclaimerVersion = HostAgreement.Version, language = "vi" }))
            {
                Assert.That(startRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                var startDoc = await startRes.Content.ReadFromJsonAsync<JsonElement>();
                var state = ParseQueryValue(startDoc.GetProperty("redirectUrl").GetString()!, "state");
                using var cbRes = await client.GetAsync($"{AdminAuthenticationDefaults.GoogleCallbackEndpointPath}?code=c2&state={Uri.EscapeDataString(state)}");
                Assert.That(cbRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
                Assert.That(cbRes.Headers.Location?.ToString(), Is.EqualTo("/create-host-account?error=google-machine-owned"));
            }

            Assert.That(await users.GetCountAsync(), Is.EqualTo(0));
            Assert.That(File.Exists(Path.Combine(save, HostAccountReadyMarker.FileName)), Is.False);

            // 4. Hub 503 outage redirects to google-unavailable so UI points host to offline fallback.
            fakeHub.ExchangeError = "outage";
            using (var startRes = await StartAsync(new { serverName = "Test MU Server", disclaimerAccepted = true, disclaimerVersion = HostAgreement.Version, language = "en" }))
            {
                Assert.That(startRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                var startDoc = await startRes.Content.ReadFromJsonAsync<JsonElement>();
                var state = ParseQueryValue(startDoc.GetProperty("redirectUrl").GetString()!, "state");
                using var cbRes = await client.GetAsync($"{AdminAuthenticationDefaults.GoogleCallbackEndpointPath}?code=c3&state={Uri.EscapeDataString(state)}");
                Assert.That(cbRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
                Assert.That(cbRes.Headers.Location?.ToString(), Is.EqualTo("/create-host-account?error=google-unavailable"));
            }

            Assert.That(await users.GetCountAsync(), Is.EqualTo(0));

            // 4b. Nonce mismatch redirects to google-verify-failed&reason=nonce (never blames network!).
            fakeHub.ExchangeError = null;
            fakeHub.EmitLiveNonceAsHash = true;
            fakeHub.OverrideRelayNonce = "wrong-nonce";
            using (var startRes = await StartAsync(new { serverName = "Test MU Server", disclaimerAccepted = true, disclaimerVersion = HostAgreement.Version, language = "en" }))
            {
                Assert.That(startRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                var startDoc = await startRes.Content.ReadFromJsonAsync<JsonElement>();
                var state = ParseQueryValue(startDoc.GetProperty("redirectUrl").GetString()!, "state");
                using var cbRes = await client.GetAsync($"{AdminAuthenticationDefaults.GoogleCallbackEndpointPath}?code=c-nonce&state={Uri.EscapeDataString(state)}");
                Assert.That(cbRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
                Assert.That(cbRes.Headers.Location?.ToString(), Is.EqualTo("/create-host-account?error=google-verify-failed&reason=nonce"));
            }

            Assert.That(await users.GetCountAsync(), Is.EqualTo(0));

            // 4c. The acceptance can't be written (a folder is in the way): no account, and the page says why.
            fakeHub.OverrideRelayNonce = null;
            Directory.CreateDirectory(HostAgreementLog.PathIn(save));
            using (var startRes = await StartAsync(new { serverName = "Test MU Server", disclaimerAccepted = true, disclaimerVersion = HostAgreement.Version, language = "en" }))
            {
                var startDoc = await startRes.Content.ReadFromJsonAsync<JsonElement>();
                var state = ParseQueryValue(startDoc.GetProperty("redirectUrl").GetString()!, "state");
                using var cbRes = await client.GetAsync($"{AdminAuthenticationDefaults.GoogleCallbackEndpointPath}?code=c-log&state={Uri.EscapeDataString(state)}");
                Assert.That(cbRes.Headers.Location?.ToString(), Is.EqualTo("/create-host-account?error=agreement-not-saved"));
            }

            Assert.That(await users.GetCountAsync(), Is.EqualTo(0));
            Directory.Delete(HostAgreementLog.PathIn(save));

            // 5. Success with exact live Hub shape ({ nonce: nonceHash, nonceHash }): passwordless Admin created, HostAdminUserId pinned, the hub sign-in kept on the server only, markers written, /finish-setup redirect.
            fakeHub.ExchangeError = null;
            fakeHub.EmitLiveNonceAsHash = true;
            fakeHub.OverrideRelayNonce = null;
            using (var startRes = await StartAsync(new
            {
                disclaimerAccepted = true,
                disclaimerVersion = HostAgreement.Version,
                heardFrom = "yt",
                brandName = "Google First MU",
                brandAccent = "#d4a64a",
                gameAddress = "play.example.com",
                gameAddressRefreshSeconds = 120,
                language = "en",
                opened = true,
            }))
            {
                Assert.That(startRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                var startDoc = await startRes.Content.ReadFromJsonAsync<JsonElement>();
                var state = ParseQueryValue(startDoc.GetProperty("redirectUrl").GetString()!, "state");
                using var cbRes = await client.GetAsync($"{AdminAuthenticationDefaults.GoogleCallbackEndpointPath}?code=ok&state={Uri.EscapeDataString(state)}");
                Assert.That(cbRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
                Assert.That(cbRes.Headers.Location?.ToString(), Is.EqualTo("/finish-setup"));
                Assert.That(string.Join(";", cbRes.Headers.GetValues("Set-Cookie")), Does.Contain(AdminAuthenticationDefaults.CookieName + "="));
            }

            Assert.That(await users.GetCountAsync(), Is.EqualTo(1));
            var createdUser = (await users.GetAllAsync()).Single();
            Assert.That(createdUser.Roles, Is.EqualTo(AdminRoles.Administrator));
            Assert.That(createdUser.PasswordHash, Is.Empty, "Google first-host user must be passwordless.");
            using (var scope = app.Services.CreateScope())
            {
                var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
                Assert.That(await userManager.HasPasswordAsync(createdUser), Is.False);
            }

            var acceptance = HostAgreementLog.Read(save).Single();
            Assert.That((acceptance.Via, acceptance.Language, acceptance.AccountName), Is.EqualTo((HostAgreementVia.Google, "en", createdUser.LoginName)));
            Assert.That(acceptance.IsOpened, Is.True);

            var linked = await ext.GetByUserIdAsync(createdUser.Id);
            Assert.That(linked, Is.Not.Null);
            Assert.That(linked!.ProviderSubject, Is.EqualTo("sub-first-host"));

            var savedSettings = HostSettingsStore.TryLoad(settingsPath)!;
            Assert.That(savedSettings.HostAdminUserId, Is.EqualTo(createdUser.Id.ToString()));
            Assert.That(savedSettings.Brand.Name, Is.EqualTo("Google First MU"));
            Assert.That(savedSettings.GameAddress, Is.EqualTo("play.example.com"));
            Assert.That(DeveloperHub.ReadState().HeardFrom, Is.EqualTo("yt"));
            Assert.That(DeveloperHub.ReadState().HostAccountToken, Is.EqualTo("hub_acc_token_first"), "Without it a given plan never arrives by itself.");
            Assert.That(DeveloperHub.IsAccountSignInNeeded(DeveloperHub.ReadState()), Is.False);
            Assert.That(DeveloperHub.ReadState().HostAccountLink, Is.Not.Null);

            Assert.That(File.Exists(Path.Combine(save, HostAccountReadyMarker.FileName)), Is.True);
            Assert.That(File.Exists(Path.Combine(save, "setup-complete.json")), Is.False);
            Assert.That((await File.ReadAllTextAsync(Path.Combine(save, HostAccountReadyMarker.WebsiteApiKeyFileName))).Trim(), Is.Not.Empty);

            // 6. Second start attempt fails closed with 409 Conflict (never creates a second host).
            var callsBefore = fakeHub.StartCalls;
            using (var secondRes = await StartAsync(new { disclaimerAccepted = true, disclaimerVersion = HostAgreement.Version, language = "en" }))
            {
                Assert.That(secondRes.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
                Assert.That(fakeHub.StartCalls, Is.EqualTo(callsBefore));
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, prevHubEnv);
            DeveloperHub.StateFile = prevStateFile;
            DeveloperHub.MachineId = prevMachine;
            DeveloperHub.LegacyMachineId = prevLegacyMachine;
            DeveloperHub.FolderCode = prevFolder;
            DeveloperHub.ResetMemoryState();
            TryDelete(root);
        }
    }

    /// <summary>L3: verifies <c>POST /auth/google/first-host/start</c> fails closed (<c>409</c>) when ready marker exists even if DB is empty.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task GoogleFirstHostStartWithReadyMarkerAndEmptyDbFailsClosedAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-l3-ready-empty-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(save);
        var settingsPath = Path.Combine(save, "hnmo-settings.json");
        HostAccountReadyMarker.EnsureWrittenIfMissing(save);

        var fakeHub = new FakeFirstHostHubHandler();
        var users = new InMemoryAdminUserRepository();
        var ext = new InMemoryAdminUserExternalLoginRepository(users);
        var apiKeys = new InMemoryApiKeyRepository();
        var audits = new InMemoryAdminAuditRepository();

        await using var app = await StartHostSetupAppAsync(users, apiKeys, settingsPath, ext, audits, fakeHub).ConfigureAwait(false);
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            var origin = address.TrimEnd('/');
            var cookies = new CookieContainer();
            using var handler = new HttpClientHandler { CookieContainer = cookies, UseCookies = true, AllowAutoRedirect = false };
            using var client = new HttpClient(handler) { BaseAddress = new Uri(address) };

            using (var claim = new HttpRequestMessage(HttpMethod.Post, HostSetupEndpoints.BrowserClaimPath))
            {
                claim.Headers.Add(HostSetupEndpoints.TokenHeaderName, Secret);
                claim.Headers.Add("Origin", origin);
                claim.Headers.Add("Sec-Fetch-Site", "same-origin");
                Assert.That((await client.SendAsync(claim)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
            }

            using (var req = new HttpRequestMessage(HttpMethod.Post, AdminAuthenticationDefaults.GoogleFirstHostStartEndpointPath))
            {
                req.Headers.Add(HostSetupBrowserGuard.BrowserRequestHeaderName, "1");
                req.Headers.Add("Origin", origin);
                req.Headers.Add("Sec-Fetch-Site", "same-origin");
                req.Content = JsonContent.Create(new { disclaimerAccepted = true, disclaimerVersion = HostAgreement.Version, language = "en" });
                var resp = await client.SendAsync(req);
                Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            }

            Assert.That(fakeHub.StartCalls, Is.EqualTo(0));
            Assert.That(await users.GetCountAsync(), Is.EqualTo(0));
        }
        finally
        {
            TryDelete(root);
        }
    }

    /// <summary>
    /// Security review HIGH #1: verifies <see cref="FirstHostAccountService.CreateFirstGoogleWithWebsiteKeyAsync"/>
    /// rolls back the created passwordless Administrator when <c>BindDirectAsync</c> throws or is cancelled,
    /// leaving setup mode active with zero dangling users.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task CreateFirstGoogleRollsBackUserOnBindExceptionAndCancellationAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-l3-rollback-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(save);
        var settingsPath = Path.Combine(save, "hnmo-settings.json");

        try
        {
            var users = new InMemoryAdminUserRepository();
            using var ctx = BuildComponentContext(users, settingsPath);
            var service = ctx.Services.GetRequiredService<FirstHostAccountService>();
            var setupMode = ctx.Services.GetRequiredService<AdminPanelSetupMode>();

            var throwingExt = new Mock<IAdminUserExternalLoginRepository>();
            throwingExt.Setup(r => r.EnsureStorageAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
            throwingExt.Setup(r => r.BindDirectAsync(
                    It.IsAny<Guid>(),
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<Guid?>(),
                    It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("simulated DB failure"));

            var throwResult = await service.CreateFirstGoogleWithWebsiteKeyAsync("owner@example.com", "sub-1", throwingExt.Object, save);
            Assert.That(throwResult.Status, Is.EqualTo(HostAccountStatus.Failed));
            Assert.That(await users.GetCountAsync(), Is.EqualTo(0), "Dangling user must be rolled back when BindDirectAsync throws.");
            Assert.That(await setupMode.IsActiveAsync(), Is.True);

            using var cts = new CancellationTokenSource();
            var cancellingExt = new Mock<IAdminUserExternalLoginRepository>();
            cancellingExt.Setup(r => r.EnsureStorageAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
            cancellingExt.Setup(r => r.BindDirectAsync(
                    It.IsAny<Guid>(),
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<Guid?>(),
                    It.IsAny<CancellationToken>()))
                .Callback(() => cts.Cancel())
                .ThrowsAsync(new OperationCanceledException(cts.Token));

            Assert.ThrowsAsync<OperationCanceledException>(async () =>
                await service.CreateFirstGoogleWithWebsiteKeyAsync("owner@example.com", "sub-2", cancellingExt.Object, save, cts.Token));
            Assert.That(await users.GetCountAsync(), Is.EqualTo(0), "Dangling user must be rolled back with CancellationToken.None even on cancellation.");
            Assert.That(await setupMode.IsActiveAsync(), Is.True);
        }
        finally
        {
            TryDelete(root);
        }
    }

    /// <summary>
    /// Security review MEDIUM #5 &amp; LOW #6: verifies oversized/control-char metadata fails with <c>400</c>,
    /// a ready marker written mid-flow short-circuits before calling Hub exchange, and corrupt <c>hnmo-settings.json</c>
    /// fails closed before creating a passwordless host user.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task GoogleFirstHostRejectsBadMetadataChecksMarkerBeforeExchangeAndFailsClosedOnCorruptSettingsAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-l3-prechecks-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(save);
        var settingsPath = Path.Combine(save, "hnmo-settings.json");

        var prevHubEnv = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        var prevStateFile = DeveloperHub.StateFile;
        var prevMachine = DeveloperHub.MachineId;
        var prevLegacyMachine = DeveloperHub.LegacyMachineId;
        var prevFolder = DeveloperHub.FolderCode;

        var fakeHub = new FakeFirstHostHubHandler();
        var users = new InMemoryAdminUserRepository();
        var ext = new InMemoryAdminUserExternalLoginRepository(users);
        var apiKeys = new InMemoryApiKeyRepository();
        var audits = new InMemoryAdminAuditRepository();

        try
        {
            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example.test");
            DeveloperHub.StateFile = Path.Combine(save, HubFolderLimits.StateFileName);
            DeveloperHub.MachineId = HostMachineIdentity.MachineId;
            DeveloperHub.LegacyMachineId = HostMachineIdentity.LegacyMachineId;
            DeveloperHub.FolderCode = FolderIdentity.CodeForSaveDirectory(save);
            DeveloperHub.ResetMemoryState();

            await using var app = await StartHostSetupAppAsync(users, apiKeys, settingsPath, ext, audits, fakeHub).ConfigureAwait(false);
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            var origin = address.TrimEnd('/');
            var cookies = new CookieContainer();
            using var handler = new HttpClientHandler { CookieContainer = cookies, UseCookies = true, AllowAutoRedirect = false };
            using var client = new HttpClient(handler) { BaseAddress = new Uri(address) };

            using (var claim = new HttpRequestMessage(HttpMethod.Post, HostSetupEndpoints.BrowserClaimPath))
            {
                claim.Headers.Add(HostSetupEndpoints.TokenHeaderName, Secret);
                claim.Headers.Add("Origin", origin);
                claim.Headers.Add("Sec-Fetch-Site", "same-origin");
                Assert.That((await client.SendAsync(claim)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
            }

            async Task<HttpResponseMessage> StartAsync(object body)
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, AdminAuthenticationDefaults.GoogleFirstHostStartEndpointPath);
                req.Headers.Add(HostSetupBrowserGuard.BrowserRequestHeaderName, "1");
                req.Headers.Add("Origin", origin);
                req.Headers.Add("Sec-Fetch-Site", "same-origin");
                req.Content = JsonContent.Create(body);
                return await client.SendAsync(req);
            }

            // LOW #6: reject oversized / control-character fields cleanly before hitting Hub.
            Assert.That((await StartAsync(new { serverName = "Test MU Server", disclaimerAccepted = true, language = "en", disclaimerVersion = new string('v', 65) })).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That((await StartAsync(new { serverName = "Test MU Server", disclaimerAccepted = true, disclaimerVersion = HostAgreement.Version, language = "en", hostName = "bad\nname" })).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That((await StartAsync(new { serverName = "Test MU Server", disclaimerAccepted = true, disclaimerVersion = HostAgreement.Version, language = "en", hostContact = new string('c', 201) })).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(fakeHub.StartCalls, Is.EqualTo(0));

            // Corrupt hnmo-settings.json: callback fails closed BEFORE creating a passwordless user.
            await File.WriteAllTextAsync(settingsPath, "{not-valid-json");
            using (var startRes = await StartAsync(new { serverName = "Test MU Server", disclaimerAccepted = true, disclaimerVersion = HostAgreement.Version, language = "en" }))
            {
                Assert.That(startRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                var doc = await startRes.Content.ReadFromJsonAsync<JsonElement>();
                var state = ParseQueryValue(doc.GetProperty("redirectUrl").GetString()!, "state");
                using var cbRes = await client.GetAsync($"{AdminAuthenticationDefaults.GoogleCallbackEndpointPath}?code=c-corrupt&state={Uri.EscapeDataString(state)}");
                Assert.That(cbRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
                Assert.That(cbRes.Headers.Location?.ToString(), Is.EqualTo("/create-host-account?error=google-unavailable"));
                Assert.That(await users.GetCountAsync(), Is.EqualTo(0), "Corrupt settings must fail closed before creating user.");
            }

            // Restore clean settings; start transaction, then write ready marker mid-flow -> callback skips Hub exchange completely!
            File.Delete(settingsPath);
            using (var startRes = await StartAsync(new { serverName = "Test MU Server", disclaimerAccepted = true, disclaimerVersion = HostAgreement.Version, language = "en" }))
            {
                Assert.That(startRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                var doc = await startRes.Content.ReadFromJsonAsync<JsonElement>();
                var state = ParseQueryValue(doc.GetProperty("redirectUrl").GetString()!, "state");
                HostAccountReadyMarker.EnsureWrittenIfMissing(save);
                var exchangeBefore = fakeHub.ExchangeCalls;
                using var cbRes = await client.GetAsync($"{AdminAuthenticationDefaults.GoogleCallbackEndpointPath}?code=c-late&state={Uri.EscapeDataString(state)}");
                Assert.That(cbRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
                Assert.That(cbRes.Headers.Location?.ToString(), Is.EqualTo("/login"));
                Assert.That(fakeHub.ExchangeCalls, Is.EqualTo(exchangeBefore), "Callback must check host-account-ready.json before calling Hub exchange.");
                Assert.That(await users.GetCountAsync(), Is.EqualTo(0));
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, prevHubEnv);
            DeveloperHub.StateFile = prevStateFile;
            DeveloperHub.MachineId = prevMachine;
            DeveloperHub.LegacyMachineId = prevLegacyMachine;
            DeveloperHub.FolderCode = prevFolder;
            DeveloperHub.ResetMemoryState();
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
        ctx.Services.AddSingleton<HNMO.Web.Shared.Services.ToastService>();
        ctx.Services.AddSingleton<HNMO.Web.Shared.Components.Toast.IToastService>(sp => sp.GetRequiredService<HNMO.Web.Shared.Services.ToastService>());
        ctx.Services.AddScoped<AdminLoginService>();
        ctx.Services.AddSingleton<AdminPrincipalValidator>();
        ctx.Services.AddScoped<AdminAuthenticationStateProvider>();
        return ctx;
    }

    private static async Task<WebApplication> StartHostSetupAppAsync(
        InMemoryAdminUserRepository users,
        InMemoryApiKeyRepository apiKeys,
        string settingsPath,
        InMemoryAdminUserExternalLoginRepository? externalLogins = null,
        InMemoryAdminAuditRepository? audits = null,
        FakeFirstHostHubHandler? fakeHub = null)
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
        builder.Services.AddSingleton<IAdminUserExternalLoginRepository>(externalLogins ?? new InMemoryAdminUserExternalLoginRepository(users));
        builder.Services.AddSingleton<IApiKeyRepository>(apiKeys);
        builder.Services.AddSingleton<IAdminAuditRepository>(audits ?? new InMemoryAdminAuditRepository());
        builder.Services.AddSingleton(Options.Create(new AdminPanelAuthOptions
        {
            Google = new AdminGoogleAuthOptions
            {
                Mode = AdminGoogleSignInMode.HubRelay,
                HubBaseUrlOverride = "https://hub.example.test",
                HubEd25519PublicKeyPem = fakeHub?.AdminAuthPublicKeyPem,
                HubLinkEd25519PublicKeyPem = fakeHub?.HostLinkPublicKeyPem,
                AllowTestOverrides = fakeHub is not null,
                VerifyHostLinkWithTestKey = fakeHub is null
                    ? null
                    : static (payload, sig, kid, machine, legacyMachine, folder, nowUtc, keyPem)
                        => HostLinkVerifier.VerifyWithTestKey(payload, sig, kid, machine, legacyMachine, folder, nowUtc, overridePublicKeyPem: keyPem),
                SaveHostLinkWithTestKey = fakeHub is null ? null : SaveHostLinkWithTestKey,
            },
        }));
        builder.Services.AddSingleton<AdminGoogleAuthStateStore>();
        builder.Services.AddSingleton<SignInTicketService>();
        builder.Services.AddSingleton<TrustedBrowserService>();
        builder.Services.AddSingleton<AdminPrincipalValidator>();
        builder.Services.AddSingleton<ReverseProxyAuthenticationService>();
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
        if (fakeHub is not null)
        {
            builder.Services.AddHttpClient(AdminGoogleAuthService.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => fakeHub);
        }
        else
        {
            builder.Services.AddHttpClient(AdminGoogleAuthService.HttpClientName);
        }

        builder.Services.AddScoped<AdminGoogleAuthService>();

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapAdminPanelAuthEndpoints();
        await app.StartAsync().ConfigureAwait(false);
        return app;
    }

    private static string ParseQueryValue(string url, string key)
    {
        var query = new Uri(url).Query.TrimStart('?');
        foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            if (eq > 0 && string.Equals(Uri.UnescapeDataString(part[..eq]), key, StringComparison.Ordinal))
            {
                return Uri.UnescapeDataString(part[(eq + 1)..]);
            }
        }

        throw new AssertionException($"Missing query key '{key}' in URL '{url}'.");
    }

    private static HostLinkValidationResult SaveHostLinkWithTestKey(AdminGoogleAuthStateStore.PendingHostLinkReceipt receipt)
    {
        var result = new HostLinkValidationResult(HostLinkValidationStatus.Missing, "Not evaluated");
        DeveloperHub.ChangeState(state =>
        {
            result = HostAccountLinkStore.TryCreateLinkStateWithTestKey(
                receipt.PayloadBase64,
                receipt.SignatureBase64,
                receipt.KeyId,
                receipt.MachineId,
                receipt.LegacyMachineId,
                receipt.FolderCode,
                DateTimeOffset.UtcNow,
                state.HostAccountLinkMinRevision,
                state.HostAccountLinkClockHighWaterUtc,
                receipt.OverridePublicKeyPem,
                out var nextLink,
                out var nextMinRev,
                out var nextHighWater);
            if (result.IsValid && nextLink is not null)
            {
                state.HostAccountLink = nextLink;
                if (!string.IsNullOrWhiteSpace(receipt.AccountToken))
                {
                    state.HostAccountToken = receipt.AccountToken.Trim();
                }

                state.HostAccountLinkMinRevision = nextMinRev;
                state.HostAccountLinkClockHighWaterUtc = nextHighWater;
            }
        });
        return result;
    }

    private sealed class FakeFirstHostHubHandler : HttpMessageHandler
    {
        private readonly AsymmetricCipherKeyPair _adminKey;
        private readonly AsymmetricCipherKeyPair _hostLinkKey;
        private readonly string _adminKeyId;
        private readonly string _hostLinkKeyId;
        private string? _lastState;
        private string? _lastNonceHash;
        private string? _lastCallback;
        private string? _lastMachine;
        private string? _lastLegacyMachine;
        private string? _lastFolder;
        private long _rev;

        public FakeFirstHostHubHandler()
        {
            var gen = new Ed25519KeyPairGenerator();
            gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
            this._adminKey = gen.GenerateKeyPair();
            this._hostLinkKey = gen.GenerateKeyPair();
            this.AdminAuthPublicKeyPem = ExportPem(this._adminKey.Public);
            this.HostLinkPublicKeyPem = ExportPem(this._hostLinkKey.Public);
            this._adminKeyId = Ed25519Verifier.ComputeKeyId(System.Text.Encoding.UTF8.GetBytes(this.AdminAuthPublicKeyPem))!;
            this._hostLinkKeyId = Ed25519Verifier.ComputeKeyId(System.Text.Encoding.UTF8.GetBytes(this.HostLinkPublicKeyPem))!;
        }

        public string AdminAuthPublicKeyPem { get; }

        public string HostLinkPublicKeyPem { get; }

        public int StartCalls { get; private set; }

        public int ExchangeCalls { get; private set; }

        public string? ExchangeError { get; set; }

        public bool EmitLiveNonceAsHash { get; set; }

        public string? OverrideRelayNonce { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            var requestOrigin = request.RequestUri!.GetLeftPart(UriPartial.Authority);
            if (path == "/api/admin-auth/start")
            {
                this.StartCalls++;
                using var doc = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                var root = doc.RootElement;
                this._lastState = root.GetProperty("state").GetString();
                this._lastNonceHash = root.GetProperty("nonceHash").GetString();
                this._lastCallback = root.GetProperty("callbackUrl").GetString();
                this._lastMachine = root.GetProperty("machine").GetString();
                this._lastLegacyMachine = root.TryGetProperty("legacyMachine", out var lm) && lm.ValueKind == JsonValueKind.String ? lm.GetString() : null;
                this._lastFolder = root.TryGetProperty("folder", out var fd) && fd.ValueKind == JsonValueKind.String ? fd.GetString() : null;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new { relayStartUrl = $"{requestOrigin}/admin-auth?state={Uri.EscapeDataString(this._lastState ?? string.Empty)}" }),
                };
            }

            if (path == "/api/admin-auth/exchange")
            {
                this.ExchangeCalls++;
                if (this.ExchangeError == "outage")
                {
                    return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                }

                if (this.ExchangeError is { Length: > 0 } err)
                {
                    return new HttpResponseMessage(err == "machine-owned" ? HttpStatusCode.Conflict : HttpStatusCode.Forbidden)
                    {
                        Content = JsonContent.Create(new { error = err }),
                    };
                }

                var now = DateTimeOffset.UtcNow;
                var claims = new JsonObject
                {
                    ["typ"] = "hnmo-admin-oidc-v1",
                    ["purpose"] = "admin",
                    ["iss"] = requestOrigin,
                    ["aud"] = this._lastCallback ?? string.Empty,
                    ["keyId"] = this._adminKeyId,
                    ["jti"] = Guid.NewGuid().ToString("N"),
                    ["iat"] = now.ToUnixTimeSeconds(),
                    ["exp"] = now.ToUnixTimeSeconds() + 300,
                    ["nonceHash"] = this._lastNonceHash ?? string.Empty,
                    ["machine"] = this._lastMachine ?? HostMachineIdentity.MachineId,
                    ["legacyMachine"] = this._lastLegacyMachine,
                    ["folder"] = this._lastFolder,
                    ["provider"] = "google",
                    ["sub"] = "sub-first-host",
                    ["email"] = "owner@example.com",
                    ["emailVerified"] = true,
                };
                if (this.EmitLiveNonceAsHash || this.OverrideRelayNonce is not null)
                {
                    claims["nonce"] = this.OverrideRelayNonce ?? this._lastNonceHash ?? string.Empty;
                }
                var payloadBytes = System.Text.Encoding.UTF8.GetBytes(claims.ToJsonString());
                var prefix = System.Text.Encoding.UTF8.GetBytes("HNMO-ADMIN-AUTH-V1\n");
                var signed = new byte[prefix.Length + payloadBytes.Length];
                prefix.CopyTo(signed, 0);
                payloadBytes.CopyTo(signed, prefix.Length);
                var sig = SignEd25519(signed, (Ed25519PrivateKeyParameters)this._adminKey.Private);

                var hlClaims = new JsonObject
                {
                    ["v"] = 1,
                    ["iss"] = "hnmo-hub",
                    ["authMethod"] = "google-relay",
                    ["purpose"] = "admin",
                    ["accountId"] = "acc_first_host",
                    ["maskedEmail"] = AdminGoogleAuthService.MaskEmail("owner@example.com"),
                    ["authMethods"] = new JsonArray("google"),
                    ["machine"] = this._lastMachine ?? HostMachineIdentity.MachineId,
                    ["legacyMachine"] = this._lastLegacyMachine,
                    ["folder"] = this._lastFolder,
                    ["rev"] = ++this._rev,
                    ["issuedAtUtc"] = now.ToString("O"),
                    ["expiresAtUtc"] = now.AddDays(30).ToString("O"),
                    ["unlimitedSeasons"] = true,
                };
                var hlBytes = System.Text.Encoding.UTF8.GetBytes(hlClaims.ToJsonString());
                var hlPrefix = System.Text.Encoding.UTF8.GetBytes(HostLinkVerifier.DomainPrefix);
                var hlSigned = new byte[hlPrefix.Length + hlBytes.Length];
                hlPrefix.CopyTo(hlSigned, 0);
                hlBytes.CopyTo(hlSigned, hlPrefix.Length);
                var hlSig = SignEd25519(hlSigned, (Ed25519PrivateKeyParameters)this._hostLinkKey.Private);

                // Exactly the fields of the hub's own answer; its test 2 in tests/admin-auth.test.mts holds them fast.
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new
                    {
                        payload = Convert.ToBase64String(payloadBytes),
                        signature = Convert.ToBase64String(sig),
                        keyId = this._adminKeyId,
                        purpose = "admin",
                        accountToken = "hub_acc_token_first",
                        hostLink = new
                        {
                            payload = Convert.ToBase64String(hlBytes),
                            signature = Convert.ToBase64String(hlSig),
                            keyId = this._hostLinkKeyId,
                        },
                    }),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static string ExportPem(AsymmetricKeyParameter publicKey)
        {
            using var writer = new StringWriter();
            new PemWriter(writer).WriteObject(publicKey);
            return writer.ToString();
        }

        private static byte[] SignEd25519(byte[] message, Ed25519PrivateKeyParameters privateKey)
        {
            var signer = new Ed25519Signer();
            signer.Init(true, privateKey);
            signer.BlockUpdate(message, 0, message.Length);
            return signer.GenerateSignature();
        }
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
