// <copyright file="HostWindowTests.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.HostWindow.Tests;

using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using HNMO.Tray;
using NUnit.Framework;

/// <summary>The host window for Linux in front of a stand-in HNMO.</summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
[TestFixture]
[NonParallelizable]
public sealed class HostWindowTests
{
    private static readonly string[] AllActions =
    [
        "admin-panel", "web-game", "start-hnmo", "restart-hnmo", "stop-hnmo", "update-hnmo", "restore-undo", "restore-discard", "create-account", "create-account-offline",
        "cancel-restart", "online-players", "message-all", "backup-now", "backup-history", "schedule-restart", "view-logs", "open-save-folder", "settings-language",
        "maintenance", "weekend-boost", "copy-lan", "copy-internet", "copy-tailscale", "show-tailscale", "test-outside", "diagnose-ports", "event-timetable", "hub-link", "hub-unlink",
    ];

    private HeadlessUnitTestSession _session = null!;

    [OneTimeSetUp]
    public void Start() => this._session = HeadlessUnitTestSession.StartNew(typeof(TestApp));

    [OneTimeTearDown]
    public void Stop() => this._session.Dispose();

    [Test]
    public Task AllSeasonsAndActionsAreShown() => this.RunAsync("en", async (hnmo, session, window) =>
    {
        await session.PollAsync();
        Assert.That(session.Status, Is.EqualTo(TrayStatus.Ready));
        Assert.That(window.Title, Is.EqualTo("HNMO test server"));
        Assert.That(window.TotalOnline, Is.EqualTo(3));
        foreach (var season in new[] { "s6", "s9", "arena", "classic" })
        {
            Assert.That(window.Buttons[$"realm-start:{season}"], Has.Count.EqualTo(2), season);
            Assert.That(window.Buttons[$"realm-start:{season}"][0].IsEnabled, Is.EqualTo(season == "classic"), season);
            Assert.That(window.Buttons[$"realm-stop:{season}"][0].IsEnabled, Is.EqualTo(season != "classic"), season);
        }

        Assert.That(window.Buttons.Keys, Is.SupersetOf(AllActions));
        Assert.That(window.Buttons["start-hnmo"][0].IsEnabled, Is.False);
        Assert.That(window.Buttons["stop-hnmo"][0].IsEnabled, Is.True);
    });

    [Test]
    public Task WithoutHostAccountTheSignUpComesFirst() => this.RunAsync("vi", async (hnmo, session, window) =>
    {
        hnmo.Summary["hostAccountReady"] = false;
        await session.PollAsync();
        var open = window.Buttons.Where(b => b.Value.Any(x => x.IsEnabled)).Select(b => b.Key);
        Assert.That(open, Is.EquivalentTo(new[] { "admin-panel", "web-game", "restart-hnmo", "stop-hnmo", "create-account", "create-account-offline", "view-logs", "settings-language" }));
        Assert.That(window.Buttons["admin-panel"][0].Content, Is.EqualTo("Đăng ký"));
        Assert.That(window.Buttons["create-account"][0].FindAncestorOfType<Border>()!.IsEffectivelyVisible, Is.True);

        hnmo.Summary["hostAccountReady"] = true;
        await session.PollAsync();
        Assert.That(window.Buttons["message-all"].All(b => b.IsEnabled), Is.True);
        Assert.That(window.Buttons["create-account"][0].IsEffectivelyVisible, Is.False);
    });

    [Test]
    public Task ActionsReachHnmo() => this.RunAsync("en", async (hnmo, session, window) =>
    {
        await session.PollAsync();
        window.AnswerForTest = _ => true;
        window.TextForTest = "Hello";
        foreach (var (key, path, body) in new[]
        {
            ("message-all", "/api/control/host-window/message", """{"message":"Hello"}"""),
            ("player-kick:s9:Rage", "/api/control/host-window/kick", """{"season":"s9","playerName":"Rage"}"""),
            ("player-message:s6:Hero", "/api/control/host-window/message", """{"season":"s6","playerName":"Hero","message":"Hello"}"""),
            ("maintenance", "/api/control/host-window/maintenance", """{"enabled":true}"""),
            ("weekend-boost", "/api/control/host-window/weekend-boost", """{"enabled":false}"""),
            ("show-tailscale", "/api/control/host-window/show-tailscale", """{"enabled":true}"""),
            ("schedule-restart", "/api/control/host-window/restart-countdown", """{"minutes":5}"""),
            ("realm-start:classic", "/api/control/realms/classic/start", "{}"),
            ("realm-restart:s9", "/api/control/realms/s9/restart", "{}"),
            ("realm-stop:s6", "/api/control/realms/s6/stop", "{}"),
            ("backup-now", "/api/control/backup", """{"manual":true}"""),
            ("test-outside", "/api/control/host-window/test-outside", "{}"),
        })
        {
            hnmo.Posts.Clear();
            Click(window.Buttons[key][0]);
            await UntilAsync(() => hnmo.Posts.Count > 0 && window.Buttons[key][0].IsEnabled | window.IsAllowed(key) is false | key.Contains(':'), key);
            Assert.That(hnmo.Posts.First(), Is.EqualTo((path, body)), key);
        }
    });

    /// <summary>Without Tailscale the switch is grey; what is on can still be turned off.</summary>
    [Test]
    public Task TheTailscaleSwitchNeedsTailscale() => this.RunAsync("en", async (hnmo, session, window) =>
    {
        await session.PollAsync();
        Assert.That(window.Buttons["show-tailscale"][0].IsEnabled, Is.True);
        hnmo.Summary["phonePlay"]!.AsArray().RemoveAt(1);
        await session.PollAsync();
        Assert.That(window.Buttons["show-tailscale"][0].IsEnabled, Is.False);
        hnmo.Summary["showTailscaleToPlayers"] = true;
        await session.PollAsync();
        Assert.That(window.Buttons["show-tailscale"][0].IsEnabled, Is.True);
    });

    /// <summary>A backup without the players' data isn't told as a success.</summary>
    [Test]
    public Task ABackupWithoutPlayerDataIsAFailure() => this.RunAsync("en", async (hnmo, session, window) =>
    {
        await session.PollAsync();
        window.AnswerForTest = _ => true;
        hnmo.Answers["/api/control/backup"] = (200, """{"backup":{"fileName":"a.zip"},"databaseDump":false}""");
        Click(window.Buttons["backup-now"][0]);
        await UntilAsync(() => window.ResultText.StartsWith("The players' data was not saved: a.zip", StringComparison.Ordinal), "the failure is told");
        hnmo.Answers["/api/control/backup"] = (200, """{"backup":{"fileName":"b.zip"},"databaseDump":true}""");
        await UntilAsync(() => window.Buttons["backup-now"][0].IsEnabled, "ready again");
        Click(window.Buttons["backup-now"][0]);
        await UntilAsync(() => window.ResultText.Contains("b.zip", StringComparison.Ordinal) && window.ResultText.StartsWith("Backup created", StringComparison.Ordinal), "the success is told");
    });

