// <copyright file="DeveloperHubDirectorySyncTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Security.Core;
using HNMO.Startup;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Tests for <see cref="PublicServerListService"/>: the public server list shows the seasons which run and take players
/// (Season 6.3, Season 9, Arena, Classic 0.97d), never those which are only switched on.
/// </summary>
[TestFixture]
[NonParallelizable]
public class DeveloperHubDirectorySyncTests
{
    private DirectoryInfo _dir = null!;
    private string? _previousHub;
    private string? _previousSettings;
    private string? _previousState;
    private string _previousMachine = string.Empty;
    private string _previousFolder = string.Empty;
    private DateTime _now;
    private string[]? _running = [];
    private HttpStatusCode _hubAnswer = HttpStatusCode.OK;
    private TimeSpan? _retryAfter;
    private List<(HttpMethod Method, JsonObject Body)> _sent = [];
    private HttpClient _client = null!;
    private string _statePath = string.Empty;

    /// <summary>Sets up an isolated temp directory, host settings path, and developer-hub state.</summary>
    [SetUp]
    public void SetUp()
    {
        this._dir = Directory.CreateTempSubdirectory("hnmo-dirsync-");
        this._previousHub = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        this._previousSettings = Environment.GetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName);
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example");

        this._previousState = DeveloperHub.StateFile;
        DeveloperHub.StateFile = Path.Combine(this._dir.FullName, "developer-hub.json");
        this._previousMachine = DeveloperHub.MachineId;
        DeveloperHub.MachineId = "machine-dirsync-test";
        this._previousFolder = DeveloperHub.FolderCode;
        DeveloperHub.FolderCode = "folder-dirsync-test";
        DeveloperHub.ResetMemoryState();
        DeveloperHub.ChangeState(s => s.Request = new DeveloperHubRequest { Id = "req-1", Token = "tok-1", SentUtc = DateTime.UtcNow, Status = "open" });

        LicensedPlayerLimit.Reset();
        LicensedPlayerLimit.ResetVerification();

