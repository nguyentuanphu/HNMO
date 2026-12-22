// <copyright file="WelcomeCoinsPortalTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// i393: the game server gives a new account its welcome coins. The website only passes on what it got: its key has no
/// right to give coins and needs none.
/// </summary>
[TestFixture]
public class WelcomeCoinsPortalTests
{
    private const string Given = """{"coins":"1000 WCoinC","coinsFailed":false}""";
    private const string Failed = """{"coins":"","coinsFailed":true}""";
    private const string Nothing = """{"coins":"","coinsFailed":false}""";

    /// <summary>A key with the role Operator alone is enough, and the page shows the amount of the server.</summary>
    [Test]
    public async Task OperatorKeyIsEnoughAndTheAmountComesFromTheServerAsync()
    {
        var backend = new Backend(HttpStatusCode.Created, Given);

        var (status, body) = await SendAsync(backend, client => client.GetAsync("/portal/status"));

        Assert.That(status, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(body.GetProperty("ready").GetBoolean(), Is.True);
        Assert.That(body.GetProperty("startingCoins").GetString(), Is.EqualTo("1000 WCoinC"));
    }

    /// <summary>What the server answers to a registration is what the page gets.</summary>
    /// <param name="answer">The server's answer.</param>
    /// <param name="coins">The coins the page shows.</param>
    /// <param name="failed">Whether the page says that the coins couldn't be given.</param>
    [TestCase(Given, "1000 WCoinC", false)]
    [TestCase(Nothing, "", false)]
    [TestCase(Failed, "", true)]
    public async Task NewAccountAsync(string answer, string coins, bool failed)
    {
        var backend = new Backend(HttpStatusCode.Created, answer);

        var (status, body) = await RegisterAsync(backend);

        Assert.That(status, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(body.GetProperty("created").GetBoolean(), Is.True);
        Assert.That(body.GetProperty("coins").GetString(), Is.EqualTo(coins));
        Assert.That(body.GetProperty("coinsFailed").GetBoolean(), Is.EqualTo(failed));
        Assert.That(backend.Calls, Is.EqualTo(new[] { "POST /api/accounts" }), "The website never gives coins itself.");
    }

    /// <summary>
    /// The name exists: with its password it is the player's second try, and the server gives what was missed; with a
    /// wrong password, or when nothing was missed, the name is taken. When the server can't answer, the page never tells
    /// players that somebody else has their account.
    /// </summary>
    /// <param name="second">The server's status for the second try.</param>
    /// <param name="answer">The server's answer.</param>
    /// <param name="expected">What the page gets.</param>
    /// <param name="failed">Whether the page says that the coins couldn't be given.</param>
    [TestCase(HttpStatusCode.OK, Given, HttpStatusCode.OK, false)]
    [TestCase(HttpStatusCode.OK, Failed, HttpStatusCode.OK, true)]
    [TestCase(HttpStatusCode.OK, Nothing, HttpStatusCode.Conflict, false)]
    [TestCase(HttpStatusCode.Unauthorized, """{"error":"login"}""", HttpStatusCode.Conflict, false)]
    [TestCase(HttpStatusCode.InternalServerError, "", HttpStatusCode.ServiceUnavailable, false)]
    [TestCase(HttpStatusCode.ServiceUnavailable, "", HttpStatusCode.ServiceUnavailable, false)]
    public async Task SecondTryAsync(HttpStatusCode second, string answer, HttpStatusCode expected, bool failed)
    {
        var backend = new Backend(HttpStatusCode.Conflict, string.Empty, second, answer);

        var (status, body) = await RegisterAsync(backend);

        Assert.That(status, Is.EqualTo(expected));
        Assert.That(backend.Calls, Is.EqualTo(new[] { "POST /api/accounts", "POST /api/website/account/welcome-coins" }));
        if (expected == HttpStatusCode.OK)
        {
            Assert.That(body.GetProperty("created").GetBoolean(), Is.True);
            Assert.That(body.GetProperty("coinsFailed").GetBoolean(), Is.EqualTo(failed));
        }
    }

    private static Task<(HttpStatusCode Status, JsonElement Body)> RegisterAsync(Backend backend) =>
        SendAsync(backend, client => client.PostAsJsonAsync("/portal/register", new { loginName = "newbie", password = "secret1" }));

    private static async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(Backend backend, Func<HttpClient, Task<HttpResponseMessage>> send)
    {
        var folder = Path.Combine(Path.GetTempPath(), "hnmo-portal-coins-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "key"), "operator-key");

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls($"{Uri.UriSchemeHttp}{Uri.SchemeDelimiter}127.0.0.1:0");
        builder.Services.AddRateLimiter(options => options.AddFixedWindowLimiter("per-visitor", limiter => { limiter.PermitLimit = 1000; limiter.Window = TimeSpan.FromMinutes(1); }));
        await using var app = builder.Build();
        using var api = new HttpClient(backend);
        app.UseRouting();
        app.UseRateLimiter();
        Portal.Map(app, new Portal(new PortalOptions { ApiBaseUrl = $"{Uri.UriSchemeHttp}{Uri.SchemeDelimiter}api.test/", ApiKeyFile = "key" }, folder, api, NullLogger<Portal>.Instance));
        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };
            using var response = await send(client);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return (response.StatusCode, document.RootElement.Clone());
        }
        finally
        {
            await app.StopAsync();
            Directory.Delete(folder, true);
        }
    }

    /// <summary>The game server: its key check names the role Operator only, and it refuses every grant of the website.</summary>
    private sealed class Backend(HttpStatusCode create, string createAnswer, HttpStatusCode second = HttpStatusCode.OK, string secondAnswer = "") : HttpMessageHandler
    {
        public List<string> Calls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/api/website/key-check")
            {
                return Task.FromResult(Answer(HttpStatusCode.OK, """{"ok":true,"roles":["Operator","Viewer"],"welcomeCoins":"1000 WCoinC"}"""));
            }

            this.Calls.Add($"{request.Method} {path}");
            return Task.FromResult(path switch
            {
                "/api/accounts" => Answer(create, createAnswer),
                "/api/website/account/welcome-coins" => Answer(second, secondAnswer),
                "/api/website/account/overview" => Answer(HttpStatusCode.OK, "{}"),
                _ => Answer(HttpStatusCode.Forbidden, string.Empty),
            });
        }

        private static HttpResponseMessage Answer(HttpStatusCode status, string json) =>
            new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }
}
