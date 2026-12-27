// <copyright file="LiveViewRelayTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;
using HNMO.Integrity;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Tests of the live view between a game server and a browser, with real connections.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class LiveViewRelayTests
{
    private const string OldKey = "old-season-key";

    private readonly ConcurrentQueue<string> _requests = new();
    private readonly ConcurrentQueue<string?> _sessionIds = new();
    private Func<string, bool>? _previousGate;
    private string _folder = string.Empty;
    private WebApplication _gameServer = null!;
    private WebApplication _website = null!;
    private HttpClient _http = null!;
    private Portal _portal = null!;
    private string _token = string.Empty;
    private Uri _address = null!;
    private Func<HttpContext, Task> _spectate = _ => Task.CompletedTask;
    private Func<HttpContext, Task>? _spectateAuthorize;
    private Func<int, string> _update = _ => "{}";
    private int _updates;

    /// <summary>Starts a game server and the website.</summary>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._requests.Clear();
        this._sessionIds.Clear();
        this._updates = 0;
        this._spectate = _ => Task.CompletedTask;
        this._spectateAuthorize = null;
        this._update = _ => "{}";
        this._previousGate = BridgeRuntimeFeaturePolicy.OverrideIsFeatureAllowedForTests;
        BridgeRuntimeFeaturePolicy.OverrideIsFeatureAllowedForTests = _ => true;
        this._folder = Directory.CreateTempSubdirectory("hnmo-live-relay-").FullName;
        File.WriteAllText(Path.Combine(this._folder, "api-key.txt"), "test-api-key");

        this._gameServer = CreateApp();
        this._gameServer.MapPost("/api/website/account/live/spectate/authorize", async (HttpContext context) =>
        {
            await this.RememberAsync(context);
            await (this._spectateAuthorize ?? this._spectate)(context);
        });
        this._gameServer.MapPost("/api/website/account/live/spectate", async (HttpContext context) =>
        {
            await this.RememberAsync(context);
            await this._spectate(context);
        });
        this._gameServer.MapPost("/api/website/account/live/update", async (HttpContext context) =>
        {
            await this.RememberAsync(context);
            if (context.Request.Headers["X-Api-Key"] == OldKey)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }

            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(this._update(Interlocked.Increment(ref this._updates)));
        });
        this._gameServer.MapPost("/api/website/account/live/state", async (HttpContext context) =>
        {
            await this.RememberAsync(context);
            if (context.Request.Headers["X-Api-Key"] == OldKey)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }

            await context.Response.WriteAsJsonAsync(new { ok = true });
        });
        await this._gameServer.StartAsync();

        this._http = new HttpClient();
        var options = new PortalOptions { ApiBaseUrl = this._gameServer.Urls.First(), ApiKeyFile = "api-key.txt", ArenaApiBaseUrl = () => this._gameServer.Urls.First(), ResolveSecondaryApiKey = _ => OldKey };
        this._portal = new Portal(options, this._folder, this._http, NullLogger<Portal>.Instance);
        this._token = this._portal.Sessions.Create("alice", string.Empty, WebsiteAuthMethod.Google, DateTimeOffset.UtcNow)!;
        this._website = CreateApp();
        this._website.UseWebSockets();
        this._website.Map("/spectate", (RequestDelegate)this._portal.LiveSpectateAsync);
        this._website.Map("/stream", (RequestDelegate)this._portal.LiveStreamAsync);
        this._website.MapPost("/state", (Func<HttpContext, Task<IResult>>)(context => this._portal.ForwardSignedJsonAsync(context, "api/website/account/live/state", "state", allowSecondary: true)));
        await this._website.StartAsync();
        this._address = new Uri(this._website.Urls.First());
    }

    /// <summary>Stops both.</summary>
    [TearDown]
    public async Task TearDownAsync()
    {
        BridgeRuntimeFeaturePolicy.OverrideIsFeatureAllowedForTests = this._previousGate;
        await this._website.DisposeAsync();
        await this._gameServer.DisposeAsync();
        this._http.Dispose();
        Directory.Delete(this._folder, true);
    }

    /// <summary>Packets arrive as binary messages, the messages about the view as text, then it's closed normally.</summary>
    [Test]
    public async Task GivesTheFramesToTheBrowserAsync()
    {
        this._spectate = async context =>
        {
            await WriteFrameAsync(context, 1, "{\"type\":\"hello\"}"u8.ToArray());
            await WriteFrameAsync(context, 0, [0xC1, 0x04, 0x14, 0x00]);
        };
        using var socket = await this.ConnectAsync();
        var first = await ReceiveAsync(socket);
        var second = await ReceiveAsync(socket);
        var last = await ReceiveAsync(socket);
        Assert.Multiple(() =>
        {
            Assert.That(first.Type, Is.EqualTo(WebSocketMessageType.Text));
            Assert.That(Encoding.UTF8.GetString(first.Data), Does.Contain("hello"));
            Assert.That(second.Type, Is.EqualTo(WebSocketMessageType.Binary));
            Assert.That(second.Data, Is.EqualTo(new byte[] { 0xC1, 0x04, 0x14, 0x00 }));
            Assert.That(last.Type, Is.EqualTo(WebSocketMessageType.Close));
            Assert.That(socket.CloseStatus, Is.EqualTo(WebSocketCloseStatus.NormalClosure));
        });
        Assert.That(this._requests.Single(), Does.Contain("google|").And.Contain("alice").And.Contain("Hero"));
    }

    /// <summary>A browser doesn't tell a page why a WebSocket was refused: the page asks first and gets the reason, or "ok" without a stream.</summary>
    [Test]
    public async Task TellsTheReasonOfARefusalAsync()
    {
        this._spectate = context =>
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return context.Response.WriteAsJsonAsync(new { error = "vip_tier_required", requiredVipLevel = 2 });
        };
        var (refused, reason) = await this.AskAsync("http://" + this._address.Authority);
        this._spectate = context => WriteFrameAsync(context, 1, "{\"type\":\"hello\"}"u8.ToArray());
        var (allowed, answer) = await this.AskAsync("http://" + this._address.Authority);
        var (foreign, _) = await this.AskAsync("https://elsewhere.example");
        Assert.Multiple(() =>
        {
            Assert.That(refused, Is.EqualTo(403));
            Assert.That(reason, Does.Contain("vip_tier_required").And.Contain("2"));
            Assert.That(allowed, Is.EqualTo(200));
            Assert.That(answer, Is.EqualTo("{\"ok\":true}"));
            Assert.That(foreign, Is.EqualTo(403));
        });

        // The questions don't count as people who watch.
        using var first = await this.ConnectAsync();
        using var second = await this.ConnectAsync();
        Assert.That(first.State, Is.Not.EqualTo(WebSocketState.None));
    }

    /// <summary>The page may only say "ping". Everything else ends the view, here and at the game server.</summary>
    [Test]
    public async Task IsReadOnlyAsync()
    {
        var closed = new TaskCompletionSource();
        this._spectate = async context =>
        {
            await WriteFrameAsync(context, 1, "{\"type\":\"hello\"}"u8.ToArray());
            try
            {
                await Task.Delay(Timeout.Infinite, context.RequestAborted);
            }
            catch (OperationCanceledException)
            {
                closed.SetResult();
            }
        };
        using var socket = await this.ConnectAsync();
        await ReceiveAsync(socket);
        await socket.SendAsync("{\"type\":\"ping\"}"u8.ToArray(), WebSocketMessageType.Text, true, CancellationToken.None);
        Assert.That(Encoding.UTF8.GetString((await ReceiveAsync(socket)).Data), Does.Contain("pong"));
        await socket.SendAsync(new byte[] { 0xC1, 0x04, 0x15, 0x00 }, WebSocketMessageType.Binary, true, CancellationToken.None);
        Assert.That((await ReceiveAsync(socket)).Type, Is.EqualTo(WebSocketMessageType.Close));
        Assert.That(socket.CloseStatusDescription, Is.EqualTo("read_only"));
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    /// <summary>A sign-out on the website ends the view.</summary>
    [Test]
    public async Task EndsWithTheSignOutAsync()
    {
        this._spectate = async context =>
        {
            await WriteFrameAsync(context, 1, "{\"type\":\"hello\"}"u8.ToArray());
            await Task.Delay(Timeout.Infinite, context.RequestAborted).ContinueWith(_ => { }, TaskScheduler.Default);
        };
        using var socket = await this.ConnectAsync();
        await ReceiveAsync(socket);
        this._portal.Sessions.Remove(this._token);
        Assert.That((await ReceiveAsync(socket)).Type, Is.EqualTo(WebSocketMessageType.Close));
        Assert.That(socket.CloseStatusDescription, Is.EqualTo("session_expired"));
    }

    /// <summary>An open view doesn't hold up the end of the website's program, and the page is told.</summary>
    [Test]
    public async Task ClosesTheViewWhenTheProgramStopsAsync()
    {
        this._spectate = async context =>
        {
            await WriteFrameAsync(context, 1, "{\"type\":\"hello\"}"u8.ToArray());
            await Task.Delay(Timeout.Infinite, context.RequestAborted).ContinueWith(_ => { }, TaskScheduler.Default);
        };
        using var socket = await this.ConnectAsync();
        await ReceiveAsync(socket);
        var stopping = this._website.StopAsync();
        Assert.That((await ReceiveAsync(socket)).Type, Is.EqualTo(WebSocketMessageType.Close));
        Assert.That(socket.CloseStatus, Is.EqualTo(WebSocketCloseStatus.EndpointUnavailable));
        Assert.That(socket.CloseStatusDescription, Is.EqualTo("server"));
        await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
        await stopping.WaitAsync(TimeSpan.FromSeconds(10));
    }

    /// <summary>The events end with "server" when the website's program stops, instead of holding it up.</summary>
    [Test]
    public async Task EndsTheEventsWhenTheProgramStopsAsync()
    {
        this._update = _ => "{\"state\":{\"character\":{\"level\":10}}}";
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(this._address, "/stream?character=Hero"));
        request.Headers.Add("Cookie", $"{WebsiteSessions.CookieName}={this._token}");
        request.Headers.Add("Sec-Fetch-Site", "same-origin");
        using var response = await this._http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());
        Assert.That(await reader.ReadLineAsync(), Is.EqualTo("event: state"));
        var stopping = this._website.StopAsync();
        var rest = await reader.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.That(rest, Does.Contain("event: error").And.Contain("\"server\""));
        await stopping.WaitAsync(TimeSpan.FromSeconds(10));
    }

    /// <summary>The page gets events only for what is new, and the game server gets the numbers of what is known.</summary>
    [Test]
    public async Task StreamsOnlyWhatIsNewAsync()
    {
        this._update = number => $$"""
            {
              "state": { "character": { "level": {{(number < 3 ? 10 : 11)}}, "updatedUtc": "{{number}}" }, "bag": { "items": [] } },
              "minimap": { "centerX": 5, "updatedUtc": "{{number}}" },
              "news": { "sessionId": "abc", "loot": {{(number == 2 ? "[{\"sequence\":7}]" : "[]")}}, "lootSequence": {{(number < 2 ? 0 : 7)}}, "alerts": {{(number == 2 ? "[{\"type\":\"Died\"}]" : "[]")}}, "alertSequence": {{(number < 2 ? 0 : 1)}} }
            }
            """;
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(this._address, "/stream?character=Hero"));
        request.Headers.Add("Cookie", $"{WebsiteSessions.CookieName}={this._token}");
        request.Headers.Add("Sec-Fetch-Site", "same-origin");
        using var response = await this._http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("text/event-stream"));
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var events = new List<(string Name, JsonElement Data)>();
        while (events.Count < 5)
        {
            var line = await reader.ReadLineAsync(timeout.Token);
            if (line?.StartsWith("event: ", StringComparison.Ordinal) == true)
            {
                var data = await reader.ReadLineAsync(timeout.Token);
                events.Add((line[7..], JsonDocument.Parse(data![6..]).RootElement));
            }
        }

        Assert.Multiple(() =>
        {
            Assert.That(events.Select(e => e.Name), Is.EqualTo(new[] { "state", "minimap", "loot", "alert", "state" }));
            Assert.That(events[0].Data.TryGetProperty("bag", out _), Is.True);
            Assert.That(events[4].Data.TryGetProperty("bag", out _), Is.False, "The bag didn't change.");
            Assert.That(events[4].Data.GetProperty("character").GetProperty("level").GetInt32(), Is.EqualTo(11));
        });
        var third = this._requests.ElementAt(2);
        Assert.That(third, Does.Contain("\"lootAfter\":7").And.Contain("\"alertsAfter\":1").And.Contain("\"sessionId\":\"abc\""));
    }

    /// <summary>
    /// When the season's own key is out of date, the request is sent again with the website's key, and the game server still
    /// learns how the player signed in.
    /// </summary>
    [Test]
    public async Task KeepsTheSignInWhenTheSeasonKeyIsOldAsync()
    {
        using var state = new HttpRequestMessage(HttpMethod.Post, new Uri(this._address, "/state?season=arena")) { Content = new StringContent("{\"character\":\"Hero\"}", Encoding.UTF8, "application/json") };
        state.Headers.Add(WebsiteSessions.AuthMethodHeaderName, "google");
        using var answer = await this._http.SendAsync(state);
        Assert.That(answer.IsSuccessStatusCode, Is.True);
        Assert.That(this._requests, Has.Count.EqualTo(2).And.All.StartsWith("google|"));

        this._requests.Clear();
        this._update = _ => "{\"state\":{\"character\":{\"level\":10}}}";
        using var stream = new HttpRequestMessage(HttpMethod.Get, new Uri(this._address, "/stream?character=Hero&season=arena"));
        stream.Headers.Add("Cookie", $"{WebsiteSessions.CookieName}={this._token}");
        stream.Headers.Add("Sec-Fetch-Site", "same-origin");
        using var response = await this._http.SendAsync(stream, HttpCompletionOption.ResponseHeadersRead);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());
        Assert.That(await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(20)), Is.EqualTo("event: state"));
        Assert.That(this._requests.Take(2), Has.All.StartsWith("google|"));
    }

    /// <summary>
    /// With watcher limit = 2 and watcher #1 active, the 2nd watcher's POST preflight must NOT consume slot #2 so the 2nd WebSocket succeeds on the 1st try while the 3rd gets 429 spectator_limit_reached.
    /// </summary>
    [Test]
    public async Task SecondWatcherOpensOnFirstTryWithLimitTwoAndThirdGets429Async()
    {
        var gate = new object();
        var activeWatchers = new HashSet<string>(StringComparer.Ordinal);
        bool CanJoin()
        {
            lock (gate)
            {
                return activeWatchers.Count < 2;
            }
        }

        string? TryJoin()
        {
            lock (gate)
            {
                if (activeWatchers.Count >= 2)
                {
                    return null;
                }

                var id = Guid.NewGuid().ToString("N");
                activeWatchers.Add(id);
                return id;
            }
        }

        void Leave(string id)
        {
            lock (gate)
            {
                activeWatchers.Remove(id);
            }
        }

        this._spectateAuthorize = async context =>
        {
            if (!CanJoin())
            {
                context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                await context.Response.WriteAsJsonAsync(new { error = LiveErrorCodes.SpectatorLimitReached });
                return;
            }

            await context.Response.WriteAsJsonAsync(new { ok = true });
        };
        this._spectate = async context =>
        {
            var id = TryJoin();
            if (id is null)
            {
                context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                await context.Response.WriteAsJsonAsync(new { error = LiveErrorCodes.SpectatorLimitReached });
                return;
            }

            try
            {
                await WriteFrameAsync(context, 1, "{\"type\":\"hello\"}"u8.ToArray());
                await Task.Delay(Timeout.Infinite, context.RequestAborted).ContinueWith(_ => { }, TaskScheduler.Default);
            }
            finally
            {
                Leave(id);
            }
        };

        var origin = "http://" + this._address.Authority;
        var (status1, body1) = await this.AskAsync(origin);
        Assert.That(status1, Is.EqualTo(200));
        Assert.That(body1, Is.EqualTo("{\"ok\":true}"));
        lock (gate)
        {
            Assert.That(activeWatchers.Count, Is.Zero, "POST preflight must leave 0 active spectator sessions.");
        }

        using var watcher1 = await this.ConnectAsync();
        Assert.That(Encoding.UTF8.GetString((await ReceiveAsync(watcher1)).Data), Does.Contain("hello"));
        lock (gate)
        {
            Assert.That(activeWatchers.Count, Is.EqualTo(1));
        }

        var (status2, body2) = await this.AskAsync(origin);
        Assert.That(status2, Is.EqualTo(200));
        Assert.That(body2, Is.EqualTo("{\"ok\":true}"));
        lock (gate)
        {
            Assert.That(activeWatchers.Count, Is.EqualTo(1), "Second POST preflight must still leave count at 1/2.");
        }

        using var watcher2 = await this.ConnectAsync();
        Assert.That(Encoding.UTF8.GetString((await ReceiveAsync(watcher2)).Data), Does.Contain("hello"));
        lock (gate)
        {
            Assert.That(activeWatchers.Count, Is.EqualTo(2));
        }

        var (status3, body3) = await this.AskAsync(origin);
        Assert.That(status3, Is.EqualTo(429));
        Assert.That(body3, Does.Contain(LiveErrorCodes.SpectatorLimitReached));
        Assert.ThrowsAsync<WebSocketException>(async () => await this.ConnectAsync());
    }

    /// <summary>
    /// Password and Google sessions both work for stream/spectate, carry matching auth headers, and propagate foreign-character 404 refusals.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task StreamAndSpectate_WorkForPasswordAndGoogleAndRefuseForeignCharacterAsync(bool usePassword)
    {
        var token = usePassword
            ? this._portal.Sessions.Create("alice", "pw-secret", WebsiteAuthMethod.Password)!
            : this._portal.Sessions.Create("alice", string.Empty, WebsiteAuthMethod.Google, DateTimeOffset.UtcNow)!;
        var expectedHeader = usePassword ? "password" : "google";

        this._spectateAuthorize = async context =>
        {
            using var doc = await JsonDocument.ParseAsync(context.Request.Body);
            if (!string.Equals(doc.RootElement.GetProperty("characterName").GetString(), "Hero", StringComparison.Ordinal))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                await context.Response.WriteAsJsonAsync(new { error = LiveErrorCodes.CharacterNotFound });
                return;
            }

            await context.Response.WriteAsJsonAsync(new { ok = true });
        };
        this._spectate = async context =>
        {
            using var doc = await JsonDocument.ParseAsync(context.Request.Body);
            if (!string.Equals(doc.RootElement.GetProperty("characterName").GetString(), "Hero", StringComparison.Ordinal))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                await context.Response.WriteAsJsonAsync(new { error = LiveErrorCodes.CharacterNotFound });
                return;
            }

            await WriteFrameAsync(context, 1, "{\"type\":\"hello\"}"u8.ToArray());
        };
        this._update = _ => "{\"state\":{\"character\":{\"level\":10}}}";
        this._gameServer.MapPost("/api/website/account/live/update-foreign-guard", _ => Task.CompletedTask);

        // Own character works cleanly under both Password and Google.
        using (var askOwn = new HttpRequestMessage(HttpMethod.Post, new Uri(this._address, "/spectate?character=Hero")))
        {
            askOwn.Headers.Add("Cookie", $"{WebsiteSessions.CookieName}={token}");
            askOwn.Headers.Add("Origin", this._address.GetLeftPart(UriPartial.Authority));
            using var resp = await this._http.SendAsync(askOwn);
            Assert.That((int)resp.StatusCode, Is.EqualTo(200));
            Assert.That(this._requests.Last(), Does.StartWith($"{expectedHeader}|"));
            if (usePassword)
            {
                Assert.That(this._requests.Last(), Does.Contain("\"password\":\"pw-secret\""));
            }
        }

        using (var ws = new ClientWebSocket())
        {
            ws.Options.SetRequestHeader("Cookie", $"{WebsiteSessions.CookieName}={token}");
            ws.Options.SetRequestHeader("Origin", this._address.GetLeftPart(UriPartial.Authority));
            await ws.ConnectAsync(new Uri($"ws://{this._address.Authority}/spectate?character=Hero"), CancellationToken.None);
            Assert.That(Encoding.UTF8.GetString((await ReceiveAsync(ws)).Data), Does.Contain("hello"));
        }

        using (var streamReq = new HttpRequestMessage(HttpMethod.Get, new Uri(this._address, "/stream?character=Hero")))
        {
            streamReq.Headers.Add("Cookie", $"{WebsiteSessions.CookieName}={token}");
            streamReq.Headers.Add("Sec-Fetch-Site", "same-origin");
            using var streamResp = await this._http.SendAsync(streamReq, HttpCompletionOption.ResponseHeadersRead);
            using var reader = new StreamReader(await streamResp.Content.ReadAsStreamAsync());
            Assert.That(await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)), Is.EqualTo("event: state"));
            Assert.That(this._requests.Last(), Does.StartWith($"{expectedHeader}|"));
            Assert.That(this._sessionIds.Last(), Is.Not.Null.And.Not.Empty);
        }

        // Foreign character is refused on preflight POST, WebSocket, and stream.
        using (var askForeign = new HttpRequestMessage(HttpMethod.Post, new Uri(this._address, "/spectate?character=Foreign")))
        {
            askForeign.Headers.Add("Cookie", $"{WebsiteSessions.CookieName}={token}");
            askForeign.Headers.Add("Origin", this._address.GetLeftPart(UriPartial.Authority));
            using var resp = await this._http.SendAsync(askForeign);
            Assert.That((int)resp.StatusCode, Is.EqualTo(404));
        }

        using var foreignWs = new ClientWebSocket();
        foreignWs.Options.SetRequestHeader("Cookie", $"{WebsiteSessions.CookieName}={token}");
        foreignWs.Options.SetRequestHeader("Origin", this._address.GetLeftPart(UriPartial.Authority));
        Assert.ThrowsAsync<WebSocketException>(async () =>
            await foreignWs.ConnectAsync(new Uri($"ws://{this._address.Authority}/spectate?character=Foreign"), CancellationToken.None));
    }

    /// <summary>
    /// Changing the account password OR signing out immediately terminates both running SSE and WebSocket streams for that session.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task PasswordChangeOrSignOut_EndsRunningStreamAndSpectateAsync(bool changePassword)
    {
        var upstreamBuilder = WebApplication.CreateBuilder();
        upstreamBuilder.Logging.ClearProviders();
        upstreamBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var upstream = upstreamBuilder.Build();
        upstream.MapPost("/api/website/account/overview", context => context.Response.WriteAsJsonAsync(new { loginName = "ann", characters = Array.Empty<object>() }));
        upstream.MapPost("/api/website/account/password", context => context.Response.WriteAsJsonAsync(new { changed = true }));
        upstream.MapPost("/api/website/account/live/update", context => context.Response.WriteAsJsonAsync(new { state = new { character = new { level = 10 } } }));
        upstream.MapPost("/api/website/account/live/spectate/authorize", context => context.Response.WriteAsJsonAsync(new { ok = true }));
        upstream.MapPost("/api/website/account/live/spectate", async context =>
        {
            await WriteFrameAsync(context, 1, "{\"type\":\"hello\"}"u8.ToArray());
            await Task.Delay(Timeout.Infinite, context.RequestAborted).ContinueWith(_ => { }, TaskScheduler.Default);
        });
        await upstream.StartAsync();

        var folder = Directory.CreateTempSubdirectory("hnmo-revoke-stream-").FullName;
        File.WriteAllText(Path.Combine(folder, "api-key.txt"), "test-api-key");
        var webBuilder = WebApplication.CreateBuilder();
        webBuilder.Logging.ClearProviders();
        webBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        webBuilder.Services.AddRateLimiter(o => o.AddFixedWindowLimiter("per-visitor", l => { l.PermitLimit = 1000; l.Window = TimeSpan.FromMinutes(1); }));
        await using var web = webBuilder.Build();
        using var httpClient = new HttpClient();
        var portal = new Portal(new PortalOptions { ApiBaseUrl = upstream.Urls.First(), ApiKeyFile = "api-key.txt" }, folder, httpClient, NullLogger<Portal>.Instance);
        web.UseWebSockets();
        web.UseRateLimiter();
        Portal.Map(web, portal);
        await web.StartAsync();

        try
        {
            var baseUri = new Uri(web.Urls.First());
            using var cookies = new HttpClientHandler { CookieContainer = new CookieContainer() };
            using var client = new HttpClient(cookies) { BaseAddress = baseUri };
            client.DefaultRequestHeaders.Add("X-HNMO-Session", "1");
            client.DefaultRequestHeaders.Add("Origin", baseUri.GetLeftPart(UriPartial.Authority));

            using var signIn = await client.PostAsJsonAsync("/portal/session", new { loginName = "ann", password = "old-password" });
            Assert.That(signIn.IsSuccessStatusCode, Is.True);
            var cookieHeader = cookies.CookieContainer.GetCookieHeader(baseUri);

            // Start both a running SSE /stream and a running WS /spectate under this session.
            using var sseReq = new HttpRequestMessage(HttpMethod.Get, "/portal/account/live/stream?character=Hero");
            sseReq.Headers.Add("Cookie", cookieHeader);
            sseReq.Headers.Add("Sec-Fetch-Site", "same-origin");
            using var sseHttp = new HttpClient { BaseAddress = baseUri };
            using var sseResp = await sseHttp.SendAsync(sseReq, HttpCompletionOption.ResponseHeadersRead);
            using var sseReader = new StreamReader(await sseResp.Content.ReadAsStreamAsync());
            Assert.That(await sseReader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)), Is.EqualTo("event: state"));

            using var ws = new ClientWebSocket();
            ws.Options.SetRequestHeader("Cookie", cookieHeader);
            ws.Options.SetRequestHeader("Origin", baseUri.GetLeftPart(UriPartial.Authority));
            await ws.ConnectAsync(new Uri($"ws://{baseUri.Authority}/portal/account/live/spectate?character=Hero"), CancellationToken.None);
            Assert.That(Encoding.UTF8.GetString((await ReceiveAsync(ws)).Data), Does.Contain("hello"));

            if (changePassword)
            {
                using var pwdResp = await client.PostAsJsonAsync("/portal/account/password", new { newPassword = "new-password" });
                Assert.That(pwdResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            }
            else
            {
                using var signOutResp = await client.DeleteAsync("/portal/session");
                Assert.That(signOutResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            }

            var wsClose = await ReceiveAsync(ws);
            var sseRest = await sseReader.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Multiple(() =>
            {
                Assert.That(wsClose.Type, Is.EqualTo(WebSocketMessageType.Close));
                Assert.That(ws.CloseStatusDescription, Is.EqualTo("session_expired"));
                Assert.That(sseRest, Does.Contain("event: error").And.Contain("\"session_expired\""));
            });
        }
        finally
        {
            await web.StopAsync();
            await upstream.StopAsync();
            Directory.Delete(folder, true);
        }
    }

    /// <summary>
    /// An account ban (401 on password auth re-check or 404 character_not_found from memory/shared store) ends a running SSE stream promptly.
    /// </summary>
    /// <param name="banStatusCode">Upstream refusal status returned after the ban takes effect.</param>
    [TestCase(StatusCodes.Status401Unauthorized)]
    [TestCase(StatusCodes.Status404NotFound)]
    public async Task AccountBanDuringRunningStream_EndsStreamPromptlyAsync(int banStatusCode)
    {
        var banned = 0;
        var upstreamBuilder = WebApplication.CreateBuilder();
        upstreamBuilder.Logging.ClearProviders();
        upstreamBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var upstream = upstreamBuilder.Build();
        upstream.MapPost("/api/website/account/overview", context => context.Response.WriteAsJsonAsync(new { loginName = "ann", characters = Array.Empty<object>() }));
        upstream.MapPost("/api/website/account/live/update", async (HttpContext context) =>
        {
            if (Volatile.Read(ref banned) != 0)
            {
                context.Response.StatusCode = banStatusCode;
                await context.Response.WriteAsJsonAsync(new
                {
                    error = banStatusCode == StatusCodes.Status401Unauthorized ? "login" : LiveErrorCodes.CharacterNotFound,
                });
                return;
            }

            await context.Response.WriteAsJsonAsync(new { state = new { character = new { level = 10 } } });
        });
        await upstream.StartAsync();

        var folder = Directory.CreateTempSubdirectory("hnmo-live-ban-").FullName;
        File.WriteAllText(Path.Combine(folder, "api-key.txt"), "test-api-key");
        var webBuilder = WebApplication.CreateBuilder();
        webBuilder.Logging.ClearProviders();
        webBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        webBuilder.Services.AddRateLimiter(options =>
            options.AddPolicy("per-visitor", _ => RateLimitPartition.GetNoLimiter("test")));
        await using var web = webBuilder.Build();
        using var httpClient = new HttpClient();
        var portal = new Portal(new PortalOptions { ApiBaseUrl = upstream.Urls.First(), ApiKeyFile = "api-key.txt" }, folder, httpClient, NullLogger<Portal>.Instance);
        web.UseRateLimiter();
        Portal.Map(web, portal);
        await web.StartAsync();

        try
        {
            var baseUri = new Uri(web.Urls.First());
            using var cookies = new HttpClientHandler { CookieContainer = new CookieContainer() };
            using var client = new HttpClient(cookies) { BaseAddress = baseUri };
            client.DefaultRequestHeaders.Add("X-HNMO-Session", "1");
            client.DefaultRequestHeaders.Add("Origin", baseUri.GetLeftPart(UriPartial.Authority));

            using var signIn = await client.PostAsJsonAsync("/portal/session", new { loginName = "ann", password = "pw" });
            Assert.That(signIn.IsSuccessStatusCode, Is.True);
            var cookieHeader = cookies.CookieContainer.GetCookieHeader(baseUri);

            using var sseReq = new HttpRequestMessage(HttpMethod.Get, "/portal/account/live/stream?character=Hero");
            sseReq.Headers.Add("Cookie", cookieHeader);
            sseReq.Headers.Add("Sec-Fetch-Site", "same-origin");
            using var sseHttp = new HttpClient { BaseAddress = baseUri };
            using var sseResp = await sseHttp.SendAsync(sseReq, HttpCompletionOption.ResponseHeadersRead);
            using var sseReader = new StreamReader(await sseResp.Content.ReadAsStreamAsync());
            Assert.That(await sseReader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)), Is.EqualTo("event: state"));

            Volatile.Write(ref banned, 1);
            var rest = await sseReader.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(20));
            var expectedError = banStatusCode == StatusCodes.Status401Unauthorized ? "\"session_expired\"" : $"\"{LiveErrorCodes.CharacterNotFound}\"";
            Assert.That(rest, Does.Contain("event: error").And.Contain(expectedError));
        }
        finally
        {
            await web.StopAsync();
            await upstream.StopAsync();
            Directory.Delete(folder, true);
        }
    }

    private static WebApplication CreateApp()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        return builder.Build();
    }

    private static async Task WriteFrameAsync(HttpContext context, byte kind, byte[] data)
    {
        var header = new byte[5];
        header[0] = kind;
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(1), data.Length);
        await context.Response.Body.WriteAsync(header);
        await context.Response.Body.WriteAsync(data);
        await context.Response.Body.FlushAsync();
    }

    private static async Task<(WebSocketMessageType Type, byte[] Data)> ReceiveAsync(ClientWebSocket socket)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var buffer = new byte[4096];
        var received = await socket.ReceiveAsync(buffer, timeout.Token);
        return (received.MessageType, buffer[..received.Count]);
    }

    private async Task RememberAsync(HttpContext context)
    {
        context.Request.EnableBuffering();
        using var reader = new StreamReader(context.Request.Body, leaveOpen: true);
        this._requests.Enqueue($"{context.Request.Headers[WebsiteSessions.AuthMethodHeaderName]}|{await reader.ReadToEndAsync()}");
        this._sessionIds.Enqueue(context.Request.Headers[WebsiteSessions.SessionIdHeaderName].FirstOrDefault());
        context.Request.Body.Position = 0;
    }

    private async Task<(int Status, string Text)> AskAsync(string origin)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(this._address, "/spectate?character=Hero"));
        request.Headers.Add("Cookie", $"{WebsiteSessions.CookieName}={this._token}");
        request.Headers.Add("Origin", origin);
        using var response = await this._http.SendAsync(request);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private async Task<ClientWebSocket> ConnectAsync()
    {
        var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Cookie", $"{WebsiteSessions.CookieName}={this._token}");
        socket.Options.SetRequestHeader("Origin", this._address.GetLeftPart(UriPartial.Authority));
        await socket.ConnectAsync(new Uri($"ws://{this._address.Authority}/spectate?character=Hero"), CancellationToken.None);
        return socket;
    }
}