    [Test]
    public Task ANoAnswerChangesNothing() => this.RunAsync("en", async (hnmo, session, window) =>
    {
        await session.PollAsync();
        var asked = 0;
        window.AnswerForTest = _ =>
        {
            asked++;
            return false;
        };
        string[] keys = ["stop-hnmo", "restart-hnmo", "realm-stop:s6", "realm-restart:s6", "maintenance", "weekend-boost", "player-kick:s6:Hero", "schedule-restart", "restore:hnmo-backup-20261223-040012.zip"];
        foreach (var key in keys)
        {
            Click(window.Buttons[key][0]);
        }

        await UntilAsync(() => asked == keys.Length, "every action asks first");
        await Task.Delay(100);
        Assert.That(hnmo.Posts, Is.Empty);
    });

    /// <summary>HNMO answers a stop before it ends: a restart must wait for the end, or nothing would run afterwards.</summary>
    [Test]
    public Task ARestartWaitsUntilHnmoIsGone() => this.RunAsync("en", async (hnmo, session, window) =>
    {
        var program = hnmo.RunProgram();
        await session.PollAsync();
        hnmo.Answers["/api/control/shutdown"] = (200, """{"ok":true}""");
        var restart = session.RestartAsync();
        await UntilAsync(() => hnmo.Posts.Any(p => p.Path == "/api/control/shutdown"), "the stop is asked");
        await Task.Delay(1000);
        Assert.That(hnmo.Starts, Is.Zero, "started while the old one still ran");
        Assert.That(restart.IsCompleted, Is.False);
        hnmo.GoAway();
        await Task.Delay(700);
        Assert.That(hnmo.Starts, Is.Zero, "started while the old program still ran");
        program.Kill();
        await program.WaitForExitAsync();
        Assert.That(await restart, Is.True, session.LastError);
        await UntilAsync(() => hnmo.Starts == 1, "the start script runs");
        Assert.That(session.Status, Is.EqualTo(TrayStatus.Starting));
    });

