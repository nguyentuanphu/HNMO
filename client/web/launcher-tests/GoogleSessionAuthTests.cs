// <copyright file="GoogleSessionAuthTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Unit tests verifying <see cref="WebsiteSessions"/> auth-method stamping, client header stripping,
/// and <c>POST /portal/google/session</c> cookie establishment.
/// </summary>
[TestFixture]
public sealed class GoogleSessionAuthTests
{
    /// <summary>Verifies client-supplied <c>X-HNMO-Auth-Method</c> is stripped and overwritten server-side from session state.</summary>
    [Test]
    public async Task WebsiteSessions_StripsSpoofedAuthMethodHeaderAndStampsFromSessionAsync()
    {
        var sessions = new WebsiteSessions(TimeProvider.System);
        var pwToken = sessions.Create("alice", "pw", WebsiteAuthMethod.Password)!;
        var googleToken = sessions.Create("bob", string.Empty, WebsiteAuthMethod.Google, DateTimeOffset.UtcNow)!;

        // Spoofed header on unauthenticated path must be stripped completely.
        var unauthCtx = new DefaultHttpContext();
        unauthCtx.Request.Path = "/website/settings";
        unauthCtx.Request.Headers[WebsiteSessions.AuthMethodHeaderName] = "google";
        unauthCtx.Request.Headers[WebsiteSessions.SessionIdHeaderName] = "spoofed-session-id";
        string? seenHeader = "sentinel";
        string? seenSessionId = "sentinel";
        await sessions.InvokeAsync(unauthCtx, () =>
        {
            seenHeader = unauthCtx.Request.Headers[WebsiteSessions.AuthMethodHeaderName].FirstOrDefault();
            seenSessionId = unauthCtx.Request.Headers[WebsiteSessions.SessionIdHeaderName].FirstOrDefault();
            return Task.CompletedTask;
        });
        Assert.That(seenHeader, Is.Null);
        Assert.That(seenSessionId, Is.Null);

        // Spoofed "google" header on password session must become "password".
        var pwCtx = new DefaultHttpContext();
        pwCtx.Request.Method = "POST";
        pwCtx.Request.Scheme = "http";
        pwCtx.Request.Host = new HostString("localhost:8080");
        pwCtx.Request.Path = "/portal/account/overview";
        pwCtx.Request.Headers["X-HNMO-Session"] = "1";
        pwCtx.Request.Headers[WebsiteSessions.AuthMethodHeaderName] = "google";
        pwCtx.Request.Headers.Cookie = $"{WebsiteSessions.CookieName}={pwToken}";
        pwCtx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes("{}"));
        pwCtx.Request.ContentLength = 2;
        await sessions.InvokeAsync(pwCtx, () =>
        {
            seenHeader = pwCtx.Request.Headers[WebsiteSessions.AuthMethodHeaderName].FirstOrDefault();
            return Task.CompletedTask;
        });
        Assert.That(seenHeader, Is.EqualTo("password"));

