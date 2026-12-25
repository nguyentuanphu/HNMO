// The first-run progress bar: the percentage is a pure function of the step, the server log's markers and the time.
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class LaunchProgressTests
{
    [Test]
    public void StepsStartAtTheirDocumentedPercentages()
    {
        Assert.That(LaunchProgress.Percent(LaunchPhase.Preparing, ServerMarker.None, true, 0), Is.EqualTo(0));
        Assert.That(LaunchProgress.Percent(LaunchPhase.CreatingDatabase, ServerMarker.None, true, 0), Is.EqualTo(5));
        Assert.That(LaunchProgress.Percent(LaunchPhase.StartingDatabase, ServerMarker.None, true, 0), Is.EqualTo(20));
        Assert.That(LaunchProgress.Percent(LaunchPhase.StartingServer, ServerMarker.None, true, 0), Is.EqualTo(25));
        Assert.That(LaunchProgress.Percent(LaunchPhase.WaitingPorts, ServerMarker.None, true, 0), Is.EqualTo(95));
        Assert.That(LaunchProgress.Percent(LaunchPhase.Ready, ServerMarker.None, true, 0), Is.EqualTo(100));
    }

    [TestCase((int)LaunchPhase.Preparing, 5)]
    [TestCase((int)LaunchPhase.CreatingDatabase, 20)]
    [TestCase((int)LaunchPhase.StartingDatabase, 25)]
    [TestCase((int)LaunchPhase.WaitingPorts, 99)]
    public void ATimeBasedEstimateNeverReachesTheNextStep(int phaseId, int nextStart)
    {
        var phase = (LaunchPhase)phaseId;
        var last = -1;
        foreach (var seconds in new double[] { 0, 1, 10, 60, 600, 100000 })
        {
            var p = LaunchProgress.Percent(phase, ServerMarker.None, true, seconds);
            Assert.That(p, Is.LessThan(nextStart).And.GreaterThanOrEqualTo(last));
            last = p;
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ServerMarkersOnlyMoveForwardAndStayInsideTheServerRange(bool firstStart)
    {
        var last = 0;
        foreach (var marker in Enum.GetValues<ServerMarker>().Where(m => firstStart || (m != ServerMarker.DatabaseInit && m != ServerMarker.DatabaseInitDone)))
        {
            foreach (var seconds in new double[] { 0, 30, 100000 })
            {
                var p = LaunchProgress.Percent(LaunchPhase.StartingServer, marker, firstStart, seconds);
                Assert.That(p, Is.InRange(25, 94), $"{marker} {seconds}");
            }

            var start = LaunchProgress.Percent(LaunchPhase.StartingServer, marker, firstStart, 0);
            Assert.That(start, Is.GreaterThanOrEqualTo(last), $"{marker} starts at or above the previous step's start");
            last = start;
        }
    }

    [Test]
    public void TheFirstStartDatabaseInitializationIsTheLongStepAndGrowsWithTime()
    {
        var at0 = LaunchProgress.Percent(LaunchPhase.StartingServer, ServerMarker.DatabaseInit, true, 0);
        var at210 = LaunchProgress.Percent(LaunchPhase.StartingServer, ServerMarker.DatabaseInit, true, 210);
        var late = LaunchProgress.Percent(LaunchPhase.StartingServer, ServerMarker.DatabaseInit, true, 3600);
        Assert.That(at0, Is.EqualTo(35));
        Assert.That(at210, Is.InRange(60, 79));
        Assert.That(late, Is.LessThan(80), "never above the next marker's bound");
        Assert.That(LaunchProgress.Percent(LaunchPhase.StartingServer, ServerMarker.DatabaseInitDone, true, 0), Is.EqualTo(80));
    }

    [Test]
    public void ALaterStartIsQuickAndDoesNotStallBeforeTheHostIsCreated()
    {
        Assert.That(LaunchProgress.Percent(LaunchPhase.StartingServer, ServerMarker.CreatingHost, false, 20), Is.GreaterThan(40));
        Assert.That(LaunchProgress.Percent(LaunchPhase.StartingServer, ServerMarker.HostCreated, false, 0), Is.EqualTo(45));
    }

    [TestCase("2026-11-29 [Information] Creating host...", (int)ServerMarker.CreatingHost)]
    [TestCase("The database is getting (re-)initialized...", (int)ServerMarker.DatabaseInit)]
    [TestCase("...initialization finished.", (int)ServerMarker.DatabaseInitDone)]
    [TestCase("[INF] Host created", (int)ServerMarker.HostCreated)]
    [TestCase("Starting host...", (int)ServerMarker.StartingHost)]
    [TestCase("Host started, elapsed time: 00:00:03", (int)ServerMarker.HostStarted)]
    [TestCase("Game Server 0 - [Season 6.3] initialized", (int)ServerMarker.GameServerInitialized)]
    public void ServerLogLinesAreRecognised(string line, int expected)
    {
        Assert.That(LaunchProgress.MarkerFromLine(line), Is.EqualTo((ServerMarker)expected));
    }

    [Test]
    public void OtherLinesAreIgnored()
    {
        Assert.That(LaunchProgress.MarkerFromLine("Admin Panel bound to urls: http://127.0.0.1:8095"), Is.Null);
    }

    [Test]
    public void TheBarLineHasFilledAndEmptyCellsAndThePercentage()
    {
        Assert.That(LaunchProgress.FormatBar(52, "Setting up"), Is.EqualTo("[##########----------]  52%  Setting up"));
        Assert.That(LaunchProgress.FormatBar(0, "x"), Is.EqualTo("[--------------------]   0%  x"));
        Assert.That(LaunchProgress.FormatBar(100, "x"), Is.EqualTo("[####################] 100%  x"));
    }

    [Test]
    public void ARedirectedOutputGetsPlainLinesWithoutCarriageReturns()
    {
        var clock = new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);
        var output = new StringWriter();
        using var bar = new LaunchProgressReporter(output, interactive: false, () => clock, timer: false);
        bar.Begin(true);
        bar.SetPhase(LaunchPhase.CreatingDatabase, "Creating the save game database");
        for (var i = 0; i < 120; i++)
        {
            clock = clock.AddSeconds(5);
            bar.Tick();
        }

        bar.SetPhase(LaunchPhase.StartingServer, "Setting up the game server");
        bar.ObserveServerLine("Game Server 0 - [x] initialized");
        bar.Complete("HNMO is ready");
        var text = output.ToString();
        Assert.That(text.Replace("\r\n", "\n"), Does.Not.Contain("\r"));
        var lines = text.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.That(lines.Length, Is.LessThan(25), "one line per 10% and per step, not one per tick");
        Assert.That(lines[^1], Does.StartWith("[####################] 100%  HNMO is ready"));
        var percents = lines.Select(l => int.Parse(l.Substring(23, 3).Trim())).ToArray();
        Assert.That(percents, Is.Ordered);
    }

    [Test]
    public void AConsoleRedrawsOneLineInPlaceAndNotesDoNotBreakIt()
    {
        var output = new StringWriter();
        using var bar = new LaunchProgressReporter(output, interactive: true, width: () => 80, timer: false);
        bar.Begin(false);
        bar.SetPhase(LaunchPhase.StartingDatabase, "Starting the database");
        bar.Note("a warning");
        bar.Complete("HNMO is ready");
        var text = output.ToString();
        Assert.That(text, Does.Contain("\r[#####"));
        Assert.That(text, Does.Contain("a warning\n").Or.Contain("a warning" + Environment.NewLine));
        Assert.That(text, Does.Contain("100%  HNMO is ready"));
        Assert.That(bar.Percent, Is.EqualTo(100));
    }

    [Test]
    public void ThePercentageNeverGoesBack()
    {
        var clock = DateTime.UtcNow;
        using var bar = new LaunchProgressReporter(new StringWriter(), false, () => clock, timer: false);
        bar.Begin(false);
        bar.SetPhase(LaunchPhase.StartingServer, "Setting up the game server");
        bar.ObserveServerLine("Host started");
        var high = bar.Percent;
        bar.ObserveServerLine("Creating host...");
        Assert.That(bar.Percent, Is.GreaterThanOrEqualTo(high));
    }

    [Test]
    public void TheLastLinesNameTheAddressToOpen()
    {
        var first = GameLauncher.ReadyLines(true, "http://127.0.0.1:8095/create-host-account", "http://localhost:8080/", "http://127.0.0.1:8095", true);
        Assert.That(first, Does.Contain("Open http://127.0.0.1:8095/create-host-account to sign up and finish the setup (Google-first, or offline host link on the page)"));
        var later = GameLauncher.ReadyLines(false, "http://127.0.0.1:8095/server-control", "http://localhost:8080/", "http://127.0.0.1:8095", false);
        Assert.That(later.Any(l => l.StartsWith("Play: http://localhost:8080/")), Is.True);
        Assert.That(later[0], Does.Contain("No browser opened"));
    }
}