        this._now = DateTime.UtcNow;
        this._running = [];
        this._hubAnswer = HttpStatusCode.OK;
        this._retryAfter = null;
        this._sent = [];
        this._client = this.CreateDirectoryClient();
        this._statePath = Path.Combine(this._dir.FullName, "save", HnmoStateStore.StateFileName);
    }

    /// <summary>Restores environment, player limits, and cleans up temporary directory.</summary>
    [TearDown]
    public void TearDown()
    {
        this._client.Dispose();
        LicensedPlayerLimit.Reset();
        LicensedPlayerLimit.ResetVerification();
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, this._previousHub);
        Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, this._previousSettings);
        DeveloperHub.StateFile = this._previousState;
        DeveloperHub.MachineId = this._previousMachine;
        DeveloperHub.FolderCode = this._previousFolder;
        DeveloperHub.ResetMemoryState();
        if (this._dir.Exists)
        {
            this._dir.Delete(recursive: true);
        }
    }

    /// <summary>Every season is switched on, but only those which run are listed; the first of them reports, for all.</summary>
    /// <param name="running">The seasons which run.</param>
    /// <returns>Async task.</returns>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    [TestCase("s6", "s9", "arena", "classic")]
    [TestCase("s9", "arena")]
    [TestCase("s6", "classic")]
    [TestCase("arena", "classic")]
    public async Task OnlySeasonsWhichRunAreListedAndTheFirstReportsAsync(params string[] running)
    {
        this.WriteHost();
        this._running = running;

        foreach (var season in HnmoSeasonInstance.AllSeasons.Select(s => s.Key))
        {
            var expected = season == running[0] ? PublicServerListService.LookResult.Sent : PublicServerListService.LookResult.OtherReports;
            Assert.That(await this.SettleAsync(this.CreateService(season)).ConfigureAwait(false), Is.EqualTo(expected), season);
        }

        Assert.That(this._sent, Has.Count.EqualTo(1));
        Assert.That(this._sent[0].Method, Is.EqualTo(HttpMethod.Post));
        Assert.That(SeasonsOf(this._sent[0].Body), Is.EqualTo(running));
        Assert.That(DeveloperHub.ReadState().DirectorySeasons, Is.EqualTo(running));
    }

    /// <summary>
    /// When every season has its own program, the Shared Host carries the key of Season 6.3 too: only the season's program
    /// reports, and the Shared Host still hides the entry when no season runs.
    /// </summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task SharedHostLeavesTheReportToTheSeasonsAsync()
    {
        Assert.That(PublicServerListService.ReporterKey(false, "s6"), Is.EqualTo("s6"));
        var sharedHost = this.CreateService(PublicServerListService.ReporterKey(true, "s6"));
        this.WriteHost();
        foreach (var running in new string[][] { ["s6", "s9", "arena", "classic"], ["s6"], ["s9"], ["classic"] })
        {
            this._running = running;
            Assert.That(await this.SettleAsync(sharedHost).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.OtherReports), string.Join(' ', running));
        }

        Assert.That(this._sent, Is.Empty);
        this.WriteListed("s6");
        this._running = [];
        Assert.That(await this.SettleAsync(sharedHost).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.Settling));
        this._now += PublicServerListService.NothingRunsWait;
        Assert.That(await this.LookAsync(sharedHost).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.Hidden));
        this.AssertHides(this._sent.Single());
    }

    /// <summary>A season which the host switched off isn't listed any more, even while its program still runs.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task SeasonWhichIsSwitchedOffIsNotListedAsync()
    {
        this.WriteHost(s6: false, arena: false);
        this._running = ["s6", "s9", "arena", "classic"];

        Assert.That(await this.SettleAsync(this.CreateService("s9")).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.Sent));

        Assert.That(SeasonsOf(this._sent.Single().Body), Is.EqualTo(new[] { "s9", "classic" }));
    }

    /// <summary>After the crash of a season the next one which runs reports without it, after the pause, and again when it is back.</summary>
    /// <param name="crashed">The season which crashes.</param>
    /// <param name="reporter">The season which reports then.</param>
    /// <returns>Async task.</returns>
    [TestCase("s6", "s9")]
    [TestCase("s9", "s6")]
    [TestCase("arena", "s6")]
    [TestCase("classic", "s6")]
    public async Task CrashIsReportedSoonAndTheReturnTooAsync(string crashed, string reporter)
    {
        string[] all = ["s6", "s9", "arena", "classic"];
        var left = all.Where(s => s != crashed).ToArray();
        this.WriteHost();
        this._running = all;
        await this.SettleAsync(this.CreateService("s6")).ConfigureAwait(false);

        this._running = left;
        var service = this.CreateService(reporter);
        Assert.That(await this.SettleAsync(service).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.Waiting), "the pause between two reports");
        Assert.That(this._sent, Has.Count.EqualTo(1));
        this._now += PublicServerListService.Pause;
        Assert.That(await this.LookAsync(service).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.Sent));
        Assert.That(SeasonsOf(this._sent[1].Body), Is.EqualTo(left));

        this._running = all;
        this._now += PublicServerListService.Pause;
        Assert.That(await this.SettleAsync(this.CreateService("s6")).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.Sent));
        Assert.That(SeasonsOf(this._sent[2].Body), Is.EqualTo(all));
    }

    /// <summary>A state which was seen only once isn't reported: a season which just answers slowly stays listed.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task OneFailedCheckChangesNothingAsync()
    {
        this.WriteHost();
        this._running = ["s6", "s9"];
        var service = this.CreateService("s6");
        await this.SettleAsync(service).ConfigureAwait(false);
        this._now += PublicServerListService.Pause;

        this._running = ["s6"];
        Assert.That(await this.LookAsync(service).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.Settling));
        this._running = ["s6", "s9"];
        Assert.That(await this.SettleAsync(service).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.UpToDate));

        Assert.That(this._sent, Has.Count.EqualTo(1));
    }

    /// <summary>An unchanged entry is renewed every hour, not at every look.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task UnchangedEntryIsRenewedHourlyAsync()
    {
        this.WriteHost();
        this._running = ["s6"];
        var service = this.CreateService("s6");
        await this.SettleAsync(service).ConfigureAwait(false);

        for (var i = 0; i < 200; i++)
        {
            Assert.That(await this.LookAsync(service).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.UpToDate));
        }

        this._now += TimeSpan.FromMinutes(15);
        Assert.That(await this.LookAsync(service).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.Sent));
        Assert.That(this._sent, Has.Count.EqualTo(2));
    }

    /// <summary>When every season is switched off, the entry is hidden, once, and keeps its short code; Season 6.3 is never sent as a stand-in.</summary>
    /// <param name="season">The season whose program still runs.</param>
    /// <returns>Async task.</returns>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task AllSeasonsOffHidesTheEntryAsync(string season)
    {
        this.WriteHost(s6: false, s9: false, arena: false, classic: false);
        this.WriteListed("s6", "s9");
        this._running = [season];
        var service = this.CreateService(season);

        Assert.That(await this.SettleAsync(service).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.Hidden));
        Assert.That(await this.SettleAsync(service).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.UpToDate));

        this.AssertHides(this._sent.Single());
        Assert.That(DeveloperHub.ReadState().DirectoryListed, Is.False);
    }

    /// <summary>Seasons are switched on, but none runs: the entry is hidden when that lasts, not during a restart, and comes back with the first season.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task NoSeasonRunsHidesTheEntryAfterAWhileAsync()
    {
        this.WriteHost();
        this.WriteListed("s6");
        this._running = [];
        var service = this.CreateService("s9");

        Assert.That(await this.SettleAsync(service).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.Settling));
        Assert.That(this._sent, Is.Empty);
        this._now += PublicServerListService.NothingRunsWait;
        Assert.That(await this.LookAsync(service).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.Hidden));
        this.AssertHides(this._sent.Single());

        this._running = ["s9"];
        this._now += PublicServerListService.Pause;
        Assert.That(await this.SettleAsync(service).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.Sent));
        Assert.That(this._sent[1].Body["listed"]!.GetValue<bool>(), Is.True);
        Assert.That(SeasonsOf(this._sent[1].Body), Is.EqualTo(new[] { "s9" }));
    }

    /// <summary>A hidden entry is renewed daily, so that no other host takes its short code.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task HiddenEntryIsRenewedDailyAsync()
    {
        this.WriteHost();
        this.WriteListed("s6");
        var service = this.CreateService("s6");
        await this.LookAsync(service).ConfigureAwait(false);
        this._now += PublicServerListService.NothingRunsWait;
        await this.LookAsync(service).ConfigureAwait(false);

        this._now += TimeSpan.FromHours(23);
        Assert.That(await this.LookAsync(service).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.UpToDate));
        this._now += TimeSpan.FromHours(1);
        Assert.That(await this.LookAsync(service).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.Hidden));

        Assert.That(this._sent, Has.Count.EqualTo(2));
        this.AssertHides(this._sent[1]);
    }

    /// <summary>Without a public address the entry can't be hidden: the hub would delete it with its short code, so nothing is sent.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task EntryWithoutAnAddressIsNotSentAsync()
    {
        this.WriteListed("s6");
        var result = await DeveloperHub.SyncDirectoryAsync(new DeveloperHub.DirectorySyncInput(true, "Realm", string.Empty, Seasons: []), Gate(), this._client).ConfigureAwait(false);

        Assert.That(result.Status, Is.EqualTo("invalid-url"));
        Assert.That(this._sent, Is.Empty);
    }

    /// <summary>Opting out deletes the entry at the next look, also a hidden one, whatever runs and whether or not that is known.</summary>
    /// <param name="stateKnown">Whether the web program answers.</param>
    /// <param name="hidden">Whether the entry is hidden.</param>
    /// <returns>Async task.</returns>
    [TestCase(true, false)]
    [TestCase(false, false)]
    [TestCase(false, true)]
    public async Task OptOutDeletesTheEntryAtOnceAsync(bool stateKnown, bool hidden)
    {
        this.WriteHost(optIn: false);
        this.WriteListed("s6");
        this._running = stateKnown ? ["s6"] : null;
        DeveloperHub.ChangeState(s => (s.DirectoryListed, s.DirectoryHidden) = (!hidden, hidden));
        var service = this.CreateService("s6");

        Assert.That(await this.LookAsync(service).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.Deleted));
        Assert.That(await this.LookAsync(service).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.NoEntry));

        Assert.That(this._sent.Single().Method, Is.EqualTo(HttpMethod.Delete));
    }

    /// <summary>A host which never opted in sends nothing and doesn't even ask for the state.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task WithoutOptInNothingHappensAsync()
    {
        this.WriteHost(optIn: false);
        var asked = false;
        var service = this.CreateService("s6", () => asked = true);

        Assert.That(await this.SettleAsync(service).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.NoEntry));

        Assert.That(asked, Is.False);
        Assert.That(this._sent, Is.Empty);
    }

    /// <summary>Without an answer about the state the entry is neither renewed nor removed.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task UnknownStateSendsNothingAsync()
    {
        this.WriteHost();
        this.WriteListed("s6");
        this._running = null;
        var service = this.CreateService("s6");

        for (var i = 0; i < 20; i++)
        {
            this._now += TimeSpan.FromMinutes(10);
            Assert.That(await this.LookAsync(service).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.Unknown));
        }

        Assert.That(this._sent, Is.Empty);
        Assert.That(DeveloperHub.ReadState().DirectoryListed, Is.True);
    }

    /// <summary>Missing or damaged host settings don't stand for Season 6.3, nor for "all off".</summary>
    /// <param name="content">The content of the settings file; none: there is no file.</param>
    /// <returns>Async task.</returns>
    [TestCase(null)]
    [TestCase("")]
    [TestCase("{ \"seasonSixEnabled\": tr")]
    [TestCase("[]")]
    public async Task MissingOrDamagedSettingsSendNothingAsync(string? content)
    {
        this.WriteHost();
        this.WriteListed("s6");
        this._running = ["s6"];
        foreach (var file in this._dir.GetFiles(HostSettingsStore.FileName + "*"))
        {
            file.Delete();
        }

        if (content is not null)
        {
            await File.WriteAllTextAsync(Path.Combine(this._dir.FullName, HostSettingsStore.FileName), content).ConfigureAwait(false);
        }

        Assert.That(await this.SettleAsync(this.CreateService("s6")).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.Unknown));

        Assert.That(this._sent, Is.Empty);
        Assert.That(DeveloperHub.ReadState().DirectoryListed, Is.True);
    }

    /// <summary>A damaged state file isn't an opt-out: the entry stays.</summary>
    /// <param name="content">The content of the state file.</param>
    /// <returns>Async task.</returns>
    [TestCase("{ \"sections\": { \"hostPho")]
    [TestCase("{ \"sections\": { \"hostPhoneReach\": 5 } }")]
    [TestCase("[]")]
    public async Task DamagedOptInIsNotAnOptOutAsync(string content)
    {
        this.WriteHost(writeOptIn: false);
        this.WriteListed("s6");
        this._running = ["s6"];
        Directory.CreateDirectory(Path.GetDirectoryName(this._statePath)!);
        await File.WriteAllTextAsync(this._statePath, content).ConfigureAwait(false);

        Assert.That(DeveloperHub.TryReadDirectoryOptIn(this._statePath, out _), Is.False);
        Assert.That(await this.SettleAsync(this.CreateService("s6")).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.Unknown));

        Assert.That(this._sent, Is.Empty);
        Assert.That(DeveloperHub.ReadState().DirectoryListed, Is.True);
    }

    /// <summary>When the seasons stop one after another, only the last one hides the entry.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task LastSeasonWhichStopsHidesTheEntryAsync()
    {
        this.WriteHost();
        this._running = ["s6", "s9", "classic"];
        await this.SettleAsync(this.CreateService("s6")).ConfigureAwait(false);

        await this.CreateService("s6").StopAsync(CancellationToken.None).ConfigureAwait(false);
        await this.CreateService("classic").StopAsync(CancellationToken.None).ConfigureAwait(false);
        await this.CreateService("arena").StopAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(this._sent, Has.Count.EqualTo(1));
        await this.CreateService("s9").StopAsync(CancellationToken.None).ConfigureAwait(false);

        Assert.That(this._sent, Has.Count.EqualTo(2));
        this.AssertHides(this._sent[1]);
        Assert.That(DeveloperHub.ReadState().DirectoryListed, Is.False);
    }

    /// <summary>When one season is stopped, the next one reports the rest without waiting for the hourly renewal.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task StoppedSeasonIsReportedByTheNextOneAsync()
    {
        this.WriteHost();
        this._running = ["s6", "s9"];
        await this.SettleAsync(this.CreateService("s6")).ConfigureAwait(false);
        await this.CreateService("s6").StopAsync(CancellationToken.None).ConfigureAwait(false);

        this._running = ["s9"];
        Assert.That(await this.SettleAsync(this.CreateService("s9")).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.Sent));

        Assert.That(SeasonsOf(this._sent[^1].Body), Is.EqualTo(new[] { "s9" }));
    }

    /// <summary>A hub which doesn't answer holds up the stop for a few seconds only.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task StopDoesNotWaitForTheHubAsync()
    {
        this.WriteHost();
        this.WriteListed("s6");
        using var never = new HttpClient(new NeverHandler());
        var service = new PublicServerListService(CreateServers(), NullLogger<PublicServerListService>.Instance, "s6", (_, _) => Task.FromResult<IReadOnlySet<string>?>(null), () => this._now, Gate(), never, this._statePath);

        await service.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(false);

        Assert.That(DeveloperHub.ReadState().DirectoryListed, Is.True, "the hub didn't confirm");
    }

    /// <summary>A stop during a report: the hub may have taken it, so the stop hides the entry.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task ReportWhichTheStopInterruptsIsHiddenAsync()
    {
        this.WriteHost();
        this._running = ["s6"];
        var service = this.CreateService("s6");
        await this.LookAsync(service).ConfigureAwait(false);
        using var stopping = new CancellationTokenSource();
        await stopping.CancelAsync().ConfigureAwait(false);
        await service.LookAsync(stopping.Token).ConfigureAwait(false);
        this._sent.Clear();

        await service.StopAsync(CancellationToken.None).ConfigureAwait(false);

        this.AssertHides(this._sent.Single());
    }

    /// <summary>However often the seasons start and crash, the hub isn't called more often than it allows, and the last state arrives.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task ManyChangesStayBelowTheHubsLimitAsync()
    {
        this.WriteHost();
        var services = new[] { this.CreateService("s6"), this.CreateService("s9") };
        var calls = new List<DateTime>();
        for (var i = 0; i < 960; i++)
        {
            // Every minute another state, for four hours; then it stays.
            this._running = i >= 900 ? ["s9", "classic"] : (i / 4 % 3) switch { 0 => ["s6", "s9"], 1 => ["s9"], _ => ["s6"] };
            this._now += PublicServerListService.LookEvery;
            foreach (var service in services)
            {
                var before = this._sent.Count;
                await service.LookAsync(CancellationToken.None).ConfigureAwait(false);
                calls.AddRange(Enumerable.Repeat(this._now, this._sent.Count - before));
            }
        }

        Assert.That(calls, Is.Not.Empty);
        Assert.That(calls.Max(c => calls.Count(o => o >= c && o - c < TimeSpan.FromHours(1))), Is.EqualTo(PublicServerListService.MaximumReportsPerHour));
        this._now += TimeSpan.FromHours(1);
        await this.SettleAsync(services[1]).ConfigureAwait(false);
        Assert.That(SeasonsOf(this._sent[^1].Body), Is.EqualTo(new[] { "s9", "classic" }));

        // A stop still gets through when the reports used up their part.
        DeveloperHub.ChangeState(s => s.DirectoryCallsUtc = [.. Enumerable.Repeat(this._now, PublicServerListService.MaximumReportsPerHour)]);
        await this.CreateService("s9").StopAsync(CancellationToken.None).ConfigureAwait(false);
        await this.CreateService("classic").StopAsync(CancellationToken.None).ConfigureAwait(false);
        this.AssertHides(this._sent[^1]);
    }

    /// <summary>
    /// The entry keeps its short code when another season reports: without a code of the host it is made of the game's
    /// name, which can differ. An opt-out gives it up, also when many reports were sent.
    /// </summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task ShortCodeStaysTheSameUntilTheOptOutAsync()
    {
        async Task<string> SendAsync(string name, string? code, params string[] seasons)
        {
            await DeveloperHub.SyncDirectoryAsync(new DeveloperHub.DirectorySyncInput(true, name, "https://play.example.com", code, seasons), Gate(), this._client).ConfigureAwait(false);
            return this._sent[^1].Body["code"]!.GetValue<string>();
        }

        Assert.That(await SendAsync("First Name", null, "s6").ConfigureAwait(false), Is.EqualTo("first-name"));
        Assert.That(await SendAsync("Other Name", null, "s9").ConfigureAwait(false), Is.EqualTo("test-realm"), "the code which the hub gave");
        Assert.That(await SendAsync("Other Name", null).ConfigureAwait(false), Is.EqualTo("test-realm"), "also when it is hidden");
        Assert.That(await SendAsync("Other Name", "my-code", "s9").ConfigureAwait(false), Is.EqualTo("my-code"), "the host's own choice");

        this.WriteHost(optIn: false);
        DeveloperHub.ChangeState(s => s.DirectoryCallsUtc = [.. Enumerable.Repeat(this._now, 12)]);
        Assert.That(await this.LookAsync(this.CreateService("s9")).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.Deleted));
        Assert.That(await SendAsync("Other Name", null, "s9").ConfigureAwait(false), Is.EqualTo("other-name"));
    }

    /// <summary>After a 429 nobody of the folder calls the hub before the time it asked for, not even after a restart.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task RetryAfterIsKeptByAllProgramsAsync()
    {
        this.WriteHost();
        this._running = ["s6"];
        this._hubAnswer = HttpStatusCode.TooManyRequests;
        this._retryAfter = TimeSpan.FromMinutes(90);
        Assert.That(await this.SettleAsync(this.CreateService("s6")).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.Failed));
        this._hubAnswer = HttpStatusCode.OK;

        this._now += TimeSpan.FromMinutes(88);
        Assert.That(await this.SettleAsync(this.CreateService("s6")).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.Waiting));
        this._running = ["s9"];
        Assert.That(await this.SettleAsync(this.CreateService("s9")).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.Waiting));
        Assert.That(this._sent, Has.Count.EqualTo(1));

        this._now += TimeSpan.FromMinutes(2);
        Assert.That(await this.SettleAsync(this.CreateService("s9")).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.Sent));
    }

    /// <summary>A hub which refuses is asked again after longer and longer waits, at most an hour.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task RefusedReportsAreRetriedLaterAndLaterAsync()
    {
        this.WriteHost();
        this._running = ["s6"];
        this._hubAnswer = HttpStatusCode.InternalServerError;
        var service = this.CreateService("s6");
        var start = this._now;
        var tries = new List<double>();
        while (this._now - start < TimeSpan.FromHours(4))
        {
            var before = this._sent.Count;
            await this.LookAsync(service).ConfigureAwait(false);
            if (this._sent.Count > before)
            {
                tries.Add(Math.Round((this._now - start).TotalMinutes, 1));
            }
        }

        Assert.That(tries, Is.EqualTo(new[] { 0.5, 5.5, 15.5, 35.5, 75.5, 135.5, 195.5 }));
    }

    /// <summary>The entry has the host's name, address, players and limit when Season 6.3 is off.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task SeasonSixOffKeepsOptInNameAndPlayerCountAsync()
    {
        this.WriteHost(s6: false, arena: false);
        this._running = ["s9", "classic"];

        // The realms' own files don't override the folder's opt-in.
        foreach (var realm in new[] { HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Classic })
        {
            HnmoStateStore.OpenForRealm(this._statePath, realm)!.WriteSection(
                "hostPhoneReach",
                new { PublicDirectoryOptIn = false, TunnelUrl = string.Empty, PublicDirectoryLabel = string.Empty },
                JsonSerializerOptions.Default);
        }

        LicensedPlayerLimit.Maximum = 25;
        Assert.That(LicensedPlayerLimit.TryAdmit(null, "acc_one"), Is.True);
        Assert.That(LicensedPlayerLimit.TryAdmit(null, "acc_two"), Is.True);

        await this.SettleAsync(this.CreateService("s9")).ConfigureAwait(false);

        var payload = this._sent.Single().Body;
        Assert.That(payload["name"]!.GetValue<string>(), Is.EqualTo("Test Realm"));
        Assert.That(payload["connectUrl"]!.GetValue<string>(), Is.EqualTo("https://tunnel.example.com/"));
        Assert.That(payload["onlinePlayers"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(payload["maxPlayers"]!.GetValue<int>(), Is.EqualTo(LicensedPlayerLimit.Maximum));
        Assert.That(SeasonsOf(payload), Is.EqualTo(new[] { "s9", "classic" }));
    }

    /// <summary>The request itself never puts in a season when it gets none.</summary>
    /// <param name="listed">Whether the host is listed.</param>
    /// <returns>Async task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task RequestWithoutSeasonsNeverListsAsync(bool listed)
    {
        if (listed)
        {
            this.WriteListed("s6");
        }

        foreach (var seasons in new IReadOnlyList<string>?[] { null, [], [" "] })
        {
            this._sent.Clear();
            await DeveloperHub.SyncDirectoryAsync(new DeveloperHub.DirectorySyncInput(true, "Realm", "https://play.example.com/", Seasons: seasons), Gate(), this._client).ConfigureAwait(false);
            if (listed)
            {
                this.AssertHides(this._sent.Single());
            }
            else
            {
                Assert.That(this._sent, Is.Empty);
            }
        }
    }

    /// <summary>The web program's answer gives the seasons which are ready, also when it says 503.</summary>
    /// <param name="status">The status of the answer.</param>
    /// <returns>Async task.</returns>
    [TestCase(HttpStatusCode.OK)]
    [TestCase(HttpStatusCode.ServiceUnavailable)]
    public async Task ReadinessGivesTheReadySeasonsAsync(HttpStatusCode status)
    {
        Uri? asked = null;
        var json = Readiness(DateTime.UtcNow, ("s6", "unready", false), ("s9", "ready", true), ("arena", "off", false), ("classic", "ready", true));
        using var client = new HttpClient(new StubHandler(req =>
        {
            asked = req.RequestUri;
            return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }));

        var running = await RunningSeasons.ReadAsync(new HostSettings { WebPort = 8123 }, client, CancellationToken.None).ConfigureAwait(false);

        Assert.That(running, Is.EquivalentTo(new[] { "s9", "classic" }));
        Assert.That(asked!.Host, Is.EqualTo("127.0.0.1"));
        Assert.That(asked.AbsolutePath, Is.EqualTo("/api/readiness"));
    }

    /// <summary>No answer, a refusal, or an answer which doesn't say it: not known, which isn't "nothing runs".</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task ReadinessWithoutAGoodAnswerIsNotKnownAsync()
    {
        var now = DateTime.UtcNow;
        Assert.Multiple(() =>
        {
            Assert.That(RunningSeasons.Parse(string.Empty, now), Is.Null);
            Assert.That(RunningSeasons.Parse("<html>", now), Is.Null);
            Assert.That(RunningSeasons.Parse("[]", now), Is.Null);
            Assert.That(RunningSeasons.Parse("{\"lastRoundUtc\":null,\"realms\":[]}", now), Is.Null, "not checked yet");
            Assert.That(RunningSeasons.Parse(Readiness(now - TimeSpan.FromMinutes(6), ("s6", "ready", true)), now), Is.Null, "too old");
            Assert.That(RunningSeasons.Parse(Readiness(now, ("s6", "ready", true)).Replace("webReady", "x", StringComparison.Ordinal), now), Is.Null);
            Assert.That(RunningSeasons.Parse(Readiness(now, ("s6", "starting", false)), now), Is.Empty);
        });

        using var refused = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)));
        Assert.That(await RunningSeasons.ReadAsync(new HostSettings(), refused, CancellationToken.None).ConfigureAwait(false), Is.Null);
        using var gone = new HttpClient(new StubHandler(_ => throw new HttpRequestException("refused")));
        Assert.That(await RunningSeasons.ReadAsync(new HostSettings(), gone, CancellationToken.None).ConfigureAwait(false), Is.Null);
    }

    /// <summary>
    /// Integration from <c>/api/readiness</c> JSON through <see cref="RunningSeasons.ReadAsync"/> to <see cref="PublicServerListService"/>
    /// with a stub Hub: all four seasons listed, one season off, bridge unreachable (kept listed), and everything off (hidden).
    /// </summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task ReadinessThroughRunningSeasonsToPublicServerListWithStubHubAsync()
    {
        this.WriteHost(s6: true, s9: true, arena: true, classic: true);

        var bridgeReachable = true;
        var readinessRealms = new (string Realm, string State, bool Ready)[]
        {
            ("s6", "ready", true),
            ("s9", "ready", true),
            ("arena", "ready", true),
            ("classic", "ready", true),
        };

        using var bridgeClient = new HttpClient(new StubHandler(req =>
        {
            Assert.That(req.RequestUri!.AbsolutePath, Is.EqualTo("/api/readiness"));
            if (!bridgeReachable)
            {
                throw new HttpRequestException("bridge refused");
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(Readiness(DateTime.UtcNow, readinessRealms), Encoding.UTF8, "application/json"),
            };
        }));

        var service = new PublicServerListService(
            CreateServers(),
            NullLogger<PublicServerListService>.Instance,
            PublicServerListService.ReporterKey(false, "s6"),
            (settings, token) => RunningSeasons.ReadAsync(settings, bridgeClient, token),
            () => this._now,
            Gate(),
            this._client,
            this._statePath);

        // 1. All four seasons running -> listed with all 4 seasons.
        Assert.That(await this.SettleAsync(service).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.Sent));
        Assert.That(this._sent, Has.Count.EqualTo(1));
        Assert.That(this._sent[^1].Method, Is.EqualTo(HttpMethod.Post));
        Assert.That(this._sent[^1].Body["listed"]!.GetValue<bool>(), Is.True);
        Assert.That(SeasonsOf(this._sent[^1].Body), Is.EqualTo(new[] { "s6", "s9", "arena", "classic" }));

        // 2. One season turned off -> after Pause, updated to the remaining 3 seasons.
        this._now += PublicServerListService.Pause;
        this.WriteHost(s6: true, s9: false, arena: true, classic: true);
        readinessRealms =
        [
            ("s6", "ready", true),
            ("s9", "off", false),
            ("arena", "ready", true),
            ("classic", "ready", true),
        ];
        Assert.That(await this.SettleAsync(service).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.Sent));
        Assert.That(this._sent, Has.Count.EqualTo(2));
        Assert.That(this._sent[^1].Body["listed"]!.GetValue<bool>(), Is.True);
        Assert.That(SeasonsOf(this._sent[^1].Body), Is.EqualTo(new[] { "s6", "arena", "classic" }));

        // 3. Bridge not reachable -> Unknown, Hub not called, server remains listed.
        bridgeReachable = false;
        Assert.That(await this.LookAsync(service).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.Unknown));
        this._now += PublicServerListService.NothingRunsWait + TimeSpan.FromMinutes(1);
        Assert.That(await this.LookAsync(service).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.Unknown));
        Assert.That(this._sent, Has.Count.EqualTo(2));
        Assert.That(DeveloperHub.ReadState().DirectoryListed, Is.True);

        // 4. Everything off -> waits NothingRunsWait then hides (listed: false).
        bridgeReachable = true;
        readinessRealms =
        [
            ("s6", "off", false),
            ("s9", "off", false),
            ("arena", "off", false),
            ("classic", "off", false),
        ];
        Assert.That(await this.SettleAsync(service).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.Settling));
        this._now += PublicServerListService.NothingRunsWait;
        Assert.That(await this.LookAsync(service).ConfigureAwait(false), Is.EqualTo(PublicServerListService.LookResult.Hidden));
        Assert.That(this._sent, Has.Count.EqualTo(3));
        this.AssertHides(this._sent[^1]);
        Assert.That(DeveloperHub.ReadState().DirectoryListed, Is.False);
    }

    private static string Readiness(DateTime checkedUtc, params (string Realm, string State, bool Ready)[] realms) => JsonSerializer.Serialize(new
    {
        ready = false,
        lastRoundUtc = checkedUtc,
        realms = realms.Select(r => new { realm = r.Realm, state = r.State, enabled = true, webReady = r.Ready }),
    });

    private static string[] SeasonsOf(JsonObject payload) => payload["seasons"]!.AsArray().Select(n => n!.GetValue<string>()).ToArray();

    private static HubFeatureGate Gate() => new(_ => AllowAllFree(), () => null, () => [], false);

    private static EffectiveFeaturePolicyState AllowAllFree() => new(
        FeaturePolicyStatus.Missing,
        IsVerified: false,
        EnforceFeatureGates: false,
        GlobalDisable: [],
        EnabledFeatures: [],
        DisabledFeatures: [],
        Revision: 0,
        IssuedAt: null,
        ExpiresAt: null,
        Message: string.Empty);

    private static IServerProvider CreateServers()
    {
        var servers = new Mock<IServerProvider>();
        servers.SetupGet(s => s.Servers).Returns([]);
        return servers.Object;
    }

    private PublicServerListService CreateService(string season, Action? asked = null) => new(
        CreateServers(),
        NullLogger<PublicServerListService>.Instance,
        season,
        (_, _) =>
        {
            asked?.Invoke();
            return Task.FromResult<IReadOnlySet<string>?>(this._running?.ToHashSet());
        },
        () => this._now,
        Gate(),
        this._client,
        this._statePath);

    private Task<PublicServerListService.LookResult> LookAsync(PublicServerListService service)
    {
        this._now += PublicServerListService.LookEvery;
        return service.LookAsync(CancellationToken.None);
    }

    private async Task<PublicServerListService.LookResult> SettleAsync(PublicServerListService service)
    {
        await this.LookAsync(service).ConfigureAwait(false);
        return await this.LookAsync(service).ConfigureAwait(false);
    }

    private HttpClient CreateDirectoryClient() => new(new StubHandler(req =>
    {
        Assert.That(req.RequestUri!.AbsolutePath, Is.EqualTo("/api/directory"));
        this._sent.Add((req.Method, JsonNode.Parse(req.Content!.ReadAsStringAsync().GetAwaiter().GetResult())!.AsObject()));
        var answer = this._hubAnswer != HttpStatusCode.OK
            ? "{\"error\":\"busy\"}"
            : req.Method == HttpMethod.Post
                ? "{\"listed\":" + (this._sent[^1].Body["listed"]!.GetValue<bool>() ? "true" : "false") + ",\"code\":\"test-realm\",\"shortUrl\":\"https://hnmo.au/j/test-realm\"}"
                : "{\"listed\":false}";
        var response = new HttpResponseMessage(this._hubAnswer) { Content = new StringContent(answer, Encoding.UTF8, "application/json") };
        response.Headers.RetryAfter = this._retryAfter is { } wait ? new RetryConditionHeaderValue(wait) : null;
        return response;
    }));

    private void AssertHides((HttpMethod Method, JsonObject Body) call)
    {
        Assert.That(call.Method, Is.EqualTo(HttpMethod.Post), "a DELETE would give up the short code");
        Assert.That(call.Body["listed"]!.GetValue<bool>(), Is.False);
        Assert.That(call.Body["connectUrl"]!.GetValue<string>(), Does.StartWith("https://"), "the hub takes a call without the address for a DELETE");
        Assert.That(SeasonsOf(call.Body), Is.Empty);
    }

    private void WriteListed(params string[] seasons) => DeveloperHub.ChangeState(s =>
    {
        s.DirectoryListed = true;
        s.DirectorySeasons = [.. seasons];
        s.DirectorySyncedUtc = this._now - TimeSpan.FromMinutes(10);
    });

    private void WriteHost(bool s6 = true, bool s9 = true, bool arena = true, bool classic = true, bool optIn = true, bool writeOptIn = true)
    {
        var path = Path.Combine(this._dir.FullName, HostSettingsStore.FileName);
        HostSettingsStore.Save(path, new HostSettings
        {
            SeasonSixEnabled = s6,
            SeasonNineEnabled = s9,
            ArenaEnabled = arena,
            ClassicEnabled = classic,
            PublicAddress = "play.example.com",
            Brand = new HostBrandSettings { Name = "Test Realm" },
        });
        Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, path);
        if (writeOptIn)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(this._statePath)!);
            HnmoStateStore.OpenShared(this._statePath)!.WriteSection(
                "hostPhoneReach",
                new { PublicDirectoryOptIn = optIn, TunnelUrl = "https://tunnel.example.com/", PublicDirectoryLabel = "my-realm" },
                JsonSerializerOptions.Default);
        }
    }

    private sealed class NeverHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException();
        }
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
