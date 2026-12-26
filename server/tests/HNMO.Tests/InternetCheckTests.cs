// <copyright file="InternetCheckTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Interfaces;

/// <summary>The host's side of the internet check: which ports the hub is asked for, and what its answer means (i380).</summary>
[TestFixture]
[NonParallelizable]
public sealed class InternetCheckTests
{
    private static readonly int[] AllFour =
    [
        8080, 8095, 55432, 54405,
        44405, 44406, 45901, 45902, 45903, 45980,
        44506, 46001, 46002, 46080,
        44606, 46101, 46180,
        44706, 46201, 46280,
    ];

    private DirectoryInfo _folder = null!;
    private string? _hub;
    private string? _stateFile;
    private string _machine = string.Empty;

    /// <summary>Uses an own state file and a hub which doesn't exist.</summary>
    [SetUp]
    public void SetUp()
    {
        this._folder = Directory.CreateTempSubdirectory("hnmo-internet-check-");
        this._hub = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "http://hub.test");
        this._stateFile = DeveloperHub.StateFile;
        this._machine = DeveloperHub.MachineId;
        DeveloperHub.StateFile = Path.Combine(this._folder.FullName, "developer-hub.json");
        DeveloperHub.MachineId = "0123456789abcdef";
        DeveloperHub.ResetMemoryState();
    }

    /// <summary>Restores everything.</summary>
    [TearDown]
    public void TearDown()
    {
        HostFeatureSource.Use(null);
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, this._hub);
        DeveloperHub.StateFile = this._stateFile;
        DeveloperHub.MachineId = this._machine;
        DeveloperHub.ResetMemoryState();
        this._folder.Delete(true);
    }

    /// <summary>All running seasons are asked for, and never the admin panel, the database or the web game's inner ports.</summary>
    [Test]
    public void AsksForThePublicPortsOfTheRunningSeasons()
    {
        var plan = Plan(new HostSettings(), AllFour);

        Assert.That(plan.Request!["seasons"]!.AsArray().Select(s => (string)s!), Is.EqualTo(new[] { "s6", "s9", "arena", "classic" }));
        Assert.That((int)plan.Request["webPort"]!, Is.EqualTo(8080));
        Assert.That((int)plan.Request["connectPort"]!, Is.EqualTo(44406));
        Assert.That(plan.Request["gamePorts"]!.AsArray().Select(p => (int)p!), Is.EqualTo(new[] { 45901, 45902, 45903 }));
        Assert.That((int)plan.Request["chatPort"]!, Is.EqualTo(45980));
        Assert.That((bool)plan.Request["includeClassicConnect"]!, Is.True);
        Assert.That(plan.Request.ToJsonString(), Does.Not.Contain("8095").And.Not.Contain("55432").And.Not.Contain("54405"));
        Assert.That(plan.NotTested, Is.Empty);
    }

    /// <summary>A season which doesn't run isn't asked for; a host with Classic only gets Classic only.</summary>
    [Test]
    public void AsksOnlyForSeasonsWhichRun()
    {
        var plan = Plan(new HostSettings { WebPort = 8180 }, [8180, 44706, 46201]);

        Assert.That(plan.Request!["seasons"]!.AsArray().Select(s => (string)s!), Is.EqualTo(new[] { "classic" }));
        Assert.That(plan.Request.ContainsKey("chatPort"), Is.True, "the hub tries the usual port when it isn't named");
        Assert.That(plan.Request["chatPort"], Is.Null);
        Assert.That(plan.Request.ContainsKey("webPort"), Is.True);
        Assert.That(plan.Request["webPort"], Is.Null, "the hub refuses the whole check for a port it doesn't know");
        Assert.That(plan.NotTested.Select(i => (i.Role, i.Port, i.State)), Does.Contain(("web", 8180, InternetCheckState.NotTested)));
        var nothing = Plan(new HostSettings(), [8080, 8095]);
        Assert.That(nothing.Request, Is.Null, "no season runs");
        Assert.That(nothing.NotTested, Is.Empty);
    }

    /// <summary>The hub takes six game servers; the others are named as not tested, not left out silently.</summary>
    [Test]
    public void NamesGameServersBeyondTheHubsLimit()
    {
        var plan = Plan(new HostSettings(), [44406, .. Enumerable.Range(45901, 8)]);

        Assert.That(plan.Request!["gamePorts"]!.AsArray(), Has.Count.EqualTo(6));
        Assert.That(plan.NotTested.Where(i => i.Role == "game").Select(i => i.Port), Is.EqualTo(new[] { 45907, 45908 }));
    }

    /// <summary>A list port which the hub doesn't know would let it refuse everything: all public ports are named as not tested.</summary>
    [Test]
    public void AChangedListPortIsNamedAsNotTested()
    {
        var plan = Plan(new HostSettings { ConnectServerPort = 40000 }, [8080, 40000, 45901, 45980]);

        Assert.That(plan.Request, Is.Null);
        Assert.That(plan.NotTested.Select(i => (i.Role, i.Port)), Is.EquivalentTo(new[] { ("web", 8080), ("connect", 40000), ("game", 45901), ("chat", 45980) }));
    }

    /// <summary>After a changed setting without a restart the season still runs, on its old list port.</summary>
    [Test]
    public void ASeasonWithAnotherListPortStillRuns()
    {
        var plan = Plan(new HostSettings { ConnectServerPort = 44410 }, [8080, 44406, 45901, 45980]);

        Assert.That(plan.Request!["seasons"]!.AsArray().Select(s => (string)s!), Is.EqualTo(new[] { "s6" }));
        Assert.That(plan.NotTested.Single().Role, Is.EqualTo("connect"));
        Assert.That(plan.NotTested.Single().HelpEn, Does.Contain("restart"));
        Assert.That(plan.Read(JsonNode.Parse("""{"items":[{"role":"connect","realm":"s6","port":44410,"status":"fail"}]}""")), Is.Empty);
    }

    /// <summary>Behind an own web server or a tunnel the web game listens on this computer only: that is not a closed port.</summary>
    [Test]
    public void AWebGameBehindAnOwnWebServerIsNotCalledClosed()
    {
        var plan = InternetCheckPlan.Create(
            new HostSettings(),
            [new IPEndPoint(IPAddress.Loopback, 8080), new IPEndPoint(IPAddress.IPv6Any, 44406), new IPEndPoint(IPAddress.Any, 45901), new IPEndPoint(IPAddress.Any, 45980)]);

        Assert.That(plan.Request!["webPort"], Is.Null);
        Assert.That(plan.NotTested.Single().Role, Is.EqualTo("web"));
        Assert.That(plan.NotTested.Single().En, Does.Contain("only on this computer"));
        Assert.That(Plan(new HostSettings(), [44406, 45901, 45980]).Request!["webPort"], Is.Null, "nothing listens there");
    }

    /// <summary>What isn't tried is said, so that nobody reads that everything is open.</summary>
    [Test]
    public void UnusualGameAndChatPortsAreNamed()
    {
        var old = Plan(new HostSettings(), [8080, 44406, 55901, 55980]);
        Assert.That(old.NotTested.Select(i => (i.Role, i.Season, i.Port)), Is.EquivalentTo(new[] { ("game", (string?)"s6", 0), ("chat", "s6", 0) }));

        var different = Plan(new HostSettings(), [8080, 44406, 45901, 45981, 44506, 46001, 46080]);
        Assert.That((int)different.Request!["chatPort"]!, Is.EqualTo(45980));
        Assert.That(different.NotTested.Select(i => (i.Role, i.Season, i.Port)), Is.EqualTo(new[] { ("chat", (string?)"s6", 45981) }));
    }

    /// <summary>The admin panels and the database are never tried, wherever the host put them.</summary>
    [Test]
    public void NeverAsksForTheAdminPanelsOrTheDatabase()
    {
        var plan = Plan(new HostSettings { AdminPort = 45950, DatabasePort = 45960 }, [8080, 44406, 45901, 45950, 45951, 45953, 45960, 45980]);
        Assert.That(plan.Request!["gamePorts"]!.AsArray().Select(p => (int)p!), Is.EqualTo(new[] { 45901 }));

        var sharedPlan = Plan(
            new HostSettings { AdminPort = 45950, DatabasePort = 45960, StandaloneSharedHostMode = true },
            [8080, 44406, 45901, 45950, 45951, 45952, 45953, 45954, 45960, 45980]);
        Assert.That(sharedPlan.Request!["gamePorts"]!.AsArray().Select(p => (int)p!), Is.EqualTo(new[] { 45901 }));
    }

    /// <summary>Only a website which the host really set with https is opened.</summary>
    /// <param name="address">The host's setting.</param>
    /// <param name="domain">What the hub is asked to open.</param>
    [TestCase("https://play.example.com/game", "https://play.example.com")]
    [TestCase("http://play.example.com", null)]
    [TestCase("play.example.com", null)]
    [TestCase("localhost", null)]
    [TestCase("https://localhost", null)]
    [TestCase("https://192.168.1.5", null)]
    [TestCase("https://play.example.com:8443", null)]
    [TestCase("https://user:secret@play.example.com", null)]
    public void OpensOnlyAnHttpsWebsite(string address, string? domain) =>
        Assert.That((string?)Plan(new HostSettings { PublicAddress = address }, AllFour).Request!["domain"], Is.EqualTo(domain));

    /// <summary>Not every season has the same number of game servers: ports on which nothing listens here aren't reported as closed.</summary>
    [Test]
    public void LeavesOutPortsWhichNobodyUses()
    {
        var plan = Plan(new HostSettings(), AllFour);
        var items = plan.Read(JsonNode.Parse("""
            {"items":[
              {"role":"connect","realm":"classic","port":44706,"status":"pass","detailEn":"open","detailVi":"mở"},
              {"role":"game","realm":"classic","port":46201,"status":"fail","detailEn":"closed","detailVi":"đóng","remediationEn":"help","remediationVi":"giúp"},
              {"role":"game","realm":"classic","port":46202,"status":"fail","detailEn":"closed","detailVi":"đóng"},
              {"role":"classicConnect","realm":"classic","port":44705,"status":"fail","detailEn":"closed","detailVi":"đóng"},
              {"role":"httpsRoot","realm":null,"port":443,"status":"untested","detailEn":"behind","detailVi":"sau"},
              {"role":7,"port":"x"}, null, "text"
            ]}
            """));

        Assert.That(items, Is.EqualTo(new[]
        {
            new InternetCheckItem("connect", "classic", 44706, InternetCheckState.Open, "open", "mở"),
            new InternetCheckItem("game", "classic", 46201, InternetCheckState.Closed, "closed", "đóng", "help", "giúp"),
            new InternetCheckItem("httpsRoot", null, 443, InternetCheckState.NotTested, "behind", "sau"),
        }));
        Assert.That(plan.Read(JsonNode.Parse("[1]")), Is.Empty);
        Assert.That(plan.Read(null), Is.Empty);
    }

    /// <summary>The request carries the signed link and nothing which the check doesn't need.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SendsTheSignedLinkAndNothingElse()
    {
        SaveLink();
        var hub = new Hub((HttpStatusCode.OK, """{"items":[{"role":"web","realm":null,"port":8080,"status":"pass","detailEn":"open","detailVi":"mở"}]}"""));

        var result = await DeveloperHub.CheckFromInternetAsync(Plan(new HostSettings(), AllFour), new HttpClient(hub)).ConfigureAwait(false);

        Assert.That(result.ProblemEn, Is.Null);
        Assert.That(result.Items.Single().State, Is.EqualTo(InternetCheckState.Open));
        Assert.That(hub.Addresses.Single(), Is.EqualTo("http://hub.test/api/reachability"));
        var sent = hub.Bodies.Single();
        Assert.That((string)sent["machine"]!, Is.EqualTo("linked-machine"), "the link names the computer it was made for");
        Assert.That((string)sent["receipt"]!["payload"]!, Is.EqualTo("cGF5bG9hZA=="));
        Assert.That((string)sent["receipt"]!["signature"]!, Is.EqualTo("c2lnbmF0dXJl"));
        Assert.That(sent.Select(p => p.Key), Is.EquivalentTo(new[] { "machine", "receipt", "seasons", "webPort", "connectPort", "includeClassicConnect", "gamePorts", "chatPort" }));
    }

    /// <summary>A website which can't be checked doesn't keep the ports from being checked.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AWrongWebsiteDoesNotStopThePorts()
    {
        SaveLink();
        var hub = new Hub(
            (HttpStatusCode.Forbidden, """{"error":"domain-target-forbidden","detailEn":"points elsewhere","detailVi":"trỏ nơi khác"}"""),
            (HttpStatusCode.OK, """{"items":[{"role":"web","port":8080,"status":"pass","detailEn":"open","detailVi":"mở"}]}"""));

        var plan = Plan(new HostSettings { PublicAddress = "https://play.example.com" }, AllFour);
        var result = await DeveloperHub.CheckFromInternetAsync(plan, new HttpClient(hub)).ConfigureAwait(false);

        Assert.That(hub.Bodies[0].ContainsKey("domain"), Is.True);
        Assert.That(hub.Bodies[1].ContainsKey("domain"), Is.False);
        Assert.That(result.Items.Select(i => (i.Role, i.State, i.Vi)), Is.EqualTo(new[] { ("web", InternetCheckState.Open, "mở"), ("httpsRoot", InternetCheckState.NotTested, "trỏ nơi khác") }));
    }

    /// <summary>Whatever goes wrong, the host reads a reason in both languages, and never the details of an error.</summary>
    /// <param name="status">The hub's answer.</param>
    /// <param name="body">The hub's text.</param>
    /// <param name="english">What the host reads.</param>
    /// <returns>The task.</returns>
    [TestCase(HttpStatusCode.TooManyRequests, """{"error":"limit","detailEn":"Too many checks.","detailVi":"Quá nhiều lần."}""", "Too many checks.", "Quá nhiều lần.")]
    [TestCase(HttpStatusCode.NotFound, "<html>not found</html>", "can't do this check yet", "Hub chưa hỗ trợ kiểm tra này.")]
    [TestCase(HttpStatusCode.NotFound, """{"error":"not_found","detailEn":"Not Found"}""", "can't do this check yet", "Hub chưa hỗ trợ kiểm tra này.")]
    [TestCase(HttpStatusCode.InternalServerError, "", "try again later", "thử lại sau")]
    [TestCase(HttpStatusCode.OK, "<html>", "try again later", "thử lại sau")]
    [TestCase(null, "secret details", "can't be reached", "không kết nối được Hub")]
    public async Task SaysWhyTheCheckWasNotPossible(HttpStatusCode? status, string body, string english, string vietnamese)
    {
        SaveLink();
        var result = await DeveloperHub.CheckFromInternetAsync(Plan(new HostSettings(), AllFour), new HttpClient(new Hub((status, body)))).ConfigureAwait(false);

        Assert.That(result.Items, Is.Empty);
        Assert.That(result.ProblemEn, Does.Contain(english).And.Not.Contain("secret").And.Not.Contain("<"));
        Assert.That(result.ProblemVi, Does.Contain(vietnamese).And.Not.EqualTo(result.ProblemEn));
    }

    /// <summary>The check follows the open-ports rule: when locked for the host (even if linked), nothing is sent to the Hub.</summary>
    /// <param name="isLinked">Whether the host is linked to a Hub account.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task FollowsOpenPortsRuleAndSendsNothingWhenLockedAsync(bool isLinked)
    {
        SaveLink();
        var hub = new Hub((HttpStatusCode.OK, """{"items":[{"role":"web","port":8080,"status":"pass","detailEn":"open","detailVi":"mở"}]}"""));
        var switches = isLinked
            ? new HostFeatureSwitches(new Dictionary<string, bool> { [HostFeatureKeys.OpenPorts] = false })
            : null;
        HostFeatureSource.Use(now => new HostFeatureRules(isLinked, null, now, hostSwitches: switches));

        var lockedResult = await DeveloperHub.CheckFromInternetAsync(Plan(new HostSettings(), AllFour), new HttpClient(hub)).ConfigureAwait(false);
        Assert.That(lockedResult.Items, Is.Empty);
        Assert.That(lockedResult.ProblemEn, Is.Not.Null.And.Not.Empty);
        Assert.That(lockedResult.ProblemVi, Is.Not.Null.And.Not.Empty.And.Not.EqualTo(lockedResult.ProblemEn));
        Assert.That(hub.Bodies, Is.Empty, "must not query the Hub when open-ports is locked");

        HostFeatureSource.Use(now => new HostFeatureRules(true, null, now));
        var unlockedResult = await DeveloperHub.CheckFromInternetAsync(Plan(new HostSettings(), AllFour), new HttpClient(hub)).ConfigureAwait(false);
        Assert.That(unlockedResult.ProblemEn, Is.Null);
        Assert.That(unlockedResult.Items.Single().State, Is.EqualTo(InternetCheckState.Open));
        Assert.That(hub.Bodies, Has.Count.EqualTo(1));
    }

    /// <summary>Without a link, without a running season or with the hub off, nothing is sent.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SendsNothingWhenThereIsNothingToAsk()
    {
        var hub = new Hub();
        var plan = Plan(new HostSettings(), AllFour);
        Assert.That((await DeveloperHub.CheckFromInternetAsync(plan, new HttpClient(hub)).ConfigureAwait(false)).ProblemEn, Does.Contain("not linked"));

        SaveLink();
        Assert.That((await DeveloperHub.CheckFromInternetAsync(Plan(new HostSettings(), []), new HttpClient(hub)).ConfigureAwait(false)).ProblemEn, Does.Contain("No season"));

        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
        Assert.That((await DeveloperHub.CheckFromInternetAsync(plan, new HttpClient(hub)).ConfigureAwait(false)).ProblemEn, Does.Contain("off"));
        Assert.That(hub.Bodies, Is.Empty);
    }

    private static InternetCheckPlan Plan(HostSettings settings, IEnumerable<int> ports) =>
        InternetCheckPlan.Create(settings, ports.Select(p => new IPEndPoint(IPAddress.Any, p)));

    private static void SaveLink() => File.WriteAllText(
        DeveloperHub.StateFile!,
        """{"HostAccountLink":{"Payload":"cGF5bG9hZA==","Signature":"c2lnbmF0dXJl","Machine":"linked-machine"}}""");

    private sealed class Hub(params (HttpStatusCode? Status, string Body)[] answers) : HttpMessageHandler
    {
        private int _next;

        public List<string> Addresses { get; } = [];

        public List<JsonObject> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Addresses.Add(request.RequestUri!.ToString());
            this.Bodies.Add(JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken).ConfigureAwait(false))!.AsObject());
            var (status, body) = answers[this._next++];
            return status is { } code
                ? new HttpResponseMessage(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") }
                : throw new HttpRequestException(body);
        }
    }
}
