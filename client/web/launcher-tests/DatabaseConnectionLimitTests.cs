// The connection limit the launcher starts the folder's PostgreSQL with (DatabaseConnectionLimits): set at every start on
// the command line, so a new save folder and one made by an earlier version both get it, and the pools of all server
// programs together stay well below it.
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using HNMO.Interfaces;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
[NonParallelizable]
public class DatabaseConnectionLimitTests
{
    /// <summary>The folder with initdb, pg_ctl and psql of a PostgreSQL to run the start tests with (not needed by the others).</summary>
    private const string PostgresBinVariable = "HNMO_TEST_POSTGRES_BIN";

    private const string TestPassword = "launcher-test";

    private const string SemaphoreFailure = """
        FATAL:  could not create semaphores: No space left on device
        DETAIL:  Failed system call was semget(5432052, 17, 03600).
        HINT:  This error does *not* mean that you have run out of disk space.
        LOG:  database system is shut down
        """;

    [Test]
    public void TheDatabaseStartsWithTheHigherConnectionLimit()
    {
        var settings = GameLauncher.DatabaseStartSettings(55432, "/tmp/hnmo-save/database", 300);
        Assert.That(settings, Does.Contain("-c max_connections=300"));
        Assert.That(settings, Does.Contain("-p 55432 -c listen_addresses=127.0.0.1"));
        Assert.That(GameLauncher.DatabaseStartSettings(55432, "/tmp/hnmo-save/database", 150), Does.Contain("-c max_connections=150"));
        Assert.That(GameLauncher.DatabaseStartSettings(55432, "/tmp/hnmo-save/database", null), Does.Not.Contain("max_connections"));
        Assert.That(DatabaseConnectionLimits.StartConnectionLimits, Is.EqualTo(new[] { 300, 200, 150 }));
    }

    [Test]
    public void MacOsUsesShortPrivateSocketDirectoryWhenPathExceeds103Utf8Bytes()
    {
        // Exceeds macOS sun_path max (103 bytes) in both NFC and NFD once /.s.PGSQL.55432 is appended.
        const string vietnamesePath = "/srv/hnmo-tests/Downloads/HNMO Thử Nghiệm Tiếng Việt Dài Hơn Giới Hạn Đường Dẫn/save/database";
        var shortDir = GameLauncher.ResolveUnixSocketDirectory(55432, vietnamesePath, isMacOs: true, userId: 501);
        Assert.That(shortDir, Does.StartWith("/tmp/hnmo-pg-501-"));
        Assert.That(System.Text.Encoding.UTF8.GetByteCount(Path.Combine(shortDir, ".s.PGSQL.55432")), Is.LessThanOrEqualTo(GameLauncher.MacOsUnixSocketPathMaxBytes));

        var macSettings = GameLauncher.DatabaseStartSettings(55432, vietnamesePath, 300, isWindows: false, isMacOs: true, userId: 501);
        Assert.That(macSettings, Does.Contain($"-c unix_socket_directories='{shortDir}'"));

        // Short macOS paths stay in save/database unchanged; Linux keeps databaseDirectory unchanged.
        Assert.That(GameLauncher.ResolveUnixSocketDirectory(55432, "/tmp/hnmo/save/database", isMacOs: true, userId: 501), Is.EqualTo("/tmp/hnmo/save/database"));
        Assert.That(GameLauncher.ResolveUnixSocketDirectory(55432, vietnamesePath, isMacOs: false, userId: 501), Is.EqualTo(vietnamesePath));

        // NFC and NFD forms resolve to the exact same socket directory on macOS.
        var nfdPath = vietnamesePath.Normalize(NormalizationForm.FormD);
        Assert.That(GameLauncher.ResolveUnixSocketDirectory(55432, nfdPath, isMacOs: true, userId: 501), Is.EqualTo(shortDir));

        // Single quotes are escaped for pg_ctl -o (/bin/sh).
        var quotedSettings = GameLauncher.DatabaseStartSettings(55432, "/tmp/O'Brien/save/database", 300, isWindows: false, isMacOs: true, userId: 501);
        Assert.That(quotedSettings, Does.Contain("-c unix_socket_directories='/tmp/O'\\''Brien/save/database'"));

        // Windows never receives unix_socket_directories.
        var winSettings = GameLauncher.DatabaseStartSettings(55432, vietnamesePath, 300, isWindows: true, isMacOs: false);
        Assert.That(winSettings, Does.Not.Contain("unix_socket_directories"));
    }

