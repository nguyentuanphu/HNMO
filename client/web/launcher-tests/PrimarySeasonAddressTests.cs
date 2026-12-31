// <copyright file="PrimarySeasonAddressTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using HNMO.Interfaces;
using HNMO.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// A host without a Hub link whose only old season isn't the first one which is on, as after an update from 1.0.7
/// (which had no switch for Season 6.3): every address HNMO shows belongs to the season which runs.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class PrimarySeasonAddressTests
{
    private const int AdminPort = 28095;
    private const int GamePort = 24406;

    private string _folder = null!;

    [SetUp]
    public void SetUp()
    {
        this._folder = Path.Combine(Path.GetTempPath(), $"hnmo-primary-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(this._folder, "save"));
        GrandfatherSealStore.StoreDirectoryOverrideForTests = Path.Combine(this._folder, "seal");
        GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = null;
    }

    [TearDown]
    public void TearDown()
    {
        GrandfatherSealStore.StoreDirectoryOverrideForTests = null;
        GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = null;
        Directory.Delete(this._folder, recursive: true);
    }

    [TestCase("s9", "s6,s9", true, "s9")]
    [TestCase("classic", "s9,classic", true, "classic")]
    [TestCase("classic", "s6,s9,arena,classic", true, "classic")]
    [TestCase("s9", "s6,s9", false, "s6")]
    [TestCase("", "s6,s9", true, "s6")]
    [TestCase("", "s9,classic", false, "classic")]
    public async Task EveryAddressBelongsToTheSeasonWhichRunsAsync(string old, string on, bool hasSeasonNineData, string runs)
    {
        var options = this.CreateOptions(old, on, hasSeasonNineData);
        var launcher = new GameLauncher(options, this._folder, new StubLifetime(), NullLogger<GameLauncher>.Instance);
        var admin = AdminPort + HnmoSeasonInstance.AdminPortOffsetFor(runs);
        var game = GamePort + HnmoSeasonInstance.PortOffsetFor(runs);
        Assert.Multiple(() =>
        {
            Assert.That(launcher.PrimarySeason, Is.EqualTo(runs));
            Assert.That(new Uri(launcher.PrimaryAdminUrl).Port, Is.EqualTo(admin));
            Assert.That(launcher.PrimaryConnectServerPort, Is.EqualTo(game));
            Assert.That(options.PrimarySeason(), Is.EqualTo(runs));
            Assert.That(new Uri(options.PrimaryAdminUrl).Port, Is.EqualTo(admin));
            Assert.That(options.PrimaryConnectServerPort, Is.EqualTo(game));
            Assert.That(ControlEndpoints.ResolvePrimaryConnectServerPort(launcher, options), Is.EqualTo(game));
            Assert.That(ControlEndpoints.ResolvePrimaryConnectServerPort(null, options, HostSettingsStore.TryLoad(options.SettingsFilePath!)), Is.EqualTo(game));
        });

        foreach (var withLauncher in new[] { true, false })
        {
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHttpClient();
            await using var app = builder.Build();
            using var http = new HttpClient();
            ControlEndpoints.Map(app, withLauncher ? launcher : null, null, options, this._folder, this._folder, http, NullLogger.Instance);
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };
            client.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, options.HostSetupToken);

            var status = await client.GetFromJsonAsync<JsonElement>("/api/control/status");
            var ports = await client.GetFromJsonAsync<JsonElement>("/api/control/ports");
            int Port(string service) => ports.EnumerateArray().Single(p => p.GetProperty("service").GetString() == service).GetProperty("port").GetInt32();
            Assert.Multiple(() =>
            {
                Assert.That(new Uri(status.GetProperty("adminUrl").GetString()!).Port, Is.EqualTo(admin));
                Assert.That(status.GetProperty("ports").GetProperty("admin").GetInt32(), Is.EqualTo(admin));
                Assert.That(status.GetProperty("ports").GetProperty("connectServer").GetInt32(), Is.EqualTo(game));
                Assert.That(Port("admin"), Is.EqualTo(admin));
                Assert.That(Port("game"), Is.EqualTo(game));
            });
            await app.StopAsync();
        }
    }

    /// <summary>The web game calls the first open season of this list: one which stays off must not be in it.</summary>
    [TestCase("s9", "s6,s9", "s9")]
    [TestCase("classic", "s6,classic", "classic")]
    [TestCase("s6", "s6,s9", "s6")]
    [TestCase("s6,s9", "s6,s9", "s6")]
    public void TheWebGameIsNotSentToASeasonWhichStaysOff(string old, string on, string runs)
    {
        var options = this.CreateOptions(old, on, true);
        var launcher = new GameLauncher(options, this._folder, new StubLifetime(), NullLogger<GameLauncher>.Instance);
        foreach (var asked in new[] { launcher, null })
        {
            var seasons = JsonSerializer.SerializeToElement(ControlEndpoints.BuildSeasonsPayload(options, asked, null));
            var isOpen = runs == "s6";
            Assert.That(seasons.GetProperty("s6").GetBoolean(), Is.EqualTo(isOpen));
            Assert.That(seasons.GetProperty("connect").GetProperty("s6").ValueKind, Is.EqualTo(isOpen ? JsonValueKind.Number : JsonValueKind.Null));
            Assert.That(seasons.GetProperty("connect").GetProperty(on.Split(',')[1]).ValueKind, Is.EqualTo(JsonValueKind.Number));
        }

        Assert.That(launcher.AdminPortsOfSeasonsWhichShouldRun(), Is.EqualTo(old.Split(',').Select(s => AdminPort + HnmoSeasonInstance.AdminPortOffsetFor(s))));
    }

    /// <summary>
    /// The host links the Hub while Season 9 runs and Season 6.3 is off: the addresses follow once Season 6.3 runs. Unlinked
    /// again, a running Season 6.3 stays in the web game's list.
    /// </summary>
    [Test]
    public void TheAddressesFollowASeasonTheStartLeftOffOnceItRuns()
    {
        var options = this.CreateOptions("s9", "s6,s9", true);
        var linked = false;
        var launcher = new GameLauncher(options, this._folder, new StubLifetime(), NullLogger<GameLauncher>.Instance)
        {
            OverrideHubLinkReaderForTest = () => new HostHubLinkStatus(linked, null, null, [], null, "test"),
        };
        bool IsSeasonSixListed() => JsonSerializer.SerializeToElement(ControlEndpoints.BuildSeasonsPayload(options, launcher, null)).GetProperty("s6").GetBoolean();

        launcher.ApplyUnpermittedBootDownReasons(launcher.EvaluateBootAdmission(HostSettingsStore.TryLoad(options.SettingsFilePath!)!));
        launcher.MarkRealmRunningForTest("s9", true);
        Assert.That(launcher.PrimarySeason, Is.EqualTo("s9"));
        linked = true;
        Assert.That(launcher.PrimarySeason, Is.EqualTo("s9"), "linked, Season 6.3 not started yet");
        Assert.That(IsSeasonSixListed(), Is.False);
        launcher.MarkRealmRunningForTest("s6", true);
        Assert.That(launcher.PrimarySeason, Is.EqualTo("s6"));
        Assert.That(IsSeasonSixListed(), Is.True);
        linked = false;
        Assert.That(IsSeasonSixListed(), Is.True, "unlinked while it runs");
    }

    /// <summary>
    /// The web readiness waits only for seasons which may run: one the start left off (no Hub link) counts as off, as in the
    /// web game's list. Once it runs it counts again. The Arena needs another season, linked or not.
    /// </summary>
    [Test]
    public void TheWebReadinessLeavesOutASeasonTheStartLeftOff()
    {
        var options = this.CreateOptions("s6", "s6,s9,arena,classic", true);
        var linked = false;
        var launcher = new GameLauncher(options, this._folder, new StubLifetime(), NullLogger<GameLauncher>.Instance)
        {
            OverrideHubLinkReaderForTest = () => new HostHubLinkStatus(linked, null, null, [], null, "test"),
        };
        var settings = HostSettingsStore.TryLoad(options.SettingsFilePath!)!;
        string Counted(HostSettings live) => string.Join(',', Program.BuildRealmSources(live, options, (_, _) => "http://127.0.0.1", launcher).Where(s => s.Enabled).Select(s => s.Realm));

        Assert.That(Counted(settings), Is.EqualTo("s6,s9,arena,classic"), "before the start decided");
        launcher.ApplyUnpermittedBootDownReasons(launcher.EvaluateBootAdmission(settings));
        launcher.MarkRealmRunningForTest("s6", true);
        Assert.That(Counted(settings), Is.EqualTo("s6"));

        linked = true;
        launcher.MarkRealmRunningForTest("s9", true);
        Assert.That(Counted(settings), Is.EqualTo("s6,s9"), "linked, Season 9 started");

        launcher.MarkRealmRunningForTest("s6", false);
        Assert.That(Counted(settings), Does.StartWith("s6"), "a season which may run but is down still counts");
        Assert.That(Counted(new HostSettings { SeasonSixEnabled = false, ArenaEnabled = true }), Is.Empty, "the Arena alone");
    }

    /// <summary>A server program follows the launcher's file; the launcher keeps it up to date and takes it away.</summary>
    [Test]
    public async Task AServerProgramFollowsTheLaunchersFileAsync()
    {
        var options = this.CreateOptions("s9", "s6,s9", true);
        var save = Path.Combine(this._folder, "save");
        string Server()
        {
            var settings = HostSettingsStore.TryLoad(options.SettingsFilePath!)!;
            settings.HubLinkCheck = () => true;
            settings.LaunchedPrimaryCheck = () => PrimarySeasonFile.Read(save)?.Season;
            return settings.GetPrimarySeason();
        }

        using var stop = new CancellationTokenSource();
        var writer = PrimarySeasonWriter.RunAsync(save, () => "s9", () => AdminPort + 1, NullLogger.Instance, stop.Token);
        for (var i = 0; i < 100 && PrimarySeasonFile.Read(save) is null; i++)
        {
            await Task.Delay(100);
        }

        Assert.That(PrimarySeasonFile.Read(save), Is.EqualTo(("s9", AdminPort + 1)));
        Assert.That(Server(), Is.EqualTo("s9"));
        PrimarySeasonFile.Write(save, "s6", AdminPort);
        Assert.That(Server(), Is.EqualTo("s6"));
        await stop.CancelAsync();
        await writer;
        Assert.That(PrimarySeasonFile.Read(save), Is.Null, "a stopped launcher leaves no file");
        Assert.That(Server(), Is.EqualTo("s6"));
    }

    /// <summary>
    /// The shared program keeps its own fixed ports whatever season the launcher has written down; only the season which
    /// is shown first (its game port on the website) follows the file.
    /// </summary>
    /// <param name="second">The season which runs beside Season 6.3.</param>
    /// <param name="offset">Its port offset.</param>
    [TestCase("s9", 100)]
    [TestCase("classic", 300)]
    public void TheSharedProgramKeepsItsPortsWithTheLaunchersFile(string second, int offset)
    {
        var options = this.CreateOptions(second, $"s6,{second}", true);
        var save = Path.Combine(this._folder, "save");
        var stored = HostSettingsStore.TryLoad(options.SettingsFilePath!)!;
        stored.StandaloneSharedHostMode = true;
        HostSettingsStore.Save(options.SettingsFilePath!, stored);
        HostSettings Server()
        {
            var settings = HostSettingsStore.TryLoad(options.SettingsFilePath!)!;
            settings.HubLinkCheck = () => true;
            settings.LaunchedPrimaryCheck = () => PrimarySeasonFile.Read(save)?.Season;
            return settings;
        }

        foreach (var written in new[] { null, second, "s6" })
        {
            PrimarySeasonFile.Delete(save);
            if (written is not null)
            {
                PrimarySeasonFile.Write(save, written, AdminPort);
            }

            var settings = Server();
            Assert.Multiple(() =>
            {
                Assert.That(settings.GetPrimarySeason(), Is.EqualTo(written ?? "s6"), "season");
                Assert.That(HnmoSeasonInstance.PortOffsetFor(settings.GetPrimarySeason()), Is.EqualTo(written == second ? offset : 0));
                Assert.That(settings.GetPrimaryAdminPort(), Is.EqualTo(AdminPort));
                Assert.That(settings.GetPrimaryConnectServerPort(), Is.EqualTo(GamePort));
                Assert.That(settings.GetAdminPanelHostSeason(), Is.EqualTo("shared"));
            });
        }
    }

    private LauncherOptions CreateOptions(string old, string on, bool hasSeasonNineData)
    {
        var seasons = on.Split(',');
        var save = Path.Combine(this._folder, "save");
        var settingsPath = Path.Combine(save, HostSettingsStore.FileName);
        HostSettingsStore.Save(settingsPath, new HostSettings
        {
            AdminPort = AdminPort,
            ConnectServerPort = GamePort,
            SeasonSixEnabled = seasons.Contains("s6"),
            SeasonNineEnabled = seasons.Contains("s9"),
            ArenaEnabled = seasons.Contains("arena"),
            ClassicEnabled = seasons.Contains("classic"),
        });

        // The check of the old databases at the first start of 1.0.8; afterwards only its record counts.
        GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = _ => old.Split(',', StringSplitOptions.RemoveEmptyEntries);
        GrandfatherSealStore.EvaluateOrRecordFirstStart(save);
        GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = null;
        return new LauncherOptions
        {
            Enabled = true,
            SavePath = save,
            SettingsFilePath = settingsPath,
            AdminUrl = $"http://127.0.0.1:{AdminPort}",
            ConnectServerPort = GamePort,
            DatabasePort = 25432,
            SeasonNineDataAvailable = hasSeasonNineData,
            HostSetupToken = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)),
        };
    }

    private sealed class StubLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => CancellationToken.None;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication()
        {
        }
    }
}
