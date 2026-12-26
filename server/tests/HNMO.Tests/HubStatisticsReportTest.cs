// <copyright file="HubStatisticsReportTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Startup;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// The statistics report for the HNMO developer's hub: one call for all seasons every two days, totals only.
/// </summary>
[TestFixture]
[NonParallelizable]
public class HubStatisticsReportTest
{
    private const string KeyVariable = "HNMO_AUTO_ERROR_FORWARD_KEY";
    private const string Key = "abcdefghijklmnopqrstuvwxyz0123456789";
    private static readonly DateTime Now = new(2026, 12, 26, 2, 30, 0, DateTimeKind.Utc); // 13:30 in Sydney

    private readonly List<(HttpRequestMessage Request, JsonObject Body)> _sent = [];
    private DirectoryInfo _dir = null!;
    private string? _previousHub;
    private string? _previousKey;
    private string? _previousTestHost;
    private string? _previousState;
    private string _previousMachine = string.Empty;
    private string _previousFolder = string.Empty;
    private string _previousLegacy = string.Empty;
    private string? _previousLicence;

    private string Save => this._dir.FullName;

    /// <summary>Uses a folder and a hub state of the test's own.</summary>
    [SetUp]
    public void SetUp()
    {
        this._sent.Clear();
        this._dir = Directory.CreateTempSubdirectory("hnmo-i346-");
        this._previousHub = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        this._previousKey = Environment.GetEnvironmentVariable(KeyVariable);
        this._previousTestHost = Environment.GetEnvironmentVariable("HNMO_TEST_HOST");
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example");
        Environment.SetEnvironmentVariable(KeyVariable, Key);
        Environment.SetEnvironmentVariable("HNMO_TEST_HOST", null);
        (this._previousState, DeveloperHub.StateFile) = (DeveloperHub.StateFile, Path.Combine(this.Save, "developer-hub.json"));
        (this._previousMachine, DeveloperHub.MachineId) = (DeveloperHub.MachineId, "machine-test-i346");
        (this._previousLegacy, DeveloperHub.LegacyMachineId) = (DeveloperHub.LegacyMachineId, "machine-old-i346");
        (this._previousFolder, DeveloperHub.FolderCode) = (DeveloperHub.FolderCode, "folder-test-i346");
        (this._previousLicence, DeveloperHub.LicenceFile) = (DeveloperHub.LicenceFile, "a licence");
        DeveloperHub.ResetMemoryState();
        HubStatistics.Stop();
    }