    [Test]
    public void TheDatabaseStartsWithPreparedTransactionsEnabled()
    {
        Assert.That(DatabaseConnectionLimits.ServerMaxPreparedTransactions, Is.EqualTo(64));
        Assert.That(DatabaseConnectionLimits.PreparedTransactionsStartSettings, Is.EqualTo("-c max_prepared_transactions=64"));

        foreach (int? maxConnections in new int?[] { 300, 150, null })
        {
            var settings = GameLauncher.DatabaseStartSettings(55432, "/tmp/hnmo-save/database", maxConnections);
            Assert.That(settings, Does.Contain("-c max_prepared_transactions=64"));
            Assert.That(settings, Does.Not.Contain("max_prepared_transactions=0"));
        }

        // Negative controls: explicit zero is distinct from the launcher default, and negative values fail closed.
        var disabled = DatabaseConnectionLimits.PreparedTransactionsSettingsFor(0);
        Assert.That(disabled, Is.EqualTo("-c max_prepared_transactions=0"));
        Assert.That(disabled, Is.Not.EqualTo(DatabaseConnectionLimits.PreparedTransactionsStartSettings));
        Assert.Throws<ArgumentOutOfRangeException>(() => DatabaseConnectionLimits.PreparedTransactionsSettingsFor(-1));
    }

    [Test]
    public void AllProgramsPoolsStayWellBelowTheLimit()
    {
        // Season 6.3: 20 + 12 + 3 x 4 + 7. Secondary realms (Season 9, Arena, Classic 0.97d): the same in their own
        // database, plus the admin panel's pool of 4 in the Season 6.3 database.
        Assert.That(DatabaseConnectionLimits.PrimaryProgramConnections, Is.EqualTo(51));
        Assert.That(DatabaseConnectionLimits.SecondaryProgramConnections, Is.EqualTo(55));
        Assert.That(DatabaseConnectionLimits.AllProgramsConnections, Is.EqualTo(216));
        Assert.That(DatabaseConnectionLimits.AllProgramsConnectionsFor(300), Is.EqualTo(216));

        // Room for the launcher's own psql calls, backups and a host's own tools.
        var usable = DatabaseConnectionLimits.ServerMaxConnections - DatabaseConnectionLimits.ReservedConnections;
        Assert.That(usable - DatabaseConnectionLimits.AllProgramsConnections, Is.GreaterThanOrEqualTo(DatabaseConnectionLimits.MinimumHeadroom));
    }

    // A database which runs with a lower limit (a fallback start): the pools get smaller in proportion, so all programs
    // still fit with a fifth of the connections or more left over.
    [TestCase(200, 126)]
    [TestCase(150, 98)]
    [TestCase(100, 74)]
    public void ThePoolsScaleDownToALowerLimit(int maxConnections, int expectedTotal)
    {
        var total = DatabaseConnectionLimits.AllProgramsConnectionsFor(maxConnections);
        var usable = maxConnections - DatabaseConnectionLimits.ReservedConnections;
        Assert.That(total, Is.EqualTo(expectedTotal));
        Assert.That(usable - total, Is.GreaterThanOrEqualTo(usable / 5));
        Assert.That(DatabaseConnectionLimits.ScaledPoolSize(DatabaseConnectionLimits.SmallPoolSize, maxConnections), Is.GreaterThanOrEqualTo(2), "config, friend and guild keep 2");
        Assert.That(DatabaseConnectionLimits.ScaledPoolSize(DatabaseConnectionLimits.AccountPoolSize, 4), Is.EqualTo(2), "never below two connections");
        Assert.That(DatabaseConnectionLimits.ScaledPoolSize(1, 4), Is.EqualTo(1), "nor above the shipped size");
        Assert.That(DatabaseConnectionLimits.ScaledPoolSize(DatabaseConnectionLimits.MainPoolSize, 500), Is.EqualTo(20), "never above the shipped size");
    }

    [TestCase("200", 200)]
    [TestCase("100", 100)]
    [TestCase(null, 300)]
    [TestCase("", 300)]
    [TestCase("lots", 300)]
    [TestCase("2", 300)]
    public void TheServerReadsTheLimitTheLauncherPasses(string? value, int expected)
    {
        Assert.That(DatabaseConnectionLimits.ParseServerConnections(value), Is.EqualTo(expected));
    }

    // A start which fails on the computer's shared memory or semaphores is tried with the next lower limit.
    [TestCase(SemaphoreFailure)]
    [TestCase("FATAL:  could not create shared memory segment: Cannot allocate memory\nDETAIL:  Failed system call was shmget(key=5432001, size=56, 03600).")]
    [TestCase("FATAL:  could not create shared memory segment: Invalid argument")]
    [TestCase("FATAL:  something: No space left on device\nDETAIL:  Failed system call was shmget(key=1, size=2, 03600).")]
    [TestCase("FATAL:  could not map anonymous shared memory: Cannot allocate memory\nHINT:  This error usually means that PostgreSQL's request for a shared memory segment exceeded available memory.")]
    public async Task ASystemLimitFailureTriesTheNextLowerLimitAsync(string logged)
    {
        var fake = new FakeStarts(failWith: limit => limit is 300 or 200 ? logged : null);

        var started = await fake.StartAsync().ConfigureAwait(false);

        Assert.That(started, Is.EqualTo(150));
        Assert.That(fake.Attempts, Is.EqualTo(new int?[] { 300, 200, 150 }));
    }

