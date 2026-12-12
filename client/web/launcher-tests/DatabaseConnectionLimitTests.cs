// The connection limit the launcher starts the folder's PostgreSQL with (DatabaseConnectionLimits): set at every start on
// the command line, so a new save folder and one made by an earlier version both get it, and the pools of all server
// programs together stay well below it.
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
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

    [Test]
    public void TheDatabaseStartsWithTheHigherConnectionLimit()
    {
        var settings = GameLauncher.DatabaseStartSettings(55432, "/tmp/hnmo-save/database", withConnectionLimit: true);
        Assert.That(settings, Does.Contain("-c max_connections=300"));
        Assert.That(settings, Does.Contain("-p 55432 -c listen_addresses=127.0.0.1"));
        Assert.That(GameLauncher.DatabaseStartSettings(55432, "/tmp/hnmo-save/database", withConnectionLimit: false), Does.Not.Contain("max_connections"));
    }

    [Test]
    public void AllProgramsPoolsStayWellBelowTheLimit()
    {
        var usable = DatabaseConnectionLimits.ServerMaxConnections - DatabaseConnectionLimits.ReservedConnections;
        var allPrograms = DatabaseConnectionLimits.ProgramsPerServer * DatabaseConnectionLimits.PerProgramConnections;
        Assert.That(allPrograms, Is.EqualTo(225));

        // Room for the launcher's own psql calls, backups and a host's own tools.
        Assert.That(usable - allPrograms, Is.GreaterThanOrEqualTo(50));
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
            Assert.That(await ShowMaxConnectionsAsync(bin, port).ConfigureAwait(false), Is.EqualTo("300"));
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
            Assert.That(await ShowMaxConnectionsAsync(bin, port).ConfigureAwait(false), Is.EqualTo("100"), "the earlier version's start");
            Stop(bin, folder);

            await launcher.EnsureDatabaseRunningAsync(CancellationToken.None).ConfigureAwait(false);

            Assert.That(await ShowMaxConnectionsAsync(bin, port).ConfigureAwait(false), Is.EqualTo("300"));
            Assert.That(await File.ReadAllTextAsync(Path.Combine(database, "postgresql.conf")).ConfigureAwait(false), Is.EqualTo(configBefore), "nothing in the save folder is written");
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

    private static GameLauncher NewLauncher(string folder, string bin, out int port)
    {
        port = FreePort();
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

    private static async Task<string> ShowMaxConnectionsAsync(string bin, int port)
    {
        var start = new ProcessStartInfo(Tool(bin, "psql"), ["-h", "127.0.0.1", "-p", port.ToString(), "-U", "postgres", "-d", "postgres", "-t", "-A", "-c", "SHOW max_connections;"])
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
        };
        start.Environment["PGPASSWORD"] = TestPassword;
        using var process = Process.Start(start)!;
        var output = await process.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
        await process.WaitForExitAsync().ConfigureAwait(false);
        Assert.That(process.ExitCode, Is.Zero, await process.StandardError.ReadToEndAsync().ConfigureAwait(false));
        return output.Trim();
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
