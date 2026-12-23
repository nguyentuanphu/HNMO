// Unit tests for GameLauncher shutdown cancellation (silent-mode / control shutdown).
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class GameLauncherShutdownTests
{
    private sealed class StubLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() { }
    }

    private sealed class StoppingLifetime(CancellationToken stopping) : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => stopping;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() { }
    }

    /// <summary>
    /// The seasons save and end when the program is asked to end, not only when the web server let go of the last
    /// player's page (that is when the host calls StopAsync, which this test never does).
    /// </summary>
    [Test]
    public async Task TheSeasonsStopBeforeThePlayersPagesAreClosedAsync()
    {
        using var stopping = new CancellationTokenSource();
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true, s9Enabled: false, arenaEnabled: false, classicEnabled: true, lifetime: new StoppingLifetime(stopping.Token)).ConfigureAwait(false);
        await env.Launcher.StartAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(() => env.Launcher.IsRealmRunningForTest("s6") && env.Launcher.IsRealmRunningForTest("classic") && !env.Launcher.IsLaunching, Is.True.After(60_000, 100));

        await stopping.CancelAsync().ConfigureAwait(false);

        Assert.That(() => env.Launcher.IsRealmRunningForTest("s6") || env.Launcher.IsRealmRunningForTest("classic"), Is.False.After(30_000, 100));
        Assert.That((await env.Launcher.RequestShutdownStopAsync().ConfigureAwait(false)).RealmsSaved, Is.True);
    }

    [Test]
    public async Task RequestShutdownStopCancelsStartupAndMarksLauncherStopped()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-launcher-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var options = new LauncherOptions
            {
                Enabled = true,
                SavePath = Path.Combine(tempDir, "save"),
                ServerPath = Path.Combine(tempDir, "server"),
                PostgresPath = Path.Combine(tempDir, "postgres", "bin"),
            };

            var launcher = new GameLauncher(options, tempDir, new StubLifetime(), NullLogger<GameLauncher>.Instance);
            launcher.RequestShutdownStop();
            await launcher.StopAsync(CancellationToken.None).ConfigureAwait(false);

            // Second call remains idempotent without throwing.
            launcher.RequestShutdownStop();
            Assert.That(launcher.IsLaunching, Is.False);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
