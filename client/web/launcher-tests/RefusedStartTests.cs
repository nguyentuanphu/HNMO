using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

/// <summary>When no enabled season may start, the window shows the reason instead of a start which stays at 0 %.</summary>
[TestFixture]
public class RefusedStartTests
{
    /// <summary>The start has failed, with the reason in both languages in the window and one line in the log.</summary>
    [TestCase(true, false, "s9DataMissing", "Season 9 data pack", "Thiếu gói dữ liệu Season 9")]
    [TestCase(false, true, "arenaRequiresBoth", "Arena", "Đấu trường")]
    [TestCase(true, true, "s9DataMissing", "Season 9 data pack", "Thiếu gói dữ liệu Season 9")]
    [TestCase(false, false, "atLeastOneSeason", "at least one", "ít nhất một")]
    public async Task TheReasonIsShownAsync(bool seasonNine, bool arena, string key, string english, string vietnamese)
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo-refused-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(root, "save"));
        try
        {
            var log = new ListLogger();
            var launcher = new GameLauncher(
                new LauncherOptions
                {
                    Enabled = true,
                    SavePath = Path.Combine(root, "save"),
                    ServerPath = Path.Combine(root, "server"),
                    PostgresPath = Path.Combine(root, "postgres", "bin"),
                    SeasonSixEnabled = false,
                    SeasonNineEnabled = seasonNine,
                    SeasonNineDataAvailable = false,
                    ArenaEnabled = arena,
                    ClassicEnabled = false,
                },
                root,
                new StubLifetime(),
                log);

            var outcome = await launcher.LaunchDetailedUnlockedAsync(CancellationToken.None).ConfigureAwait(false);

            var snapshot = launcher.GetStartupSnapshot();
            Assert.Multiple(() =>
            {
                Assert.That(outcome.Ok, Is.False);
                Assert.That(outcome.MessageKey, Is.EqualTo(key));
                Assert.That(snapshot.Stage, Is.EqualTo(StartupStage.Failed), "the windows show the reason in this stage");
                Assert.That(snapshot.Error, Does.Contain(english).IgnoreCase.And.Contain(vietnamese).IgnoreCase);
                Assert.That(log.Errors, Has.Exactly(1).Contains(english).IgnoreCase);
            });
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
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

    private sealed class ListLogger : ILogger<GameLauncher>
    {
        public List<string> Errors { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error)
            {
                this.Errors.Add(formatter(state, exception));
            }
        }
    }
}
