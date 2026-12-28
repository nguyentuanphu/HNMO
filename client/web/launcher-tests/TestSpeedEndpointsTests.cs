// <copyright file="TestSpeedEndpointsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

/// <summary>
/// Behavioural tests for <see cref="TestSpeedEndpoints"/> (<c>/portal/test-speed</c>):
/// host-browser + same-origin guards, season routing fail-closed, login fallback, and backend error mapping.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class TestSpeedEndpointsTests
{
    private string _folder = null!;
    private string? _previousHostToken;

    [SetUp]
    public void SetUp()
    {
        this._folder = Path.Combine(Path.GetTempPath(), "hnmo-test-speed-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._folder);
        File.WriteAllText(Path.Combine(this._folder, "key"), "operator-key");
        this._previousHostToken = Environment.GetEnvironmentVariable(HostSetupSecret.EnvironmentVariableName);
        Environment.SetEnvironmentVariable(HostSetupSecret.EnvironmentVariableName, "test-host-secret-token");
    }

    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(HostSetupSecret.EnvironmentVariableName, this._previousHostToken);
        try
        {
            if (Directory.Exists(this._folder))
            {
                Directory.Delete(this._folder, recursive: true);
            }
        }
        catch
        {
        }
    }

    [Test]
    public async Task GetAndPostRejectNonHostBrowserAndCrossOriginWith403Async()
    {
        var backend = new RecordingBackend(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"available\":true}", Encoding.UTF8, "application/json"),
        }));
        await using var harness = await StartPortalAsync(backend);
        using var client = new HttpClient { BaseAddress = harness.BaseAddress };

        var unauthenticated = await client.GetAsync("/portal/test-speed");
        Assert.That(unauthenticated.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(unauthenticated.Headers.CacheControl?.NoStore, Is.True);
        var unauthJson = await unauthenticated.Content.ReadFromJsonAsync<JsonElement>();
        Assert.That(unauthJson.GetProperty("blockReason").GetString(), Is.EqualTo("host_only"));
        Assert.That(backend.Requests, Is.Empty);

        using var forwardedReq = new HttpRequestMessage(HttpMethod.Get, "/portal/test-speed");
        forwardedReq.Headers.Add(HostSetupSecret.HeaderName, "test-host-secret-token");
        forwardedReq.Headers.Add("X-Forwarded-For", "203.0.113.10");
        var forwarded = await client.SendAsync(forwardedReq);
        Assert.That(forwarded.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(backend.Requests, Is.Empty);

        // POST requires both HostOnly.IsHostsBrowser and WebsiteSessions.IsSameOrigin (Origin header).
        using var missingOriginPost = new HttpRequestMessage(HttpMethod.Post, "/portal/test-speed")
        {
            Content = JsonContent.Create(new { speedMultiplier = 2, fastClickToMove = true }),
        };
        missingOriginPost.Headers.Add(HostSetupSecret.HeaderName, "test-host-secret-token");
        var missingOriginResp = await client.SendAsync(missingOriginPost);
        Assert.That(missingOriginResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        var postErr = await missingOriginResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.That(postErr.GetProperty("error").GetString(), Is.EqualTo("host_only"));
        Assert.That(backend.Requests, Is.Empty);
    }

    [Test]
    public async Task GetRoutesBySeasonFallsBackToSessionLoginAndMapsBackendResponsesAsync()
    {
        var nextStatus = HttpStatusCode.OK;
        var nextBody = "{\"available\":true,\"eligible\":true,\"speedMultiplier\":3,\"fastClickToMove\":true}";
        var throwTransport = false;

        var backend = new RecordingBackend(req =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/api/website/account/overview", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"loginName\":\"ann\"}", Encoding.UTF8, "application/json"),
                });
            }

            if (throwTransport)
            {
                throw new HttpRequestException("backend down");
            }

            return Task.FromResult(new HttpResponseMessage(nextStatus)
            {
                Content = new StringContent(nextBody, Encoding.UTF8, "application/json"),
            });
        });

        await using var harness = await StartPortalAsync(backend);
        using var cookies = new HttpClientHandler { CookieContainer = new CookieContainer() };
        using var client = new HttpClient(cookies) { BaseAddress = harness.BaseAddress };
        client.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, "test-host-secret-token");
        client.DefaultRequestHeaders.Add("Origin", harness.BaseAddress.ToString().TrimEnd('/'));
        client.DefaultRequestHeaders.Add("X-HNMO-Session", "1");
        client.DefaultRequestHeaders.Add("X-HNMO-Session", "1");

        // Explicit ?login= query overrides session login.
        var explicitResp = await client.GetAsync("/portal/test-speed?login=alice");
        Assert.That(explicitResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(backend.Requests.Last().Uri.PathAndQuery, Is.EqualTo("/api/website/test-speed?login=alice"));
        Assert.That(backend.Requests.Last().ApiKey, Is.EqualTo("operator-key"));

        // Disconnected secondary season fails closed without calling backend.
        var beforeSecondary = backend.Requests.Count;
        var s9Resp = await client.GetAsync("/portal/test-speed?season=s9");
        Assert.That(s9Resp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(backend.Requests.Count, Is.EqualTo(beforeSecondary));

        // Without ?login=, falls back to signed-in portal session login.
        using var playerClient = new HttpClient(cookies, disposeHandler: false) { BaseAddress = harness.BaseAddress };
        playerClient.DefaultRequestHeaders.Add("Origin", harness.BaseAddress.ToString().TrimEnd('/'));
        playerClient.DefaultRequestHeaders.Add("X-HNMO-Session", "1");
        var loginResp = await playerClient.PostAsJsonAsync("/portal/session", new { loginName = "ann", password = "secret" });
        Assert.That(loginResp.IsSuccessStatusCode, Is.True);
        var sessionResp = await client.GetAsync("/portal/test-speed");
        Assert.That(sessionResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(backend.Requests.Last().Uri.PathAndQuery, Is.EqualTo("/api/website/test-speed?login=ann"));

        // 403 JSON from game server is forwarded verbatim.
        nextStatus = HttpStatusCode.Forbidden;
        nextBody = "{\"available\":false,\"eligible\":false,\"blockReason\":\"not_eligible\"}";
        var forbiddenResp = await client.GetAsync("/portal/test-speed?login=bob");
        Assert.That(forbiddenResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        var forbiddenJson = await forbiddenResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.That(forbiddenJson.GetProperty("blockReason").GetString(), Is.EqualTo("not_eligible"));

        // 500 or transport failure maps to 502 server_unavailable.
        nextStatus = HttpStatusCode.InternalServerError;
        nextBody = "internal error";
        var err500 = await client.GetAsync("/portal/test-speed?login=bob");
        Assert.That(err500.StatusCode, Is.EqualTo(HttpStatusCode.BadGateway));
        Assert.That((await err500.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("blockReason").GetString(), Is.EqualTo("server_unavailable"));

        throwTransport = true;
        var errDown = await client.GetAsync("/portal/test-speed?login=bob");
        Assert.That(errDown.StatusCode, Is.EqualTo(HttpStatusCode.BadGateway));
        Assert.That((await errDown.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("blockReason").GetString(), Is.EqualTo("server_unavailable"));
    }

    [Test]
    public async Task PostValidatesJsonForwardsPayloadAndMapsTransportErrorsAsync()
    {
        var throwTransport = false;
        var backend = new RecordingBackend(_ =>
        {
            if (throwTransport)
            {
                throw new HttpRequestException("offline");
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"available\":true,\"eligible\":true,\"speedMultiplier\":4,\"fastClickToMove\":true}", Encoding.UTF8, "application/json"),
            });
        });

        await using var harness = await StartPortalAsync(backend);
        using var client = new HttpClient { BaseAddress = harness.BaseAddress };
        client.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, "test-host-secret-token");
        client.DefaultRequestHeaders.Add("Origin", harness.BaseAddress.ToString().TrimEnd('/'));
        client.DefaultRequestHeaders.Add("X-HNMO-Session", "1");

        // Malformed JSON -> 400 request.
        using var badJsonContent = new StringContent("{not-json", Encoding.UTF8, "application/json");
        var badJsonResp = await client.PostAsync("/portal/test-speed", badJsonContent);
        Assert.That(badJsonResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await badJsonResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString(), Is.EqualTo("request"));

        // Valid JSON forwards speedMultiplier, fastClickToMove, and loginName.
        var okResp = await client.PostAsJsonAsync("/portal/test-speed", new { speedMultiplier = 4, fastClickToMove = true, loginName = "bob" });
        Assert.That(okResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var recorded = backend.Requests.Single();
        Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Post));
        Assert.That(recorded.Uri.AbsolutePath, Is.EqualTo("/api/website/test-speed"));
        using var sentDoc = JsonDocument.Parse(recorded.Body!);
        Assert.That(sentDoc.RootElement.GetProperty("speedMultiplier").GetInt32(), Is.EqualTo(4));
        Assert.That(sentDoc.RootElement.GetProperty("fastClickToMove").GetBoolean(), Is.True);
        Assert.That(sentDoc.RootElement.GetProperty("loginName").GetString(), Is.EqualTo("bob"));

        throwTransport = true;
        var downResp = await client.PostAsJsonAsync("/portal/test-speed", new { speedMultiplier = 2, fastClickToMove = false, loginName = "bob" });
        Assert.That(downResp.StatusCode, Is.EqualTo(HttpStatusCode.BadGateway));
        Assert.That((await downResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString(), Is.EqualTo("server_unavailable"));
    }

    private async Task<PortalHarness> StartPortalAsync(RecordingBackend backend)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(options => options.AddFixedWindowLimiter("per-visitor", limiter =>
        {
            limiter.PermitLimit = 1000;
            limiter.Window = TimeSpan.FromMinutes(1);
        }));

        var app = builder.Build();
        var api = new HttpClient(backend);
        app.UseRouting();
        app.UseRateLimiter();
        Portal.Map(app, new Portal(new PortalOptions { ApiBaseUrl = "http://s6.test/", ApiKeyFile = "key" }, this._folder, api, NullLogger<Portal>.Instance));
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return new PortalHarness(app, api, new Uri(address));
    }

    private sealed class PortalHarness : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly HttpClient _api;

        public PortalHarness(WebApplication app, HttpClient api, Uri baseAddress)
        {
            this._app = app;
            this._api = api;
            this.BaseAddress = baseAddress;
        }

        public Uri BaseAddress { get; }

        public async ValueTask DisposeAsync()
        {
            await this._app.DisposeAsync();
            this._api.Dispose();
        }
    }

    private sealed record RecordedRequest(HttpMethod Method, Uri Uri, string? ApiKey, string? Body);

    private sealed class RecordingBackend : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, Task<HttpResponseMessage>> _responder;

        public RecordingBackend(Func<HttpRequestMessage, Task<HttpResponseMessage>> responder)
        {
            this._responder = responder;
        }

        public List<RecordedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is not null ? await request.Content.ReadAsStringAsync(cancellationToken) : null;
            var apiKey = request.Headers.TryGetValues("X-Api-Key", out var keys) ? keys.FirstOrDefault() : null;
            this.Requests.Add(new RecordedRequest(request.Method, request.RequestUri!, apiKey, body));
            return await this._responder(request);
        }
    }
}
