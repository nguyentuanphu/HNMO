using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

/// <summary>
/// Audit reproductions for the website key (1.0.2). Each test PINS the current behaviour that the audit report calls a
/// weakness; a test turning red later means the weakness was fixed (update the expectation then). Fake keys only.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class WebsiteKeyAuditTests
{
    private const string FakeKey = "omu_FAKEFAKEFAKEFAKEFAKEFAKEFAKEFAKEFAKEFAKE";
    private string _dir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        this._dir = Path.Combine(Path.GetTempPath(), "hnmo-audit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._dir);
    }

    [TearDown]
    public void TearDown()
    {
        try { foreach (var f in Directory.EnumerateFiles(this._dir, "*", SearchOption.AllDirectories)) { try { File.SetUnixFileMode(f, UnixFileMode.UserRead | UnixFileMode.UserWrite); } catch { } } Directory.Delete(this._dir, true); } catch { }
    }

    // ---- Claim 2: "kept" means "non-empty", not "valid" ----

    [TestCase("omu_FAKEFAKE")]            // half-written (crash / ENOSPC after a partial write)
    [TestCase("garbage\0\0\0")]           // corrupt
    [TestCase("omu_REVOKED_OLD_KEY_NOT_IN_DB")] // a key the server no longer knows (revoked)
    public void AnyNonEmptyFileCountsAsKeptEvenWhenUnusable(string content)
    {
        var path = Path.Combine(this._dir, "api-key.txt");
        File.WriteAllText(path, content);
        Assert.That(WebsiteKeyFile.SaveIfMissing(path, FakeKey), Is.EqualTo(WebsiteKeyFile.Outcome.Kept));
        Assert.That(File.ReadAllText(path), Is.EqualTo(content), "the freshly issued key is dropped; the server now holds an orphan Administrator key nobody knows");
    }

    [Test]
    public void SaveIsNotAtomic_ItTruncatesFirstOnUnixThenWrites()
    {
        // Static evidence in code: File.WriteAllText(path, string.Empty) then File.WriteAllText(path, key). A reader in between sees an empty file.
        var path = Path.Combine(this._dir, "api-key.txt");
        Assert.That(WebsiteKeyFile.SaveIfMissing(path, FakeKey), Is.EqualTo(WebsiteKeyFile.Outcome.Created));
        // No temp+rename was used: no sibling temp files exist and nothing was fsynced (cannot be observed here); pin only the final state.
        Assert.That(Directory.GetFiles(this._dir), Is.EqualTo(new[] { path }));
    }

    [Test]
    public void SymlinkToAnEmptyFile_IsFollowed_KeyAndChmodGoToTheTarget()
    {
        if (OperatingSystem.IsWindows()) Assert.Ignore("Unix only");
        var target = Path.Combine(this._dir, "elsewhere.txt");
        File.WriteAllText(target, string.Empty);
        File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        var link = Path.Combine(this._dir, "api-key.txt");
        File.CreateSymbolicLink(link, target);
        Assert.That(WebsiteKeyFile.SaveIfMissing(link, FakeKey), Is.EqualTo(WebsiteKeyFile.Outcome.Created));
        Assert.That(File.ReadAllText(target), Is.EqualTo(FakeKey), "written through the link");
        Assert.That(File.GetUnixFileMode(target), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite), "chmod followed the link too");
        Assert.That(File.ResolveLinkTarget(link, false), Is.Not.Null, "the link was not refused or replaced");
    }

    [Test]
    public void DanglingSymlink_WhatHappens()
    {
        if (OperatingSystem.IsWindows()) Assert.Ignore("Unix only");
        var target = Path.Combine(this._dir, "missing-target.txt");
        var link = Path.Combine(this._dir, "api-key.txt");
        File.CreateSymbolicLink(link, target);
        var outcome = WebsiteKeyFile.SaveIfMissing(link, FakeKey);
        TestContext.Out.WriteLine("dangling link outcome: " + outcome + "; target exists: " + File.Exists(target));
        Assert.That(outcome, Is.EqualTo(WebsiteKeyFile.Outcome.Failed), ".NET does not create through a dangling link here; the host sees 'manual' guidance (fail-safe)");
    }

    [Test]
    public void HandleNeverEchoesTheKeyOnTheDonePath()
    {
        var path = Path.Combine(this._dir, "api-key.txt");
        var (body, outcome) = WebsiteKeyFile.Handle(path, JsonSerializer.Serialize(new { status = "Done", websiteKey = FakeKey }), 200);
        Assert.That(outcome, Is.EqualTo(WebsiteKeyFile.Outcome.Created));
        Assert.That(body, Does.Not.Contain(FakeKey).And.Not.Contain("websiteKey"));
    }

    [Test]
    public void HandleOnlyStripsWhenStatusIsDone200_OtherShapesPassThroughRaw()
    {
        // The real server only ever sends websiteKey together with status "Done" / HTTP 200 (HostSetupEndpoints.ToResult), so this is
        // not reachable today; it documents that the stripping is allow-list-less (a future change that adds the key elsewhere leaks it).
        var path = Path.Combine(this._dir, "api-key.txt");
        var other = JsonSerializer.Serialize(new { status = "Failed", websiteKey = FakeKey });
        Assert.That(WebsiteKeyFile.Handle(path, other, 200).Body, Does.Contain(FakeKey));
        Assert.That(WebsiteKeyFile.Handle(path, JsonSerializer.Serialize(new { status = "Done", websiteKey = FakeKey }), 201).Body, Does.Contain(FakeKey));
        Assert.That(File.Exists(path), Is.False);
    }

    [Test]
    public void HandleThrowsOnANonStringStatus_Unhandled()
    {
        var path = Path.Combine(this._dir, "api-key.txt");
        Assert.That(() => WebsiteKeyFile.Handle(path, "{\"status\":1,\"websiteKey\":\"x\"}", 200), Throws.InstanceOf<InvalidOperationException>());
    }

    // ---- Claim 3 + 6: Portal reads the file on every call; failure modes ----

    private static async Task<(WebApplication App, HttpClient Browser, Backend Api, string Address)> StartAsync(string dir, Backend? api = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(o => o.AddFixedWindowLimiter("per-visitor", l => { l.PermitLimit = 1000; l.Window = TimeSpan.FromMinutes(1); }));
        var app = builder.Build();
        api ??= new Backend();
        var http = new HttpClient(api);
        app.UseRouting();
        app.UseRateLimiter();
        Portal.Map(app, new Portal(new PortalOptions { ApiBaseUrl = "http://api.test/", ApiKeyFile = "key.txt" }, dir, http, NullLogger<Portal>.Instance));
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        var handler = new HttpClientHandler { UseCookies = false };
        return (app, new HttpClient(handler) { BaseAddress = new Uri(address) }, api, address);
    }

    private static HttpRequestMessage SessionPost(string address, string path, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-HNMO-Session", "1");
        request.Headers.Add("Origin", address);
        return request;
    }

    [Test]
    public async Task RevokedKey_UpstreamBare401_LooksLikeAWrongPasswordToThePlayer()
    {
        await File.WriteAllTextAsync(Path.Combine(this._dir, "key.txt"), FakeKey);
        var (app, browser, api, address) = await StartAsync(this._dir, new Backend { KeyRevoked = true });
        try
        {
            var revoked = await browser.SendAsync(SessionPost(address, "/portal/session", new { loginName = "ann", password = "secret" }));
            api.KeyRevoked = false; api.Password = "secret";
            var wrong = await browser.SendAsync(SessionPost(address, "/portal/session", new { loginName = "ann", password = "WRONG" }));
            Assert.That((int)revoked.StatusCode, Is.EqualTo(401));
            Assert.That((int)wrong.StatusCode, Is.EqualTo(401));
            Assert.That(await revoked.Content.ReadAsStringAsync(), Is.EqualTo(await wrong.Content.ReadAsStringAsync()), "identical status and body: the browser shows 'loginError' (wrong password) for a revoked key (accountPage.ts:480)");
        }
        finally { browser.Dispose(); await app.StopAsync(); }
    }

    [Test]
    public async Task RevokedKey_OtherPortalCalls_Become502Server()
    {
        await File.WriteAllTextAsync(Path.Combine(this._dir, "key.txt"), FakeKey);
        var (app, browser, _, _) = await StartAsync(this._dir, new Backend { KeyRevoked = true });
        try
        {
            var overview = await browser.PostAsJsonAsync("/portal/account/overview", new { loginName = "ann", password = "secret" });
            var register = await browser.PostAsJsonAsync("/portal/register", new { loginName = "bob", password = "secret" });
            var status = await browser.GetFromJsonAsync<JsonElement>("/portal/status");
            Assert.That((int)overview.StatusCode, Is.EqualTo(502));
            Assert.That((int)register.StatusCode, Is.EqualTo(502));
            Assert.That(status.GetProperty("ready").GetBoolean(), Is.False);
        }
        finally { browser.Dispose(); await app.StopAsync(); }
    }

    [TestCase("")]
    [TestCase("   \r\n")]
    public async Task MissingOrEmptyFile_Is503SetupWithHostInstructionsShownToPlayers(string content)
    {
        if (content.Length > 0) await File.WriteAllTextAsync(Path.Combine(this._dir, "key.txt"), content);
        var (app, browser, _, address) = await StartAsync(this._dir);
        try
        {
            var response = await browser.SendAsync(SessionPost(address, "/portal/session", new { loginName = "ann", password = "secret" }));
            Assert.That((int)response.StatusCode, Is.EqualTo(503));
            var register = await browser.PostAsJsonAsync("/portal/register", new { loginName = "bob", password = "secret" });
            Assert.That((int)register.StatusCode, Is.EqualTo(503));
            Assert.That(await register.Content.ReadAsStringAsync(), Does.Contain("Administrator key"), "the player-facing JSON names the Administrator key and the host's page");
        }
        finally { browser.Dispose(); await app.StopAsync(); }
    }

    [TestCase("omu_line1\nomu_line2")]
    [TestCase("omu_\u0001bad")]
    public async Task CorruptKeyFile_ThrowsInsideTheHandler_Plain500(string content)
    {
        await File.WriteAllTextAsync(Path.Combine(this._dir, "key.txt"), content);
        var (app, browser, _, _) = await StartAsync(this._dir);
        try
        {
            var status = await browser.GetAsync("/portal/status");
            var register = await browser.PostAsJsonAsync("/portal/register", new { loginName = "bob", password = "secret" });
            Assert.That((int)status.StatusCode, Is.EqualTo(500), "not {ready:false}: FormatException from HttpRequestHeaders.Add is not caught");
            Assert.That((int)register.StatusCode, Is.EqualTo(500));
        }
        finally { browser.Dispose(); await app.StopAsync(); }
    }

    [Test]
    public async Task UnreadableFile_IsAnUnhandled500_NotSetup()
    {
        if (OperatingSystem.IsWindows()) Assert.Ignore("ACLs are not covered here");
        var file = Path.Combine(this._dir, "key.txt");
        await File.WriteAllTextAsync(file, FakeKey);
        File.SetUnixFileMode(file, UnixFileMode.None);
        try { File.ReadAllText(file); Assert.Ignore("running as a user that ignores file modes (root); run this test as a normal user"); } catch (UnauthorizedAccessException) { }
        var (app, browser, _, address) = await StartAsync(this._dir);
        try
        {
            var response = await browser.SendAsync(SessionPost(address, "/portal/session", new { loginName = "ann", password = "secret" }));
            Assert.That((int)response.StatusCode, Is.EqualTo(500));
        }
        finally { browser.Dispose(); await app.StopAsync(); }
    }

    [Test]
    public async Task PartialKeyRead_ShowsAsAWrongPassword()
    {
        // A reader that lands between truncate and write (or on a half-written key) sends a bad key: upstream 401 -> player sees loginError.
        await File.WriteAllTextAsync(Path.Combine(this._dir, "key.txt"), FakeKey[..10]);
        var (app, browser, _, address) = await StartAsync(this._dir, new Backend { ExpectedKey = FakeKey, Password = "secret" });
        try
        {
            var response = await browser.SendAsync(SessionPost(address, "/portal/session", new { loginName = "ann", password = "secret" }));
            Assert.That((int)response.StatusCode, Is.EqualTo(401));
        }
        finally { browser.Dispose(); await app.StopAsync(); }
    }

    // ---- Claim 3: manual /portal/setup ----

    [Test]
    public async Task ManualSetup_WritesWorldReadable_AndOverwritesAKeyInUse()
    {
        if (OperatingSystem.IsWindows()) Assert.Ignore("Unix modes");
        var file = Path.Combine(this._dir, "key.txt");
        await File.WriteAllTextAsync(file, FakeKey); // the website key in use
        File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        var (app, browser, api, address) = await StartAsync(this._dir, new Backend { AcceptAnyKeyForStatus = true });
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/portal/setup") { Content = JsonContent.Create(new { apiKey = "omu_ANOTHER_VIEWER_KEY" }) };
            request.Headers.Host = "localhost:" + new Uri(address).Port; request.Headers.Add("Origin", "http://localhost:" + new Uri(address).Port);
            var response = await browser.SendAsync(request);
            Assert.That((int)response.StatusCode, Is.EqualTo(200));
            Assert.That(File.ReadAllText(file), Is.EqualTo("omu_ANOTHER_VIEWER_KEY"), "replaced although the old key was in use; any key that /api/status accepts (Viewer is enough) wins");
            Assert.That(File.GetUnixFileMode(file) & (UnixFileMode.GroupRead | UnixFileMode.OtherRead), Is.Not.EqualTo(UnixFileMode.None), "mode kept as it was; WriteAllTextAsync does not set 0600 on a new file either");
        }
        finally { browser.Dispose(); await app.StopAsync(); }
    }

    [Test]
    public async Task ManualSetup_NewFile_GetsDefaultUmaskNotOwnerOnly()
    {
        if (OperatingSystem.IsWindows()) Assert.Ignore("Unix modes");
        var (app, browser, _, address) = await StartAsync(this._dir, new Backend { AcceptAnyKeyForStatus = true });
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/portal/setup") { Content = JsonContent.Create(new { apiKey = FakeKey }) };
            request.Headers.Host = "localhost:" + new Uri(address).Port;
            var response = await browser.SendAsync(request);
            Assert.That((int)response.StatusCode, Is.EqualTo(200));
            var mode = File.GetUnixFileMode(Path.Combine(this._dir, "key.txt"));
            TestContext.Out.WriteLine("mode of api-key written by /portal/setup: " + mode);
            Assert.That(mode, Is.Not.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite), "unlike WebsiteKeyFile.SaveIfMissing (0600)");
        }
        finally { browser.Dispose(); await app.StopAsync(); }
    }

    [Test]
    public async Task ManualSetup_BadJson_Is500()
    {
        var (app, browser, _, address) = await StartAsync(this._dir);
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/portal/setup") { Content = new StringContent("{not json", Encoding.UTF8, "application/json") };
            request.Headers.Host = "localhost:" + new Uri(address).Port;
            Assert.That((int)(await browser.SendAsync(request)).StatusCode, Is.EqualTo(500));
        }
        finally { browser.Dispose(); await app.StopAsync(); }
    }

    // ---- Claim 4: which key does the website send where ----

    [Test]
    public async Task WelcomeCoins_AmountAccountAndTypeAreServerSideNotCallerChosen()
    {
        await File.WriteAllTextAsync(Path.Combine(this._dir, "key.txt"), FakeKey);
        var (app, browser, api, _) = await StartAsync(this._dir);
        try
        {
            var response = await browser.PostAsJsonAsync("/portal/register", new { loginName = "bob", password = "secret", eMail = "x@y.z", amount = 999999, coinType = "WCoinP", grant = new { amount = 5 } });
            Assert.That((int)response.StatusCode, Is.EqualTo(200));
            var grant = api.Seen.Single(s => s.Path.EndsWith("/cash-shop/grants"));
            Assert.That(grant.Path, Is.EqualTo("/api/accounts/bob/cash-shop/grants"));
            using var doc = JsonDocument.Parse(grant.Body);
            Assert.That(doc.RootElement.GetProperty("amount").GetInt32(), Is.EqualTo(1000));
            Assert.That(doc.RootElement.GetProperty("coinType").GetString(), Is.EqualTo("WCoinC"));
            Assert.That(doc.RootElement.GetProperty("reference").GetString(), Is.EqualTo("welcome-bob"));
            Assert.That(api.Seen.Single(s => s.Path == "/api/accounts").Body, Does.Contain("\"eMail\":null"), "website form never sends an unverified e-mail");
        }
        finally { browser.Dispose(); await app.StopAsync(); }
    }

    // ---- Host-only checks behind a proxy ----

    private static DefaultHttpContext Request(string method, string host, string remote, params (string Name, string Value)[] headers)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Host = new HostString(host);
        context.Connection.RemoteIpAddress = IPAddress.Parse(remote);
        foreach (var (name, value) in headers) context.Request.Headers[name] = value;
        return context;
    }

    [Test]
    public void HostOnly_ProxyThatKeepsNoForwardingHeadersAndRewritesHostToLoopback_IsTreatedAsTheHost()
    {
        // nginx "proxy_pass http://127.0.0.1:8080;" with defaults: Host becomes 127.0.0.1:8080 and no X-Forwarded-* is added.
        Assert.That(HostOnly.IsHostRequest(Request("POST", "127.0.0.1:8080", "127.0.0.1")), Is.True, "a non-browser caller through such a proxy passes IsHostRequest");
    }

    [Test]
    public void HostOnly_BrowserThroughThatProxy_IsRefusedByOriginButCurlIsNot()
    {
        Assert.That(HostOnly.IsHostRequest(Request("POST", "127.0.0.1:8080", "127.0.0.1", ("Origin", "https://game.example.com"), ("Sec-Fetch-Site", "same-origin"))), Is.False);
        Assert.That(HostOnly.IsHostRequest(Request("POST", "127.0.0.1:8080", "127.0.0.1", ("User-Agent", "curl/8"))), Is.True);
    }

    [TestCase("X-Forwarded-For")]
    [TestCase("X-Forwarded-Host")]
    [TestCase("Forwarded")]
    [TestCase("CF-Connecting-IP")]
    [TestCase("Via")]
    public void HostOnly_KnownForwardingHeadersAreRefused(string header)
        => Assert.That(HostOnly.IsHostRequest(Request("POST", "localhost:8080", "127.0.0.1", (header, "203.0.113.9"))), Is.False);

    [Test]
    public void HostOnly_PublicHostHeaderIsRefused_NonLoopbackPeerIsRefused()
    {
        Assert.That(HostOnly.IsHostRequest(Request("POST", "game.example.com", "127.0.0.1")), Is.False);
        Assert.That(HostOnly.IsHostRequest(Request("POST", "localhost:8080", "203.0.113.9")), Is.False);
    }

    private sealed record Seen(string Method, string Path, string Body, string? Key);

    private sealed class Backend : HttpMessageHandler
    {
        public bool KeyRevoked { get; set; }
        public bool AcceptAnyKeyForStatus { get; set; }
        public string? ExpectedKey { get; set; }
        public string Password { get; set; } = "secret";
        public List<Seen> Seen { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            var key = request.Headers.TryGetValues("X-Api-Key", out var values) ? values.Single() : null;
            this.Seen.Add(new Seen(request.Method.Method, request.RequestUri!.AbsolutePath, body, key));
            var keyBad = this.KeyRevoked || (this.ExpectedKey is not null && key != this.ExpectedKey);
            if (keyBad && !(this.AcceptAnyKeyForStatus && request.RequestUri.AbsolutePath == "/api/status"))
            {
                var challenge = new HttpResponseMessage(HttpStatusCode.Unauthorized); // what ApiKeyAuthenticationHandler.HandleChallengeAsync produces: empty body
                challenge.Headers.TryAddWithoutValidation("WWW-Authenticate", "ApiKey");
                return challenge;
            }

            var path = request.RequestUri.AbsolutePath;
            if (path == "/api/status") return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };
            if (path == "/api/accounts") return new HttpResponseMessage(HttpStatusCode.Created);
            if (path.EndsWith("/cash-shop/grants")) return new HttpResponseMessage(HttpStatusCode.Created);
            if (path == "/api/website/account/overview")
            {
                using var doc = JsonDocument.Parse(body);
                return doc.RootElement.GetProperty("password").GetString() == this.Password
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { loginName = doc.RootElement.GetProperty("loginName").GetString() }) }
                    : new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = JsonContent.Create(new { error = "login" }) };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }
}
