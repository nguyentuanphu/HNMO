using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

/// <summary>Website sessions bind existing password-verified handlers without browser credential storage.</summary>
[TestFixture]
public sealed class WebsiteSessionTests
{
    /// <summary>Opaque sessions expire, rotate, remain bounded and never print credentials.</summary>
    [Test]
    public void ExpiryCapacityAndOpaqueIdentity()
    {
        var clock = new Clock(); var store = new WebsiteSessions(clock, 1);
        var token = store.Create("ann", "private-password")!;
        Assert.That(token.Length, Is.EqualTo(64));
        Assert.That(token, Does.Not.Contain("private-password"));
        Assert.That(store.TryGet(token, out var session), Is.True);
        Assert.That(session!.ToString(), Does.Not.Contain("private-password"));
        Assert.That(store.Create("other", "secret"), Is.Null);
        clock.Advance(TimeSpan.FromHours(1));
        Assert.That(store.TryGet(token, out _), Is.False);
        var renewed = store.Create("ann", "private-password")!;
        Assert.That(renewed, Is.Not.EqualTo(token));
        for (var i = 0; i < 15; i++) { clock.Advance(TimeSpan.FromMinutes(30)); Assert.That(store.TryGet(renewed, out _), Is.True); }
        clock.Advance(TimeSpan.FromMinutes(30));
        Assert.That(store.TryGet(renewed, out _), Is.False, "Activity cannot extend the absolute eight-hour limit.");
    }

    /// <summary>Explicit revocation invalidates the same token.</summary>
    [Test]
    public void RevocationCannotBeReplayed()
    {
        var store = new WebsiteSessions(new Clock()); var token = store.Create("ann", "secret");
        store.Remove(token);
        Assert.That(store.TryGet(token, out _), Is.False);
        Assert.That(store.TryGet("not-a-token", out _), Is.False);
    }

    /// <summary>Origin and opt-in header protect cookie-authenticated operations.</summary>
    /// <param name="origin">The browser origin.</param>
    /// <param name="site">Fetch-site metadata.</param>
    /// <param name="marker">Explicit cookie authentication opt-in.</param>
    /// <param name="allowed">Whether it is accepted.</param>
    [TestCase("https://site.test", "same-origin", "1", true)]
    [TestCase("https://site.test:443", "same-origin", "1", true)]
    [TestCase("https://other.test", "same-origin", "1", false)]
    [TestCase("https://site.test", "cross-site", "1", false)]
    [TestCase("https://site.test", "same-site", "1", false)]
    [TestCase("https://site.test", "same-origin", "", false)]
    [TestCase("http://site.test", "same-origin", "1", false)]
    public void RequiresSameOrigin(string origin, string site, string marker, bool allowed)
    {
        var context = new DefaultHttpContext(); context.Request.Scheme = "https"; context.Request.Host = new HostString("site.test");
        context.Request.Headers.Origin = origin; context.Request.Headers["Sec-Fetch-Site"] = site; context.Request.Headers["X-HNMO-Session"] = marker;
        Assert.That(WebsiteSessions.IsSameOrigin(context), Is.EqualTo(allowed));
    }

    /// <summary>Existing handlers receive only the cookie account, never a browser-selected substitute.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AdaptsLegacyHandlersAndBoundsInputAsync()
    {
        var store = new WebsiteSessions(new Clock()); var token = store.Create("ann", "actual-secret")!;
        var context = Context(token, "{\"LoginName\":\"victim\",\"password\":\"fake\",\"code\":\"GIFT\"}");
        await store.InvokeAsync(context, async () =>
        {
            using var payload = await JsonDocument.ParseAsync(context.Request.Body);
            Assert.That(payload.RootElement.GetProperty("loginName").GetString(), Is.EqualTo("ann"));
            Assert.That(payload.RootElement.GetProperty("password").GetString(), Is.EqualTo("actual-secret"));
            Assert.That(payload.RootElement.GetProperty("code").GetString(), Is.EqualTo("GIFT"));
            Assert.That(payload.RootElement.TryGetProperty("LoginName", out _), Is.False);
        });
        Assert.That(context.Request.Body.Position, Is.GreaterThan(0), "Original stream is restored, not retained credential-bearing injected JSON.");
        var large = Context(token, new string('x', 65537));
        await store.InvokeAsync(large, () => throw new AssertionException("Oversized body reached the handler."));
        Assert.That(large.Response.StatusCode, Is.EqualTo(413));
        var malformed = Context(token, "[");
        await store.InvokeAsync(malformed, () => throw new AssertionException("Malformed JSON reached the handler."));
        Assert.That(malformed.Response.StatusCode, Is.EqualTo(400));
        var missing = Context(new string('a', 64), "{}");
        await store.InvokeAsync(missing, () => throw new AssertionException("Missing identity reached the handler."));
        Assert.That(missing.Response.StatusCode, Is.EqualTo(401));
    }

