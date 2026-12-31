// <copyright file="SeasonDiagnosticsEndpointTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HNMO.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>The figures of a season's own server, as the launcher's season panel asks for them.</summary>
[TestFixture]
[NonParallelizable]
public sealed class SeasonDiagnosticsEndpointTests
{
    private const string Path = "/api/control/host-window/season-diagnostics";

    private static readonly string Secret = string.Concat(Enumerable.Repeat("0123456789abcdef", 4));

    /// <summary>The launcher gets exactly what the season measured; the web program adds and changes nothing.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task PassesOnWhatTheSeasonMeasuredAsync()
    {
        await using var env = await Env.StartAsync("s6");

        var answer = await env.Client.GetFromJsonAsync<JsonElement>($"{Path}?realm=s6");

        Assert.That(answer.GetProperty("running").GetBoolean(), Is.True);
        Assert.That(answer.GetProperty("measured").GetRawText(), Is.EqualTo(Env.Measured("s6")));
    }

    /// <summary>Another season's server on that port is not taken for the asked one.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnotherSeasonDoesNotCountAsync()
    {
        await using var env = await Env.StartAsync("s9");

        var answer = await env.Client.GetFromJsonAsync<JsonElement>($"{Path}?realm=s6");

        Assert.That(answer.GetProperty("running").GetBoolean(), Is.False);
        Assert.That(answer.GetProperty("measured").ValueKind, Is.EqualTo(JsonValueKind.Null));
    }

    /// <summary>A season which HNMO doesn't run is stopped, even if something still answers on its port.</summary>
    /// <param name="runs">Whether HNMO runs the season.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task TheLauncherKnowsWhetherItRunsAsync(bool runs)
    {
        await using var env = await Env.StartAsync("s6", launcherRuns: runs);

        var answer = await env.Client.GetFromJsonAsync<JsonElement>($"{Path}?realm=s6");

        Assert.That(answer.GetProperty("running").GetBoolean(), Is.EqualTo(runs));
        Assert.That(answer.GetProperty("measured").ValueKind, Is.EqualTo(runs ? JsonValueKind.Object : JsonValueKind.Null));
    }

    /// <summary>A server which was started by hand is asked itself.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AServerStartedByHandRunsAsync()
    {
        await using var env = await Env.StartAsync("s6", launcherRuns: false, launcherStarts: false);

        var answer = await env.Client.GetFromJsonAsync<JsonElement>($"{Path}?realm=s6");

        Assert.That(answer.GetProperty("running").GetBoolean(), Is.True);
        Assert.That(answer.GetProperty("measured").ValueKind, Is.EqualTo(JsonValueKind.Object));
    }

    /// <summary>Without the host token there is no answer, and an unknown season is refused.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task RefusesStrangersAndUnknownSeasonsAsync()
    {
        await using var env = await Env.StartAsync("s6");

        using var unknown = await env.Client.GetAsync($"{Path}?realm=nothing");
        Assert.That(unknown.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        env.Client.DefaultRequestHeaders.Remove(HostSetupSecret.HeaderName);
        using var stranger = await env.Client.GetAsync($"{Path}?realm=s6");
        Assert.That(stranger.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    private sealed class Env : IAsyncDisposable
    {
        private readonly WebApplication _season;
        private readonly WebApplication _web;
        private readonly HttpClient _http;
        private readonly string _root;

        private Env(WebApplication season, WebApplication web, HttpClient http, string root)
        {
            (this._season, this._web, this._http, this._root) = (season, web, http, root);
            this.Client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(web.Urls.Single()) };
            this.Client.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, Secret);
        }

        public HttpClient Client { get; }

        public static string Measured(string realm)
            => $$"""{"realm":"{{realm}}","players":3,"offlinePlayers":1,"bots":20,"activeMaps":5,"cpuPercent":4.2,"ramMb":742}""";

        public static async Task<Env> StartAsync(string answeringRealm, bool? launcherRuns = null, bool launcherStarts = true)
        {
            var root = Directory.CreateTempSubdirectory("hnmo-season-diag-").FullName;
            var season = Build();
            season.MapGet("/api/internal/host-window/diagnostics", (HttpContext ctx) =>
                ctx.Request.Headers[HostSetupSecret.HeaderName] == Secret
                    ? Results.Text(Measured(answeringRealm), "application/json")
                    : Results.StatusCode(StatusCodes.Status403Forbidden));
            await season.StartAsync();

            var options = new LauncherOptions { Enabled = launcherStarts, HostSetupToken = Secret, SavePath = root, AdminUrl = season.Urls.Single() };
            var http = new HttpClient(new HttpClientHandler { UseProxy = false });
            var web = Build();
            var launcher = launcherRuns is null ? null : new GameLauncher(options, root, web.Lifetime, NullLogger<GameLauncher>.Instance);
            launcher?.MarkRealmRunningForTest("s6", launcherRuns is true);
            ControlEndpoints.Map(web, launcher, null, options, root, root, http, NullLogger.Instance);
            await web.StartAsync();
            return new Env(season, web, http, root);
        }

        public async ValueTask DisposeAsync()
        {
            this.Client.Dispose();
            await this._web.DisposeAsync();
            await this._season.DisposeAsync();
            this._http.Dispose();
            Directory.Delete(this._root, true);
        }

        private static WebApplication Build()
        {
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHttpClient();
            return builder.Build();
        }
    }

    [Test]
    public void EvaluateStartPreflight_BlocksUncNetworkPath_WithLocalizedEnAndViGuidance()
    {
        var blocked = GameLauncher.EvaluateStartPreflight(@"\\Mac\Home\Downloads\HNMO\save");
        Assert.That(blocked.CanStart, Is.False);
        Assert.That(blocked.BlockersEn, Has.Some.Contains("local drive"));
        Assert.That(blocked.BlockersVi, Has.Some.Contains("ổ đĩa cục bộ"));

        var localPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "HNMO", "save");
        var local = GameLauncher.EvaluateStartPreflight(localPath);
        Assert.That(local.CanStart, Is.True);
        Assert.That(local.BlockersEn, Is.Empty);
    }
}
