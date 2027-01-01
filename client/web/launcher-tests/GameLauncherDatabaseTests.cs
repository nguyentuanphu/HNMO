// Unit tests for the databases the launcher makes before it starts a season's game server program.
using System.Net;
using System.Net.Sockets;
using HNMO.Interfaces;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class GameLauncherDatabaseTests
{
    // A fresh save folder has only "hnmo"; Season 9 and the Arena get their own databases made before they start,
    // the same names their server programs open (HnmoSeasonInstance.DatabaseNameFor).
    [TestCase(HnmoSeasonInstance.SeasonSix, "hnmo")]
    [TestCase(HnmoSeasonInstance.SeasonNine, "hnmo_s9")]
    [TestCase(HnmoSeasonInstance.Arena, "hnmo_arena")]
    [TestCase(HnmoSeasonInstance.Classic, "hnmo_classic")]
    public void EachSeasonGetsTheDatabaseItsServerOpens(string season, string expected)
    {
        Assert.That(GameLauncher.SeasonDatabaseName(season), Is.EqualTo(expected));
        Assert.That(GameLauncher.SeasonDatabaseName(season), Is.EqualTo(HnmoSeasonInstance.DatabaseNameFor(season, "hnmo")));
    }

    [Test]
    public async Task CheckDatabasePortBeforeStart_FreePort_ReturnsNull()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var freePort = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        var described = false;
        var error = await GameLauncher.CheckDatabasePortBeforeStartAsync(
            freePort,
            _ => Task.FromResult(false),
            GameLauncher.IsPortOpenAsync,
            _ =>
            {
                described = true;
                return "unexpected";
            },
            CancellationToken.None);

        Assert.That(error, Is.Null);
        Assert.That(described, Is.False);
    }

    [TestCase("OtherApp (PID 4242)", "OtherApp (PID 4242)", "OtherApp (PID 4242)")]
    [TestCase(null, "another program", "một chương trình khác")]
    public async Task CheckDatabasePortBeforeStart_ForeignProgram_ReturnsBilingualMessage(string? owner, string expectedEn, string expectedVi)
    {
        using var foreign = new TcpListener(IPAddress.Loopback, 0);
        foreign.Start();
        var takenPort = ((IPEndPoint)foreign.LocalEndpoint).Port;
        try
        {
            var error = await GameLauncher.CheckDatabasePortBeforeStartAsync(
                takenPort,
                _ => Task.FromResult(false),
                GameLauncher.IsPortOpenAsync,
                _ => owner,
                CancellationToken.None);

            Assert.That(error, Is.Not.Null);
            Assert.That(error, Does.Contain(takenPort.ToString()));
            Assert.That(error, Does.Contain(expectedEn));
            Assert.That(error, Does.Contain(expectedVi));
            Assert.That(error, Does.Contain("DatabasePort"));
            Assert.That(error, Does.Contain("save/hnmo-settings.json"));
        }
        finally
        {
            foreign.Stop();
        }
    }

    [Test]
    public async Task CheckDatabasePortBeforeStart_OwnRunningDatabase_ReturnsNull()
    {
        using var own = new TcpListener(IPAddress.Loopback, 0);
        own.Start();
        var ownPort = ((IPEndPoint)own.LocalEndpoint).Port;
        try
        {
            var probedPort = false;
            var described = false;
            var error = await GameLauncher.CheckDatabasePortBeforeStartAsync(
                ownPort,
                _ => Task.FromResult(true),
                (_, _) =>
                {
                    probedPort = true;
                    return Task.FromResult(true);
                },
                _ =>
                {
                    described = true;
                    return "postgres (PID 100)";
                },
                CancellationToken.None);

            Assert.That(error, Is.Null);
            Assert.That(probedPort, Is.False);
            Assert.That(described, Is.False);
        }
        finally
        {
            own.Stop();
        }
    }

    [Test]
    public void TryRemoveStalePostmasterPid_RemovesOnlyForeignPid_KeepsDeadOrPostgresPid()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-pid-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var pidFile = Path.Combine(dir, "postmaster.pid");
        try
        {
            // 1. Dead PID (no live process): MUST be kept (not removed blindly).
            File.WriteAllText(pidFile, "99999\n5432\n");
            Assert.That(GameLauncher.TryRemoveStalePostmasterPid(dir, probeProcess: _ => (false, null)), Is.False);
            Assert.That(File.Exists(pidFile), Is.True);

            // 2. PID reused by an unrelated process AND no postgres/postmaster part running: safely removed.
            File.WriteAllText(pidFile, "4321\n5432\n");
            Assert.That(GameLauncher.TryRemoveStalePostmasterPid(dir, probeProcess: _ => (true, "notepad"), anyPostgresRunning: () => false), Is.True);
            Assert.That(File.Exists(pidFile), Is.False);

            // 2b. PID reused by an unrelated process BUT a postgres/postmaster part still runs: MUST keep lock file.
            File.WriteAllText(pidFile, "4321\n5432\n");
            Assert.That(GameLauncher.TryRemoveStalePostmasterPid(dir, probeProcess: _ => (true, "notepad"), anyPostgresRunning: () => true), Is.False);
            Assert.That(File.Exists(pidFile), Is.True);

            // 3. Live postgres process holds PID: MUST be kept.
            File.WriteAllText(pidFile, "1234\n5432\n");
            Assert.That(GameLauncher.TryRemoveStalePostmasterPid(dir, probeProcess: _ => (true, "postgres"), anyPostgresRunning: () => false), Is.False);
            Assert.That(File.Exists(pidFile), Is.True);

            // 4. Live postmaster process holds PID: MUST be kept.
            Assert.That(GameLauncher.TryRemoveStalePostmasterPid(dir, probeProcess: _ => (true, "postmaster"), anyPostgresRunning: () => false), Is.False);
            Assert.That(File.Exists(pidFile), Is.True);

            // 5. Unknown empty process name: keep in doubt.
            Assert.That(GameLauncher.TryRemoveStalePostmasterPid(dir, probeProcess: _ => (true, string.Empty), anyPostgresRunning: () => false), Is.False);
            Assert.That(File.Exists(pidFile), Is.True);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