    /// <summary>Restores what the test changed.</summary>
    [TearDown]
    public void TearDown()
    {
        HubStatistics.Stop();
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, this._previousHub);
        Environment.SetEnvironmentVariable(KeyVariable, this._previousKey);
        Environment.SetEnvironmentVariable("HNMO_TEST_HOST", this._previousTestHost);
        DeveloperHub.StateFile = this._previousState;
        DeveloperHub.MachineId = this._previousMachine;
        DeveloperHub.LegacyMachineId = this._previousLegacy;
        DeveloperHub.FolderCode = this._previousFolder;
        DeveloperHub.LicenceFile = this._previousLicence;
        DeveloperHub.ResetMemoryState();
        this._dir.Delete(recursive: true);
    }

    /// <summary>All four seasons go in one call, and the hub gets only the fields it knows.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OneCallCarriesAllSeasonsAndOnlyTotalsAsync()
    {
        foreach (var season in new[] { "s6", "s9", "arena", "classic" })
        {
            this.Count(season, Now, logins: 2, players: 5);
        }

        Directory.CreateDirectory(Path.Combine(this.Save, "backups"));
        File.WriteAllText(Path.Combine(this.Save, "backups", "a.zip"), "x");
        File.SetLastWriteTimeUtc(Path.Combine(this.Save, "backups", "a.zip"), Now.AddHours(-3));
        CrashWatchStore.RecordIncident(this.Save, new CrashIncident { Id = "1", OccurredAtUtc = Now.AddHours(-1) });

        var answer = await this.ReportAsync("s6", Now).ConfigureAwait(false);

        Assert.That(answer, Is.EqualTo(new HubStatisticsAnswer(true, true, 200)));
        Assert.That(this._sent, Has.Count.EqualTo(1));
        var (request, body) = this._sent[0];
        Assert.That(request.RequestUri!.AbsolutePath, Is.EqualTo("/api/statistics"));
        Assert.That(request.Headers.GetValues("X-Hnmo-Auto-Error-Key"), Is.EqualTo(new[] { Key }));
        Assert.That(body.Select(field => field.Key), Is.EquivalentTo(new[] { "machine", "folder", "version", "os", "at", "uptimeSeconds", "crashes", "restarts", "backupOk", "backupAt", "seasons" }));
        Assert.That((string?)body["at"], Is.EqualTo("2026-12-26T02:30:00Z"));
        Assert.That((bool?)body["backupOk"], Is.True);
        Assert.That((string?)body["backupAt"], Is.EqualTo("2026-12-25T23:30:00Z"));
        Assert.That((int?)body["crashes"], Is.EqualTo(1));
        Assert.That((string?)body["os"], Does.Match(new Regex(@"^(Windows|Linux|macOS|FreeBSD)(\s+[A-Za-z0-9._-]+)*$")));
        Assert.That(body["seasons"]!.AsObject().Select(season => season.Key), Is.EqualTo(new[] { "s6", "s9", "arena", "classic" }));
        var day = body["seasons"]!["classic"]!["days"]!["2026-12-26"]!.AsObject();
        Assert.That(day.Select(field => field.Key), Is.EquivalentTo(new[] { "hours", "logins", "newCharacters", "folderPeak" }));
        Assert.That((int?)day["logins"], Is.EqualTo(2));
        Assert.That((int?)day["newCharacters"], Is.EqualTo(1));
        Assert.That((int?)day["folderPeak"], Is.EqualTo(6));
        Assert.That(day["hours"]!.AsArray().Select(hour => (int?)hour), Is.EqualTo(Enumerable.Range(0, 24).Select(hour => hour == 13 ? 5 : (int?)null)));
    }

    /// <summary>A taken report and a refused one both wait two days; only a missing connection is tried again after six hours.</summary>
    /// <param name="status">The hub's status; 0: no connection.</param>
    /// <param name="hours">The hours until the next call.</param>
    /// <returns>The task.</returns>
    [TestCase(200, 48)]
    [TestCase(400, 48)]
    [TestCase(401, 48)]
    [TestCase(404, 48)]
    [TestCase(0, 6)]
    public async Task NextCallWaitsAsync(int status, int hours)
    {
        this.Count("s6", Now, logins: 1, players: 1);
        await this.ReportAsync("s6", Now, status).ConfigureAwait(false);
        Assert.That(this._sent, Has.Count.EqualTo(1));

        Assert.That(await this.ReportAsync("s6", Now.AddHours(hours).AddMinutes(-1), status).ConfigureAwait(false), Is.Null);
        Assert.That(this._sent, Has.Count.EqualTo(1));

        Assert.That(await this.ReportAsync("s6", Now.AddHours(hours), status).ConfigureAwait(false), Is.Not.Null);
        Assert.That(this._sent, Has.Count.EqualTo(2));
    }

    /// <summary>The next report starts with the day of the last taken one, because that day wasn't over; a refused one loses nothing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NextReportStartsWithTheDayOfTheLastOneAsync()
    {
        this.Count("s6", Now.AddDays(-1), logins: 1, players: 1);
        this.Count("s6", Now, logins: 1, players: 1);
        await this.ReportAsync("s6", Now).ConfigureAwait(false);
        this.Count("s6", Now.AddHours(5), logins: 4, players: 3);
        this.Count("s6", Now.AddDays(1), logins: 1, players: 1);

        await this.ReportAsync("s6", Now.AddDays(2), 400).ConfigureAwait(false);
        await this.ReportAsync("s6", Now.AddDays(4)).ConfigureAwait(false);

        Assert.That(this.DaysSent(0), Is.EqualTo(new[] { "2026-12-25", "2026-12-26" }));
        Assert.That(this.DaysSent(1), Is.EqualTo(new[] { "2026-12-26", "2026-12-27" }));
        Assert.That(this.DaysSent(2), Is.EqualTo(new[] { "2026-12-26", "2026-12-27" }));
        Assert.That((int?)this._sent[2].Body["seasons"]!["s6"]!["days"]!["2026-12-26"]!["logins"], Is.EqualTo(5), "the whole day, not only what came later");
    }

    /// <summary>Nothing goes out from a program which isn't the main one, without a proof, without numbers or from a test machine.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NoCallWithoutReasonAsync()
    {
        Assert.That(await this.ReportAsync("s6", Now).ConfigureAwait(false), Is.Null, "no numbers");
        this.Count("s6", Now, logins: 1, players: 1);
        Assert.That(await this.ReportAsync("s9", Now, isPrimary: false).ConfigureAwait(false), Is.Null, "not the main program");

        Environment.SetEnvironmentVariable("HNMO_TEST_HOST", "1");
        Assert.That(await this.ReportAsync("s6", Now).ConfigureAwait(false), Is.Null, "a test machine");
        Environment.SetEnvironmentVariable("HNMO_TEST_HOST", null);

        Environment.SetEnvironmentVariable(KeyVariable, null);
        Assert.That((await this.ReportAsync("s6", Now).ConfigureAwait(false))?.Sent, Is.False, "no proof");
        Assert.That(this._sent, Is.Empty);
    }

    /// <summary>Later numbers of a day are added, the most players at once stay, and days older than two weeks go.</summary>
    [Test]
    public void DaysAreAddedUpAndOldOnesDropped()
    {
        this.Count("s6", Now.AddDays(-14), logins: 9, players: 9);
        this.Count("s6", Now.AddDays(-13), logins: 1, players: 1);
        this.Count("s6", Now, logins: 1, players: 7);
        this.Count("s6", Now, logins: 2, players: 3);

        var days = HubStatisticsStore.BuildSeasons(this.Save, null, Now)["s6"]!["days"]!.AsObject();

        Assert.That(days.Select(day => day.Key), Is.EqualTo(new[] { "2026-12-13", "2026-12-26" }));
        Assert.That((int?)days["2026-12-26"]!["logins"], Is.EqualTo(3));
        Assert.That((int?)days["2026-12-26"]!["hours"]![13], Is.EqualTo(7));
        Assert.That((int?)days["2026-12-26"]!["folderPeak"], Is.EqualTo(8));
    }

    /// <summary>A damaged file costs the statistics, never an error.</summary>
    /// <param name="text">The file's text.</param>
    [TestCase("{")]
    [TestCase("null")]
    [TestCase("{\"Days\":null}")]
    [TestCase("{\"Days\":{\"2026-12-26\":{\"Hours\":[1]}}}")]
    public void DamagedFileStartsAnew(string text)
    {
        Directory.CreateDirectory(Path.Combine(this.Save, "statistics"));
        File.WriteAllText(Path.Combine(this.Save, "statistics", "s6.json"), text);
        this.Count("s6", Now, logins: 1, players: 1);
        Assert.That(HubStatisticsStore.BuildSeasons(this.Save, null, Now)["s6"]!["days"]!.AsObject(), Has.Count.EqualTo(1));
    }

    /// <summary>The first start is no restart; later ones count until a report was taken.</summary>
    [Test]
    public void RestartsAreCountedSinceTheLastReport()
    {
        HubStatisticsStore.NoteStart(this.Save, "s6", Now.AddHours(-9));
        Assert.That(HubStatisticsStore.CountRestarts(this.Save, "s6", null), Is.Zero);
        HubStatisticsStore.NoteStart(this.Save, "s6", Now.AddHours(-5));
        HubStatisticsStore.NoteStart(this.Save, "s6", Now.AddHours(-1));
        Assert.That(HubStatisticsStore.CountRestarts(this.Save, "s6", null), Is.EqualTo(2));
        Assert.That(HubStatisticsStore.CountRestarts(this.Save, "s6", Now.AddHours(-2)), Is.EqualTo(1));
    }

    /// <summary>Days and hours are those of Sydney, in summer time and in winter time.</summary>
    [Test]
    public void DaysAndHoursAreThoseOfSydney()
    {
        Assert.That(HubStatistics.SydneyTimeOf(new DateTime(2026, 12, 26, 13, 5, 0, DateTimeKind.Utc)), Is.EqualTo((new DateOnly(2026, 12, 27), 0)));
        Assert.That(HubStatistics.SydneyTimeOf(new DateTime(2026, 7, 1, 13, 5, 0, DateTimeKind.Utc)), Is.EqualTo((new DateOnly(2026, 7, 1), 23)));
    }

    private void Count(string season, DateTime nowUtc, int logins, int players)
    {
        HubStatistics.Start();
        for (var i = 0; i < logins; i++)
        {
            HubStatistics.NoteLogin(nowUtc);
        }

        HubStatistics.NoteNewCharacter(nowUtc);
        HubStatistics.NoteOnline(players, players + 1, nowUtc);
        this.Service(season).Save(nowUtc);
    }

    private HubStatisticsService Service(string season, bool isPrimary = true)
        => new(NullLogger<HubStatisticsService>.Instance, this.Save, season, () => isPrimary, Now.AddHours(-1));

    private async Task<HubStatisticsAnswer?> ReportAsync(string season, DateTime nowUtc, int status = 200, bool isPrimary = true)
    {
        using var client = new HttpClient(new StubHandler(async request =>
        {
            this._sent.Add((request, JsonNode.Parse(await request.Content!.ReadAsStringAsync().ConfigureAwait(false))!.AsObject()));
            if (status == 0)
            {
                throw new HttpRequestException("no connection");
            }

            return new HttpResponseMessage((HttpStatusCode)status)
            {
                Content = new StringContent(status == 200 ? "{\"ok\":true,\"accepted\":[],\"statsHours\":48}" : "{\"error\":\"refused\"}", Encoding.UTF8, "application/json"),
            };
        }));
        return await this.Service(season, isPrimary).ReportIfDueAsync(nowUtc, client).ConfigureAwait(false);
    }

    private IEnumerable<string> DaysSent(int call) => this._sent[call].Body["seasons"]!["s6"]!["days"]!.AsObject().Select(day => day.Key);

    private sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => responder(request);
    }
}
