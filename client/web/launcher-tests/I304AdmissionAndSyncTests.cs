using HNMO.Integrity;
using HNMO.Interfaces;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Regression tests for 1.0.9 i304 #677 boot admission checks on start/restart/crash auto-restart.
/// </summary>
[TestFixture]
public class I304AdmissionAndSyncTests
{
    private string _saveDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        this._saveDir = Path.Combine(Path.GetTempPath(), "hnmo-i304-adm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._saveDir);
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            if (Directory.Exists(this._saveDir))
            {
                Directory.Delete(this._saveDir, recursive: true);
            }
        }
        catch
        {
        }
    }

    [Test]
    public void EvaluateRealmStartOrBootAllowsPrimaryFallbackWhenNoOtherRealmRunningAndBlocksSecondary()
    {
        var options = new LauncherOptions
        {
            SavePath = this._saveDir,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
        };
        var launcher = new GameLauncher(options, this._saveDir, new StubLifetime(), NullLogger<GameLauncher>.Instance);
        var unlinkedMulti = new HostSettings
        {
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = false,
            ClassicEnabled = false,
        };

        var s6NoOther = launcher.EvaluateRealmStartOrBoot(unlinkedMulti, HnmoSeasonInstance.SeasonSix, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        var s6WithS9Running = launcher.EvaluateRealmStartOrBoot(unlinkedMulti, HnmoSeasonInstance.SeasonSix, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { HnmoSeasonInstance.SeasonNine });
        var s9NoOther = launcher.EvaluateRealmStartOrBoot(unlinkedMulti, HnmoSeasonInstance.SeasonNine, new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        Assert.Multiple(() =>
        {
            Assert.That(s6NoOther.Allowed, Is.True);
            Assert.That(s6WithS9Running.Allowed, Is.False);
            Assert.That(s9NoOther.Allowed, Is.False);
        });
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
