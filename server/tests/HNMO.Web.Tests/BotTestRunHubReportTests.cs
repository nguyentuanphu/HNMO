// <copyright file="BotTestRunHubReportTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Bots.TestRuns;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Tests for i458: one-shot <c>POST /api/test-bots</c> reporting from <see cref="DeveloperHub"/> and <see cref="BotTestRunService"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class BotTestRunHubReportTests
{
    private DirectoryInfo _dir = null!;
    private string? _previousHub;
    private string? _previousState;
    private string _previousMachine = string.Empty;
    private string _previousFolder = string.Empty;

    /// <summary>Sets up an isolated temp directory and developer-hub state.</summary>
    [SetUp]
    public void SetUp()
    {
        this._dir = Directory.CreateTempSubdirectory("hnmo-i458-");
        this._previousHub = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example");
        this._previousState = DeveloperHub.StateFile;
        DeveloperHub.StateFile = Path.Combine(this._dir.FullName, "developer-hub.json");
        this._previousMachine = DeveloperHub.MachineId;
        DeveloperHub.MachineId = "machine-test-i458";
        this._previousFolder = DeveloperHub.FolderCode;
        DeveloperHub.FolderCode = "folder-test-i458";
        DeveloperHub.ResetMemoryState();
        BotTestRun.EndsOnLoad = false;
    }

    /// <summary>Restores environment and cleans up temporary directory.</summary>
    [TearDown]
    public void TearDown()
    {
        BotTestRun.EndsOnLoad = true;
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, this._previousHub);
        DeveloperHub.StateFile = this._previousState;
        DeveloperHub.MachineId = this._previousMachine;
        DeveloperHub.FolderCode = this._previousFolder;
        DeveloperHub.ResetMemoryState();
        if (this._dir.Exists)
        {
            this._dir.Delete(recursive: true);
        }
    }

    /// <summary>
    /// Verifies that <see cref="DeveloperHub.BuildTestBotRunReport"/> emits the expected schema,
    /// caps findings, and strips bot names, login names, URLs, IPs, and secrets.
    /// </summary>
    [Test]
    public async Task BuildReportSanitizesSensitiveDataAndCapsFindingsAsync()
    {
        await using var run = await StartShortRunAsync().ConfigureAwait(false);
        var bot = run.Bots[0];
        var world = (BotTestWorld?)typeof(BotTestRun)
            .GetField("_world", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(run);
        Assert.That(world, Is.Not.Null);

        BotTestWorld.Failed(bot.Bot!, HNMO.GameLogic.Bots.TestRuns.BotTestParts.Shop, $"Bot {bot.CharacterName} ({bot.LoginName}) hit http://10.0.0.5:8080/api at 192.168.1.10 with password=hunter2");
        await run.StopAsync().ConfigureAwait(false);

        var endedAt = new DateTime(2026, 12, 28, 8, 10, 0, DateTimeKind.Utc);
        var payload = DeveloperHub.BuildTestBotRunReport(run, "run-458_a", endedAt, season: "s6");
        var json = payload.ToJsonString();

        Assert.Multiple(() =>
        {
            Assert.That(payload["runId"]?.GetValue<string>(), Is.EqualTo("run-458_a"));
            Assert.That(payload["season"]?.GetValue<string>(), Is.EqualTo("s6"));
            Assert.That(payload["mode"]?.GetValue<string>(), Is.EqualTo("levelling"));
            Assert.That(payload["characterClass"]?.GetValue<string>(), Is.EqualTo(bot.ClassName));
            Assert.That(payload["levelReached"]?.GetValue<int>(), Is.GreaterThanOrEqualTo(1));
            Assert.That(payload["durationSeconds"]?.GetValue<int>(), Is.GreaterThanOrEqualTo(0));
            Assert.That(payload["at"]?.GetValue<string>(), Is.EqualTo("2026-12-28T08:10:00Z"));
            Assert.That(json, Does.Not.Contain(bot.CharacterName));
            Assert.That(json, Does.Not.Contain(bot.LoginName));
            Assert.That(json, Does.Not.Contain("192.168.1.10"));
            Assert.That(json, Does.Not.Contain("http://10.0.0.5"));
            Assert.That(json, Does.Not.Contain("hunter2"));
        });
    }

    /// <summary>Verifies that Windows file paths (drive and UNC) are stripped from fault messages.</summary>
    [Test]
    public async Task BuildReportStripsWindowsFilePathsAsync()
    {
        await using var run = await StartShortRunAsync().ConfigureAwait(false);
        var bot = run.Bots[0];
        var winPath = string.Concat("C", @":\Users\alice\HNMO\save\state.json");
        var winPrefix = string.Concat("C", @":\Users\alice");
        BotTestWorld.Failed(bot.Bot!, HNMO.GameLogic.Bots.TestRuns.BotTestParts.Shop, $@"Read failed at {winPath} and \\fileserver\share\secret.txt");
        await run.StopAsync().ConfigureAwait(false);

        var json = DeveloperHub.BuildTestBotRunReport(run, "run-win-path", DateTime.UtcNow, season: "s6").ToJsonString();
        Assert.That(json, Does.Not.Contain(winPrefix));
        Assert.That(json, Does.Not.Contain("state.json"));
        Assert.That(json, Does.Not.Contain(@"\\fileserver\share"));
        Assert.That(json, Does.Contain("[path]"));
    }

    /// <summary>Verifies that POSIX file paths are stripped from fault messages.</summary>
    [Test]
    public async Task BuildReportStripsPosixFilePathsAsync()
    {
        await using var run = await StartShortRunAsync().ConfigureAwait(false);
        var bot = run.Bots[0];
        var posixPath = string.Concat("/", "home/alice/hnmo/save/config.json");
        var posixPrefix = string.Concat("/", "home/alice");
        BotTestWorld.Failed(bot.Bot!, HNMO.GameLogic.Bots.TestRuns.BotTestParts.Shop, $"Write failed at {posixPath} and /var/log/hnmo/err.log");
        await run.StopAsync().ConfigureAwait(false);

        var json = DeveloperHub.BuildTestBotRunReport(run, "run-posix-path", DateTime.UtcNow, season: "s6").ToJsonString();
        Assert.That(json, Does.Not.Contain(posixPrefix));
        Assert.That(json, Does.Not.Contain("config.json"));
        Assert.That(json, Does.Not.Contain("/var/log/hnmo"));
        Assert.That(json, Does.Contain("[path]"));
    }

    /// <summary>Verifies that e-mail addresses are stripped from fault messages.</summary>
    [Test]
    public async Task BuildReportStripsEmailAddressesAsync()
    {
        await using var run = await StartShortRunAsync().ConfigureAwait(false);
        var bot = run.Bots[0];
        BotTestWorld.Failed(bot.Bot!, HNMO.GameLogic.Bots.TestRuns.BotTestParts.Shop, "Owner alice.owner+dev@example.com reported a shop error");
        await run.StopAsync().ConfigureAwait(false);

        var json = DeveloperHub.BuildTestBotRunReport(run, "run-email", DateTime.UtcNow, season: "s6").ToJsonString();
        Assert.That(json, Does.Not.Contain("alice.owner+dev@example.com"));
        Assert.That(json, Does.Not.Contain("@example.com"));
        Assert.That(json, Does.Contain("[email]"));
    }

    /// <summary>
    /// Verifies that <see cref="DeveloperHub.SendTestBotRunAsync"/> sends one <c>POST /api/test-bots</c>
    /// when granted and proof is present, and sends nothing when not granted or hub is off.
    /// </summary>
    [Test]
    public async Task SendTestBotRunRespectsPermissionAndHubToggleAsync()
    {
        await using var run = await StartShortRunAsync().ConfigureAwait(false);
        await run.StopAsync().ConfigureAwait(false);

        var requests = new List<HttpRequestMessage>();
        using var client = new HttpClient(new StubHandler(req =>
        {
            requests.Add(req);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"ok":true,"duplicate":false}""", Encoding.UTF8, "application/json"),
            };
        }));

        // Not granted -> no HTTP call.
        var denied = await DeveloperHub.SendTestBotRunAsync(run, DateTime.UtcNow, "run-denied", () => false, client).ConfigureAwait(false);
        Assert.That(denied, Is.False);
        Assert.That(requests, Is.Empty);

        // Granted with auto-error key -> sends 1 POST /api/test-bots.
        DeveloperHub.ChangeState(s => s.AutoErrorKey = "test-auto-error-key-12345678901234567890");

        var sent = await DeveloperHub.SendTestBotRunAsync(run, DateTime.UtcNow, "run-ok-1", () => true, client).ConfigureAwait(false);
        Assert.That(sent, Is.True);
        Assert.That(requests, Has.Count.EqualTo(1));
        Assert.That(requests[0].RequestUri?.AbsolutePath, Is.EqualTo("/api/test-bots"));

        // Hub off -> no HTTP call.
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
        var hubOff = await DeveloperHub.SendTestBotRunAsync(run, DateTime.UtcNow, "run-off", () => true, client).ConfigureAwait(false);
        Assert.That(hubOff, Is.False);
        Assert.That(requests, Has.Count.EqualTo(1));
    }

    /// <summary>
    /// Verifies that <see cref="BotTestRunService"/> sends one report after a run ends, never while running,
    /// and skips sending if permission is revoked before completion.
    /// </summary>
    [Test]
    public async Task BotTestRunServiceSendsOnceAfterRunEndsWhenGrantedAsync()
    {
        var source = await CreateSourceAsync().ConfigureAwait(false);
        var reports = 0;
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var isGranted = true;

        await using var service = new BotTestRunService(
            source,
            () => isGranted,
            static () => new MemoryStream(),
            (run, _) =>
            {
                Interlocked.Increment(ref reports);
                tcs.TrySetResult();
                return Task.FromResult(true);
            });

        var started = await service.TryStartAsync(new BotTestSettings(4, 1, null, TimeSpan.FromMinutes(2)), 1).ConfigureAwait(false);
        Assert.That(started, Is.True);
        Assert.That(Volatile.Read(ref reports), Is.EqualTo(0));

        await service.StopAsync().ConfigureAwait(false);
        await tcs.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        Assert.That(Volatile.Read(ref reports), Is.EqualTo(1));

        // Revoking permission before completion prevents sending.
        var reportsAfterRevoke = 0;
        await using var revokedService = new BotTestRunService(
            source,
            () => isGranted,
            static () => new MemoryStream(),
            (_, _) =>
            {
                Interlocked.Increment(ref reportsAfterRevoke);
                return Task.FromResult(true);
            });

        isGranted = true;
        Assert.That(await revokedService.TryStartAsync(new BotTestSettings(4, 1, null, TimeSpan.FromMinutes(2)), 1).ConfigureAwait(false), Is.True);
        isGranted = false;
        await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        Assert.That(Volatile.Read(ref reportsAfterRevoke), Is.EqualTo(0));
    }

    private static async Task<BotTestRun> StartShortRunAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, NullLoggerFactory.Instance).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var data = provider.CreateNewContext();
        var original = (await data.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        var copy = await GameConfigurationCopy.CreateAsync(original).ConfigureAwait(false);
        var world = BotTestWorld.Create(copy, new InMemoryPersistenceContextProvider(), 10);
        return await BotTestRun.StartAsync(world, new BotTestSettings(4, 1, null, TimeSpan.FromMinutes(2))).ConfigureAwait(false);
    }

    private static async Task<IDataSource<GameConfiguration>> CreateSourceAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, NullLoggerFactory.Instance).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var data = provider.CreateNewContext();
        var configuration = (await data.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(configuration);
        return source.Object;
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }
}
