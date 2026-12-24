// <copyright file="SeasonSwitchProgressTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using Bunit;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Components.Dashboard;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// What the host sees while seasons start: the progress at the switch, no link to a panel that doesn't answer yet, and
/// one setup checklist for all seasons.
/// </summary>
[TestFixture]
[NonParallelizable]
public class SeasonSwitchProgressTests
{
    private static readonly string[] Seasons = ["s6", "s9", "arena", "classic"];

    private DirectoryInfo _dir = null!;
    private WebApplication _launcher = null!;
    private Dictionary<string, object> _realms = null!;
    private TaskCompletionSource _syncDone = null!;
    private IResult _syncAnswer = null!;
    private HostSettings _saved = null!;
    private int _savesBeforeFailure = int.MaxValue;
    private string? _previousPort;
    private CultureInfo _previousCulture = null!;

    /// <summary>Starts a stand-in for the launcher.</summary>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._dir = Directory.CreateTempSubdirectory("hnmo-season-switch-");
        this._previousCulture = CultureInfo.CurrentUICulture;
        this._previousPort = Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName);
        this._syncDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        this._syncAnswer = Results.Ok(new { ok = true });
        this._savesBeforeFailure = int.MaxValue;
        this._realms = Seasons.ToDictionary(s => s, s => Realm(s, "ready"));
        this._saved = new HostSettings { DatabasePassword = "pw", SeasonSixEnabled = true, SeasonNineEnabled = true, ArenaEnabled = true, ClassicEnabled = true };

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseSetting("urls", "http://127.0.0.1:0");
        this._launcher = builder.Build();
        this._launcher.MapGet("/api/control/status", () => Results.Ok(new { hubLinked = true, realmStatuses = this._realms.Values.ToArray() }));
        this._launcher.MapPost("/api/control/seasons/sync", async () =>
        {
            await this._syncDone.Task.ConfigureAwait(false);
            return this._syncAnswer;
        });
        await this._launcher.StartAsync().ConfigureAwait(false);
        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, new Uri(this._launcher.Urls.Single()).Port.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Stops the stand-in.</summary>
    [TearDown]
    public async Task TearDownAsync()
    {
        this._syncDone.TrySetResult();
        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, this._previousPort);
        CultureInfo.CurrentUICulture = this._previousCulture;
        await this._launcher.DisposeAsync().ConfigureAwait(false);
        this._dir.Delete(true);
    }

    /// <summary>A season on its way up shows its progress under its switch, and its panel can't be opened before it runs.</summary>
    /// <param name="season">The season.</param>
    /// <param name="culture">The language.</param>
    /// <param name="waiting">Whether it waits for its turn.</param>
    [Test]
    public void ProgressIsShownAtTheSwitch(
        [Values("s6", "s9", "arena", "classic")] string season,
        [Values("en", "vi")] string culture,
        [Values(true, false)] bool waiting)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        this._realms[season] = Realm(season, waiting ? "stopped" : "starting", waiting ? null : 12, waiting);
        using var ctx = this.CreateContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;

        var page = ctx.Render<SeasonsPage>();

        page.WaitForState(() => page.FindAll($"#season-{season}-progress").Count > 0, TimeSpan.FromSeconds(10));
        var card = page.Find($"#season-card-{season}");
        Assert.That(card.QuerySelector($"#season-{season}-progress")?.TextContent, Does.Contain(waiting
                ? culture == "vi" ? "Đang chờ đến lượt" : "Waiting for its turn"
                : culture == "vi" ? "Đang khởi động (12s)" : "Starting (12s)"));
        foreach (var other in Seasons.Where(s => s != season))
        {
            Assert.That(page.FindAll($"#season-{other}-progress"), Is.Empty, other);
            Assert.That(page.Find($"#season-{other}-open").TagName, Is.EqualTo("A"), other);
        }

        if (season != HnmoSeasonInstance.Current)
        {
            Assert.That(page.Find($"#season-{season}-open").HasAttribute("disabled"), Is.True, "a panel that doesn't answer yet");
        }
    }

    /// <summary>Switching one of four seasons off restarts none of the others, so the page doesn't warn.</summary>
    /// <param name="season">The season.</param>
    /// <returns>The test task.</returns>
    [Test]
    public async Task SwitchingOffWarnsOfNoRestartAsync([Values("s6", "s9", "arena", "classic")] string season)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        foreach (var running in Seasons)
        {
            this._realms[running] = new { season = running, state = "ready", startedForPrograms = 4, closedPortsEn = "Port 1 is closed" };
        }

        using var ctx = this.CreateContext();
        var page = ctx.Render<SeasonsPage>();

        // The launcher's answer has arrived once the closed ports are shown.
        page.WaitForState(() => page.FindAll("#season-arena-closed-ports").Count > 0, TimeSpan.FromSeconds(10));
        var id = season switch { "s6" => "#season-six-enabled", "s9" => "#season-nine-enabled", _ => $"#{season}-enabled" };
        await page.Find(id).ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = false }).ConfigureAwait(false);
        Assert.That(page.FindAll("#seasons-restarts-others"), Is.Empty);
    }

    /// <summary>The page shows what happens while the launcher still works, and says "saved" only afterwards.</summary>
    [Test]
    public async Task SaveShowsTheProgressUntilTheLauncherIsDoneAsync()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._saved.ClassicEnabled = false;
        this._realms["classic"] = Realm("classic", "off");
        using var ctx = this.CreateContext();
        var page = ctx.Render<SeasonsPage>();

        await page.InvokeAsync(() => page.Find("#classic-enabled").Change(true)).ConfigureAwait(false);
        var click = page.InvokeAsync(() => page.Find("#save-seasons-btn").ClickAsync(new()));

        page.WaitForState(() => page.FindAll("#season-classic-progress").Count > 0, TimeSpan.FromSeconds(10));
        Assert.Multiple(() =>
        {
            Assert.That(page.Find("#season-classic-progress").TextContent, Does.Contain("Waiting for its turn"));
            Assert.That(page.Find("#save-seasons-btn").HasAttribute("disabled"), Is.True);
            Assert.That(page.Find("#season-classic-open").HasAttribute("disabled"), Is.True);
            Assert.That(page.FindAll("#seasons-status"), Is.Empty);
        });

        this._realms["classic"] = Realm("classic", "ready");
        this._syncDone.SetResult();
        await click.ConfigureAwait(false);
        page.WaitForState(() => page.FindAll("#seasons-status").Count > 0, TimeSpan.FromSeconds(10));
        Assert.Multiple(() =>
        {
            Assert.That(page.FindAll("#season-classic-progress"), Is.Empty);
            Assert.That(page.Find("#season-classic-open").TagName, Is.EqualTo("A"));
            Assert.That(page.FindAll("#seasons-status"), Has.Count.EqualTo(1));
        });
    }

    /// <summary>After a refusal the reason is shown, never "saved", and the switches show what is really on.</summary>
    /// <param name="season">The season that is switched off.</param>
    /// <param name="status">The launcher's answer.</param>
    [Test]
    public async Task RefusalPutsTheSwitchesBackAsync([Values("s9", "arena", "classic")] string season, [Values(400, 409, 500)] int status)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var id = season switch { "s9" => "#season-nine-enabled", "arena" => "#arena-enabled", _ => "#classic-enabled" };
        this._syncAnswer = status == 500 ? Results.StatusCode(500) : Results.Json(new { ok = false, messageEn = "Not possible now.", messageVi = "Chưa được." }, statusCode: status);
        this._syncDone.SetResult();
        using var ctx = this.CreateContext();
        var page = ctx.Render<SeasonsPage>();
        Assert.That(page.Find(id).HasAttribute("checked"), Is.True);

        await page.InvokeAsync(() => page.Find(id).Change(false)).ConfigureAwait(false);
        await page.InvokeAsync(() => page.Find("#save-seasons-btn").ClickAsync(new())).ConfigureAwait(false);
        page.WaitForState(() => page.FindAll("#seasons-errors").Count > 0 && !page.Find("#save-seasons-btn").HasAttribute("disabled"), TimeSpan.FromSeconds(10));

        Assert.Multiple(() =>
        {
            Assert.That(page.Find("#seasons-errors").TextContent, Does.Contain(status == 500 ? "Could not sync" : "Not possible now."));
            Assert.That(page.FindAll("#seasons-status"), Is.Empty);
            Assert.That(page.FindAll("#seasons-restart-banner"), Is.Empty);
            Assert.That(page.Find(id).HasAttribute("checked"), Is.True, "the page");
            Assert.That(HnmoSeasonInstance.IsEnabled(this._saved, season), Is.True, "the file");
            Assert.That(page.FindAll($"#season-{season}-open"), Has.Count.EqualTo(1));
        });
    }

    /// <summary>A refusal whose old switches can't be saved again shows both reasons and never says "saved".</summary>
    [Test]
    public async Task RefusalWithAHeldSettingsFileIsNotReportedAsSavedAsync()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._syncAnswer = Results.Json(new { ok = false, messageEn = "Not possible now." }, statusCode: 409);
        this._syncDone.SetResult();
        this._savesBeforeFailure = 1;
        using var ctx = this.CreateContext();
        var page = ctx.Render<SeasonsPage>();

        await page.InvokeAsync(() => page.Find("#classic-enabled").Change(false)).ConfigureAwait(false);
        await page.InvokeAsync(() => page.Find("#save-seasons-btn").ClickAsync(new())).ConfigureAwait(false);
        page.WaitForState(() => page.FindAll("#seasons-errors").Count > 0, TimeSpan.FromSeconds(10));

        Assert.That(page.Find("#seasons-errors").TextContent, Does.Contain("Not possible now.").And.Contain("The file is held."));
        Assert.That(page.FindAll("#seasons-status"), Is.Empty);
        Assert.That(page.Find("#classic-enabled").HasAttribute("checked"), Is.False, "what is in the file");
    }

    /// <summary>When the launcher takes too long, the page says so; it doesn't say "saved" and doesn't ask for a restart.</summary>
    /// <param name="culture">The language.</param>
    /// <param name="text">A part of the expected text.</param>
    [TestCase("en", "haven't finished starting")]
    [TestCase("vi", "vẫn chưa khởi động")]
    public async Task SlowLauncherIsReportedAsSuchAsync(string culture, string text)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        var before = SeasonsPage.SwitchTimeout;
        SeasonsPage.SwitchTimeout = TimeSpan.FromMilliseconds(300);
        try
        {
            using var ctx = this.CreateContext();
            var page = ctx.Render<SeasonsPage>();
            await page.InvokeAsync(() => page.Find("#classic-enabled").Change(false)).ConfigureAwait(false);
            await page.InvokeAsync(() => page.Find("#save-seasons-btn").ClickAsync(new())).ConfigureAwait(false);
            page.WaitForState(() => page.FindAll("#seasons-errors").Count > 0, TimeSpan.FromSeconds(10));

            Assert.That(page.Find("#seasons-errors").TextContent, Does.Contain(text));
            Assert.That(page.FindAll("#seasons-restart-banner"), Is.Empty);
            Assert.That(this._saved.ClassicEnabled, Is.False, "the choice is kept");
        }
        finally
        {
            SeasonsPage.SwitchTimeout = before;
        }
    }

    /// <summary>The season menu on every page and the dashboard's buttons lead to the progress, not to a dead address.</summary>
    /// <param name="season">The season.</param>
    /// <param name="culture">The language.</param>
    [Test]
    public void MenusLeadToTheProgressUntilTheSeasonRuns([Values("s9", "arena", "classic")] string season, [Values("en", "vi")] string culture)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        this._realms[season] = Realm(season, "starting", 3);
        using var ctx = this.CreateContext();

        var menu = ctx.Render<SeasonSwitcher>();
        var buttons = ctx.Render<SeasonChooser>();

        menu.WaitForState(() => menu.Find($"#season-switch-{season}").GetAttribute("href") == "seasons", TimeSpan.FromSeconds(10));
        buttons.WaitForState(() => buttons.Find($"#season-button-{season}").GetAttribute("href") == "seasons", TimeSpan.FromSeconds(10));
        Assert.That(menu.Find($"#season-switch-{season}").GetAttribute("title"), Does.Contain(culture == "vi" ? "đang khởi động" : "is starting"));

        this._realms[season] = Realm(season, "ready");
        menu.WaitForState(() => menu.Find($"#season-switch-{season}").GetAttribute("href")!.StartsWith("http", StringComparison.Ordinal), TimeSpan.FromSeconds(10));

        _ = menu.InvokeAsync(() => menu.Find($"#season-switch-{season}").ClickAsync(new()));
        menu.WaitForState(() => menu.Find($"#season-switch-{season}").QuerySelector(".spinner-border") is not null, TimeSpan.FromSeconds(10));
    }

    /// <summary>The setup wizard shows the seasons that are starting.</summary>
    [Test]
    public void WizardShowsTheStartingSeasons()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._realms["s9"] = Realm("s9", "starting", 5);
        this._realms["arena"] = Realm("arena", "stopped", null, waiting: true);
        using var ctx = this.CreateContext();

        var progress = ctx.Render<SeasonStartProgress>();

        progress.WaitForState(() => progress.FindAll("#season-start-progress").Count > 0, TimeSpan.FromSeconds(10));
        Assert.Multiple(() =>
        {
            Assert.That(progress.Find("#season-start-s9").TextContent, Does.Contain("starting (5s)"));
            Assert.That(progress.Find("#season-start-arena").TextContent, Does.Contain("waiting for its turn"));
            Assert.That(progress.FindAll("#season-start-classic"), Is.Empty);
        });
    }

    /// <summary>A setup finished in one season's panel is finished in all of them, also after it was unticked there.</summary>
    [Test]
    public void ChecklistIsSharedByTheSeasons()
    {
        var path = Path.Combine(this._dir.FullName, "host-setup-checklist.json");
        SetupWizardService Panel(IHnmoPlayerStateRowBackend database) =>
            new(new ServiceCollection().BuildServiceProvider(), NullLogger<SetupWizardService>.Instance, database, path);
        var first = Panel(new InMemoryHnmoPlayerStateRowBackend());
        var second = Panel(new InMemoryHnmoPlayerStateRowBackend());

        first.ToggleChecklistItem("seasons", true);
        first.CompleteWizard();
        Assert.That(second.LoadChecklist().WizardCompleted, Is.True);
        Assert.That(second.LoadChecklist().Seasons, Is.True);

        second.ToggleChecklistItem("seasons", false);
        Assert.That(first.LoadChecklist().Seasons, Is.False, "unticked in one season, not brought back by the other's old copy");
        Assert.That(first.LoadChecklist().WizardCompleted, Is.True);
    }

    /// <summary>A checklist from before the shared one is taken over, whichever season's panel is opened first.</summary>
    [Test]
    public void OldChecklistIsTakenOver([Values(true, false)] bool otherSeasonFirst)
    {
        var path = Path.Combine(this._dir.FullName, "host-setup-checklist.json");
        var database = new InMemoryHnmoPlayerStateRowBackend();
        var before = new SetupWizardService(new ServiceCollection().BuildServiceProvider(), null, database);
        before.ToggleChecklistItem("gameName", true);
        before.CompleteWizard();
        if (otherSeasonFirst)
        {
            // Another season wrote the file before this one's panel was opened after the update.
            File.WriteAllText(path, JsonSerializer.Serialize(new SetupWizardChecklistState { Email = true, TakenOverSeasons = ["another"] }));
        }

        var state = new SetupWizardService(new ServiceCollection().BuildServiceProvider(), null, database, path).LoadChecklist();

        Assert.That(state.WizardCompleted, Is.True);
        Assert.That(state.GameName, Is.True);
        Assert.That(state.Email, Is.EqualTo(otherSeasonFirst));
        Assert.That(JsonSerializer.Deserialize<SetupWizardChecklistState>(File.ReadAllText(path))!.WizardCompleted, Is.True);
    }

    /// <summary>A damaged shared file isn't replaced by one season's older copy; it is kept when the host changes something.</summary>
    [Test]
    public void DamagedSharedChecklistIsKept()
    {
        var path = Path.Combine(this._dir.FullName, "host-setup-checklist.json");
        var service = new SetupWizardService(new ServiceCollection().BuildServiceProvider(), null, new InMemoryHnmoPlayerStateRowBackend(), path);
        service.CompleteWizard();
        File.WriteAllText(path, "{ broken");

        Assert.That(service.LoadChecklist().WizardCompleted, Is.True);
        Assert.That(File.ReadAllText(path), Is.EqualTo("{ broken"), "reading changes nothing");

        service.ToggleChecklistItem("email", true);
        Assert.That(service.LoadChecklist().Email, Is.True);
        Assert.That(File.ReadAllText(path + ".damaged"), Is.EqualTo("{ broken"));
    }

    /// <summary>A file that another program holds is not replaced: the other seasons' progress is in it.</summary>
    [Test]
    [Platform("Win")]
    public void HeldSharedChecklistIsNotReplaced()
    {
        var path = Path.Combine(this._dir.FullName, "host-setup-checklist.json");
        File.WriteAllText(path, JsonSerializer.Serialize(new SetupWizardChecklistState { Email = true, Safety = true, TakenOverSeasons = ["another"] }));
        var database = new InMemoryHnmoPlayerStateRowBackend();
        new SetupWizardService(new ServiceCollection().BuildServiceProvider(), null, database).ToggleChecklistItem("gameName", true);
        var service = new SetupWizardService(new ServiceCollection().BuildServiceProvider(), null, database, path);

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.That(service.LoadChecklist().GameName, Is.True);
        }

        var state = service.LoadChecklist();
        Assert.That((state.Email, state.Safety, state.GameName), Is.EqualTo((true, true, true)));
    }

    /// <summary>Two seasons take over at the same moment: the one whose write was lost is taken over at its next load.</summary>
    [Test]
    public void LostWriteOfAnotherSeasonIsTakenOverAgain()
    {
        var path = Path.Combine(this._dir.FullName, "host-setup-checklist.json");
        var database = new InMemoryHnmoPlayerStateRowBackend();
        new SetupWizardService(new ServiceCollection().BuildServiceProvider(), null, database).ToggleChecklistItem("gameName", true);
        var service = new SetupWizardService(new ServiceCollection().BuildServiceProvider(), null, database, path);
        _ = service.LoadChecklist();

        // The other season read the file before this one wrote, and wrote after it.
        File.WriteAllText(path, JsonSerializer.Serialize(new SetupWizardChecklistState { Email = true, TakenOverSeasons = ["another"] }));

        var state = service.LoadChecklist();
        Assert.That((state.Email, state.GameName), Is.EqualTo((true, true)));
        Assert.That(state.TakenOverSeasons, Is.EquivalentTo(new[] { "another", HnmoSeasonInstance.Current }));
        Assert.That(state.Clone().TakenOverSeasons, Is.EquivalentTo(state.TakenOverSeasons), "a copy that is saved keeps the marks");
    }

    private static object Realm(string season, string state, int? elapsed = null, bool waiting = false) =>
        new { season, state, elapsedSeconds = elapsed, waiting, firstStartNote = false };

    private BunitContext CreateContext()
    {
        var ctx = new BunitContext();
        var settings = new Mock<IHostSettingsService>();
        settings.SetupGet(s => s.SettingsFilePath).Returns(Path.Combine(this._dir.FullName, "hnmo-settings.json"));
        settings.Setup(s => s.Load()).Returns(Copy);
        settings.Setup(s => s.LoadToSave()).Returns(Copy);
        settings.Setup(s => s.IsHubAccountLinked()).Returns(true);
        settings.Setup(s => s.Validate(It.IsAny<HostSettings>(), It.IsAny<IReadOnlySet<int>?>())).Returns([]);
        settings.Setup(s => s.SaveAsync(It.IsAny<HostSettings>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Returns<HostSettings, string?, CancellationToken>((s, _, _) =>
            {
                if (this._savesBeforeFailure-- <= 0)
                {
                    throw new IOException("The file is held.");
                }

                this._saved = s.CloneAdmissionSnapshot();
                this._saved.DatabasePassword = s.DatabasePassword;
                return Task.CompletedTask;
            });
        ctx.Services.AddSingleton(settings.Object);
        ctx.Services.AddSingleton(Mock.Of<IServerRestartService>());
        ctx.Services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext { Connection = { RemoteIpAddress = System.Net.IPAddress.Loopback, LocalIpAddress = System.Net.IPAddress.Loopback }, Request = { Host = new HostString("localhost", 8095) } },
        });
        ctx.Services.AddSingleton<NavigationHistory>();
        return ctx;

        HostSettings Copy()
        {
            var copy = this._saved.CloneAdmissionSnapshot();
            copy.DatabasePassword = this._saved.DatabasePassword;
            return copy;
        }
    }
}