    [Test]
    public async Task WhenNoLimitWorksTheDatabaseStartsWithPostgreSqlsDefaultAsync()
    {
        var fake = new FakeStarts(failWith: limit => limit is null ? null : SemaphoreFailure);

        var started = await fake.StartAsync().ConfigureAwait(false);

        Assert.That(started, Is.EqualTo(100));
        Assert.That(fake.Attempts, Is.EqualTo(new int?[] { 300, 200, 150, null }));
    }

    // Any other failure is not retried: the start fails at once, with what PostgreSQL logged.
    [TestCase("FATAL:  lock file \"postmaster.pid\" already exists")]
    [TestCase("FATAL:  data directory \"/save/database\" has invalid permissions")]
    [TestCase("LOG:  could not bind IPv4 address \"127.0.0.1\": Address already in use")]
    [TestCase("")]
    public void AnyOtherFailureIsThrownAtOnceWithItsCause(string logged)
    {
        var fake = new FakeStarts(failWith: _ => logged);

        var thrown = Assert.ThrowsAsync<InvalidOperationException>(() => fake.StartAsync());

        Assert.That(fake.Attempts, Is.EqualTo(new int?[] { 300 }));
        Assert.That(thrown!.Message, Does.Contain("pg_ctl failed"));
        Assert.That(thrown.Message, Does.Contain(logged));
    }

    // The log keeps the lines of earlier starts: a semaphore failure of an earlier start doesn't make a later failure
    // of another kind look like a system limit. Only what this start logged counts.
    [Test]
    public void AnEarlierStartsSystemLimitFailureInTheLogDoesNotCount()
    {
        var fake = new FakeStarts(failWith: _ => "FATAL:  lock file \"postmaster.pid\" already exists", earlierLog: SemaphoreFailure);

        var thrown = Assert.ThrowsAsync<InvalidOperationException>(() => fake.StartAsync());

        Assert.That(fake.Attempts, Is.EqualTo(new int?[] { 300 }));
        Assert.That(thrown!.Message, Does.Contain("lock file"));
        Assert.That(thrown.Message, Does.Not.Contain("could not create semaphores"));
    }

    [Test]
    public void ASystemLimitFailureOfARunningDatabaseIsNotRetried()
    {
        var fake = new FakeStarts(failWith: _ => SemaphoreFailure) { Running = true };

        Assert.ThrowsAsync<InvalidOperationException>(() => fake.StartAsync());
        Assert.That(fake.Attempts, Is.EqualTo(new int?[] { 300 }));
    }

    [Test]
    public void ASystemLimitFailureWithPostgreSqlsDefaultIsThrown()
    {
        var fake = new FakeStarts(failWith: _ => SemaphoreFailure);

        var thrown = Assert.ThrowsAsync<InvalidOperationException>(() => fake.StartAsync());
        Assert.That(fake.Attempts, Is.EqualTo(new int?[] { 300, 200, 150, null }));
        Assert.That(thrown!.Message, Does.Contain("could not create semaphores"));
    }

    // A new save folder: the launcher makes the database (initdb) and starts it with the limit.
    [Test]
    public async Task ANewSaveFolderRunsWithTheLimitAsync()
    {
        var bin = PostgresBin();
        var folder = NewFolder();
        var launcher = NewLauncher(folder, bin, out var port);
        try
        {
            await launcher.EnsureDatabaseRunningAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(await ShowSettingAsync(bin, port, "max_connections").ConfigureAwait(false), Is.EqualTo("300"));
            Assert.That(await ShowSettingAsync(bin, port, "max_prepared_transactions").ConfigureAwait(false), Is.EqualTo("64"));
            Assert.That(launcher.DatabaseMaxConnections, Is.EqualTo(300), "given to the server programs");
        }
        finally
        {
            Stop(bin, folder);
            Delete(folder);
        }
    }

