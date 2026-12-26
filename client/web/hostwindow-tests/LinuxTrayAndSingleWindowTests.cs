// <copyright file="LinuxTrayAndSingleWindowTests.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.HostWindow.Tests;

using Avalonia;
using Avalonia.Headless;
using Avalonia.Themes.Fluent;
using HNMO.Tray;
using NUnit.Framework;

/// <summary>Tests for Linux/macOS tray menu entries, D-Bus tray detection, way-back hint, and second-start reopening.</summary>
[TestFixture]
public sealed class LinuxTrayAndSingleWindowTests
{
    private HeadlessUnitTestSession _session = null!;

    [OneTimeSetUp]
    public void Start() => this._session = HeadlessUnitTestSession.StartNew(typeof(TestApp));

    [OneTimeTearDown]
    public void Stop() => this._session.Dispose();

    [Test]
    public void SingleWindow_SecondStartCreatesShowRequestConsumedOnce()
    {
        var temp = Path.Combine(Path.GetTempPath(), "hnmo-single-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var first = SingleWindow.Take(temp, TimeSpan.Zero);
            Assert.That(first, Is.Not.Null);
            Assert.That(first!.WasAskedFor(), Is.False);

            using var second = SingleWindow.Take(temp, TimeSpan.Zero);
            Assert.That(second, Is.Null, "Second launch for the same folder must defer to the running window.");
            Assert.That(first.WasAskedFor(), Is.True, "Running window must see the show request from the second launch.");
            Assert.That(first.WasAskedFor(), Is.False, "Show request must be consumed once.");
        }
        finally
        {
            if (Directory.Exists(temp))
            {
                Directory.Delete(temp, recursive: true);
            }
        }
    }

    [TestCase("   boolean true\n", true)]
    [TestCase("method return time=1 sender=:1.0 -> destination=:1.2\n   boolean true\n", true)]
    [TestCase("   boolean false\n", false)]
    [TestCase("(true,)\n", true)]
    [TestCase("(false,)\n", false)]
    [TestCase("", false)]
    [TestCase(null, false)]
    public void ParseStatusNotifierHasOwner_RecognizesDbusSendAndGdbusReplies(string? reply, bool expected)
    {
        Assert.That(HostWindowApp.ParseStatusNotifierHasOwner(reply), Is.EqualTo(expected));
    }

    [Test]
    public Task BuildTrayMenuEntries_ContainsExactSevenItemsInOrder() => this._session.Dispatch(
        () =>
        {
            var temp = Path.Combine(Path.GetTempPath(), "hnmo-menu-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                using var session = new HostSession(temp, new TraySettings { Language = "vi" }, () => { });
                var window = new HostWindow(session);
                var items = HostWindowApp.BuildTrayMenuEntries(window)
                    .Where(e => e is not null)
                    .Select(e => (e!.Value.En, e.Value.Vi))
                    .ToList();

                Assert.That(items, Is.EqualTo(new[]
                {
                    ("Host window", "Cửa sổ server"),
                    ("Open the game", "Mở game"),
                    ("Open the admin panel", "Mở trang quản trị"),
                    ("Show the log", "Xem nhật ký"),
                    ("Restart HNMO", "Khởi động lại HNMO"),
                    ("Stop HNMO", "Tắt HNMO"),
                    ("Quit (stop HNMO and close)", "Thoát (tắt HNMO và đóng)"),
                }));

                window.Close();
            }
            finally
            {
                Directory.Delete(temp, recursive: true);
            }

            return Task.FromResult(true);
        },
        CancellationToken.None);

    [Test]
    public Task SetTrayAvailable_TogglesWayBackHintAndShowAgainRestoresHiddenWindow() => this._session.Dispatch(
        () =>
        {
            var temp = Path.Combine(Path.GetTempPath(), "hnmo-hint-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                using var session = new HostSession(temp, new TraySettings { Language = "vi", KeepRunningOnClose = true }, () => { });
                var window = new HostWindow(session);
                window.Show();

                window.SetTrayAvailable(false);
                Assert.That(window.KeepRunningHintControl.IsVisible, Is.True);
                Assert.That(window.KeepRunningHintControl.Text, Is.EqualTo("Mở lại HNMO để hiện lại cửa sổ này."));

                window.SetLanguage("en");
                Assert.That(window.KeepRunningHintControl.Text, Is.EqualTo("Open HNMO again to show this window again."));

                window.SetTrayAvailable(true);
                Assert.That(window.KeepRunningHintControl.IsVisible, Is.False);

                // Closing with KeepRunningOnClose hides; ShowAgain (called by second start) brings it back.
                window.Hide();
                Assert.That(window.IsVisible, Is.False);
                window.ShowAgain();
                Assert.That(window.IsVisible, Is.True);

                window.Close();
            }
            finally
            {
                Directory.Delete(temp, recursive: true);
            }

            return Task.FromResult(true);
        },
        CancellationToken.None);

    private sealed class TestApp : Application
    {
        public override void Initialize() => this.Styles.Add(new FluentTheme());

        public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<TestApp>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }
}
