// The real actions of the host update flow (bridge/HostUpdateService.cs LauncherHostUpdateActions): the notice goes to
// every admin panel with the host secret, a step is written to save/logs/update.log, and the install asks the hub's
// update-check first: a refusal (403) or no hub is reported, never a started update. Nothing leaves this computer.
using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
[NonParallelizable]
public class HostUpdateActionsTests
{
    private string? _previousHub;
    private string _root = null!;
    private string _save = null!;

    [SetUp]
    public void SetUp()
    {
        this._previousHub = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB");
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "https://hub.example");
        this._root = Path.Combine(Path.GetTempPath(), "hnmo-hostupdate-actions-" + Guid.NewGuid().ToString("N"));
        this._save = Path.Combine(this._root, "save");
        Directory.CreateDirectory(this._save);
    }

    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", this._previousHub);
        if (Directory.Exists(this._root))
        {
            Directory.Delete(this._root, true);
        }
    }

    [Test]
    public async Task ARefusingHubIsReportedAndTheUpdaterIsNotStartedAsync()
    {
        var calls = new List<string>();
        var starts = 0;
        var actions = this.Actions(
            request =>
            {
                calls.Add(request.RequestUri!.AbsolutePath);
                return request.RequestUri.AbsolutePath == "/api/update-check"
                    ? new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("""{"error":"licence_withdrawn"}""", Encoding.UTF8, "application/json") }
                    : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"players":0,"saved":0}""", Encoding.UTF8, "application/json") };
            },
            () =>
            {
                starts++;
                return (true, "started");
            });

        var outcome = await actions.InstallAsync(CancellationToken.None);
        Assert.That(outcome.Kind, Is.EqualTo(HostUpdateOutcome.RefusedKind));
        Assert.That(outcome.Reason, Does.Contain("403").And.Contain("licence_withdrawn"));
        Assert.That(starts, Is.EqualTo(0));
        Assert.That(calls.Count(c => c == "/api/update-check"), Is.EqualTo(1));
        Assert.That(calls.First(), Is.EqualTo(LauncherHostUpdateActions.NoticePath), "the players are told and saved before the check");

        // The preparation asks the same check and says nothing in the game.
        calls.Clear();
        outcome = await actions.PrepareAsync(CancellationToken.None);
        Assert.That(outcome.Kind, Is.EqualTo(HostUpdateOutcome.RefusedKind));
        Assert.That(calls, Is.EqualTo(new[] { "/api/update-check" }));
    }

    [Test]
    public async Task NoOfferFromTheHubIsNotYetNotARefusalAsync()
    {
        var actions = this.Actions(
            request => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(request.RequestUri!.AbsolutePath == "/api/update-check" ? "{}" : """{"players":0,"saved":0}""", Encoding.UTF8, "application/json") },
            () => (true, "started"));

        var outcome = await actions.PrepareAsync(CancellationToken.None);
        Assert.That(outcome.Kind, Is.EqualTo(HostUpdateOutcome.NotYetKind));
        Assert.That(outcome.Reason, Does.Contain("no newer version"));
        Assert.That((await actions.InstallAsync(CancellationToken.None)).Kind, Is.EqualTo(HostUpdateOutcome.NotYetKind));
    }

    [Test]
    public async Task PausedAutoUpdatesFromHubReturnsPausedOutcomeWithoutErrorAsync()
    {
        var starts = 0;
        var actions = this.Actions(
            request => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    request.RequestUri!.AbsolutePath == "/api/update-check"
                        ? """{"available":false,"limits":{"enforce":false},"featurePolicy":null}"""
                        : """{"players":0,"saved":0}""",
                    Encoding.UTF8,
                    "application/json"),
            },
            () =>
            {
                starts++;
                return (true, "started");
            });

        var prepareOutcome = await actions.PrepareAsync(CancellationToken.None);
        Assert.That(prepareOutcome.Kind, Is.EqualTo(HostUpdateOutcome.PausedKind));
        Assert.That(starts, Is.EqualTo(0));

        var installOutcome = await actions.InstallAsync(CancellationToken.None);
        Assert.That(installOutcome.Kind, Is.EqualTo(HostUpdateOutcome.PausedKind));
        Assert.That(starts, Is.EqualTo(0));
    }

    [Test]
    public async Task AnUnreachableHubIsNotARefusalAsync()
    {
        var actions = this.Actions(
            request => request.RequestUri!.AbsolutePath == "/api/update-check"
                ? throw new HttpRequestException("No such host is known.")
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") },
            () => (true, "started"));

        var outcome = await actions.PrepareAsync(CancellationToken.None);
        Assert.That(outcome.Kind, Is.EqualTo(HostUpdateOutcome.FailedKind), "tried again at the next quiet time, not marked refused");
        Assert.That(outcome.Reason, Does.Contain("can't be reached"));
    }

    [Test]
    public async Task NoticesCarryTheHostSecretAndStepsAreLoggedAsync()
    {
        var seen = new List<(string Url, string? Token, string Body)>();
        var actions = this.Actions(
            request =>
            {
                seen.Add((request.RequestUri!.ToString(), request.Headers.TryGetValues("X-HNMO-Host-Token", out var v) ? v.Single() : null, request.Content!.ReadAsStringAsync().Result));
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"players":2,"saved":2}""") };
            },
            () => (true, "started"),
            ["http://127.0.0.1:18495", "http://127.0.0.1:18496"]);

        await actions.NoticeAsync(5, savePlayers: false, CancellationToken.None);
        Assert.That(seen.Select(s => s.Url), Is.EqualTo(new[] { "http://127.0.0.1:18495/api/host-setup/update-notice", "http://127.0.0.1:18496/api/host-setup/update-notice" }));
        Assert.That(seen.All(s => s.Token == "test-token"), Is.True);
        Assert.That(seen[0].Body, Does.Contain("\"minutesLeft\":5").And.Contain("\"savePlayers\":false"));

        seen.Clear();
        await actions.LogAsync("HNMO 1.0.6 is available", CancellationToken.None);
        Assert.That(File.ReadAllText(Path.Combine(this._save, "logs", "update.log")), Does.Contain("Host update: HNMO 1.0.6 is available").And.Contain(" +07:00 Host update:"), "stamped in the host's timezone");
        Assert.That(seen.Single().Url, Does.StartWith("http://127.0.0.1:18495/"), "the activity log of the main admin panel only");
        Assert.That(seen.Single().Body, Does.Contain("\"log\":\"HNMO 1.0.6 is available\""));
    }

    [Test]
    public void AFailedOrRolledBackInstallIsReadFromTheUpdatersResult()
    {
        var actions = this.Actions(_ => new HttpResponseMessage(HttpStatusCode.OK), () => (true, "started"));
        Assert.That(actions.LastInstallProblem(), Is.Null);
        Directory.CreateDirectory(Path.Combine(this._save, "updates"));
        File.WriteAllText(Path.Combine(this._save, "updates", "last.json"), """{"state":"rolled-back","message":"HNMO 1.0.6 didn't start"}""");
        Assert.That(actions.LastInstallProblem(), Is.EqualTo("HNMO 1.0.6 didn't start"));
        File.WriteAllText(Path.Combine(this._save, "updates", "last.json"), """{"state":"done","message":"Updated."}""");
        Assert.That(actions.LastInstallProblem(), Is.Null);
    }

    private LauncherHostUpdateActions Actions(Func<HttpRequestMessage, HttpResponseMessage> answer, Func<(bool Ok, string Message)> start, IReadOnlyList<string>? admins = null)
    {
        var handler = new Stub(answer);
        var updater = new HnmoUpdater(this._root, this._save, 8080, 8095, new Factory(handler), NullLogger.Instance, () => "aaaa1111bbbb2222", () => "cccc3333dddd4444");
        return new LauncherHostUpdateActions(updater, this._save, () => admins ?? ["http://127.0.0.1:18495"], "test-token", new HttpClient(handler, false), start, () => TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh"), NullLogger.Instance);
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(answer(request));
    }
}