    /// <summary>
    /// The token is checked again after the body was read and right before the handler: a sign-out or an expiry while a
    /// slow body was read stops the request (401) instead of acting for the old session. REBUILD of c68ab250.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SessionRevokedOrExpiredWhileTheBodyIsReadNeverReachesTheHandlerAsync()
    {
        var store = new WebsiteSessions(new Clock()); var token = store.Create("ann", "actual-secret")!;
        var revoked = Context(token, "{}");
        revoked.Request.Body = new OnFirstRead(Encoding.UTF8.GetBytes("{\"code\":\"GIFT\"}"), () => store.Remove(token));
        await store.InvokeAsync(revoked, () => throw new AssertionException("A revoked session reached the handler."));
        Assert.That(revoked.Response.StatusCode, Is.EqualTo(401));

        var clock = new Clock(); var expiring = new WebsiteSessions(clock); var other = expiring.Create("ann", "actual-secret")!;
        var expired = Context(other, "{}");
        expired.Request.Body = new OnFirstRead(Encoding.UTF8.GetBytes("{}"), () => clock.Advance(TimeSpan.FromHours(2)));
        await expiring.InvokeAsync(expired, () => throw new AssertionException("An expired session reached the handler."));
        Assert.That(expired.Response.StatusCode, Is.EqualTo(401));

        var replaced = new WebsiteSessions(new Clock()); var first = replaced.Create("ann", "actual-secret")!;
        Assert.That(replaced.TryGet(first, out var session), Is.True);
        Assert.That(replaced.IsStillCurrent(first, session!), Is.True);
        replaced.Remove(first);
        Assert.That(replaced.IsStillCurrent(first, session!), Is.False);

        var reached = false; var live = Context(token = store.Create("ann", "actual-secret")!, "{}");
        await store.InvokeAsync(live, () => { reached = true; return Task.CompletedTask; });
        Assert.That(reached, Is.True, "a live session still reaches the handler");
    }

    /// <summary>The browser receives only an opaque HttpOnly, same-site, bounded cookie.</summary>
    [Test]
    public void CookieIsNotAJavaScriptCredential()
    {
        var context = new DefaultHttpContext(); context.Request.Scheme = "https";
        WebsiteSessions.SetCookie(context, new string('A', 64));
        var cookie = context.Response.Headers.SetCookie.ToString();
        Assert.That(cookie, Does.Contain("httponly").And.Contain("secure").And.Contain("samesite=strict").And.Contain("max-age=28800").And.Contain("path=/"));
    }

