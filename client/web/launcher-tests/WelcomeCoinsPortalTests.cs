// <copyright file="WelcomeCoinsPortalTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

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
using Microsoft.Extensions.Configuration;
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
    /// An account made with Google goes the same way as the website's form, with the address Google has checked: it gets the
    /// coins, and the page hears when they failed.
    /// </summary>
    /// <param name="answer">The server's answer.</param>
    /// <param name="coins">The coins the page shows.</param>
    /// <param name="failed">Whether the page says that the coins couldn't be given.</param>
    [TestCase(Given, "1000 WCoinC", false)]
    [TestCase(Failed, "", true)]
    public async Task NewAccountWithGoogleAsync(string answer, string coins, bool failed)
    {
        var backend = new Backend(HttpStatusCode.Created, answer);

        var (status, body) = await SendAsync(backend, client => client.PostAsJsonAsync("/portal/google", new { credential = "google-token", loginName = "newbie", password = "secret1" }));

        Assert.That(status, Is.EqualTo(HttpStatusCode.OK), body.ToString());
        Assert.That(body.GetProperty("created").GetBoolean(), Is.True);
        Assert.That(body.GetProperty("coins").GetString(), Is.EqualTo(coins));
        Assert.That(body.GetProperty("coinsFailed").GetBoolean(), Is.EqualTo(failed));
        Assert.That(backend.Calls, Is.EqualTo(new[] { "GET /api/accounts/by-email", "POST /api/accounts" }), "The website never gives coins itself.");
        Assert.That(backend.Registration, Does.Contain("\"eMail\":\"player@example.test\""));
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

    /// <summary>A new account made with Google is registered the same way, so it gets the coins too.</summary>
    [Test]
    public async Task NewAccountWithGoogleAsync()
    {
        var backend = new Backend(HttpStatusCode.Created, Given);

        var (status, body) = await SendAsync(backend, client => client.PostAsJsonAsync("/portal/google", new { credential = "google-token", loginName = "newbie", password = "secret1" }));

        Assert.That(status, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(body.GetProperty("created").GetBoolean(), Is.True);
        Assert.That(body.GetProperty("coins").GetString(), Is.EqualTo("1000 WCoinC"));
        Assert.That(backend.Calls, Is.EqualTo(new[] { "GET /api/accounts/by-email", "POST /api/accounts" }));
    }

    /// <summary>The first start takes over what the host had set for the website, and leaves the rest of the file as it is.</summary>
    /// <param name="oldAmount">The old amount.</param>
    /// <param name="oldType">The old coin type.</param>
    /// <param name="amount">The amount afterwards.</param>
    /// <param name="type">The coin type afterwards.</param>
    [TestCase("250", null, 250, "WCoinC")]
    [TestCase("0", null, 0, "WCoinC")]
    [TestCase("-5", null, 0, "WCoinC")]
    [TestCase("70", "goblinpoints", 70, "GoblinPoints")]
    [TestCase(null, "WCoinP", 1000, "WCoinP")]
    public void FirstStartTakesTheOldAmountOver(string? oldAmount, string? oldType, int amount, string type)
    {
        this.WithSettings("""{"WebPort":8123,"SomethingNewer":{"a":1}}""", path =>
        {
            var settings = HostSettingsStore.TryLoad(path)!;

            Assert.That(OldWelcomeCoins.TakeOver(path, settings, false, Old(oldAmount, oldType)), Does.Contain($"{amount} {type}"));

            Assert.That((settings.WelcomeCoins, settings.WelcomeCoinType), Is.EqualTo((amount, type)));
            var saved = HostSettingsStore.TryLoad(path)!;
            Assert.That((saved.WelcomeCoins, saved.WelcomeCoinType, saved.WebPort), Is.EqualTo((amount, type, 8123)));
            using var file = JsonDocument.Parse(File.ReadAllText(path));
            Assert.That(file.RootElement.EnumerateObject().Select(value => value.Name), Is.EqualTo(new[] { "WebPort", "SomethingNewer", "WelcomeCoins", "WelcomeCoinType" }));
            Assert.That(Environment.GetEnvironmentVariable(HostSettingsStore.WelcomeCoinsWaitVariableName), Is.Null);

            // Only once: from now on the amount the host sets in the panel counts.
            saved.WelcomeCoins = 42;
            HostSettingsStore.Save(path, saved);
            Assert.That(OldWelcomeCoins.TakeOver(path, saved, false, Old(oldAmount, oldType)), Is.Null);
            Assert.That(HostSettingsStore.TryLoad(path)!.WelcomeCoins, Is.EqualTo(42));
        });
    }

    /// <summary>A file which this start made holds only the default amount, so the old one still counts.</summary>
    [Test]
    public void NewSettingsFileTakesTheOldAmountOver() => this.WithSettings(null, path =>
    {
        var settings = HostSettingsStore.LoadOrMigrate(path);

        Assert.That(OldWelcomeCoins.TakeOver(path, settings, true, Old("0", null)), Is.Not.Null);

        Assert.That(HostSettingsStore.TryLoad(path)!.WelcomeCoins, Is.Zero);
    });

    /// <summary>Without an old setting nothing is written, and the default counts.</summary>
    [Test]
    public void NoOldAmountChangesNothing() => this.WithSettings("""{"WebPort":8123}""", path =>
    {
        Assert.That(OldWelcomeCoins.TakeOver(path, HostSettingsStore.TryLoad(path)!, false, Old(null, null)), Is.Null);

        Assert.That(File.ReadAllText(path), Is.EqualTo("""{"WebPort":8123}"""));
        Assert.That(Environment.GetEnvironmentVariable(HostSettingsStore.WelcomeCoinsWaitVariableName), Is.Null);
    });

    /// <summary>An old setting which can't be understood or saved: the file stays, and the game servers are told to wait.</summary>
    /// <param name="oldAmount">The old amount.</param>
    /// <param name="oldType">The old coin type.</param>
    /// <param name="damaged">Whether the file becomes unreadable after it was read.</param>
    [TestCase("many", null, false)]
    [TestCase("250", "Zen", false)]
    [TestCase("250", null, true)]
    public void OldAmountWhichCannotBeTakenOverWaits(string oldAmount, string? oldType, bool damaged) => this.WithSettings("{}", path =>
    {
        var settings = HostSettingsStore.TryLoad(path)!;
        var content = damaged ? "{" : "{}";
        File.WriteAllText(path, content);

        Assert.That(OldWelcomeCoins.TakeOver(path, settings, false, Old(oldAmount, oldType)), Does.Contain("couldn't be taken over"));

        Assert.That(File.ReadAllText(path), Is.EqualTo(content));
        Assert.That(Environment.GetEnvironmentVariable(HostSettingsStore.WelcomeCoinsWaitVariableName), Is.EqualTo("1"));
    });

    /// <summary>
    /// The host changes the amount in the panel while HNMO runs, then switches a season in the HNMO window: the amount stays,
    /// also when the switch fails and the settings from before come back.
    /// </summary>
    /// <param name="works">Whether the season starts.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task SeasonSwitchKeepsTheAmountAsync(bool works)
    {
        var folder = Directory.CreateTempSubdirectory("hnmo-coins-switch-");
        try
        {
            var path = Path.Combine(folder.FullName, HostSettingsStore.FileName);
            HostSettingsStore.Save(path, new HostSettings { SeasonSixEnabled = true, ClassicEnabled = true });
            Assert.That(HostSettingsStore.TryLoad(path)!.WelcomeCoins, Is.EqualTo(1000));
            var panel = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(path))!; // another program saves
            panel["WelcomeCoins"] = 0;
            panel["WelcomeCoinType"] = "GoblinPoints";
            await File.WriteAllTextAsync(path, panel.ToJsonString());

            var decision = await HostWindowSupport.ApplyAsync(
                path,
                "classic",
                enabled: false,
                new HNMO.Integrity.SeasonAdmissionService(folder.FullName),
                () => new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                seasonNineDataAvailable: true,
                works ? null : _ => throw new OperationCanceledException(),
                CancellationToken.None);

            Assert.That(decision.Allowed, Is.EqualTo(works));
            var saved = HostSettingsStore.TryLoad(path)!;
            Assert.That((saved.ClassicEnabled, saved.WelcomeCoins, saved.WelcomeCoinType), Is.EqualTo((!works, 0, "GoblinPoints")));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    private static IConfiguration Old(string? amount, string? type) => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["StartingCoins"] = amount, ["StartingCoinType"] = type }.Where(value => value.Value is not null))
        .Build();

    private void WithSettings(string? content, Action<string> test)
    {
        var folder = Directory.CreateTempSubdirectory("hnmo-old-coins-");
        try
        {
            var path = Path.Combine(folder.FullName, HostSettingsStore.FileName);
            if (content is not null)
            {
                File.WriteAllText(path, content);
            }

            test(path);
        }
        finally
        {
            Environment.SetEnvironmentVariable(HostSettingsStore.WelcomeCoinsWaitVariableName, null);
            folder.Delete(true);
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
        Portal.Map(app, new Portal(new PortalOptions { ApiBaseUrl = $"{Uri.UriSchemeHttp}{Uri.SchemeDelimiter}api.test/", ApiKeyFile = "key", GoogleTokenInfoUrl = $"{Uri.UriSchemeHttp}{Uri.SchemeDelimiter}google.test/tokeninfo" }, folder, api, NullLogger<Portal>.Instance));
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

        public string Registration { get; private set; } = string.Empty;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/api/website/key-check")
            {
                return Answer(HttpStatusCode.OK, """{"ok":true,"roles":["Operator","Viewer"],"welcomeCoins":"1000 WCoinC"}""");
            }

            if (path == "/api/website/settings/public")
            {
                return Answer(HttpStatusCode.OK, """{"googleClientId":"client"}""");
            }

            if (path == "/tokeninfo")
            {
                var expires = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds();
                return Answer(HttpStatusCode.OK, $$"""{"aud":"client","iss":"accounts.google.com","exp":"{{expires}}","email":"player@example.test","email_verified":"true"}""");
            }

            if (path == "/api/accounts")
            {
                this.Registration = await request.Content!.ReadAsStringAsync(cancellationToken);
            }

            if (path == "/api/website/settings/public")
            {
                return Task.FromResult(Answer(HttpStatusCode.OK, """{"googleClientId":"client"}"""));
            }

            if (path == "/tokeninfo")
            {
                return Task.FromResult(Answer(HttpStatusCode.OK, $$"""{"iss":"accounts.google.com","aud":"client","email":"new@example.test","email_verified":"true","exp":"{{DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds()}}"}"""));
            }

            this.Calls.Add($"{request.Method} {path}");
            return path switch
            {
                "/api/accounts/by-email" => Answer(HttpStatusCode.NotFound, string.Empty),
                "/api/accounts" => Answer(create, createAnswer),
                "/api/website/account/welcome-coins" => Answer(second, secondAnswer),
                "/api/website/account/overview" => Answer(HttpStatusCode.OK, "{}"),
                "/api/accounts/by-email" => Answer(HttpStatusCode.NotFound, string.Empty),
                _ => Answer(HttpStatusCode.Forbidden, string.Empty),
            };
        }

        private static HttpResponseMessage Answer(HttpStatusCode status, string json) =>
            new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }
}
