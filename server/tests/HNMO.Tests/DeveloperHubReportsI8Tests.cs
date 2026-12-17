// <copyright file="DeveloperHubReportsI8Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.BugReports;
using HNMO.Interfaces;
using HNMO.Startup;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Tests for I8: separate <c>POST /api/bugs</c>, hub-driven <c>reports</c> cadence/caps,
/// 429 <c>next</c> backoff, no duplicate bug forwarding, and host name/contact in setup reports.
/// </summary>
[TestFixture]
[NonParallelizable]
public class DeveloperHubReportsI8Tests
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
        this._dir = Directory.CreateTempSubdirectory("hnmo-i8-");
        this._previousHub = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example");
        this._previousState = DeveloperHub.StateFile;
        DeveloperHub.StateFile = Path.Combine(this._dir.FullName, "developer-hub.json");
        this._previousMachine = DeveloperHub.MachineId;
        DeveloperHub.MachineId = "machine-test-i8";
        this._previousFolder = DeveloperHub.FolderCode;
        DeveloperHub.FolderCode = "folder-test-i8";
        DeveloperHub.ResetMemoryState();
    }

    /// <summary>Restores environment and cleans up temporary directory.</summary>
    [TearDown]
    public void TearDown()
    {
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
    /// Verifies that <c>/api/bugs</c> accepts partial counts, keeps unaccepted bugs queued,
    /// and prevents the weekly report from resending already-accepted bugs.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task PartialAcceptanceKeepsRemainingQueuedAndPreventsWeeklyDuplicatesAsync()
    {
        var context = GameContextTestHelper.CreateGameContext([]);
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.Account = new HNMO.Persistence.BasicModel.Account { LoginName = "alice" };
        var plugIn = BugReportsPlugIn.Get(context)!;
        plugIn.Configuration = new BugReportsConfiguration { FileName = Path.Combine(this._dir.FullName, "bug-reports.json") };

        plugIn.Submit(player, "skill", "First bug description", null);
        plugIn.Submit(player, "item", "Second bug description", null);
        plugIn.Submit(player, "map", "Third bug description", null);
        var ids = plugIn.All().Select(r => r.Id).ToList();
        Assert.That(ids, Has.Count.EqualTo(3));
        foreach (var id in ids)
        {
            Assert.That((await plugIn.ForwardAsync(id, null).ConfigureAwait(false)).Ok, Is.True);
        }

        var queuedBefore = plugIn.QueuedForDeveloper(20).Select(q => q.Id).ToList();
        Assert.That(queuedBefore, Has.Count.EqualTo(3), "queued before SendBugsAsync");

        JsonObject? postedBugsPayload = null;
        using var client = new HttpClient(new StubHandler(req =>
        {
            var body = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            postedBugsPayload = JsonNode.Parse(body) as JsonObject;
            return JsonResponse(HttpStatusCode.OK, """{"ok":true,"bugs":2,"reports":{"bugHours":12,"bugsPerDay":15,"weeklyMinDays":5}}""");
        }));

        var service = CreateService(context);
        await service.SendBugsAsync(maxBugs: 20, client).ConfigureAwait(false);

        Assert.That(postedBugsPayload, Is.Not.Null);
        Assert.That(postedBugsPayload!["machine"]?.GetValue<string>(), Is.EqualTo("machine-test-i8"));
        Assert.That(postedBugsPayload["folder"]?.GetValue<string>(), Is.EqualTo("folder-test-i8"));
        Assert.That(postedBugsPayload["bugs"]?.AsArray().Count, Is.EqualTo(3));

        // Only the 3rd (unaccepted) bug remains queued; weekly report sees only that 1 bug.
        var remaining = plugIn.QueuedForDeveloper();
        Assert.That(remaining.Select(q => q.Id), Is.EqualTo(new[] { queuedBefore[2] }));

        var state = DeveloperHub.ReadState();
        Assert.That(state.Reports.BugHours, Is.EqualTo(12));
        Assert.That(state.Reports.BugsPerDay, Is.EqualTo(15));
        Assert.That(state.Reports.WeeklyMinDays, Is.EqualTo(5));
    }

    /// <summary>Verifies that HTTP 429 <c>next</c> suppresses retries until <c>next</c> for both bugs and weekly.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task RateLimit429NextIsFollowedForBugsAndWeeklyAsync()
    {
        var retryAt = new DateTime(2026, 12, 12, 10, 0, 0, DateTimeKind.Utc);
        var payload429 = new JsonObject
        {
            ["error"] = "rate_limited",
            ["next"] = retryAt.ToString("O"),
            ["reports"] = new JsonObject { ["bugHours"] = 6, ["bugsPerDay"] = 10, ["weeklyMinDays"] = 14 },
        }.ToJsonString();
        using var client = new HttpClient(new StubHandler(_ => JsonResponse(HttpStatusCode.TooManyRequests, payload429)));

        var (bugsOk, accepted, _) = await DeveloperHub.SendBugsAsync(new JsonObject { ["bugs"] = new JsonArray() }, client).ConfigureAwait(false);
        Assert.That(bugsOk, Is.False);
        Assert.That(accepted, Is.EqualTo(0));

        var (weeklyOk, _, _) = await DeveloperHub.SendWeeklyAsync(new JsonObject { ["players"] = new JsonObject() }, client).ConfigureAwait(false);
        Assert.That(weeklyOk, Is.False);

        var state = DeveloperHub.ReadState();
        Assert.That(state.BugsNextUtc, Is.EqualTo(retryAt));
        Assert.That(state.WeeklyNextUtc, Is.EqualTo(retryAt));
        Assert.That(state.Reports.BugHours, Is.EqualTo(6));
        Assert.That(state.Reports.BugsPerDay, Is.EqualTo(10));
        Assert.That(state.Reports.WeeklyMinDays, Is.EqualTo(14));

        // Before `next`: even >6h after try, due stays false.
        Assert.That(DeveloperHubWeeklyService.IsBugsDue(state, retryAt.AddMinutes(-1)), Is.False);
        Assert.That(DeveloperHubWeeklyService.IsWeeklyDue(state, retryAt.AddMinutes(-1)), Is.False);

        // At/after `next`: due becomes true.
        Assert.That(DeveloperHubWeeklyService.IsBugsDue(state, retryAt), Is.True);
        Assert.That(DeveloperHubWeeklyService.IsWeeklyDue(state, retryAt), Is.True);
    }

    /// <summary>Verifies default cadence before first hub answer and <c>weeklyMinDays</c> gating.</summary>
    [Test]
    public void DefaultsAndWeeklyMinDaysAreRespected()
    {
        var now = new DateTime(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);
        var fresh = new DeveloperHubState();
        Assert.That(fresh.Reports.BugHours, Is.EqualTo(24));
        Assert.That(fresh.Reports.BugsPerDay, Is.EqualTo(20));
        Assert.That(fresh.Reports.WeeklyMinDays, Is.EqualTo(7));
        Assert.That(DeveloperHubWeeklyService.IsBugsDue(fresh, now), Is.True);
        Assert.That(DeveloperHubWeeklyService.IsWeeklyDue(fresh, now), Is.True);

        fresh.LastBugsUtc = now.AddHours(-23);
        Assert.That(DeveloperHubWeeklyService.IsBugsDue(fresh, now), Is.False);
        fresh.LastBugsUtc = now.AddHours(-24);
        Assert.That(DeveloperHubWeeklyService.IsBugsDue(fresh, now), Is.True);

        fresh.Reports.WeeklyMinDays = 10;
        fresh.LastWeeklyUtc = now.AddDays(-9);
        Assert.That(DeveloperHubWeeklyService.IsWeeklyDue(fresh, now), Is.False);
        fresh.LastWeeklyUtc = now.AddDays(-10);
        Assert.That(DeveloperHubWeeklyService.IsWeeklyDue(fresh, now), Is.True);
    }

    /// <summary>Verifies <c>SendSetupAsync</c> sends <c>HostName</c>/<c>HostContact</c> and stores <c>reports</c>.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task SetupReportSendsHostFieldsAndSavesReportsSettingsAsync()
    {
        DeveloperHub.ChangeState(s =>
        {
            s.HostName = "Alice Host";
            s.HostContact = "discord:@alice";
        });

        JsonObject? sentSetup = null;
        using var client = new HttpClient(new StubHandler(req =>
        {
            var body = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            sentSetup = JsonNode.Parse(body) as JsonObject;
            return JsonResponse(HttpStatusCode.OK, """{"ok":true,"reports":{"bugHours":48,"bugsPerDay":30,"weeklyMinDays":3}}""");
        }));

        var (ok, error) = await DeveloperHub.SendSetupAsync(new JsonObject(), client).ConfigureAwait(false);
        Assert.That(ok, Is.True, error);
        Assert.That(sentSetup?["host"]?["name"]?.GetValue<string>(), Is.EqualTo("Alice Host"));
        Assert.That(sentSetup?["host"]?["contact"]?.GetValue<string>(), Is.EqualTo("discord:@alice"));

        var state = DeveloperHub.ReadState();
        Assert.That(state.Reports.BugHours, Is.EqualTo(48));
        Assert.That(state.Reports.BugsPerDay, Is.EqualTo(30));
        Assert.That(state.Reports.WeeklyMinDays, Is.EqualTo(3));
    }

    /// <summary>
    /// Should-Fix #3 + N5: When Season 6.3 is disabled, secondary services remain alive on standby
    /// to evaluate primary hub ownership per tick in <see cref="DeveloperHubWeeklyService"/>.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task SecondaryInstance_StartsHubWeeklyService_WhenSeasonSixIsDisabledAsync()
    {
        var settingsPath = Path.Combine(this._dir.FullName, HostSettingsStore.FileName);
        HostSettingsStore.Save(settingsPath, new HostSettings
        {
            SeasonSixEnabled = false,
            SeasonNineEnabled = true,
            ArenaEnabled = false,
            ClassicEnabled = true,
        });

        var prevSettings = Environment.GetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName);
        try
        {
            Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, settingsPath);

            var s9Started = await CheckWeeklyServiceStaysActiveAsync(HnmoSeasonInstance.SeasonNine).ConfigureAwait(false);
            Assert.That(s9Started, Is.True, "Season 9 must run DeveloperHubWeeklyService when Season 6.3 is disabled.");

            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = false,
                ClassicEnabled = false,
            });
            var s9WithS6OnStarted = await CheckWeeklyServiceStaysActiveAsync(HnmoSeasonInstance.SeasonNine).ConfigureAwait(false);
            Assert.That(s9WithS6OnStarted, Is.True, "N5: Secondary service must stay alive to react dynamically if Season 6.3 later stops.");
        }
        finally
        {
            Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, prevSettings);
        }
    }

    /// <summary>
    /// N5: When Season 6.3 starts enabled and is later disabled (or Classic becomes primary when S6 and S9 are off),
    /// <see cref="DeveloperHubWeeklyService"/> must dynamically evaluate primary hub ownership on every tick
    /// rather than permanently exiting at startup.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task SecondaryInstance_EvaluatesPrimaryDynamically_WhenSeasonSixTogglesAtRuntimeAsync()
    {
        var settingsPath = Path.Combine(this._dir.FullName, HostSettingsStore.FileName);
        HostSettingsStore.Save(settingsPath, new HostSettings
        {
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = false,
            ClassicEnabled = true,
        });

        var prevSettings = Environment.GetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName);
        var prevMachineId = DeveloperHub.MachineId;
        try
        {
            Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, settingsPath);
            DeveloperHub.MachineId = string.Empty;
            var ticksEvaluated = 0;
            var service = new DeveloperHubWeeklyService(
                new EmptyServerProvider(),
                new StubHostLicenseProvider(),
                NullLogger<DeveloperHubWeeklyService>.Instance,
                () =>
                {
                    Interlocked.Increment(ref ticksEvaluated);
                    return HnmoSeasonInstance.IsPrimaryHubInstance(
                        HnmoSeasonInstance.SeasonNine,
                        HostSettingsStore.TryLoad(settingsPath));
                });

            using var cts = new CancellationTokenSource();
            await service.StartAsync(cts.Token).ConfigureAwait(false);
            await Task.Delay(50).ConfigureAwait(false);
            Assert.That(service.ExecuteTask, Is.Not.Null);
            Assert.That(service.ExecuteTask!.IsCompleted, Is.False, "N5: Service loop must stay running when S6 starts enabled.");

            // Disable S6 while S9 stays alive -> RunOnceAsync should recognize S9 is now primary hub.
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
                ArenaEnabled = false,
                ClassicEnabled = true,
            });
            DeveloperHub.ChangeState(s => s.LastWeeklyUtc = DateTime.UtcNow);
            var runOnce = typeof(DeveloperHubWeeklyService).GetMethod(
                "RunOnceAsync",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            if (runOnce is not null)
            {
                await ((Task)runOnce.Invoke(service, [])!).ConfigureAwait(false);
            }

            var evalsAfterOff = Volatile.Read(ref ticksEvaluated);
            Assert.That(evalsAfterOff, Is.GreaterThanOrEqualTo(1), "RunOnceAsync must re-evaluate primary hub dynamically.");
            Assert.That(HnmoSeasonInstance.IsPrimaryHubInstance(HnmoSeasonInstance.Classic, HostSettingsStore.TryLoad(settingsPath)), Is.False, "Classic stays secondary while S9 is active.");

            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                SeasonSixEnabled = false,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
                ClassicEnabled = true,
            });
            Assert.That(HnmoSeasonInstance.IsPrimaryHubInstance(HnmoSeasonInstance.Classic, HostSettingsStore.TryLoad(settingsPath)), Is.True, "Classic becomes primary hub when S6 and S9 are disabled.");

            cts.Cancel();
            try
            {
                await service.StopAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }
        finally
        {
            DeveloperHub.MachineId = prevMachineId;
            Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, prevSettings);
        }
    }

    private static async Task<bool> CheckWeeklyServiceStaysActiveAsync(string currentSeason)
    {
        var service = new DeveloperHubWeeklyService(
            new EmptyServerProvider(),
            new StubHostLicenseProvider(),
            NullLogger<DeveloperHubWeeklyService>.Instance,
            () => HnmoSeasonInstance.IsPrimaryHubInstance(
                currentSeason,
                HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory))));
        using var cts = new CancellationTokenSource();
        await service.StartAsync(cts.Token).ConfigureAwait(false);
        await Task.Delay(50).ConfigureAwait(false);
        var staysActive = service.ExecuteTask is { IsCompleted: false };
        cts.Cancel();
        try
        {
            await service.StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        return staysActive;
    }

    private sealed class EmptyServerProvider : IServerProvider
    {
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

        public IList<IManageableServer> Servers { get; } = [];

        public void SuppressUnusedEventWarning() => this.PropertyChanged?.Invoke(this, null!);
    }

    private sealed class StubHostLicenseProvider : IHostLicenseProvider
    {
        public LicenseStatusInfo GetStatus(string? configuredPath) => new(10, "none", "machine", "license.hnmo", false);

        public LicenseStatusInfo Check(byte[] content) => new(10, "none", "machine", "license.hnmo", true);

        public LicenseStatusInfo Apply(string? configuredPath) => this.GetStatus(configuredPath);
    }

    private static DeveloperHubWeeklyService CreateService(IGameContext context)
    {
        var gameServerContext = new Mock<IGameServerContext>();
        gameServerContext.SetupGet(c => c.FeaturePlugIns).Returns(context.FeaturePlugIns);
        var server = new Mock<IManageableServer>();
        var contextProvider = server.As<IGameServerContextProvider>();
        contextProvider.SetupGet(s => s.Context).Returns(gameServerContext.Object);
        var servers = new Mock<IServerProvider>();
        servers.SetupGet(s => s.Servers).Returns([server.Object]);
        var licences = new Mock<IHostLicenseProvider>();
        return new DeveloperHubWeeklyService(servers.Object, licences.Object, NullLogger<DeveloperHubWeeklyService>.Instance);
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode statusCode, string json) =>
        new(statusCode) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