    /// <summary>Real bridge endpoints verify login first, restore across requests, reject forgery and revoke after logout or server rejection.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RealPortalCookieRoundTripAndFreshPasswordChecksAsync()
    {
        var folder = Path.Combine(Path.GetTempPath(), "hnmo-session-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "key"), "operator-key");
        var builder = WebApplication.CreateBuilder(); builder.Logging.ClearProviders(); builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(options => options.AddFixedWindowLimiter("per-visitor", limiter => { limiter.PermitLimit = 1000; limiter.Window = TimeSpan.FromMinutes(1); }));
        await using var app = builder.Build();
        var backend = new Backend(); using var api = new HttpClient(backend);
        app.UseRouting(); app.UseRateLimiter(); Portal.Map(app, new Portal(new PortalOptions { ApiBaseUrl = "http://api.test/", ApiKeyFile = "key" }, folder, api, NullLogger<Portal>.Instance));
        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var handler = new HttpClientHandler { CookieContainer = new CookieContainer() }; using var browser = new HttpClient(handler) { BaseAddress = new Uri(address) };
            browser.DefaultRequestHeaders.Add("X-HNMO-Session", "1"); browser.DefaultRequestHeaders.Add("Origin", address);
            var wrong = await browser.PostAsJsonAsync("/portal/session", new { loginName = "ann", password = "wrong" });
            Assert.That(wrong.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized)); Assert.That(wrong.Headers.Contains("Set-Cookie"), Is.False);
            var login = await browser.PostAsJsonAsync("/portal/session", new { loginName = "ann", password = "secret" });
            Assert.That(login.IsSuccessStatusCode, Is.True); Assert.That(await login.Content.ReadAsStringAsync(), Does.Not.Contain("secret"));
            Assert.That(await browser.GetStringAsync("/portal/session"), Does.Contain("true"));
            var restored = await browser.PostAsJsonAsync("/portal/account/overview", new { loginName = "victim", password = "forged", page = 0 });
            Assert.That(restored.IsSuccessStatusCode, Is.True); Assert.That(backend.LastLogin, Is.EqualTo("ann")); Assert.That(backend.LastPassword, Is.EqualTo("secret"));
            // An old in-flight request may finish after the user signs in again. Its rejection cannot clear the new cookie.
            backend.DelayNext = true;
            var stale = browser.PostAsJsonAsync("/portal/account/overview", new { });
            await backend.Arrived.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var rotated = await browser.PostAsJsonAsync("/portal/session", new { loginName = "ann", password = "secret" });
            Assert.That(rotated.IsSuccessStatusCode, Is.True);
            backend.Release.SetResult();
            var rejected = await stale;
            Assert.That(rejected.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(rejected.Headers.Contains("Set-Cookie"), Is.False);
            Assert.That(await browser.GetStringAsync("/portal/session"), Does.Contain("true"));
            browser.DefaultRequestHeaders.Remove("Origin"); browser.DefaultRequestHeaders.Add("Origin", "https://attacker.test");
            Assert.That((await browser.PostAsJsonAsync("/portal/account/overview", new { })).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            browser.DefaultRequestHeaders.Remove("Origin"); browser.DefaultRequestHeaders.Add("Origin", address);
            Assert.That((await browser.DeleteAsync("/portal/session")).IsSuccessStatusCode, Is.True);
            Assert.That(await browser.GetStringAsync("/portal/session"), Does.Contain("false"));
            Assert.That((await browser.PostAsJsonAsync("/portal/account/overview", new { })).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            await browser.PostAsJsonAsync("/portal/session", new { loginName = "ann", password = "secret" }); backend.Valid = false;
            Assert.That((await browser.PostAsJsonAsync("/portal/account/overview", new { })).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(await browser.GetStringAsync("/portal/session"), Does.Contain("false"), "Server password/ban rejection revokes the bridge session.");
        }
        finally { await app.StopAsync(); Directory.Delete(folder, true); }
    }

    /// <summary>When upstream overview fails or is unreachable, /portal/session returns 502 and logs a warning without the account name.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SignInSessionLogsWarningWithoutAccountNameOnUpstream502Async()
    {
        var folder = Path.Combine(Path.GetTempPath(), "hnmo-session-log-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "key"), "operator-key");
        var logRecorder = new RecordingPortalLogger();
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(options => options.AddFixedWindowLimiter("per-visitor", limiter => { limiter.PermitLimit = 1000; limiter.Window = TimeSpan.FromMinutes(1); }));
        await using var app = builder.Build();
        var backend = new FailingOverviewBackend();
        using var api = new HttpClient(backend);
        app.UseRouting();
        app.UseRateLimiter();
        Portal.Map(app, new Portal(new PortalOptions { ApiBaseUrl = "http://api.test/", ApiKeyFile = "key" }, folder, api, logRecorder));
        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var browser = new HttpClient { BaseAddress = new Uri(address) };
            browser.DefaultRequestHeaders.Add("X-HNMO-Session", "1");
            browser.DefaultRequestHeaders.Add("Origin", address);

            var resp = await browser.PostAsJsonAsync("/portal/session", new { loginName = "secretusr", password = "secret-password" });
            Assert.That((int)resp.StatusCode, Is.EqualTo(502));
            Assert.That(logRecorder.Warnings, Has.Count.EqualTo(1));
            Assert.That(logRecorder.Warnings[0], Does.Contain("500"));
            Assert.That(logRecorder.Warnings[0], Does.Not.Contain("secretusr").IgnoreCase);
            Assert.That(logRecorder.Warnings[0], Does.Not.Contain("secret-password"));
        }
        finally
        {
            await app.StopAsync();
            Directory.Delete(folder, true);
        }
    }

    private sealed class RecordingPortalLogger : ILogger<Portal>
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning)
            {
                this.Warnings.Add(formatter(state, exception));
            }
        }
    }

