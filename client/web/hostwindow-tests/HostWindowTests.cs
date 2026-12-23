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
[TestFixture]
[NonParallelizable]
public sealed class HostWindowTests
{
    private static readonly string[] AllActions =
    [
        "admin-panel", "web-game", "start-hnmo", "restart-hnmo", "stop-hnmo", "update-hnmo", "restore-undo", "restore-discard", "create-account", "create-account-offline",
        "cancel-restart", "online-players", "message-all", "backup-now", "backup-history", "schedule-restart", "view-logs", "open-save-folder", "settings-language",
        "maintenance", "weekend-boost", "copy-lan", "copy-internet", "copy-tailscale", "test-outside", "diagnose-ports", "event-timetable", "hub-link", "hub-unlink",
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

    [Test]
    public Task ARefusedStopKeepsHnmoRunning() => this.RunAsync("en", async (hnmo, session, window) =>
    {
        await session.PollAsync();
        hnmo.Answers["/api/control/shutdown"] = (409, """{"ok":false,"error":"A backup is running."}""");
        Assert.That(await session.StopAsync(), Is.False);
        Assert.That(session.StoppedByHost, Is.False);
        Assert.That(session.LastError, Is.Not.Empty);
        await session.PollAsync();
        Assert.That(session.Status, Is.EqualTo(TrayStatus.Ready));
    });

    [Test]
    public Task AfterAStopOnlyStartIsOpen() => this.RunAsync("en", async (hnmo, session, window) =>
    {
        await session.PollAsync();
        hnmo.Answers["/api/control/shutdown"] = (200, """{"ok":true,"playersSaved":true}""");
        Assert.That(await session.StopAsync(), Is.True, session.LastError);
        hnmo.GoAway();
        Assert.That(session.StoppedByHost, Is.True);
        Assert.That(window.Buttons["start-hnmo"][0].IsEnabled, Is.True);
        foreach (var key in new[] { "stop-hnmo", "restart-hnmo", "admin-panel", "backup-now", "message-all", "realm-stop:s6", "maintenance" })
        {
            Assert.That(window.Buttons[key][0].IsEnabled, Is.False, key);
        }

        // Started again elsewhere, for example in a terminal: the window follows it.
        hnmo.Listen();
        await session.PollAsync();
        Assert.That(session.StoppedByHost, Is.False);
        Assert.That(window.Buttons["stop-hnmo"][0].IsEnabled, Is.True);
    });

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
