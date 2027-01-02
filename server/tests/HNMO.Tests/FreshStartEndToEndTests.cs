// <copyright file="FreshStartEndToEndTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Npgsql;

/// <summary>
/// End-to-end fresh-start tests that launch the real <c>HNMO.Startup</c> host against:
/// <list type="bullet">
/// <item><description>An empty demo store (first start until the ConnectServer port accepts TCP, then a second start on the same save directory).</description></item>
/// <item><description>An empty PostgreSQL database (first start until the ConnectServer port accepts TCP, then a second start on the same database and save directory).</description></item>
/// </list>
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class FreshStartEndToEndTests
{
    private const string PostgresConnEnv = "HNMO_TEST_POSTGRES";

    /// <summary>
    /// Starts the real host with an empty demo save directory until its ConnectServer port answers,
    /// stops it, and starts it a second time on the same save directory.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FreshStart_DemoEmptyStore_OpensConnectPortAndRestartsCleanlyAsync()
    {
        var startupExe = ResolveStartupExecutable();
        if (startupExe is null)
        {
            Assert.Ignore("HNMO.Startup executable not found; build HNMO.Startup first.");
        }

        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-fresh-demo-{Guid.NewGuid():N}");
        var saveDir = Path.Combine(tempDir, "save");
        Directory.CreateDirectory(saveDir);
        try
        {
            var offset = AllocateFreePortOffset();
            var connectPort = 44406 + offset;

            await RunHostOnceAsync(
                startupExe,
                saveDir,
                ["-demo", "-autostart", "-resolveIP:loopback"],
                connectPort,
                offset,
                postgresConnString: null,
                phase: "demo-first").ConfigureAwait(false);

            await RunHostOnceAsync(
                startupExe,
                saveDir,
                ["-demo", "-autostart", "-resolveIP:loopback"],
                connectPort,
                offset,
                postgresConnString: null,
                phase: "demo-second").ConfigureAwait(false);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    /// <summary>
    /// Starts the real host against a brand-new empty PostgreSQL database until its ConnectServer port answers,
    /// stops it, and starts it a second time on the exact same database and save directory.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FreshStart_EmptyPostgresDatabase_OpensConnectPortAndRestartsCleanlyAsync()
    {
        var connStr = Environment.GetEnvironmentVariable(PostgresConnEnv);
        if (string.IsNullOrWhiteSpace(connStr))
        {
            Assert.Ignore($"Set {PostgresConnEnv} to run the empty-PostgreSQL fresh-start test.");
        }

        var startupExe = ResolveStartupExecutable();
        if (startupExe is null)
        {
            Assert.Ignore("HNMO.Startup executable not found; build HNMO.Startup first.");
        }

        var dbName = $"hnmo_fresh_{Guid.NewGuid():N}"[..24];
        var adminConn = new NpgsqlConnectionStringBuilder(connStr)
        {
            Database = "postgres",
            Pooling = false,
            CommandTimeout = 60,
        }.ConnectionString;

        await using (var conn = new NpgsqlConnection(adminConn))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var createCmd = conn.CreateCommand();
            createCmd.CommandText = $"CREATE DATABASE \"{dbName}\";";
            await createCmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        var targetBuilder = new NpgsqlConnectionStringBuilder(connStr)
        {
            Database = dbName,
            Pooling = false,
        };

        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-fresh-pg-{Guid.NewGuid():N}");
        var saveDir = Path.Combine(tempDir, "save");
        Directory.CreateDirectory(saveDir);
        try
        {
            var offset = AllocateFreePortOffset();
            var connectPort = 44406 + offset;

            await RunHostOnceAsync(
                startupExe,
                saveDir,
                ["-autostart", "-resolveIP:loopback"],
                connectPort,
                offset,
                targetBuilder.ConnectionString,
                phase: "pg-first").ConfigureAwait(false);

            var countAfterFirst = await CountGameConfigurationsAsync(targetBuilder.ConnectionString).ConfigureAwait(false);
            Assert.That(countAfterFirst, Is.GreaterThanOrEqualTo(1), "First start must initialize GameConfiguration.");

            await RunHostOnceAsync(
                startupExe,
                saveDir,
                ["-autostart", "-resolveIP:loopback"],
                connectPort,
                offset,
                targetBuilder.ConnectionString,
                phase: "pg-second").ConfigureAwait(false);

            var countAfterSecond = await CountGameConfigurationsAsync(targetBuilder.ConnectionString).ConfigureAwait(false);
            Assert.That(countAfterSecond, Is.EqualTo(countAfterFirst), "Second start must reuse the existing GameConfiguration without re-seeding.");
        }
        finally
        {
            TryDeleteDirectory(tempDir);
            try
            {
                await using var conn = new NpgsqlConnection(adminConn);
                await conn.OpenAsync().ConfigureAwait(false);
                await using var dropCmd = conn.CreateCommand();
                dropCmd.CommandText = $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{dbName}' AND pid <> pg_backend_pid(); DROP DATABASE IF EXISTS \"{dbName}\";";
                await dropCmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            }
            catch
            {
                // Best-effort cleanup of disposable test DB.
            }
        }
    }

    private static async Task<long> CountGameConfigurationsAsync(string connectionString)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """SELECT count(*) FROM config."GameConfiguration";""";
        var result = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
        return Convert.ToInt64(result, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task RunHostOnceAsync(
        string startupExe,
        string saveDir,
        string[] arguments,
        int connectPort,
        int portOffset,
        string? postgresConnString,
        string phase)
    {
        var output = new StringBuilder();
        var psi = new ProcessStartInfo
        {
            FileName = startupExe,
            WorkingDirectory = Path.GetDirectoryName(startupExe)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        psi.Environment["HNMO_DEVELOPER_HUB"] = "off";
        psi.Environment["HNMO_SAVE_DIR"] = saveDir;
        psi.Environment["HNMO_SEASON"] = "s6";

        if (postgresConnString is not null)
        {
            var b = new NpgsqlConnectionStringBuilder(postgresConnString);
            var settingsFile = Path.Combine(saveDir, "hnmo-settings.json");
            File.WriteAllText(
                settingsFile,
                $$"""
                {
                  "DatabaseHost": "{{b.Host}}",
                  "DatabasePort": {{b.Port}},
                  "DatabaseName": "{{b.Database}}",
                  "DatabaseUser": "{{b.Username}}",
                  "DatabasePassword": "{{b.Password}}",
                  "PortOffset": 0,
                  "AdminPort": {{8095 + portOffset}},
                  "ConnectServerPort": {{connectPort}}
                }
                """);
            psi.Environment["HNMO_SETTINGS_FILE"] = settingsFile;
            psi.Environment["DB_HOST"] = b.Host ?? "127.0.0.1";
            psi.Environment["DB_ADMIN_USER"] = b.Username ?? "postgres";
            psi.Environment["DB_ADMIN_PW"] = b.Password ?? string.Empty;
        }
        else
        {
            psi.Environment["HNMO_PORT_OFFSET"] = portOffset.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        using var process = new Process { StartInfo = psi };
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                lock (output)
                {
                    if (output.Length < 16384)
                    {
                        output.AppendLine(e.Data);
                    }
                }
            }
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                lock (output)
                {
                    if (output.Length < 16384)
                    {
                        output.AppendLine("[ERR] " + e.Data);
                    }
                }
            }
        };

        Assert.That(process.Start(), Is.True, $"Failed to start HNMO.Startup ({phase}).");
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(180);
            var connected = false;
            while (DateTime.UtcNow < deadline)
            {
                if (process.HasExited)
                {
                    lock (output)
                    {
                        Assert.Fail($"HNMO.Startup exited early ({process.ExitCode}) during {phase}:\n{output}");
                    }
                }

                if (await TryConnectTcpAsync("127.0.0.1", connectPort).ConfigureAwait(false))
                {
                    connected = true;
                    break;
                }

                await Task.Delay(500).ConfigureAwait(false);
            }

            if (!connected)
            {
                lock (output)
                {
                    Assert.Fail($"ConnectServer port {connectPort} did not answer within 180s during {phase}:\n{output}");
                }
            }
        }
        finally
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync().ConfigureAwait(false);
                }
            }
            catch
            {
                // Best-effort cleanup.
            }
        }
    }

    private static async Task<bool> TryConnectTcpAsync(string host, int port)
    {
        try
        {
            using var client = new TcpClient();
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
            await client.ConnectAsync(host, port, cts.Token).ConfigureAwait(false);
            return client.Connected;
        }
        catch
        {
            return false;
        }
    }

    private static int AllocateFreePortOffset()
    {
        for (var offset = 8000; offset <= 16000; offset += 1000)
        {
            if (IsPortFree(44406 + offset) && IsPortFree(45901 + offset) && IsPortFree(45980 + offset))
            {
                return offset;
            }
        }

        return 11000;
    }

    private static bool IsPortFree(int port)
    {
        try
        {
            using var listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            listener.Stop();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private static string? ResolveStartupExecutable()
    {
        var baseDir = AppContext.BaseDirectory;
        var serverRoot = Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", ".."));
        string[] candidates =
        [
            Path.Combine(serverRoot, "src", "Startup", "bin", "Debug", "HNMO.Startup.exe"),
            Path.Combine(serverRoot, "src", "Startup", "bin", "Debug", "net10.0", "HNMO.Startup.exe"),
            Path.Combine(serverRoot, "src", "Startup", "bin", "Release", "win-x64", "HNMO.Startup.exe"),
            Path.Combine(serverRoot, "src", "Startup", "bin", "Release", "HNMO.Startup.exe"),
            Path.Combine(serverRoot, "src", "Startup", "bin", "Debug", "HNMO.Startup"),
            Path.Combine(serverRoot, "src", "Startup", "bin", "Release", "HNMO.Startup"),
        ];
        return candidates.FirstOrDefault(File.Exists);
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Best-effort temp cleanup.
        }
    }
}