    /// <summary>After "not everybody could be saved" HNMO ends all the same: the warning is shown, and Start opens.</summary>
    [Test]
    public Task AStopWithAProblemOpensStartOnceHnmoIsGone() => this.RunAsync("en", async (hnmo, session, window) =>
    {
        var program = hnmo.RunProgram();
        await session.PollAsync();
        hnmo.Answers["/api/control/shutdown"] = (409, """{"ok":false,"error":"Not all players were saved."}""");
        var stop = session.StopAsync();
        await UntilAsync(() => hnmo.Posts.Any(p => p.Path == "/api/control/shutdown"), "the stop is asked");
        hnmo.GoAway();
        await Task.Delay(700);
        Assert.That(stop.IsCompleted, Is.False, "the program still runs");
        Assert.That(window.Buttons["start-hnmo"][0].IsEnabled, Is.False);
        program.Kill();
        await program.WaitForExitAsync();
        Assert.That(await stop, Is.True, session.LastError);
        Assert.That(session.StoppedByHost, Is.True);
        Assert.That(window.Buttons["start-hnmo"][0].IsEnabled, Is.True);
        Assert.That(window.Buttons["stop-hnmo"][0].IsEnabled, Is.False);
        Assert.That(window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text), Has.Some.Contains("Not all players were saved."));
    });

    /// <summary>One season wasn't confirmed as saved: HNMO ends all the same, so a restart must start it again.</summary>
    [Test]
    public Task ARestartWithAProblemStartsAgainAndShowsTheWarning() => this.RunAsync("en", async (hnmo, session, window) =>
    {
        var program = hnmo.RunProgram();
        await session.PollAsync();
        hnmo.Answers["/api/control/shutdown"] = (409, """{"ok":false,"error":"Season 9 was not confirmed."}""");
        var restart = session.RestartAsync();
        await UntilAsync(() => hnmo.Posts.Any(p => p.Path == "/api/control/shutdown"), "the stop is asked");
        await Task.Delay(700);
        Assert.That(hnmo.Starts, Is.Zero, "started while the old one still ran");
        hnmo.GoAway();
        program.Kill();
        await program.WaitForExitAsync();
        Assert.That(await restart, Is.True, session.LastError);
        await UntilAsync(() => hnmo.Starts == 1, "the start script runs");
        Assert.That(session.Status, Is.EqualTo(TrayStatus.Starting));
        Assert.That(window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text), Has.Some.Contains("Season 9 was not confirmed."), "the warning stays while HNMO starts");
    });

    /// <summary>HNMO which stays although it answered a stop is not called stopped, and nothing is started next to it.</summary>
    [Test]
    public Task ARestartOfAnHnmoWhichStaysStartsNothing() => this.RunAsync("en", async (hnmo, session, window) =>
    {
        hnmo.RunProgram();
        await session.PollAsync();
        var limit = HostSession.EndLimit;
        HostSession.EndLimit = TimeSpan.FromSeconds(1);
        try
        {
            hnmo.Answers["/api/control/shutdown"] = (409, """{"ok":false,"error":"Season 9 was not confirmed."}""");
            Assert.That(await session.RestartAsync(), Is.False);
        }
        finally
        {
            HostSession.EndLimit = limit;
        }

        Assert.That(session.LastError, Does.Contain("Season 9 was not confirmed."));
        Assert.That(session.StoppedByHost, Is.False);
        Assert.That(hnmo.Starts, Is.Zero);
    });

    /// <summary>HNMO which refuses the request (the host's key is wrong) doesn't end: the window says so at once.</summary>
    [Test]
    public Task ARefusedRequestIsNotWaitedFor() => this.RunAsync("en", async (hnmo, session, window) =>
    {
        hnmo.RunProgram();
        await session.PollAsync();
        hnmo.Answers["/api/control/shutdown"] = (403, """{"message":"Only on the host's computer."}""");
        var stop = session.StopAsync();
        Assert.That(await Task.WhenAny(stop, Task.Delay(5000)), Is.SameAs(stop));
        Assert.That(await stop, Is.False);
        Assert.That(session.LastError, Does.Contain("Only on the host's computer."));
    });

    /// <summary>Each reason of the launcher why a season doesn't run has a text; an unknown one would show its key.</summary>
    /// <param name="reason">The launcher's reason key.</param>
    /// <param name="en">A part of the English text.</param>
    /// <param name="vi">A part of the Vietnamese text.</param>
    [TestCase("seasonSwitchedOffByHub", "HNMO turned this season off", "HNMO đã tắt season này")]
    [TestCase("arenaDependencyTurnedOff", "the seasons that Arena needs", "các season mà Arena cần")]
    public void ASeasonWhichTheHubSwitchedOffSaysSo(string reason, string en, string vi)
    {
        Assert.That(TrayState.DownReasonText(reason, "en"), Does.Contain(en));
        Assert.That(TrayState.DownReasonText(reason, "vi"), Does.Contain(vi));
    }

    /// <summary>A season whose port is closed names the port, as the Windows window does, and HNMO isn't called ready.</summary>
    [TestCase("en", "Port 44405 is closed.", "HNMO is running, but not everything is open")]
    [TestCase("vi", "Cổng 44405 đang đóng.", "HNMO đang chạy, nhưng chưa mở hết")]
    public Task AClosedPortIsNamed(string language, string port, string status) => this.RunAsync(language, async (hnmo, session, window) =>
    {
        var season = hnmo.Summary["realmStatuses"]!.AsArray()[1]!;
        season["downReason"] = "port-in-use";
        season["closedPortsEn"] = "Port 44405 is closed.";
        season["closedPortsVi"] = "Cổng 44405 đang đóng.";
        season["notOpen"] = true;
        hnmo.Summary["recentEvents"] = new JsonArray(); // so the overview shows the lines of the window itself
        await session.PollAsync();
        var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.That(texts, Has.Some.EqualTo(port));
        Assert.That(texts, Has.None.EqualTo(TrayState.DownReasonText("port-in-use", language)));

        Assert.That(window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text), Has.Some.Contains(status));
    });

    /// <summary>The desktop alert at the end of a start names the season which isn't open, instead of calling HNMO ready.</summary>
    [Test]
    public Task TheAlertAfterAStartNamesAClosedSeason() => this.RunAsync("en", async (hnmo, session, window) =>
    {
        var alerts = Path.Combine(hnmo.Root, "alerts.log");
        var alert = Path.Combine(hnmo.Root, "notify");
        File.WriteAllText(alert, $"#!/bin/sh\necho \"$*\" >> '{alerts}'\n");
        File.SetUnixFileMode(alert, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Environment.SetEnvironmentVariable("HNMO_NOTIFY_SEND", alert);
        try
        {
            hnmo.Summary["realmStatuses"]!.AsArray()[1]!["notOpen"] = true;
            await session.PollAsync();
            await UntilAsync(() => File.Exists(alerts) && new FileInfo(alerts).Length > 0, "the alert");
            Assert.That(File.ReadAllText(alerts), Does.Contain("Season 9").And.Not.Contain("HNMO is ready"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_NOTIFY_SEND", null);
        }
    });

    /// <summary>HNMO is found when a folder above its own is a link, as the home folders of some systems are.</summary>
    [Test]
    public void HnmoIsFoundBehindALinkedParentFolder()
    {
        using var hnmo = new FakeHnmo();
        hnmo.RunProgram();
        var links = Directory.CreateTempSubdirectory("hnmo-link-");
        try
        {
            var parent = Path.Combine(links.FullName, "home");
            Directory.CreateSymbolicLink(parent, Path.GetDirectoryName(hnmo.Root)!);
            var root = Path.Combine(parent, Path.GetFileName(hnmo.Root));
            Assert.That(HostSystem.RealPath(root), Is.EqualTo(HostSystem.RealPath(hnmo.Root)));
            Assert.That(HostSystem.Running(root), Is.Not.Null);
        }
        finally
        {
            links.Delete(true);
        }
    }

    [Test]
    public Task AfterAStopOnlyStartIsOpen() => this.RunAsync("en", async (hnmo, session, window) =>
    {
        await session.PollAsync();
        Assert.That(Texts(), Does.Contain("3/4"));
        hnmo.Answers["/api/control/shutdown"] = (200, """{"ok":true}""");
        var stop = session.StopAsync();
        await UntilAsync(() => hnmo.Posts.Any(p => p.Path == "/api/control/shutdown"), "the stop is asked");
        hnmo.GoAway();
        Assert.That(await stop, Is.True, session.LastError);
        Assert.That(session.StoppedByHost, Is.True);
        Assert.That(window.Buttons["start-hnmo"][0].IsEnabled, Is.True);
        Assert.That(Texts(), Does.Contain("0/4"), "nothing runs any more");
        foreach (var key in new[] { "stop-hnmo", "restart-hnmo", "admin-panel", "backup-now", "message-all", "realm-stop:s6", "maintenance" })
        {
            Assert.That(window.Buttons[key][0].IsEnabled, Is.False, key);
        }

        // Started again elsewhere, for example in a terminal: the window follows it.
        hnmo.Listen();
        await session.PollAsync();
        Assert.That(session.StoppedByHost, Is.False);
        Assert.That(window.Buttons["stop-hnmo"][0].IsEnabled, Is.True);

        IEnumerable<string?> Texts() => window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text);
    });

    [Test]
    public Task AStartWhichHnmoRefusesIsExplained() => this.RunAsync("en", async (hnmo, session, window) =>
    {
        var asked = string.Empty;
        window.AnswerForTest = q =>
        {
            asked = q;
            return false;
        };
        hnmo.RunProgram("exit 77").Kill();
        hnmo.GoAway();
        await UntilAsync(() => HostSystem.Running(hnmo.Root) is null, "the program ends");
        // Without a log there is nothing to open: the reason stands in the window.
        Assert.That(await session.StartAsync(), Is.True);
        await UntilAsync(() => window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("hnmo-settings.json", StringComparison.Ordinal) is true), "the reason in the window");
        Assert.That(asked, Is.Empty);

        var log = Path.Combine(hnmo.Root, "save", "logs", TrayState.StoppedMessage(TrayState.SettingsUnreadableExitCode, null).LogFile);
        Directory.CreateDirectory(Path.GetDirectoryName(log)!);
        await File.WriteAllTextAsync(log, "x");
        await UntilAsync(() => window.Buttons["start-hnmo"][0].IsEnabled, "the next start");
        Assert.That(await session.StartAsync(), Is.True);
        await UntilAsync(() => asked.Contains("hnmo-settings.json", StringComparison.Ordinal), "the reason");
        Assert.That(window.Buttons["start-hnmo"][0].IsEnabled, Is.True);
    });

    /// <summary>A start which failed is not called ready: the window names it and shows the reason.</summary>
    [Test]
    public Task AFailedStartIsNotReadyAndShowsItsReason() => this.RunAsync("en", async (hnmo, session, window) =>
    {
        hnmo.Summary["startup"] = System.Text.Json.Nodes.JsonNode.Parse("""{"stage":"failed","percent":10,"phase":"creatingDatabase","text":"","firstRun":true,"elapsedSeconds":3,"error":"The disk is full."}""");
        foreach (var realm in hnmo.Summary["realmStatuses"]!.AsArray())
        {
            realm!["state"] = "stopped";
        }

        await session.PollAsync();

        var texts = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Assert.That(session.Status, Is.EqualTo(TrayStatus.Error));
        Assert.That(texts, Does.Contain("HNMO did not start").And.Contain("The disk is full.").And.Not.Contain("HNMO is starting..."));
    });

    [Test]
    public Task AnUpdateIsNotAStop() => this.RunAsync("en", async (hnmo, session, window) =>
    {
        var program = hnmo.RunProgram();
        await session.PollAsync();
        Directory.CreateDirectory(Path.Combine(hnmo.Root, "save", "updates", "runner"));
        var runner = Path.Combine(hnmo.Root, "save", "updates", "runner", "HNMO");
        File.Copy(Path.Combine(hnmo.Root, "web", "HNMO"), runner);
        using var installer = FakeHnmo.RunWaiting(runner);
        HostSession.MissingLimit = TimeSpan.Zero;
        program.Kill();
        await program.WaitForExitAsync();
        hnmo.GoAway();
        await session.PollAsync();
        Assert.That(session.StoppedByHost, Is.False);
        Assert.That(session.Leaving, Is.False);
        var came = 0;
        session.CameBack = () => came++;
        hnmo.Listen();
        await session.PollAsync();
        Assert.That(came, Is.EqualTo(1));
        installer.Kill();
        await installer.WaitForExitAsync();
    });

    [Test]
    public Task AQuestionBringsAHiddenWindowBack() => this.RunAsync("en", async (hnmo, session, window) =>
    {
        await session.PollAsync();
        window.Close();
        Assert.That(window.IsVisible, Is.False, "closing only hides");
        var question = window.ConfirmAsync("Really?", "HNMO");
        await UntilAsync(() => window.OwnedWindows.Count == 1, "the question opens");
        Assert.That(window.IsVisible, Is.True);
        window.OwnedWindows[0].Close();
        Assert.That(await question, Is.False);
    });

    [Test]
    public async Task ABrowserWhichDoesntOpenIsToldWithoutTheKey()
    {
        var script = Path.GetTempFileName();
        File.WriteAllText(script, "#!/bin/sh\necho \"no way to open $1\" >&2\nexit 3\n");
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Environment.SetEnvironmentVariable("HNMO_XDG_OPEN", script);
        try
        {
            await this.RunAsync("en", async (hnmo, session, window) =>
            {
                File.WriteAllText(Path.Combine(hnmo.Root, "save", "host-setup.token"), "secret-key");
                hnmo.Summary["hostAccountReady"] = false;
                await session.PollAsync();
                Click(window.Buttons["create-account"][0]);
                await UntilAsync(() => window.ResultText.StartsWith("Could not open it", StringComparison.Ordinal), "the reason");
                Assert.That(window.ResultText, Does.Contain("create-host-account").And.Not.Contain("secret-key"));
                Assert.That(File.ReadAllText(TrayLog.PathFor(hnmo.Root)), Does.Not.Contain("secret-key"));
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_XDG_OPEN", null);
            File.Delete(script);
        }
    }

    [Test]
    public void OneWindowForAFolder()
    {
        using var hnmo = new FakeHnmo();
        using var first = SingleWindow.Take(hnmo.Root, TimeSpan.Zero);
        Assert.That(first, Is.Not.Null);
        Assert.That(first!.WasAskedFor(), Is.False);
        Assert.That(SingleWindow.Take(hnmo.Root, TimeSpan.Zero), Is.Null);
        Assert.That(first.WasAskedFor(), Is.True);
        Assert.That(first.WasAskedFor(), Is.False);
    }

    [Test]
    public Task HnmoWhichGoesAwayIsShownAsStopped() => this.RunAsync("en", async (hnmo, session, window) =>
    {
        var asked = string.Empty;
        window.AnswerForTest = q =>
        {
            asked = q;
            return false;
        };
        await session.PollAsync();
        hnmo.GoAway();
        HostSession.MissingLimit = TimeSpan.Zero;
        await session.PollAsync();
        Assert.That(session.Status, Is.EqualTo(TrayStatus.Error));
        Assert.That(asked, Does.StartWith("HNMO stopped by itself."));
        Assert.That(window.Buttons["start-hnmo"][0].IsEnabled, Is.True);
    });

    [TestCase("overview", 0)]
    [TestCase("players", 1)]
    [TestCase("seasons", 2)]
    [TestCase("connection", 3)]
    [TestCase("events", 4)]
    [TestCase("settings", 5)]
    public async Task EverySectionIsDrawnInBothLanguages(string name, int section)
    {
        foreach (var language in new[] { "en", "vi" })
        {
            await this.RunAsync(language, async (hnmo, session, window) =>
            {
                await session.PollAsync();
                window.Select(section);
                Save(window, $"{name}-{language}");
                foreach (var text in window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible))
                {
                    Assert.That(text.Bounds.Width, Is.LessThanOrEqualTo(window.Width), text.Text);
                }
            });
        }
    }

    [Test]
    public Task SwitchingLanguageRefreshesRealmsAndPlayers() => this.RunAsync("en", async (hnmo, session, window) =>
    {
        await session.PollAsync();
        Assert.That(window.Buttons["realm-start:s6"].Select(b => b.Content?.ToString()), Has.All.EqualTo("▷ Start"));

        window.SetLanguage("vi");
        Assert.That(window.Buttons["realm-start:s6"].Select(b => b.Content?.ToString()), Has.All.EqualTo("▷ Bật"));
    });

    [TestCase("en")]
    [TestCase("vi")]
    public Task SpecialStatesAreDrawn(string language) => this.RunAsync(language, async (hnmo, session, window) =>
    {
        hnmo.Summary["hostAccountReady"] = false;
        await session.PollAsync();
        Save(window, $"first-start-{language}");
        window.Select(HostWindow.Options);
        Save(window, $"first-start-settings-{language}");
        window.Select(HostWindow.Overview);
        hnmo.Summary["hostAccountReady"] = true;
        hnmo.Summary["interruptedRestoreId"] = "x";
        hnmo.Summary["interruptedRestoreTime"] = "2026-12-23 13:00";
        hnmo.Summary["webGame"] = false;
        hnmo.Summary["scheduledRestart"] = new JsonObject { ["active"] = true, ["remainingSeconds"] = 299 };
        await session.PollAsync();
        Save(window, $"notices-{language}");
        hnmo.Summary["startup"] = new JsonObject { ["stage"] = "starting", ["percent"] = 40, ["phase"] = "server", ["text"] = "Setting up the game server", ["firstRun"] = true, ["elapsedSeconds"] = 80 };
        await session.PollAsync();
        Assert.That(session.Status, Is.EqualTo(TrayStatus.Starting));
        Save(window, $"starting-{language}");
    });

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static async Task UntilAsync(Func<bool> done, string what)
    {
        for (var i = 0; i < 200; i++)
        {
            if (done())
            {
                return;
            }

            await Task.Delay(25);
        }

        Assert.Fail("Waited too long: " + what);
    }

    // With HNMO_WINDOW_PICTURES set, the pictures stay for a person to look at.
    private static void Save(HostWindow window, string name)
    {
        var folder = Environment.GetEnvironmentVariable("HNMO_WINDOW_PICTURES");
        if (!string.IsNullOrEmpty(folder))
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var page = window.GetVisualDescendants().OfType<ScrollViewer>().First(v => v.IsEffectivelyVisible && v.Content is StackPanel);
            window.Height = Math.Max(560, window.Height + page.Extent.Height - page.Viewport.Height);
        }

        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        Assert.That(frame, Is.Not.Null);
        if (!string.IsNullOrEmpty(folder))
        {
            frame!.Save(Path.Combine(folder, name + ".png"), new PngBitmapEncoderOptions());
        }
    }

    [TestCase("en", "Starting the save game database...")]
    [TestCase("vi", "Đang khởi động cơ sở dữ liệu game...")]
    public Task StartupZeroPercent_IsIndeterminateAndHidesZeroPercent(string language, string expectedPhase) => this.RunAsync(language, async (hnmo, session, window) =>
    {
        hnmo.Summary["startup"] = JsonNode.Parse("""{"stage":"starting","percent":0,"phase":"startingDatabase","text":"","firstRun":true,"elapsedSeconds":12}""");
        await session.PollAsync();

        var bar = window.GetVisualDescendants().OfType<ProgressBar>().Single();
        var texts = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? string.Empty).ToList();
        Assert.That(bar.IsIndeterminate, Is.True);
        Assert.That(texts.Any(t => t.Contains(expectedPhase, StringComparison.Ordinal) && !t.Contains("0%", StringComparison.Ordinal)), Is.True);

        hnmo.Summary["startup"] = JsonNode.Parse("""{"stage":"starting","percent":40,"phase":"startingServer","text":"","firstRun":false,"elapsedSeconds":25}""");
        await session.PollAsync();
        Assert.That(bar.IsIndeterminate, Is.False);
        Assert.That(bar.Value, Is.EqualTo(40));
        texts = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? string.Empty).ToList();
        Assert.That(texts.Any(t => t.StartsWith("40%", StringComparison.Ordinal)), Is.True);
    });

    [TestCase("en", "HNMO is ready for players.")]
    [TestCase("vi", "HNMO đã sẵn sàng đón người chơi.")]
    public Task RecentActivity_TranslatesKnownLinesAndDropsInternalLines(string language, string expectedLine) => this.RunAsync(language, async (hnmo, session, window) =>
    {
        hnmo.Summary["recentEvents"] = JsonNode.Parse(
            """
            [
              { "time": "13:40", "message": "HNMO is ready" },
              { "time": "13:39", "message": "Some internal debug trace line" }
            ]
            """);
        await session.PollAsync();
        var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? string.Empty).ToList();
        Assert.That(texts.Any(t => t.Contains(expectedLine, StringComparison.Ordinal)), Is.True);
        Assert.That(texts.Any(t => t.Contains("Some internal debug trace line", StringComparison.Ordinal)), Is.False);
    });

    [Test]
    public Task BrandTheme_PreservesDynamicCardsMenuAndUpdateButton() => this.RunAsync("en", async (hnmo, session, window) =>
    {
        await session.PollAsync();
        var lightTheme = HostWindowTheme.Resolve("#1E40AF", "#F5F7FA", "#FFFFFF", "#B0B7C3");
        var branded = JsonNode.Parse(hnmo.Summary.ToJsonString())!.AsObject();
        branded["accentColor"] = "#1E40AF";
        branded["backgroundColor"] = "#F5F7FA";
        branded["panelColor"] = "#FFFFFF";
        branded["textColor"] = "#B0B7C3";
        window.ApplySummary(System.Text.Json.JsonDocument.Parse(branded.ToJsonString()).RootElement.Clone());

        Assert.That(window.RequestedThemeVariant, Is.EqualTo(Avalonia.Styling.ThemeVariant.Light));
        var innerColor = Avalonia.Media.Color.FromRgb(lightTheme.BgInner.R, lightTheme.BgInner.G, lightTheme.BgInner.B);
        var windowColor = Avalonia.Media.Color.FromRgb(lightTheme.BgWindow.R, lightTheme.BgWindow.G, lightTheme.BgWindow.B);
        var accentColor = Avalonia.Media.Color.FromRgb(lightTheme.Accent.R, lightTheme.Accent.G, lightTheme.Accent.B);

        var dynamicCards = window.GetVisualDescendants().OfType<Border>().Where(b => b.Tag is ThemeRole.Inner).ToList();
        Assert.That(dynamicCards, Is.Not.Empty);
        Assert.That(dynamicCards.All(b => ((Avalonia.Media.ISolidColorBrush)b.Background!).Color == innerColor), Is.True);
        Assert.That(dynamicCards.All(b => ((Avalonia.Media.ISolidColorBrush)b.Background!).Color != windowColor), Is.True);

        var pills = window.GetVisualDescendants().OfType<Pill>().ToList();
        Assert.That(pills, Is.Not.Empty);
        Assert.That(pills.All(p => ((Avalonia.Media.ISolidColorBrush)p.Background!).Color != windowColor), Is.True);

        window.ApplyUpdateStatus(new TrayState.TrayUpdateStatus("1.0.9", "1.1.0", true, "idle", null, null, false, 0, 0));
        Assert.That(((Avalonia.Media.ISolidColorBrush)window.Buttons[HostWindow.UpdateKey][0].Background!).Color, Is.EqualTo(accentColor));

        window.Select(HostWindow.Players);
        var activeMenu = window.GetVisualDescendants().OfType<Button>().First(b => Equals(b.Content, "Players"));
        Assert.That(((Avalonia.Media.ISolidColorBrush)activeMenu.Background!).Color, Is.EqualTo(innerColor));

        // Reset to unbranded dark green.
        window.ApplySummary(System.Text.Json.JsonDocument.Parse(hnmo.Summary.ToJsonString()).RootElement.Clone());
        Assert.That(window.RequestedThemeVariant, Is.EqualTo(Avalonia.Styling.ThemeVariant.Dark));
    });

    [Test]
    public void AppleScriptNotification_EscapesQuotesBackslashesAndControlChars()
    {
        var script = HostSystem.BuildMacNotificationScript("HNMO", "Line \"1\"\\path\r\nline\t2\x07 $(id)");
        Assert.That(script, Is.EqualTo("display notification \"Line \\\"1\\\"\\\\path  line 2 $(id)\" with title \"HNMO\""));
    }

    [Test]
    public void MacOsProcessParsing_MatchesSpacesSymlinksAndDotnetCwdOnly()
    {
        string[] places = ["/private/var/test/Application Support/HNMO/web/", "/var/test/Application Support/HNMO/web/"];
        var ps = """
            100 /var/test/Application Support/HNMO/web/HNMO --no-browser
            101 /other/var/test/Application Support/HNMO/web/HNMO --no-browser
            102 /private/var/test/Application Support/HNMO/launcher/osx-x64/HNMO.HostWindow /var/test/Application Support/HNMO
            103 /private/var/test/Application Support/HNMO/runtime/osx-x64/dotnet HNMO.dll --no-browser
            104 /bin/bash -l
            105 /private/var/test/Application Support/HNMO/web/HNMO --no-browser
            """;

        var matched = HostSystem.ParsePsMatchingPids(ps, places, selfPid: 105, StringComparison.OrdinalIgnoreCase, out var candidates);
        Assert.That(matched, Is.EquivalentTo(new[] { 100 }));
        Assert.That(candidates.Keys, Is.EquivalentTo(new[] { 101, 103 }));

        var lsof = """
            p101
            ftxt
            n/other/var/test/Application Support/HNMO/web/HNMO
            p103
            fcwd
            n/private/var/test/Application Support/HNMO/web
            ftxt
            n/private/var/test/Application Support/HNMO/runtime/osx-x64/dotnet
            p200
            fcwd
            n/private/var/test/Application Support/HNMO/web
            p201
            ftxt
            n/private/var/test/Application Support/HNMO/web/HNMO
            """;
        var lsofMatches = HostSystem.ParseLsofMatchingPids(lsof, places, candidates, StringComparison.OrdinalIgnoreCase);
        Assert.That(lsofMatches, Is.EquivalentTo(new[] { 103, 201 }));
    }

    [Test]
    public void ReadLogEnd_FiltersLinesCaseInsensitivelyAndKeepsTail()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(path, ["info one", "ERROR first", "info two", "error second", "Error third"]);
            Assert.That(HostWindow.ReadLogEnd(path, 2, "en", "error"), Is.EqualTo("error second\nError third"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void HostWindowMenuUsesCuaSoServer()
    {
        Assert.That(HostWindowApp.HostWindowMenuItem, Is.EqualTo(("Host window", "Cửa sổ server")));
    }

    [Test]
    public void RunToolCapture_TimesOutAndKillsHangingCommand()
    {
        var pidFile = Path.Combine(Path.GetTempPath(), $"hnmo-timeout-test-{Guid.NewGuid():N}.pid");
        try
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var output = HostSystem.RunToolCapture("/bin/sh", ["-c", $"echo $$ > '{pidFile}'; exec /bin/sleep 30"], TimeSpan.FromMilliseconds(600));
            watch.Stop();

            Assert.That(output, Is.Null);
            Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(2.5)));
            Assert.That(File.Exists(pidFile), Is.True);
            var pid = int.Parse(File.ReadAllText(pidFile).Trim(), System.Globalization.CultureInfo.InvariantCulture);
            var stopped = false;
            for (var i = 0; i < 20 && !stopped; i++)
            {
                try
                {
                    using var proc = System.Diagnostics.Process.GetProcessById(pid);
                    stopped = proc.HasExited;
                }
                catch (ArgumentException)
                {
                    stopped = true;
                }

                if (!stopped)
                {
                    Thread.Sleep(25);
                }
            }

            Assert.That(stopped, Is.True, $"pid {pid} should have been killed on timeout");
        }
        finally
        {
            if (File.Exists(pidFile))
            {
                File.Delete(pidFile);
            }
        }
    }

    [Test]
    public Task VietnameseFooterUsesChuServerAndOnlineButtonHasNoSmileyGlyph() => this.RunAsync("vi", async (hnmo, session, window) =>
    {
        await session.PollAsync();
        var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? string.Empty).ToList();
        Assert.That(texts.Any(t => t.Contains("chủ server vận hành", StringComparison.Ordinal)), Is.True);
        Assert.That(texts.Any(t => t.Contains("chủ máy chủ", StringComparison.Ordinal)), Is.False);
        Assert.That(window.Buttons["online-players"][0].Content?.ToString(), Is.EqualTo("Người chơi online (3)"));
    });

    [Test]
    public Task EqualBrandColours_ThenResetToNoBrand_RestoresEveryPartColour() => this.RunAsync("en", (hnmo, _, window) =>
    {
        var initialBg = ((Avalonia.Media.ISolidColorBrush)window.Background!).Color;
        var branded = System.Text.Json.JsonDocument.Parse("""{"gameName":"X","version":"1.0.9","accentColor":"#1E40AF","backgroundColor":"#222222","panelColor":"#222222","textColor":"#D0D0D0"}""").RootElement.Clone();
        window.ApplySummary(branded);
        Assert.That(((Avalonia.Media.ISolidColorBrush)window.Background!).Color, Is.Not.EqualTo(initialBg));

        var reset = System.Text.Json.JsonDocument.Parse("""{"gameName":"HNMO","version":"1.0.9"}""").RootElement.Clone();
        window.ApplySummary(reset);
        Assert.That(((Avalonia.Media.ISolidColorBrush)window.Background!).Color, Is.EqualTo(initialBg));
        return Task.CompletedTask;
    });

    [Test]
    public Task LightTheme_AndViCopy_FixNoticeCardsScrollFooterDisabledButtonsAndQrFrame() => this.RunAsync("vi", async (hnmo, session, window) =>
    {
        // Before any status event arrives, the empty Events page shows a full sentence (not a bare dash).
        var initialTexts = window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? string.Empty).ToList();
        Assert.That(initialTexts.Any(t => t.Contains("Chưa có sự kiện nào. Các thao tác và sự kiện của server sẽ hiện ở đây.", StringComparison.Ordinal)), Is.True);

        hnmo.Summary["hostAccountReady"] = false;
        hnmo.Summary["desktopReady"] = true;
        hnmo.Summary["webGame"] = false;
        hnmo.Summary["maintenanceMode"] = null;
        hnmo.Summary["weekendBoost"] = null;
        hnmo.Summary["recentEvents"] = new JsonArray();
        hnmo.Summary["backups"] = new JsonArray();
        hnmo.Summary["lastBackup"] = null;
        hnmo.Summary["accentColor"] = "#1E40AF";
        hnmo.Summary["backgroundColor"] = "#F5F7FA";
        hnmo.Summary["panelColor"] = "#FFFFFF";
        hnmo.Summary["textColor"] = "#B0B7C3";
        hnmo.Summary["showTailscaleToPlayers"] = false;
        hnmo.Summary["phonePlay"] = JsonNode.Parse("""[{"kind":"home","url":"http://192.168.1.10:8080","qrPng":"iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="}]""");
        await session.PollAsync();

        static double Lum(Avalonia.Media.Color c) => (0.299 * c.R) + (0.587 * c.G) + (0.114 * c.B);

        // Notice cards switch to light backgrounds with dark readable text.
        var signUpCard = window.GetVisualDescendants().OfType<Border>().Single(b => b.Tag is ThemeRole.GreenCard);
        var signUpBg = ((Avalonia.Media.ISolidColorBrush)signUpCard.Background!).Color;
        Assert.That(Lum(signUpBg), Is.GreaterThan(200));
        var signUpTexts = signUpCard.GetVisualDescendants().OfType<TextBlock>().Where(t => !string.IsNullOrWhiteSpace(t.Text) && t.FindAncestorOfType<Button>() is null).ToList();
        Assert.That(signUpTexts, Is.Not.Empty);
        Assert.That(signUpTexts.All(t => Lum(((Avalonia.Media.ISolidColorBrush)t.Foreground!).Color) < 100), Is.True);

        var noticeBanners = window.GetVisualDescendants().OfType<Border>().Where(b => b.Tag is ThemeRole.NoticeCard && b.IsVisible).ToList();
        Assert.That(noticeBanners, Is.Not.Empty);
        Assert.That(noticeBanners.All(b => Lum(((Avalonia.Media.ISolidColorBrush)b.Background!).Color) > 200), Is.True);

        // Outer ScrollViewer holds notices and pages, and footer border stays opaque on top with z-index.
        var scroll = window.GetVisualDescendants().OfType<ScrollViewer>().First(v => v.IsEffectivelyVisible && v.Content is StackPanel);
        Assert.That(scroll.ClipToBounds, Is.True);
        var footerBorder = window.GetVisualDescendants().OfType<Border>().First(b => b.Tag is ThemeRole.Window && b.BorderThickness.Top > 0);
        Assert.That(footerBorder.ZIndex, Is.GreaterThanOrEqualTo(10));
        Assert.That(Lum(((Avalonia.Media.ISolidColorBrush)footerBorder.Background!).Color), Is.GreaterThan(200));

        // Unknown maintenance/boost switches are disabled and dimmed.
        Assert.That(window.Buttons["maintenance"][0].IsEnabled, Is.False);
        Assert.That(window.Buttons["maintenance"][0].Opacity, Is.LessThan(0.9));
        Assert.That(window.Buttons["weekend-boost"][0].IsEnabled, Is.False);
        Assert.That(window.Buttons["weekend-boost"][0].Opacity, Is.LessThan(0.9));

        // VI copy checks (no "tài khoản host", "Giờ trên máy host", "Relay lỗi", or bare "—").
        var allTexts = window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? string.Empty).ToList();
        Assert.That(allTexts.Any(t => t.Contains("Đăng ký tài khoản chủ server trước", StringComparison.Ordinal)), Is.True);
        Assert.That(allTexts.Any(t => t.Contains("tài khoản host", StringComparison.Ordinal)), Is.False);
        Assert.That(allTexts.Any(t => t.Contains("Chưa có bản sao lưu", StringComparison.Ordinal)), Is.True);
        Assert.That(allTexts.Any(t => t.Contains("Giờ trên server", StringComparison.Ordinal)), Is.False);
        Assert.That(allTexts.Any(t => t.Contains("Kết nối game web chưa sẵn sàng.", StringComparison.Ordinal)), Is.True);
        Assert.That(allTexts.Any(t => t.Contains("Kết nối game web lỗi", StringComparison.Ordinal)), Is.True);

        // QR code frame stays pure white even when switching back to dark theme.
        var qrFrames = window.GetVisualDescendants().OfType<PhoneCode>().SelectMany(p => p.GetVisualDescendants().OfType<Border>()).Where(b => b.Tag is ThemeRole.Fixed).ToList();
        Assert.That(qrFrames, Is.Not.Empty);
        var darkSummary = JsonNode.Parse(hnmo.Summary.ToJsonString())!.AsObject();
        darkSummary.Remove("accentColor");
        darkSummary.Remove("backgroundColor");
        darkSummary.Remove("panelColor");
        darkSummary.Remove("textColor");
        window.ApplySummary(System.Text.Json.JsonDocument.Parse(darkSummary.ToJsonString()).RootElement.Clone());
        Assert.That(qrFrames.All(f => ((Avalonia.Media.ISolidColorBrush)f.Background!).Color == Avalonia.Media.Colors.White), Is.True);
    });

    [Test]
    public Task VietnameseUppercaseMarks_DrawnHeightFitsWithinLineHeight() => this.RunAsync("vi", (hnmo, session, window) =>
    {
        const string sample = "Ấ Ở Ẫ Ổ";
        var fontFamily = OperatingSystem.IsMacOS() ? Ui.MacDefaultFont : Avalonia.Media.FontManager.Current.DefaultFontFamily;
        var skName = OperatingSystem.IsMacOS() ? ".AppleSystemUIFont" : null;
        foreach (var size in new[] { 11.0, 11.5, 12.0, 12.5, 13.0, 14.0, 20.0 })
        {
            var lineHeight = Ui.VietnameseLineHeight(size);
            foreach (var bold in new[] { false, true })
            {
                var weight = bold ? Avalonia.Media.FontWeight.Bold : Avalonia.Media.FontWeight.Normal;
                var skStyle = bold ? SkiaSharp.SKFontStyle.Bold : SkiaSharp.SKFontStyle.Normal;
                using var skTypeface = skName is null
                    ? SkiaSharp.SKTypeface.FromFamilyName(null, skStyle)
                    : SkiaSharp.SKTypeface.FromFamilyName(skName, skStyle);
                using var skFont = new SkiaSharp.SKFont(skTypeface, (float)size);
                skFont.MeasureText(sample, out var bounds);
                using var layout = new Avalonia.Media.TextFormatting.TextLayout(
                    sample,
                    new Avalonia.Media.Typeface(fontFamily, weight: weight),
                    size,
                    Avalonia.Media.Brushes.White,
                    lineHeight: lineHeight);
                var line = layout.TextLines[0];
                Assert.That(bounds.Height, Is.LessThanOrEqualTo(line.Height), $"'{sample}' taller than line at {size}px bold={bold}");
                if (OperatingSystem.IsMacOS())
                {
                    Assert.That(line.Baseline + bounds.Top, Is.GreaterThanOrEqualTo(0), $"'{sample}' clipped at top at {size}px bold={bold}");
                    Assert.That(line.Baseline + bounds.Bottom, Is.LessThanOrEqualTo(line.Height), $"'{sample}' clipped at bottom at {size}px bold={bold}");
                }
            }
        }

        // Verify every visible TextBlock in the window picked up the global line-height handler.
        var blocks = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.FontSize > 0).ToList();
        Assert.That(blocks, Is.Not.Empty);
        Assert.That(blocks.All(t => !double.IsNaN(t.LineHeight) && t.LineHeight >= Ui.VietnameseLineHeight(t.FontSize)), Is.True);
        if (OperatingSystem.IsMacOS())
        {
            var wrong = blocks.Where(t => t.FontFamily.Name != ".AppleSystemUIFont").Select(t => $"{t.Text} -> '{t.FontFamily}' (Name='{t.FontFamily.Name}')").Take(5).ToList();
            Assert.That(wrong, Is.Empty, string.Join("; ", wrong));
        }

        return Task.CompletedTask;
    });

    [Test]
    public Task ProcessChecksRunOffUiThreadWithoutBlockingDispatcher() => this.RunAsync("en", async (hnmo, session, window) =>
    {
        var uiThreadId = Environment.CurrentManagedThreadId;

        async Task AssertDispatcherResponsiveAsync()
        {
            var uiRan = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            Dispatcher.UIThread.Post(() => uiRan.TrySetResult(Environment.CurrentManagedThreadId));
            var callbackThreadId = await uiRan.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.That(callbackThreadId, Is.EqualTo(uiThreadId));
        }

        // 1. PollAsync -> FollowMissingAsync: both RunningCheck and InstallingCheck run off the UI thread.
        hnmo.GoAway();
        var runningEntered = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var installingEntered = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseRunning = new ManualResetEventSlim(false);
        using var releaseInstalling = new ManualResetEventSlim(false);
        session.RunningCheck = _ =>
        {
            runningEntered.TrySetResult(Environment.CurrentManagedThreadId);
            releaseRunning.Wait(TimeSpan.FromSeconds(5));
            return null;
        };
        session.InstallingCheck = _ =>
        {
            installingEntered.TrySetResult(Environment.CurrentManagedThreadId);
            releaseInstalling.Wait(TimeSpan.FromSeconds(5));
            return false;
        };

        var poll = session.PollAsync();
        try
        {
            Assert.That(await runningEntered.Task.WaitAsync(TimeSpan.FromSeconds(5)), Is.Not.EqualTo(uiThreadId), "PollAsync RunningCheck");
            Assert.That(poll.IsCompleted, Is.False);
            await AssertDispatcherResponsiveAsync();
            releaseRunning.Set();

            Assert.That(await installingEntered.Task.WaitAsync(TimeSpan.FromSeconds(5)), Is.Not.EqualTo(uiThreadId), "PollAsync InstallingCheck");
            Assert.That(poll.IsCompleted, Is.False);
            await AssertDispatcherResponsiveAsync();
        }
        finally
        {
            releaseRunning.Set();
            releaseInstalling.Set();
        }

        await poll;

        // 2. StartAsync -> StartCoreAsync: RunningCheck runs off the UI thread.
        var startEntered = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseStart = new ManualResetEventSlim(false);
        session.RunningCheck = _ =>
        {
            startEntered.TrySetResult(Environment.CurrentManagedThreadId);
            releaseStart.Wait(TimeSpan.FromSeconds(5));
            return (1234, DateTimeOffset.UtcNow);
        };

        var start = session.StartAsync();
        try
        {
            Assert.That(await startEntered.Task.WaitAsync(TimeSpan.FromSeconds(5)), Is.Not.EqualTo(uiThreadId), "StartAsync RunningCheck");
            Assert.That(start.IsCompleted, Is.False);
            await AssertDispatcherResponsiveAsync();
        }
        finally
        {
            releaseStart.Set();
        }

        Assert.That(await start, Is.True);

        // 3. StopAsync -> IsGoneAsync: RunningCheck runs off the UI thread.
        using var healthyHnmo = new FakeHnmo("en");
        using var stopSession = new HostSession(healthyHnmo.Root, TraySettings.Load(healthyHnmo.Root), () => { });
        healthyHnmo.Answers["/api/control/shutdown"] = (200, """{"ok":true}""");
        var stopEntered = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseStop = new ManualResetEventSlim(false);
        stopSession.RunningCheck = _ =>
        {
            stopEntered.TrySetResult(Environment.CurrentManagedThreadId);
            releaseStop.Wait(TimeSpan.FromSeconds(5));
            return null;
        };

        var stop = stopSession.StopAsync();
        try
        {
            Assert.That(await stopEntered.Task.WaitAsync(TimeSpan.FromSeconds(5)), Is.Not.EqualTo(uiThreadId), "StopAsync RunningCheck");
            Assert.That(stop.IsCompleted, Is.False);
            await AssertDispatcherResponsiveAsync();
            healthyHnmo.GoAway();
        }
        finally
        {
            releaseStop.Set();
        }

        Assert.That(await stop, Is.True, stopSession.LastError);
    });

    [Test]
    public Task FollowMissingStopsAfterLeaveWhileRunningCheckIsInFlight() => this.RunAsync("en", async (hnmo, session, window) =>
    {
        hnmo.GoAway();
        var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim(false);
        var installingCalled = false;
        session.RunningCheck = _ =>
        {
            entered.TrySetResult(true);
            release.Wait(TimeSpan.FromSeconds(5));
            return null;
        };
        session.InstallingCheck = _ =>
        {
            installingCalled = true;
            return true;
        };

        var poll = session.PollAsync();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            session.Leave();
        }
        finally
        {
            release.Set();
        }

        await poll;
        Assert.That(installingCalled, Is.False);
        Assert.That(session.Updating, Is.False);
    });

    [Test]
    public Task ThemeChooser_SwitchesAllFivePresetsAndHonoursCustomBrandAsync() => this.RunAsync("en", async (hnmo, session, window) =>
    {
        await session.PollAsync();
        Assert.That(window.Buttons.ContainsKey("settings-theme"), Is.True);
        var themeButtons = window.Buttons["settings-theme"];
        Assert.That(themeButtons.Select(b => b.Content?.ToString()), Is.EqualTo(new[] { "Green", "Blue", "Gold", "Red", "Violet" }));

        window.SetLanguage("vi");
        Assert.That(themeButtons.Select(b => b.Content?.ToString()), Is.EqualTo(new[] { "Xanh lá", "Xanh dương", "Vàng", "Đỏ", "Tím" }));
        window.SetLanguage("en");

        var initialBg = ((Avalonia.Media.ISolidColorBrush)window.Background!).Color;
        var expectedVioletBg = Ui.ToBrush(HostWindowTheme.ForPreset("violet").BgWindow).Color;
        Click(themeButtons[4]); // Violet
        await UntilAsync(() =>
            hnmo.Posts.Any(p => p.Path == "/api/control/host-window/theme" && p.Body.Contains("\"violet\"", StringComparison.Ordinal))
            && ((Avalonia.Media.ISolidColorBrush)window.Background!).Color == expectedVioletBg,
            "violet theme saved and applied");
        var violetBg = ((Avalonia.Media.ISolidColorBrush)window.Background!).Color;
        Assert.That(violetBg, Is.Not.EqualTo(initialBg));
        Assert.That(violetBg, Is.EqualTo(expectedVioletBg));
        await UntilAsync(() => themeButtons.All(b => b.IsEnabled), "theme action finished");

        // Brand priority: custom brand colours override preset visuals even when windowTheme is a preset.
        hnmo.Summary["windowTheme"] = "blue";
        hnmo.Summary["hasCustomBrand"] = true;
        hnmo.Summary["accentColor"] = "#1E40AF";
        hnmo.Summary["backgroundColor"] = "#F5F7FA";
        hnmo.Summary["panelColor"] = "#FFFFFF";
        hnmo.Summary["textColor"] = "#B0B7C3";
        var expectedBrandBg = Ui.ToBrush(HostWindowTheme.Resolve("#1E40AF", "#F5F7FA", "#FFFFFF", "#B0B7C3").BgWindow).Color;
        for (var attempt = 0; attempt < 40 && ((Avalonia.Media.ISolidColorBrush)window.Background!).Color != expectedBrandBg; attempt++)
        {
            await Task.Delay(25);
            await session.PollAsync();
        }

        var lightBrandBg = ((Avalonia.Media.ISolidColorBrush)window.Background!).Color;
        Assert.That(lightBrandBg, Is.EqualTo(expectedBrandBg));
    });

    [Test]
    public Task HiddenRealm_ShowsNoticeAndShowAgainButton_AndClearsOnceVisibleAsync() => this.RunAsync("vi", async (hnmo, session, window) =>
    {
        hnmo.Summary["realmStatuses"] = JsonNode.Parse("""
            [
              { "season": "s6", "name": "Season 6.3", "state": "ready", "onlineCount": 2, "visible": true },
              { "season": "s9", "name": "Season 9", "state": "ready", "onlineCount": 1, "visible": false },
              { "season": "arena", "name": "Arena", "state": "starting", "onlineCount": 0, "visible": true },
              { "season": "classic", "name": "Classic 0.97d", "state": "stopped", "onlineCount": 0, "visible": true }
            ]
            """);
        await session.PollAsync();
        Assert.That(window.Buttons.ContainsKey("realm-show:s9"), Is.True);
        Assert.That(window.Buttons["realm-show:s9"][0].Content, Is.EqualTo("Hiện lại"));
        Assert.That(window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text), Has.Some.EqualTo("Đang ẩn với người chơi"));

        Click(window.Buttons["realm-show:s9"][0]);
        await UntilAsync(() => hnmo.Posts.Any(p => p.Path == "/api/control/realms/s9/visibility" && p.Body.Contains("\"visible\":true", StringComparison.Ordinal)), "unhide posted");
    });

    private Task RunAsync(string language, Func<FakeHnmo, HostSession, HostWindow, Task> test) => this._session.Dispatch(
        async () =>
        {
            HostSession.MissingLimit = TimeSpan.FromSeconds(20);
            using var hnmo = new FakeHnmo(language);
            using var session = new HostSession(hnmo.Root, TraySettings.Load(hnmo.Root), () => { });
            var window = new HostWindow(session);
            session.Attach(window);
            window.Show();
            await test(hnmo, session, window);
            session.Leave();
            window.Close();
            return true;
        },
        CancellationToken.None);

    private sealed class TestApp : Application
    {
        public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure(() => new HostWindowApp(string.Empty, null)).UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }
}