    // A save folder made and started by an earlier version (PostgreSQL's default of 100): the next start has the limit,
    // and its postgresql.conf is left as it was.
    [Test]
    public async Task AnExistingSaveFolderGetsTheLimitAtItsNextStartAsync()
    {
        var bin = PostgresBin();
        var folder = NewFolder();
        var launcher = NewLauncher(folder, bin, out var port);
        var database = Path.Combine(folder, "save", "database");
        try
        {
            var passwordFile = Path.Combine(folder, "pw.txt");
            await File.WriteAllTextAsync(passwordFile, TestPassword).ConfigureAwait(false);
            Run(bin, "initdb", "-D", database, "-U", "postgres", "--pwfile", passwordFile, "-A", "scram-sha-256", "-E", "UTF8", "--locale=C");
            var configBefore = await File.ReadAllTextAsync(Path.Combine(database, "postgresql.conf")).ConfigureAwait(false);
            Run(bin, "pg_ctl", "start", "-D", database, "-l", Path.Combine(folder, "old.log"), "-o", $"-p {port} -c listen_addresses=127.0.0.1" + SocketSetting(database), "-w", "-t", "60");
            Assert.That(await ShowSettingAsync(bin, port, "max_connections").ConfigureAwait(false), Is.EqualTo("100"), "the earlier version's start");
            Assert.That(await ShowSettingAsync(bin, port, "max_prepared_transactions").ConfigureAwait(false), Is.EqualTo("0"), "earlier start left prepared transactions disabled");
            Stop(bin, folder);

            await launcher.EnsureDatabaseRunningAsync(CancellationToken.None).ConfigureAwait(false);

            Assert.That(await ShowSettingAsync(bin, port, "max_connections").ConfigureAwait(false), Is.EqualTo("300"));
            Assert.That(await ShowSettingAsync(bin, port, "max_prepared_transactions").ConfigureAwait(false), Is.EqualTo("64"));
            Assert.That(launcher.DatabaseMaxConnections, Is.EqualTo(300), "given to the server programs");
            Assert.That(await File.ReadAllTextAsync(Path.Combine(database, "postgresql.conf")).ConfigureAwait(false), Is.EqualTo(configBefore), "nothing in the save folder is written");
        }
        finally
        {
            Stop(bin, folder);
            Delete(folder);
        }
    }

    // A database which just ends still counts as running while an open session finishes and the port is already closed:
    // HNMO waits until PostgreSQL is really gone (longer than the old 1s wait) and starts it again.
    [TestCase(false)]
    [TestCase(true)]
    public async Task ADatabaseWhichIsEndingIsStartedAgainAsync(bool afterRestartOfHnmo)
    {
        var bin = PostgresBin();
        var folder = NewFolder();
        var launcher = NewLauncher(folder, bin, out var port);
        try
        {
            await launcher.EnsureDatabaseRunningAsync(CancellationToken.None).ConfigureAwait(false);
            await ShowSettingAsync(bin, port, "port").ConfigureAwait(false);

            // "smart" closes the port right away and waits for the last session (4s > old 1s end timeout).
            var session = RunPsqlAsync(bin, port, "SELECT pg_sleep(4)");
            await Task.Delay(TimeSpan.FromMilliseconds(500)).ConfigureAwait(false);
            Run(bin, "pg_ctl", "stop", "-D", Path.Combine(folder, "save", "database"), "-m", "smart", "-W");
            for (var i = 0; i < 100 && (await RunPsqlAsync(bin, port, "SELECT 1").ConfigureAwait(false)).ExitCode == 0; i++)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(20)).ConfigureAwait(false);
            }

            if (afterRestartOfHnmo)
            {
                launcher = NewLauncher(folder, bin, out _, port);
            }