    private sealed class FailingOverviewBackend : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)
            {
                Content = new StringContent("<!DOCTYPE html><html>Error</html>"),
            });
    }

    /// <summary>HTTPS termination works through a local proxy without trusting internet-supplied forwarding headers.</summary>
    [Test]
    public void LocalProxyOriginAndSecureCookieDoNotTrustRemoteHeaders()
    {
        var context = new DefaultHttpContext(); context.Request.Scheme = "http"; context.Request.Host = new HostString("localhost", 8117);
        context.Connection.RemoteIpAddress = IPAddress.Loopback;
        context.Request.Headers["X-HNMO-Session"] = "1"; context.Request.Headers.Origin = "https://public.test";
        context.Request.Headers["X-Forwarded-Proto"] = "https"; context.Request.Headers["X-Forwarded-Host"] = "public.test";
        Assert.That(WebsiteSessions.IsSameOrigin(context), Is.True);
        WebsiteSessions.SetCookie(context, new string('A', 64));
        Assert.That(context.Response.Headers.SetCookie.ToString(), Does.Contain("secure"));
        context.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.10");
        Assert.That(WebsiteSessions.IsSameOrigin(context), Is.False);
        context.Connection.RemoteIpAddress = IPAddress.Loopback; context.Request.Headers["X-Forwarded-Host"] = "public.test,attacker.test";
        Assert.That(WebsiteSessions.IsSameOrigin(context), Is.False);
    }

    /// <summary>Website session middleware binds desktop-ticket minting while leaving launcher redeem anonymous.</summary>
    [Test]
    public void DesktopTicketPathIsSessionProtectedAndRedeemIsExcluded()
    {
        Assert.That(WebsiteSessions.IsAccountPath("/portal/desktop-ticket"), Is.True);
        Assert.That(WebsiteSessions.IsAccountPath("/portal/desktop-ticket/redeem"), Is.False);
    }

    /// <summary>Real bridge endpoints verify website cookie on desktop-ticket (S6/S9), strip spoofed identities, and enforce CSRF/redeem rules.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RealPortalDesktopTicketCookieRoundTripAndGuardsAsync()
    {
        var folder = Path.Combine(Path.GetTempPath(), "hnmo-desktop-session-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "key"), "operator-key");
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(options => options.AddFixedWindowLimiter("per-visitor", limiter => { limiter.PermitLimit = 1000; limiter.Window = TimeSpan.FromMinutes(1); }));
        await using var app = builder.Build();
        var backend = new DesktopTicketBackend();
        using var api = new HttpClient(backend);
        app.UseRouting();
        app.UseRateLimiter();
        Portal.Map(app, new Portal(new PortalOptions { ApiBaseUrl = "http://api.test/", ApiKeyFile = "key" }, folder, api, NullLogger<Portal>.Instance));
        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var cookies = new HttpClientHandler { CookieContainer = new CookieContainer() };
            using var browser = new HttpClient(cookies) { BaseAddress = new Uri(address) };
            browser.DefaultRequestHeaders.Add("X-HNMO-Session", "1");
            browser.DefaultRequestHeaders.Add("Origin", address);

            var signIn = await browser.PostAsJsonAsync("/portal/session", new { loginName = "ann", password = "secret" });
            Assert.That(signIn.IsSuccessStatusCode, Is.True);

            // Missing cookie + valid header/origin -> 401.
            using var unauth = new HttpClient { BaseAddress = new Uri(address) };
            unauth.DefaultRequestHeaders.Add("X-HNMO-Session", "1");
            unauth.DefaultRequestHeaders.Add("Origin", address);
            Assert.That((await unauth.PostAsJsonAsync("/portal/desktop-ticket", new { serverId = "srv-alpha", season = "s6" })).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            // Invalid cookie -> 401.
            using var badCookieHandler = new HttpClientHandler { UseCookies = false };
            using var badCookie = new HttpClient(badCookieHandler) { BaseAddress = new Uri(address) };
            badCookie.DefaultRequestHeaders.Add("X-HNMO-Session", "1");
            badCookie.DefaultRequestHeaders.Add("Origin", address);
            badCookie.DefaultRequestHeaders.Add("Cookie", $"{WebsiteSessions.CookieName}={new string('f', 64)}");
            Assert.That((await badCookie.PostAsJsonAsync("/portal/desktop-ticket", new { serverId = "srv-alpha", season = "s6" })).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            // Cross-origin with valid cookie + header -> 403.
            browser.DefaultRequestHeaders.Remove("Origin");
            browser.DefaultRequestHeaders.Add("Origin", "https://attacker.test");
            Assert.That((await browser.PostAsJsonAsync("/portal/desktop-ticket", new { serverId = "srv-alpha", season = "s6" })).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            browser.DefaultRequestHeaders.Remove("Origin");
            browser.DefaultRequestHeaders.Add("Origin", address);

            // Cookie present without X-HNMO-Session and without credentials -> 400 (cookie auth never activates without opt-in header).
            using var noMarker = new HttpClient(new HttpClientHandler { CookieContainer = cookies.CookieContainer }) { BaseAddress = new Uri(address) };
            noMarker.DefaultRequestHeaders.Add("Origin", address);
            Assert.That((await noMarker.PostAsJsonAsync("/portal/desktop-ticket", new { serverId = "srv-alpha", season = "s6" })).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

            // Cookie + X-HNMO-Session + same-origin mints S6 & S9 tickets for cookie account even if body tries to spoof victim.
            var s6Resp = await browser.PostAsJsonAsync("/portal/desktop-ticket", new { loginName = "victim", password = "wrong", serverId = "srv-alpha", season = "s6" });
            Assert.That(s6Resp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using var s6Doc = JsonDocument.Parse(await s6Resp.Content.ReadAsStringAsync());
            var s6Ticket = s6Doc.RootElement.GetProperty("ticket").GetString()!;
            Assert.That(s6Doc.RootElement.GetProperty("loginName").GetString(), Is.EqualTo("ann"));
            Assert.That(s6Ticket, Is.Not.Empty);

            var s9Resp = await browser.PostAsJsonAsync("/portal/desktop-ticket", new { loginName = "victim", password = "wrong", serverId = "srv-alpha", season = "s9" });
            Assert.That(s9Resp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using var s9Doc = JsonDocument.Parse(await s9Resp.Content.ReadAsStringAsync());
            var s9Ticket = s9Doc.RootElement.GetProperty("ticket").GetString()!;
            Assert.That(s9Doc.RootElement.GetProperty("loginName").GetString(), Is.EqualTo("ann"));
            Assert.That(s9Ticket, Is.Not.EqualTo(s6Ticket));

            // Launcher redeem (anonymous, no cookie, no X-HNMO-Session) enforces account/server/season and single-use.
            using var launcher = new HttpClient { BaseAddress = new Uri(address) };
            Assert.That((await launcher.PostAsJsonAsync("/portal/desktop-ticket/redeem", new { loginName = "bob", ticket = s6Ticket, serverId = "srv-alpha", season = "s6" })).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That((await launcher.PostAsJsonAsync("/portal/desktop-ticket/redeem", new { loginName = "ann", ticket = s6Ticket, serverId = "srv-other", season = "s6" })).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That((await launcher.PostAsJsonAsync("/portal/desktop-ticket/redeem", new { loginName = "ann", ticket = s6Ticket, serverId = "srv-alpha", season = "s9" })).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That((await launcher.PostAsJsonAsync("/portal/desktop-ticket/redeem", new { loginName = "ann", ticket = s6Ticket, serverId = "srv-alpha", season = "s6" })).StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((await launcher.PostAsJsonAsync("/portal/desktop-ticket/redeem", new { loginName = "ann", ticket = s6Ticket, serverId = "srv-alpha", season = "s6" })).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That((await launcher.PostAsJsonAsync("/portal/desktop-ticket/redeem", new { loginName = "ann", ticket = s9Ticket, serverId = "srv-alpha", season = "s9" })).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }
        finally
        {
            await app.StopAsync();
            Directory.Delete(folder, true);
        }
    }

    private static DefaultHttpContext Context(string token, string body)
    {
        var context = new DefaultHttpContext(); context.Request.Path = "/portal/gift-codes/redeem"; context.Request.Headers["X-HNMO-Session"] = "1";
        context.Request.Headers.Cookie = WebsiteSessions.CookieName + "=" + token;
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body)); return context;
    }

    private sealed class OnFirstRead(byte[] content, Action onFirstRead) : MemoryStream(content)
    {
        private bool _read;

        /// <inheritdoc/>
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (!this._read) { this._read = true; onFirstRead(); }
            return base.ReadAsync(buffer, cancellationToken);
        }
    }

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 11, 22, 0, 0, 0, TimeSpan.Zero);
        /// <inheritdoc/>
        public override DateTimeOffset GetUtcNow() => this._now;
        internal void Advance(TimeSpan value) => this._now += value;
    }

    private sealed class Backend : HttpMessageHandler
    {
        internal bool Valid { get; set; } = true;
        internal bool DelayNext { get; set; }
        internal TaskCompletionSource Arrived { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal string? LastLogin { get; private set; }
        internal string? LastPassword { get; private set; }
        /// <inheritdoc/>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var rejectDelayed = this.DelayNext;
            if (rejectDelayed) { this.DelayNext = false; this.Arrived.SetResult(); await this.Release.Task.WaitAsync(cancellationToken); }
            using var doc = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            this.LastLogin = doc.RootElement.GetProperty("loginName").GetString(); this.LastPassword = doc.RootElement.GetProperty("password").GetString();
            return new HttpResponseMessage(!rejectDelayed && this.Valid && this.LastLogin == "ann" && this.LastPassword == "secret" ? HttpStatusCode.OK : HttpStatusCode.Unauthorized)
            { Content = JsonContent.Create(new { loginName = "ann", page = 0 }) };
        }
    }

    private sealed class DesktopTicketBackend : HttpMessageHandler
    {
        private readonly Dictionary<string, (string LoginName, string ServerId, string Season, bool Used)> _tickets = new(StringComparer.Ordinal);
        private int _counter;

        /// <inheritdoc/>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var doc = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var root = doc.RootElement;
            string Field(string key) => root.TryGetProperty(key, out var prop) && prop.ValueKind == JsonValueKind.String ? prop.GetString() ?? string.Empty : string.Empty;
            var path = request.RequestUri!.AbsolutePath;
            if (path is "/api/website/account/overview" or "/api/website/login-ticket")
            {
                var ok = Field("loginName") == "ann" && Field("password") == "secret";
                return new HttpResponseMessage(ok ? HttpStatusCode.OK : HttpStatusCode.Unauthorized)
                {
                    Content = JsonContent.Create(ok ? new { loginName = "ann", page = 0, ticket = "web-1" } : (object)new { error = "login" }),
                };
            }

            if (path == "/api/website/login-ticket/desktop")
            {
                var loginName = Field("loginName");
                var serverId = Field("serverId");
                var season = Field("season");
                var ticket = $"dt-{++this._counter}";
                this._tickets[ticket] = (loginName, serverId, season, false);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new { loginName, serverId, season, ticket, expiresInSeconds = 60 }),
                };
            }

            if (path == "/api/website/login-ticket/desktop/redeem")
            {
                var ticket = Field("ticket");
                if (!this._tickets.TryGetValue(ticket, out var entry) || entry.Used)
                {
                    return new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = JsonContent.Create(new { error = "invalid_or_reused" }) };
                }

                if (Field("loginName") != entry.LoginName)
                {
                    return new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = JsonContent.Create(new { error = "wrong_account" }) };
                }

                if (Field("serverId") != entry.ServerId)
                {
                    return new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = JsonContent.Create(new { error = "wrong_server" }) };
                }

                if (Field("season") != entry.Season)
                {
                    return new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = JsonContent.Create(new { error = "wrong_season" }) };
                }

                this._tickets[ticket] = entry with { Used = true };
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new { ok = true, entry.LoginName, entry.ServerId, entry.Season, gameTicket = "game-1" }),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }
}