        // Password session must stamp "password" and inject password for /portal/account/live/state as well.
        var pwLiveCtx = new DefaultHttpContext();
        pwLiveCtx.Request.Method = "POST";
        pwLiveCtx.Request.Scheme = "http";
        pwLiveCtx.Request.Host = new HostString("localhost:8080");
        pwLiveCtx.Request.Path = "/portal/account/live/state";
        pwLiveCtx.Request.Headers["X-HNMO-Session"] = "1";
        pwLiveCtx.Request.Headers[WebsiteSessions.AuthMethodHeaderName] = "google";
        pwLiveCtx.Request.Headers[WebsiteSessions.SessionIdHeaderName] = "spoofed-pw-session-id";
        pwLiveCtx.Request.Headers.Cookie = $"{WebsiteSessions.CookieName}={pwToken}";
        pwLiveCtx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes("{}"));
        pwLiveCtx.Request.ContentLength = 2;
        string? pwLiveSessionId = null;
        await sessions.InvokeAsync(pwLiveCtx, () =>
        {
            seenHeader = pwLiveCtx.Request.Headers[WebsiteSessions.AuthMethodHeaderName].FirstOrDefault();
            pwLiveSessionId = pwLiveCtx.Request.Headers[WebsiteSessions.SessionIdHeaderName].FirstOrDefault();
            return Task.CompletedTask;
        });
        Assert.That(seenHeader, Is.EqualTo("password"));
        Assert.That(pwLiveSessionId, Is.Not.Null.And.Not.Empty.And.Not.EqualTo("spoofed-pw-session-id"));

        // Google session must stamp "google".
        var gCtx = new DefaultHttpContext();
        gCtx.Request.Method = "POST";
        gCtx.Request.Scheme = "http";
        gCtx.Request.Host = new HostString("localhost:8080");
        gCtx.Request.Path = "/portal/account/live/state";
        gCtx.Request.Headers["X-HNMO-Session"] = "1";
        gCtx.Request.Headers[WebsiteSessions.AuthMethodHeaderName] = "password";
        gCtx.Request.Headers[WebsiteSessions.SessionIdHeaderName] = "spoofed-google-session-id";
        gCtx.Request.Headers.Cookie = $"{WebsiteSessions.CookieName}={googleToken}";
        gCtx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes("{}"));
        gCtx.Request.ContentLength = 2;
        string? googleSessionId = null;
        await sessions.InvokeAsync(gCtx, () =>
        {
            seenHeader = gCtx.Request.Headers[WebsiteSessions.AuthMethodHeaderName].FirstOrDefault();
            googleSessionId = gCtx.Request.Headers[WebsiteSessions.SessionIdHeaderName].FirstOrDefault();
            return Task.CompletedTask;
        });
        Assert.That(seenHeader, Is.EqualTo("google"));
        Assert.That(googleSessionId, Is.Not.Null.And.Not.Empty.And.Not.EqualTo("spoofed-google-session-id").And.Not.EqualTo(pwLiveSessionId));
    }

    /// <summary>
    /// A session of a Google sign-in has no password: what needs one is answered here with <c>password_required</c>, and no
    /// refusal of the game server ends the session. A session with a wrong password still ends.
    /// </summary>
    /// <param name="isGoogle">Whether it's a Google session.</param>
    /// <param name="path">The path.</param>
    /// <param name="isForwarded">Whether the game server is asked.</param>
    /// <param name="isKept">Whether the session is there afterwards.</param>
    [TestCase(true, "/portal/account/overview", false, true)]
    [TestCase(true, "/portal/account/liveness", false, true)]
    [TestCase(true, "/portal/login-ticket", false, true)]
    [TestCase(true, "/portal/market/buy", false, true)]
    [TestCase(true, "/portal/account/live/state", true, true)]
    [TestCase(false, "/portal/account/overview", true, false)]
    public async Task WebsiteSessions_AsksForThePasswordInsteadOfDroppingTheGoogleSessionAsync(bool isGoogle, string path, bool isForwarded, bool isKept)
    {
        var sessions = new WebsiteSessions(TimeProvider.System);
        var token = sessions.Create("bob", isGoogle ? string.Empty : "old", isGoogle ? WebsiteAuthMethod.Google : WebsiteAuthMethod.Password, isGoogle ? DateTimeOffset.UtcNow : null)!;
        var wasForwarded = false;
        await using var app = WebApplication.CreateSlimBuilder(["--urls", "http://127.0.0.1:0"]).Build();
        app.Use((context, next) => sessions.InvokeAsync(context, () => next(context)));
        app.MapFallback(context =>
        {
            wasForwarded = true;
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        });
        await app.StartAsync();
        using var http = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, app.Urls.First() + path) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
        request.Headers.Add("X-HNMO-Session", "1");
        request.Headers.Add("Origin", app.Urls.First());
        request.Headers.Add("Cookie", $"{WebsiteSessions.CookieName}={token}");
        using var response = await http.SendAsync(request);
        var answer = await response.Content.ReadAsStringAsync();
        Assert.Multiple(() =>
        {
            Assert.That(wasForwarded, Is.EqualTo(isForwarded));
            Assert.That((int)response.StatusCode, Is.EqualTo(isForwarded ? 401 : 403));
            Assert.That(answer, Is.EqualTo(isForwarded ? string.Empty : "{\"error\":\"password_required\"}"));
            Assert.That(sessions.TryGet(token, out _), Is.EqualTo(isKept));
        });
    }

    /// <summary>Verifies <c>POST /portal/google/session</c> establishes an HttpOnly cookie with <c>authMethod: "google"</c>.</summary>
    [Test]
    public async Task GoogleSessionEndpoint_CreatesGoogleAuthenticatedSessionCookieAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-i311-gsess-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var keyFile = Path.Combine(tempDir, "api-key.txt");
        File.WriteAllText(keyFile, "test-api-key");
        try
        {
            var portalOptions = new PortalOptions
            {
                ApiBaseUrl = "http://127.0.0.1:18095",
                ApiKeyFile = keyFile,
                GoogleTokenInfoUrl = "https://oauth2.googleapis.com/tokeninfo",
            };

            using var handler = new GoogleStubHandler();
            using var upstream = new HttpClient(handler);
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddRateLimiter(r =>
            {
                r.AddFixedWindowLimiter("auth", o => { o.PermitLimit = 100; o.Window = TimeSpan.FromMinutes(1); });
                r.AddFixedWindowLimiter("per-visitor", o => { o.PermitLimit = 100; o.Window = TimeSpan.FromMinutes(1); });
            });
            await using var app = builder.Build();
            app.UseRateLimiter();
            var portal = new Portal(portalOptions, tempDir, upstream, NullLogger<Portal>.Instance);
            Portal.Map(app, portal);
            await app.StartAsync();

            using var cookies = new HttpClientHandler { CookieContainer = new CookieContainer() };
            using var client = new HttpClient(cookies) { BaseAddress = new Uri(app.Urls.Single()) };

            // Missing X-HNMO-Session / Origin must fail closed with 403.
            using var csrfBlocked = await client.PostAsJsonAsync("/portal/google/session", new { credential = "fake-valid-id-token" });
            Assert.That(csrfBlocked.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

            client.DefaultRequestHeaders.Add("X-HNMO-Session", "1");
            client.DefaultRequestHeaders.Add("Origin", app.Urls.Single());

            var oldToken = portal.Sessions.Create("olduser", "oldpw")!;
            cookies.CookieContainer.Add(new Uri(app.Urls.Single()), new Cookie(WebsiteSessions.CookieName, oldToken));

            using var resp = await client.PostAsJsonAsync("/portal/google/session", new { credential = "fake-valid-id-token" });
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            Assert.Multiple(() =>
            {
                Assert.That(doc.RootElement.GetProperty("authenticated").GetBoolean(), Is.True);
                Assert.That(doc.RootElement.GetProperty("authMethod").GetString(), Is.EqualTo("google"));
                Assert.That(doc.RootElement.GetProperty("loginName").GetString(), Is.EqualTo("gplayer1"));
                Assert.That(portal.Sessions.TryGet(oldToken, out _), Is.False, "Previous session cookie must be revoked.");
            });

            using var statusResp = await client.GetAsync("/portal/session");
            Assert.That(statusResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using var statusDoc = JsonDocument.Parse(await statusResp.Content.ReadAsStringAsync());
            Assert.Multiple(() =>
            {
                Assert.That(statusDoc.RootElement.GetProperty("authenticated").GetBoolean(), Is.True);
                Assert.That(statusDoc.RootElement.GetProperty("authMethod").GetString(), Is.EqualTo("google"));
            });

            // Banned / bot upstream response must return 403 blocked.
            handler.ByEmailResponse = new(HttpStatusCode.Forbidden) { Content = new StringContent("""{"error":"blocked"}""", Encoding.UTF8, "application/json") };
            using var bannedResp = await client.PostAsJsonAsync("/portal/google/session", new { credential = "fake-valid-id-token" });
            Assert.That(bannedResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

            await app.StopAsync();
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Test]
    public void WebsiteSessions_OnPasswordChanged_PreservesCallerCookieWithRotatedIdAndRevokesStreamsAndOtherSessions()
    {
        var sessions = new WebsiteSessions(TimeProvider.System);
        var callerToken = sessions.Create("alice", "old-pw", WebsiteAuthMethod.Password, null)!;
        var otherToken = sessions.Create("alice", "old-pw", WebsiteAuthMethod.Password, null)!;
        var bobToken = sessions.Create("bob", "bob-pw", WebsiteAuthMethod.Password, null)!;
        var googleCallerToken = sessions.Create("guser", string.Empty, WebsiteAuthMethod.Google, DateTimeOffset.UtcNow)!;

        Assert.That(sessions.TryGet(callerToken, out var callerSession), Is.True);
        Assert.That(sessions.TryGet(otherToken, out var otherSession), Is.True);
        Assert.That(sessions.TryGet(bobToken, out var bobSession), Is.True);
        Assert.That(sessions.TryGet(googleCallerToken, out var googleSession), Is.True);

        var oldCallerId = callerSession!.Id;
        var oldCallerStreamToken = callerSession.StreamRevokedToken;
        var otherRevokedToken = otherSession!.RevokedToken;
        var bobRevokedToken = bobSession!.RevokedToken;
        var oldGoogleId = googleSession!.Id;
        var oldGoogleStreamToken = googleSession.StreamRevokedToken;

        sessions.OnPasswordChanged("alice", callerToken, "new-pw");

        Assert.That(sessions.TryGet(callerToken, out var updatedCaller), Is.True);
        Assert.That(updatedCaller!.Password, Is.EqualTo("new-pw"));
        Assert.That(updatedCaller.Id, Is.Not.EqualTo(oldCallerId));
        Assert.That(oldCallerStreamToken.IsCancellationRequested, Is.True);
        Assert.That(updatedCaller.StreamRevokedToken.IsCancellationRequested, Is.False);
        Assert.That(updatedCaller.RevokedToken.IsCancellationRequested, Is.False);
        Assert.That(sessions.TryGet(otherToken, out _), Is.False);
        Assert.That(otherRevokedToken.IsCancellationRequested, Is.True);
        Assert.That(sessions.TryGet(bobToken, out _), Is.True);
        Assert.That(bobRevokedToken.IsCancellationRequested, Is.False);

        sessions.OnPasswordChanged("guser", googleCallerToken, "new-pw");
        Assert.That(sessions.TryGet(googleCallerToken, out var updatedGoogle), Is.True);
        Assert.That(updatedGoogle!.Password, Is.EqualTo(string.Empty));
        Assert.That(updatedGoogle.Id, Is.Not.EqualTo(oldGoogleId));
        Assert.That(oldGoogleStreamToken.IsCancellationRequested, Is.True);
        Assert.That(updatedGoogle.StreamRevokedToken.IsCancellationRequested, Is.False);
    }

    private sealed class GoogleStubHandler : HttpMessageHandler
    {
        public HttpResponseMessage? ByEmailResponse { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.ToString();
            if (url.Contains("api/website/settings", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(Json("""{"googleClientId":"test-client.apps.googleusercontent.com"}"""));
            }

            if (url.Contains("oauth2.googleapis.com/tokeninfo", StringComparison.OrdinalIgnoreCase))
            {
                var exp = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds();
                return Task.FromResult(Json($$"""{"aud":"test-client.apps.googleusercontent.com","iss":"https://accounts.google.com","exp":"{{exp}}","email":"player@example.com","email_verified":"true"}"""));
            }

            if (url.Contains("api/accounts/by-email", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(this.ByEmailResponse ?? Json("""{"loginName":"gplayer1"}"""));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json(string body)
            => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}