            var sw = Stopwatch.StartNew();
            await launcher.EnsureDatabaseRunningAsync(CancellationToken.None).ConfigureAwait(false);
            sw.Stop();
            Assert.That(sw.Elapsed, Is.GreaterThan(TimeSpan.FromMilliseconds(1500)), "must wait for smart-stop PostgreSQL to finish shutting down, not return after 1s");
            await session.ConfigureAwait(false);
            var (exitCode, _, error) = await RunPsqlAsync(bin, port, "SELECT 1").ConfigureAwait(false);
            Assert.That(exitCode, Is.Zero, error);
        }
        finally
        {
            Stop(bin, folder);
            Delete(folder);
        }
    }

    // A leftover postmaster.pid whose number now belongs to another program must be cleared immediately
    // without blocking start for DatabaseAnswerTimeout even on a fresh check.
    [TestCase(false)]
    [TestCase(true)]
    public async Task StalePidOfAnotherProgramStartsWithoutWaitingAsync(bool beforeFirstStart)
    {
        var bin = PostgresBin();
        var folder = NewFolder();
        var launcher = NewLauncher(folder, bin, out var port);
        var previousTimeout = GameLauncher.DatabaseAnswerTimeout;
        GameLauncher.DatabaseAnswerTimeout = TimeSpan.FromSeconds(15);
        Process? unrelatedProcess = null;
        try
        {
            await launcher.EnsureDatabaseRunningAsync(CancellationToken.None).ConfigureAwait(false);
            Stop(bin, folder);

            unrelatedProcess = Process.Start(new ProcessStartInfo(
                OperatingSystem.IsWindows() ? "cmd.exe" : "/bin/sleep",
                OperatingSystem.IsWindows() ? ["/c", "ping -n 30 127.0.0.1 >nul"] : ["30"])
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            })!;

            var database = Path.Combine(folder, "save", "database");
            await File.WriteAllTextAsync(Path.Combine(database, "postmaster.pid"), $"{unrelatedProcess.Id}\n{database}\n").ConfigureAwait(false);

            var target = beforeFirstStart ? NewLauncher(folder, bin, out _, port) : launcher;
            var sw = Stopwatch.StartNew();
            await target.EnsureDatabaseRunningAsync(CancellationToken.None).ConfigureAwait(false);
            sw.Stop();

            Assert.That(sw.Elapsed, Is.LessThan(TimeSpan.FromSeconds(8)));
            var (exitCode, _, error) = await RunPsqlAsync(bin, port, "SELECT 1").ConfigureAwait(false);
            Assert.That(exitCode, Is.Zero, error);
        }
        finally
        {
            GameLauncher.DatabaseAnswerTimeout = previousTimeout;
            if (unrelatedProcess is not null)
            {
                try
                {
                    if (!unrelatedProcess.HasExited)
                    {
                        unrelatedProcess.Kill(entireProcessTree: true);
                    }
                }
                catch
                {
                }

                unrelatedProcess.Dispose();
            }

            Stop(bin, folder);
            Delete(folder);
        }
    }

    // If a shutting-down database has still not finished or answered by answerUntil, HNMO throws a plain
    // bilingual error rather than falsely reporting it as running.
    [TestCase(false)]
    [TestCase(true)]
    public async Task StuckShuttingDownDatabaseThrowsPlainErrorAtAnswerTimeoutAsync(bool afterRestartOfHnmo)
    {
        var bin = PostgresBin();
        var folder = NewFolder();
        var launcher = NewLauncher(folder, bin, out var port);
        var previousTimeout = GameLauncher.DatabaseAnswerTimeout;
        Task<(int ExitCode, string Output, string Error)>? session = null;
        try
        {
            await launcher.EnsureDatabaseRunningAsync(CancellationToken.None).ConfigureAwait(false);
            await ShowSettingAsync(bin, port, "port").ConfigureAwait(false);

            session = RunPsqlAsync(bin, port, "SELECT pg_sleep(6)");
            await Task.Delay(TimeSpan.FromMilliseconds(500)).ConfigureAwait(false);
            Run(bin, "pg_ctl", "stop", "-D", Path.Combine(folder, "save", "database"), "-m", "smart", "-W");
            for (var i = 0; i < 100 && (await RunPsqlAsync(bin, port, "SELECT 1").ConfigureAwait(false)).ExitCode == 0; i++)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(20)).ConfigureAwait(false);
            }

            GameLauncher.DatabaseAnswerTimeout = TimeSpan.FromSeconds(2);
            var target = afterRestartOfHnmo ? NewLauncher(folder, bin, out _, port) : launcher;
            var ex = Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await target.EnsureDatabaseRunningAsync(CancellationToken.None).ConfigureAwait(false));
            Assert.That(ex!.Message, Does.Contain("did not answer or finish shutting down"));
            Assert.That(ex.Message, Does.Contain("không phản hồi hoặc chưa tắt xong"));
        }
        finally
        {
            GameLauncher.DatabaseAnswerTimeout = previousTimeout;
            if (session is not null)
            {
                try
                {
                    await session.ConfigureAwait(false);
                }
                catch
                {
                }
            }

            Stop(bin, folder);
            Delete(folder);
        }
    }

    // Any FATAL line outside the 4 start/stop/recovery messages is an answer; resets/EOFs without FATAL stay "wait".
    [TestCase("psql: error: connection to server failed: FATAL:  sorry, too many clients already", true)]
    [TestCase("psql: error: connection to server failed: FATAL:  remaining connection slots are reserved for roles with the SUPERUSER attribute", true)]
    [TestCase("psql: error: connection to server failed: FATAL:  no pg_hba.conf entry for host \"127.0.0.1\", user \"postgres\"", true)]
    [TestCase("psql: error: connection to server failed: FATAL:  permission denied for database \"postgres\"", true)]
    [TestCase("psql: error: connection to server failed: FATAL:  password authentication failed for user \"postgres\"", true)]
    [TestCase("psql: error: connection to server failed: FATAL:  the database system is shutting down", false)]
    [TestCase("psql: error: connection to server failed: FATAL:  the database system is starting up", false)]
    [TestCase("psql: error: connection to server failed: FATAL:  the database system is in recovery mode", false)]
    [TestCase("psql: error: connection to server failed: FATAL:  the database system is not yet accepting connections", false)]
    [TestCase("psql: error: server closed the connection unexpectedly", false)]
    [TestCase("psql: error: connection to server at \"127.0.0.1\", port 5432 failed: Connection reset by peer", false)]
    [TestCase("psql: error: connection to server at \"127.0.0.1\", port 5432 failed: Connection refused", false)]
    public void IsDatabaseAnswerError_ClassifiesFatalAndResetLinesCorrectly(string errorText, bool expectedAnswer)
    {
        Assert.That(GameLauncher.IsDatabaseAnswerError(errorText), Is.EqualTo(expectedAnswer));
    }

    // A database that is already running with all connection slots occupied ("sorry, too many clients already")
    // answers with FATAL: and is recognized at once without waiting for DatabaseAnswerTimeout.
    [Test]
    public async Task AFullDatabaseWithNoFreeConnectionIsTreatedAsRunningAtOnceAsync()
    {
        var bin = PostgresBin();
        var folder = NewFolder();
        var launcher = NewLauncher(folder, bin, out var port);
        var database = Path.Combine(folder, "save", "database");
        var previousTimeout = GameLauncher.DatabaseAnswerTimeout;
        var blockers = new List<Task<(int ExitCode, string Output, string Error)>>();
        try
        {
            var passwordFile = Path.Combine(folder, "pw.txt");
            await File.WriteAllTextAsync(passwordFile, TestPassword).ConfigureAwait(false);
            Run(bin, "initdb", "-D", database, "-U", "postgres", "--pwfile", passwordFile, "-A", "scram-sha-256", "-E", "UTF8", "--locale=C");
            Run(bin, "pg_ctl", "start", "-D", database, "-l", Path.Combine(folder, "full.log"), "-o", $"-p {port} -c max_connections=4 -c superuser_reserved_connections=0 -c listen_addresses=127.0.0.1" + SocketSetting(database), "-w", "-t", "60");

            for (var i = 0; i < 4; i++)
            {
                blockers.Add(RunPsqlAsync(bin, port, "SELECT pg_sleep(10)"));
            }

            await Task.Delay(TimeSpan.FromSeconds(1)).ConfigureAwait(false);

            string probeError = string.Empty;
            var saturated = false;
            for (var i = 0; i < 100; i++)
            {
                for (var b = 0; b < blockers.Count; b++)
                {
                    if (blockers[b].IsCompleted)
                    {
                        blockers[b] = RunPsqlAsync(bin, port, "SELECT pg_sleep(10)");
                    }
                }

                var (exitCode, _, error) = await RunPsqlAsync(bin, port, "SELECT 1").ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(error))
                {
                    probeError = error;
                }

                if (exitCode != 0 && error.Contains("too many clients", StringComparison.OrdinalIgnoreCase))
                {
                    saturated = true;
                    break;
                }

                await Task.Delay(TimeSpan.FromMilliseconds(50)).ConfigureAwait(false);
            }

            Assert.That(saturated, Is.True, $"Expected saturated connections, got: {probeError}");

            GameLauncher.DatabaseAnswerTimeout = TimeSpan.FromSeconds(15);
            var sw = Stopwatch.StartNew();
            await launcher.EnsureDatabaseRunningAsync(CancellationToken.None).ConfigureAwait(false);
            sw.Stop();

            Assert.That(sw.Elapsed, Is.LessThan(TimeSpan.FromSeconds(3)));
        }
        finally
        {
            GameLauncher.DatabaseAnswerTimeout = previousTimeout;
            foreach (var blocker in blockers)
            {
                try
                {
                    await blocker.ConfigureAwait(false);
                }
                catch
                {
                }
            }

            Stop(bin, folder);
            Delete(folder);
        }
    }

    // A database still running from an earlier start (here: the old way, with PostgreSQL's 100) is used as it is; the
    // server programs get the limit it runs with, so their pools fit it.
    [Test]
    public async Task AStillRunningDatabaseGivesItsOwnLimitToTheServersAsync()
    {
        var bin = PostgresBin();
        var folder = NewFolder();
        var launcher = NewLauncher(folder, bin, out var port);
        var database = Path.Combine(folder, "save", "database");
        try
        {
            var passwordFile = Path.Combine(folder, "pw.txt");
            await File.WriteAllTextAsync(passwordFile, TestPassword).ConfigureAwait(false);
            Run(bin, "initdb", "-D", database, "-U", "postgres", "--pwfile", passwordFile, "-A", "scram-sha-256", "-E", "UTF8", "--locale=C");
            Run(bin, "pg_ctl", "start", "-D", database, "-l", Path.Combine(folder, "old.log"), "-o", $"-p {port} -c listen_addresses=127.0.0.1" + SocketSetting(database), "-w", "-t", "60");

            await launcher.EnsureDatabaseRunningAsync(CancellationToken.None).ConfigureAwait(false);

            Assert.That(launcher.DatabaseMaxConnections, Is.EqualTo(100));
        }
        finally
        {
            Stop(bin, folder);
            Delete(folder);
        }
    }

    // An already-initialized cluster (e.g. an earlier install whose postgresql.conf leaves max_prepared_transactions=0)
    // fails PREPARE TRANSACTION under the old start, succeeds after the launcher starts it, and does not block on a
    // subsequent restart when a leftover prepared transaction remains from a crash.
    [Test]
    public async Task AnExistingClusterAllowsPreparedTransactionsAndSurvivesLeftoverAcrossRestartAsync()
    {
        var bin = PostgresBin();
        var folder = NewFolder();
        var launcher = NewLauncher(folder, bin, out var port);
        var database = Path.Combine(folder, "save", "database");
        const string gid = "hnmo:s9:0123456789abcdef0123456789abcdef";
        try
        {
            var passwordFile = Path.Combine(folder, "pw.txt");
            await File.WriteAllTextAsync(passwordFile, TestPassword).ConfigureAwait(false);
            Run(bin, "initdb", "-D", database, "-U", "postgres", "--pwfile", passwordFile, "-A", "scram-sha-256", "-E", "UTF8", "--locale=C");
            Run(bin, "pg_ctl", "start", "-D", database, "-l", Path.Combine(folder, "old.log"), "-o", $"-p {port} -c listen_addresses=127.0.0.1" + SocketSetting(database), "-w", "-t", "60");

            // Negative control: before the launcher enables max_prepared_transactions, PREPARE TRANSACTION fails.
            var (oldExit, _, oldError) = await RunPsqlAsync(bin, port, $"BEGIN; SELECT 1; PREPARE TRANSACTION '{gid}';").ConfigureAwait(false);
            Assert.That(oldExit, Is.Not.Zero);
            Assert.That(oldError, Does.Contain("prepared transactions are disabled"));
            Stop(bin, folder);

            // First start with the launcher: prepared transactions are now enabled on the existing cluster.
            await launcher.EnsureDatabaseRunningAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(int.Parse(await ShowSettingAsync(bin, port, "max_prepared_transactions").ConfigureAwait(false)), Is.GreaterThanOrEqualTo(64));

            var (prepExit, _, prepError) = await RunPsqlAsync(bin, port, $"BEGIN; SELECT 1; PREPARE TRANSACTION '{gid}';").ConfigureAwait(false);
            Assert.That(prepExit, Is.Zero, prepError);

            // Simulate crash/shutdown while the prepared transaction is still open, then start again.
            Stop(bin, folder);
            await launcher.EnsureDatabaseRunningAsync(CancellationToken.None).ConfigureAwait(false);

            var (listExit, listOutput, listError) = await RunPsqlAsync(bin, port, $"SELECT gid FROM pg_prepared_xacts WHERE gid = '{gid}';").ConfigureAwait(false);
            Assert.That(listExit, Is.Zero, listError);
            Assert.That(listOutput, Is.EqualTo(gid));

            var (rbExit, _, rbError) = await RunPsqlAsync(bin, port, $"ROLLBACK PREPARED '{gid}';").ConfigureAwait(false);
            Assert.That(rbExit, Is.Zero, rbError);
        }
        finally
        {
            Stop(bin, folder);
            Delete(folder);
        }
    }

    private static string PostgresBin()
    {
        var bin = Environment.GetEnvironmentVariable(PostgresBinVariable);
        if (string.IsNullOrWhiteSpace(bin) || !File.Exists(Path.Combine(bin, OperatingSystem.IsWindows() ? "pg_ctl.exe" : "pg_ctl")))
        {
            Assert.Ignore($"Set {PostgresBinVariable} to a PostgreSQL bin folder (initdb, pg_ctl, psql) to run the database start tests.");
        }

        return bin!;
    }

    private static string NewFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"hnmo-pg-limit-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static GameLauncher NewLauncher(string folder, string bin, out int port, int? samePort = null)
    {
        port = samePort ?? FreePort();
        var options = new LauncherOptions
        {
            Enabled = true,
            SavePath = Path.Combine(folder, "save"),
            ServerPath = Path.Combine(folder, "server"),
            PostgresPath = bin,
            DatabasePort = port,
            DatabasePassword = TestPassword,
        };
        return new GameLauncher(options, folder, new StubLifetime(), NullLogger<GameLauncher>.Instance);
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static string SocketSetting(string database) => OperatingSystem.IsWindows() ? string.Empty : $" -c unix_socket_directories='{database}'";

    private static async Task<string> ShowSettingAsync(string bin, int port, string settingName)
    {
        var (exitCode, output, error) = await RunPsqlAsync(bin, port, $"SHOW {settingName};").ConfigureAwait(false);
        Assert.That(exitCode, Is.Zero, error);
        return output;
    }

    private static async Task<(int ExitCode, string Output, string Error)> RunPsqlAsync(string bin, int port, string sql)
    {
        var start = new ProcessStartInfo(Tool(bin, "psql"), ["-h", "127.0.0.1", "-p", port.ToString(), "-U", "postgres", "-d", "postgres", "-v", "ON_ERROR_STOP=1", "-t", "-A", "-c", sql])
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
        };
        start.Environment["PGPASSWORD"] = TestPassword;
        using var process = Process.Start(start)!;
        var output = await process.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
        var error = await process.StandardError.ReadToEndAsync().ConfigureAwait(false);
        await process.WaitForExitAsync().ConfigureAwait(false);
        return (process.ExitCode, output.Trim(), error.Trim());
    }

    private static void Stop(string bin, string folder)
    {
        var database = Path.Combine(folder, "save", "database");
        if (File.Exists(Path.Combine(database, "postmaster.pid")))
        {
            Run(bin, "pg_ctl", "stop", "-D", database, "-m", "fast", "-w", "-t", "30");
        }
    }

    private static void Delete(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A file still held for a moment after the stop; the temp folder is cleaned up later.
        }
    }

    private static void Run(string bin, string tool, params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(Tool(bin, tool), arguments)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
        })!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        process.WaitForExit();

        // Read only after a failure: the database server started by "pg_ctl start" keeps its output pipes open.
        if (process.ExitCode != 0)
        {
            Assert.Fail($"{tool}: {error.Result}{output.Result}");
        }
    }

    private static string Tool(string bin, string name) => Path.Combine(bin, OperatingSystem.IsWindows() ? name + ".exe" : name);

    // Starts which fail with the given log text (null: the start works), as pg_ctl does.
    private sealed class FakeStarts(Func<int?, string?> failWith, string earlierLog = "LOG:  an earlier start")
    {
        private readonly StringBuilder _log = new StringBuilder(earlierLog).Append('\n');

        public List<int?> Attempts { get; } = [];

        public bool Running { get; init; }

        public Task<int> StartAsync() => GameLauncher.StartWithConnectionLimitAsync(
            limit =>
            {
                this.Attempts.Add(limit);
                if (failWith(limit) is { } logged)
                {
                    this._log.Append(logged).Append('\n');
                    throw new InvalidOperationException("pg_ctl failed: pg_ctl: could not start server\nExamine the log output.");
                }

                return Task.CompletedTask;
            },
            () => Task.FromResult(this.Running),
            () => this._log.Length,
            from => this._log.ToString((int)from, this._log.Length - (int)from),
            NullLogger.Instance,
            CancellationToken.None);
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

    [Test]
    public void LauncherPassesProgramCountEnvVarBasedOnEnabledRealms()
    {
        var method = typeof(GameLauncher).GetMethod("ActiveProgramCount", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
        Assert.That(method, Is.Not.Null, "GameLauncher must compute active program count for HNMO_DB_PROGRAM_COUNT");

        Assert.Multiple(() =>
        {
            Assert.That(GameLauncher.ActiveProgramCount(new LauncherOptions { SeasonSixEnabled = false, SeasonNineEnabled = false, ArenaEnabled = false, ClassicEnabled = true }), Is.EqualTo(1));
            Assert.That(GameLauncher.ActiveProgramCount(new LauncherOptions { SeasonSixEnabled = true, SeasonNineEnabled = false, ArenaEnabled = true, ClassicEnabled = false }), Is.EqualTo(2));
            Assert.That(GameLauncher.ActiveProgramCount(new LauncherOptions { SeasonSixEnabled = false, SeasonNineEnabled = true, ArenaEnabled = true, ClassicEnabled = false }), Is.EqualTo(2));
            Assert.That(GameLauncher.ActiveProgramCount(new LauncherOptions { SeasonSixEnabled = false, SeasonNineEnabled = false, ArenaEnabled = true, ClassicEnabled = true }), Is.EqualTo(2));
            Assert.That(GameLauncher.ActiveProgramCount(new LauncherOptions { SeasonSixEnabled = true, SeasonNineEnabled = true, ArenaEnabled = false, ClassicEnabled = false }), Is.EqualTo(2));
            Assert.That(GameLauncher.ActiveProgramCount(new LauncherOptions { SeasonSixEnabled = true, SeasonNineEnabled = true, ArenaEnabled = true, ClassicEnabled = false }), Is.EqualTo(3));
            Assert.That(GameLauncher.ActiveProgramCount(new LauncherOptions { SeasonSixEnabled = true, SeasonNineEnabled = true, ArenaEnabled = true, ClassicEnabled = true }), Is.EqualTo(4));
        });
    }
}
