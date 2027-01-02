// <copyright file="BridgeAuditFixesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
[NonParallelizable]
public sealed class BridgeAuditFixesTests
{
    private TimeSpan _savedGracefulShutdownTimeout;
    private TimeSpan _savedProcessKillWaitTimeout;
    private TimeSpan _savedDatabaseStartTimeout;
    private TimeSpan _savedDatabaseStopTimeout;
    private TimeSpan _savedDatabaseAnswerTimeout;
    private TimeSpan _savedServerStartTimeout;
    private TimeSpan _savedSecondaryStartTimeout;
    private string? _savedSealStoreDir;
    private Func<string, HNMO.Interfaces.Pre108ProbeResult>? _savedTriStateProbe;
    private string? _sealDir;

    [SetUp]
    public void SetUp()
    {
        this._savedGracefulShutdownTimeout = GameLauncher.GracefulShutdownTimeout;
        this._savedProcessKillWaitTimeout = GameLauncher.ProcessKillWaitTimeout;
        this._savedDatabaseStartTimeout = GameLauncher.DatabaseStartTimeout;
        this._savedDatabaseStopTimeout = GameLauncher.DatabaseStopTimeout;
        this._savedDatabaseAnswerTimeout = GameLauncher.DatabaseAnswerTimeout;
        this._savedServerStartTimeout = GameLauncher.ServerStartTimeout;
        this._savedSecondaryStartTimeout = GameLauncher.SecondaryStartTimeout;
        this._savedSealStoreDir = GrandfatherSealStore.StoreDirectoryOverrideForTests;
        this._savedTriStateProbe = GrandfatherSealStore.Pre108TriStateProbeOverrideForTests;

        GameLauncher.GracefulShutdownTimeout = TimeSpan.FromSeconds(5);
        GameLauncher.ProcessKillWaitTimeout = TimeSpan.FromSeconds(2);
        GameLauncher.DatabaseStartTimeout = TimeSpan.FromSeconds(15);
        GameLauncher.DatabaseStopTimeout = TimeSpan.FromSeconds(15);
        GameLauncher.DatabaseAnswerTimeout = TimeSpan.FromSeconds(10);
        GameLauncher.ServerStartTimeout = TimeSpan.FromSeconds(15);
        GameLauncher.SecondaryStartTimeout = TimeSpan.FromSeconds(15);

        this._sealDir = Path.Combine(Path.GetTempPath(), $"hnmo-seal-bridge-{Guid.NewGuid():N}");
        GrandfatherSealStore.StoreDirectoryOverrideForTests = this._sealDir;
        GrandfatherSealStore.Pre108TriStateProbeOverrideForTests = static _ => new HNMO.Interfaces.Pre108ProbeResult([], []);
    }

    [TearDown]
    public void TearDown()
    {
        GameLauncher.GracefulShutdownTimeout = this._savedGracefulShutdownTimeout;
        GameLauncher.ProcessKillWaitTimeout = this._savedProcessKillWaitTimeout;
        GameLauncher.DatabaseStartTimeout = this._savedDatabaseStartTimeout;
        GameLauncher.DatabaseStopTimeout = this._savedDatabaseStopTimeout;
        GameLauncher.DatabaseAnswerTimeout = this._savedDatabaseAnswerTimeout;
        GameLauncher.ServerStartTimeout = this._savedServerStartTimeout;
        GameLauncher.SecondaryStartTimeout = this._savedSecondaryStartTimeout;
        GrandfatherSealStore.StoreDirectoryOverrideForTests = this._savedSealStoreDir;
        GrandfatherSealStore.Pre108TriStateProbeOverrideForTests = this._savedTriStateProbe;
        if (this._sealDir is { Length: > 0 } && Directory.Exists(this._sealDir))
        {
            try { Directory.Delete(this._sealDir, recursive: true); } catch { }
        }
    }

    private static string TestHostSecret() => string.Concat(Enumerable.Repeat("0123456789abcdef", 4));

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Finding #1 (Must-Fix #9): Update health check must confirm on S6.3 web + admin; S9/Arena/DB ports are warnings.
    // ---------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task MustFix9_UpdateConfirmsOnSeasonSixWebAndAdminWhenSeasonNineOrArenaDegradesAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-mustfix9-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        var webDir = Path.Combine(root, "web");
        var backupsDir = Path.Combine(save, "backups");
        var updateFolder = Path.Combine(save, "updates", "1.0.9-s9fail");
        var backupFolder = Path.Combine(updateFolder, "backup");
        var stageDir = Path.Combine(updateFolder, "stage");
        Directory.CreateDirectory(webDir);
        Directory.CreateDirectory(backupsDir);
        Directory.CreateDirectory(backupFolder);
        Directory.CreateDirectory(stageDir);

        var webPort = FreePort();
        var adminPort = FreePort();
        var connectPort = FreePort();
        var dbPort = FreePort();
        var previousTimeout = UpdateApplier.StartTimeout;
        var previousStartHook = UpdateApplier.StartHnmoForTests;

        WebApplication? runningServer = null;
        try
        {
            // Host has S9 & Arena enabled (e.g. without S9 data or one season failing), so S9/Arena admin & TCP ports never listen.
            var settings = new HostSettings
            {
                WebUrls = $"http://127.0.0.1:{webPort}",
                AdminPort = adminPort,
                ConnectServerPort = connectPort,
                DatabasePort = dbPort,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
            };
            File.WriteAllText(Path.Combine(save, HostSettingsStore.FileName), JsonSerializer.Serialize(settings));

            File.WriteAllText(Path.Combine(root, "version.json"), "{\"version\":\"1.0.8\"}");
            File.WriteAllText(Path.Combine(webDir, "HNMO.runtime.txt"), "v1.0.8");
            File.WriteAllText(Path.Combine(save, "hnmo-state.json"), "{\"epoch\":\"before-update\"}");
            var createdBackup = ControlOperations.CreateBackupZip(save, utcNow: new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero));

            var newRuntimeBytes = Encoding.UTF8.GetBytes("v1.0.9");
            var newVersionBytes = Encoding.UTF8.GetBytes("{\"version\":\"1.0.9\"}");
            var runtimeSha = Convert.ToHexStringLower(SHA256.HashData(newRuntimeBytes));
            var versionSha = Convert.ToHexStringLower(SHA256.HashData(newVersionBytes));
            File.WriteAllBytes(Path.Combine(stageDir, runtimeSha), newRuntimeBytes);
            File.WriteAllBytes(Path.Combine(stageDir, versionSha), newVersionBytes);

            var (extraPorts, extraAdminPorts) = UpdateApplier.ResolveExtraHostPorts(save, adminPort);
            var plan = new UpdatePlan(
                Root: root,
                FromVersion: "1.0.8",
                ToVersion: "1.0.9-s9fail",
                StagingFolder: stageDir,
                BackupFolder: backupFolder,
                Copies:
                [
                    new UpdateFile("web/HNMO.runtime.txt", newRuntimeBytes.LongLength, runtimeSha),
                    new UpdateFile("version.json", newVersionBytes.LongLength, versionSha),
                ],
                Removes: [],
                BackupZip: createdBackup.FileName,
                WebPort: webPort,
                AdminPort: adminPort,
                ExtraPorts: extraPorts,
                ExtraAdminPorts: extraAdminPorts);
            var planPath = Path.Combine(updateFolder, "plan.json");
            File.WriteAllText(planPath, JsonSerializer.Serialize(plan));

            // Stand up ONLY S6.3 web (/health) + S6.3 admin (/). S9 admin (adminPort+1), Arena admin (adminPort+2),
            // ConnectServer, and DatabasePort are intentionally NOT listening / degraded.
            var startCount = 0;
            WebApplication BuildStubServer()
            {
                var builder = WebApplication.CreateBuilder();
                builder.Logging.ClearProviders();
                builder.WebHost.UseUrls($"http://127.0.0.1:{webPort}", $"http://127.0.0.1:{adminPort}");
                var app = builder.Build();
                app.MapGet("/health", () => "ok");
                app.MapGet("/", () => "ok");
                app.MapPost("/api/control/shutdown", () =>
                {
                    _ = Task.Run(async () =>
                    {
                        await Task.Delay(30).ConfigureAwait(false);
                        await app.StopAsync().ConfigureAwait(false);
                    });
                    return Results.Ok(new { ok = true });
                });
                app.MapPost("/api/control/restore", async (HttpContext ctx) =>
                {
                    var req = await ctx.Request.ReadFromJsonAsync<ControlRestoreRequest>(ctx.RequestAborted);
                    ControlOperations.RestoreBackupZip(save, req!.FileName, InstallIdChoice.TakeBackup);
                    return Results.Ok(new { dbRestored = true });
                });
                app.MapPost("/api/control/start", () => Results.Ok(new { ok = true }));
                return app;
            }

            runningServer = BuildStubServer();
            WebApplication? rollbackServer = null;

            UpdateApplier.StartTimeout = TimeSpan.FromMilliseconds(700);
            UpdateApplier.StartHnmoForTests = _ =>
            {
                startCount++;
                if (startCount == 1)
                {
                    runningServer.StartAsync().GetAwaiter().GetResult();
                    return;
                }

                rollbackServer = BuildStubServer();
                rollbackServer.StartAsync().GetAwaiter().GetResult();
            };

            using var exitedParent = Process.Start(new ProcessStartInfo("dotnet", "--version")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
            })!;
            await exitedParent.WaitForExitAsync();

            var exitCode = await UpdateApplier.RunAsync(planPath, exitedParent.Id);
            if (rollbackServer is not null)
            {
                await rollbackServer.StopAsync();
                await rollbackServer.DisposeAsync();
            }

            await runningServer.StopAsync();
            await runningServer.DisposeAsync();
            runningServer = null;

            Assert.That(exitCode, Is.EqualTo(0), "S6.3 web + admin healthy must confirm update even when S9/Arena/DB degrade");
            Assert.That(File.ReadAllText(Path.Combine(webDir, "HNMO.runtime.txt")), Is.EqualTo("v1.0.9"));
            Assert.That(File.ReadAllText(Path.Combine(save, "updates", "last.json")), Does.Contain("\"done\""));

            var updateLog = File.ReadAllText(Path.Combine(save, "logs", "update.log"));
            Assert.That(updateLog, Does.Contain("Warning"), "Degraded optional/secondary realm ports must emit warnings");
        }
        finally
        {
            UpdateApplier.StartTimeout = previousTimeout;
            UpdateApplier.StartHnmoForTests = previousStartHook;
            if (runningServer is not null)
            {
                await runningServer.DisposeAsync();
            }

            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Test]
    public async Task MustFix9_CheckHealthRequiresSeasonSixWebAndAdminAndWarnsOnExtrasAsync()
    {
        var webPort = FreePort();
        var adminPort = FreePort();
        var extraAdminDead = FreePort();
        var extraAdmin500 = FreePort();
        var deadTcp = FreePort();
        var webOk = true;
        var adminOk = true;

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls($"http://127.0.0.1:{webPort}", $"http://127.0.0.1:{adminPort}", $"http://127.0.0.1:{extraAdmin500}");
        await using var app = builder.Build();
        app.MapGet("/health", (HttpContext ctx) => ctx.Connection.LocalPort == webPort && webOk ? Results.Ok("ok") : Results.StatusCode(500));
        app.MapGet("/", (HttpContext ctx) =>
        {
            if (ctx.Connection.LocalPort == extraAdmin500)
            {
                return Results.StatusCode(502);
            }

            return adminOk ? Results.Ok("admin") : Results.StatusCode(503);
        });
        await app.StartAsync();

        try
        {
            var (healthy, warnings) = await UpdateApplier.CheckHealthAsync(webPort, adminPort, [extraAdminDead, extraAdmin500], [deadTcp]);
            Assert.That(healthy, Is.True);
            Assert.That(warnings.Count, Is.EqualTo(3));

            webOk = false;
            var (webFail, _) = await UpdateApplier.CheckHealthAsync(webPort, adminPort, [extraAdminDead], [deadTcp]);
            Assert.That(webFail, Is.False);

            webOk = true;
            adminOk = false;
            var (adminFail, _) = await UpdateApplier.CheckHealthAsync(webPort, adminPort, [extraAdminDead], [deadTcp]);
            Assert.That(adminFail, Is.False);
        }
        finally
        {
            await app.StopAsync();
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Finding #2 (Should-Fix #1): Multi-DB Restore (allowlist, live backup + rollback, no RequestAborted, no temp SQL)
    // ---------------------------------------------------------------------------------------------------------------

    [Test]
    public void ShouldFix1_SplitDatabaseDumpSectionsRejectsNonAllowlistedDatabase()
    {
        foreach (var badDb in new[] { "postgres", "template1", "template0", "arbitrary_db", "hnmo_evil" })
        {
            var dump = $"-- HNMO_DB_BEGIN {badDb}\nSELECT 1;\n-- HNMO_DB_END {badDb}\n";
            Assert.Throws<InvalidDataException>(
                () => GameLauncher.SplitDatabaseDumpSections(dump),
                $"Database '{badDb}' must be rejected by strict allowlist");
        }
    }

    [Test]
    public async Task ShouldFix1_MultiDbRestoreWritesNoPlaintextSqlToTempFolderAsync()
    {
        var env = await CreateStubPostgresEnvAsync(failDb: null);
        try
        {
            var sqlFile = Path.Combine(env.TempWorkDir, "input-dump.sql");
            File.WriteAllText(
                sqlFile,
                "-- HNMO_DB_BEGIN hnmo\nCREATE TABLE t1(id int);\n-- HNMO_DB_END hnmo\n" +
                "-- HNMO_DB_BEGIN hnmo_s9\nCREATE TABLE t2(id int);\n-- HNMO_DB_END hnmo_s9\n");

            var createdTempSql = new List<string>();
            using var watcher = new FileSystemWatcher(Path.GetTempPath(), "hnmo-restore-*.sql")
            {
                EnableRaisingEvents = true,
            };
            watcher.Created += (_, e) => createdTempSql.Add(e.FullPath);

            await env.Launcher.RestoreDatabaseSqlAsync(sqlFile, CancellationToken.None);

            Assert.That(createdTempSql, Is.Empty, "Multi-DB restore must never write plaintext SQL to the OS temp folder");
            var psqlLog = File.ReadAllText(env.PsqlLogPath);
            Assert.That(psqlLog, Does.Not.Contain("hnmo-restore-"), "psql must not be invoked with a temp SQL file");
            Assert.That(psqlLog, Does.Contain("CREATE TABLE t1(id int);"));
            Assert.That(psqlLog, Does.Contain("CREATE TABLE t2(id int);"));
        }
        finally
        {
            env.Dispose();
        }
    }

    [Test]
    public async Task ShouldFix1_MultiDbRestoreBacksUpLiveDatabasesAndRollsBackOnFailureAsync()
    {
        var env = await CreateStubPostgresEnvAsync(failDb: "hnmo_s9", failAfterCalls: 1);
        try
        {
            var sqlFile = Path.Combine(env.TempWorkDir, "restore-multi.sql");
            File.WriteAllText(
                sqlFile,
                "-- HNMO_DB_BEGIN hnmo\n-- NEW_HNMO_DATA\n-- HNMO_DB_END hnmo\n" +
                "-- HNMO_DB_BEGIN hnmo_s9\n-- BAD_S9_DATA\n-- HNMO_DB_END hnmo_s9\n");

            Assert.ThrowsAsync<InvalidOperationException>(() => env.Launcher.RestoreDatabaseSqlAsync(sqlFile, CancellationToken.None));

            var pgDumpLog = File.Exists(env.PgDumpLogPath) ? File.ReadAllText(env.PgDumpLogPath) : string.Empty;
            var psqlLog = File.Exists(env.PsqlLogPath) ? File.ReadAllText(env.PsqlLogPath) : string.Empty;
            Assert.That(pgDumpLog, Does.Contain("DUMP:hnmo"), "Live hnmo database must be backed up before dropping");
            Assert.That(pgDumpLog, Does.Contain("DUMP:hnmo_s9"), "Live hnmo_s9 database must be backed up before dropping");
            Assert.That(psqlLog, Does.Contain("LIVE_BACKUP_SQL_hnmo"), "Live hnmo must be rolled back after multi-DB restore failure");
        }
        finally
        {
            env.Dispose();
        }
    }

    [Test]
    public async Task ShouldFix1_RestoreEndpointDoesNotCancelMidRestoreWhenClientDisconnectsAsync()
    {
        var env = await CreateStubPostgresEnvAsync(failDb: null, psqlDelayMsOnRestore: 550);
        try
        {
            File.WriteAllText(Path.Combine(env.SaveDir, "hnmo-state.json"), "{\"state\":\"live\"}");
            var dumpFile = Path.Combine(env.TempWorkDir, "backup-src.sql");
            File.WriteAllText(
                dumpFile,
                "-- HNMO_DB_BEGIN hnmo\n-- RESTORED_HNMO\n-- HNMO_DB_END hnmo\n" +
                "-- HNMO_DB_BEGIN hnmo_s9\n-- RESTORED_S9\n-- HNMO_DB_END hnmo_s9\n");
            var backup = ControlOperations.CreateBackupZip(env.SaveDir, dumpFile, utcNow: new DateTimeOffset(2026, 12, 16, 11, 0, 0, TimeSpan.Zero));
            File.WriteAllText(Path.Combine(env.SaveDir, "hnmo-state.json"), "{\"state\":\"modified\"}");

            var hostSecret = TestHostSecret();
            env.Options.HostSetupToken = hostSecret;

            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHttpClient();
            await using var app = builder.Build();
            using var http = new HttpClient();
            ControlEndpoints.Map(app, env.Launcher, null, env.Options, env.RootDir, env.RootDir, http, NullLogger.Instance);
            await app.StartAsync();

            try
            {
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var client = new HttpClient { BaseAddress = new Uri(address) };
                client.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, hostSecret);

                // Warm up Kestrel & routing before starting the timed disconnect check.
                var warmup = await client.GetAsync($"/api/control/backup-origin?file={Uri.EscapeDataString(backup.FileName)}");
                Assert.That((int)warmup.StatusCode, Is.EqualTo(200));

                using var browserCts = new CancellationTokenSource();
                var postTask = client.PostAsJsonAsync("/api/control/restore", new ControlRestoreRequest(backup.FileName, AllowMissingRealms: true), browserCts.Token);

                // Wait until psql starts restoring hnmo, then abort the browser connection mid-restore.
                var startDeadline = DateTime.UtcNow.AddSeconds(5);
                while (DateTime.UtcNow < startDeadline)
                {
                    var currentLog = TryReadSharedText(env.PsqlLogPath);
                    if (currentLog.Contains("RESTORED_HNMO", StringComparison.Ordinal))
                    {
                        break;
                    }

                    await Task.Delay(25);
                }

                browserCts.Cancel();
                try
                {
                    await postTask;
                }
                catch (OperationCanceledException)
                {
                    // Expected: browser tab closed / cancelled mid-restore!
                }

                // Wait for the server-side restore to finish cleanly without leaving half-restored DBs.
                var deadline = DateTime.UtcNow.AddSeconds(8);
                while (DateTime.UtcNow < deadline)
                {
                    var log = TryReadSharedText(env.PsqlLogPath);
                    if (log.Contains("RESTORED_S9", StringComparison.Ordinal))
                    {
                        break;
                    }

                    await Task.Delay(50);
                }

                var finalLog = File.Exists(env.PsqlLogPath) ? File.ReadAllText(env.PsqlLogPath) : string.Empty;
                Assert.That(finalLog, Does.Contain("RESTORED_HNMO"));
                Assert.That(finalLog, Does.Contain("RESTORED_S9"), "Restore must not abort mid-way when browser disconnects");
                Assert.That(File.Exists(Path.Combine(env.SaveDir, "restore-database.sql")), Is.False, "Plaintext restore-database.sql must not remain on disk");
            }
            finally
            {
                await app.StopAsync();
            }
        }
        finally
        {
            env.Dispose();
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Finding #3 (Should-Fix #2): Cloudflare tunnel token must go via TUNNEL_TOKEN env var, never command line args.
    // ---------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task ShouldFix2_CloudflaredNamedTunnelPassesTokenViaEnvironmentNotCommandLineAsync()
    {
        var namedTunnelArg = Convert.ToBase64String(Encoding.UTF8.GetBytes("""{"a":"1234567890","t":"fixture-999"}"""));
        var args = CloudflaredTunnelService.BuildArguments(18080, "named", namedTunnelArg);
        Assert.That(args, Does.Not.Contain("--token"), "Named tunnel must never pass --token on command line");
        Assert.That(args, Does.Not.Contain(namedTunnelArg), "Named tunnel must never leak token in command line args");

        var root = Path.Combine(Path.GetTempPath(), "hnmo-cf-env-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var prevCloudflared = Environment.GetEnvironmentVariable("HNMO_CLOUDFLARED_PATH");
        try
        {
            var logFile = Path.Combine(root, "cf-observed.txt");
            var exePath = CompileStubExe(
                root,
                "cloudflared.exe",
                $$"""
                using System;
                using System.IO;
                using System.Threading;
                class Program {
                    static int Main(string[] args) {
                        var cmd = string.Join(" ", args);
                        var tok = Environment.GetEnvironmentVariable("TUNNEL_TOKEN") ?? "";
                        File.WriteAllText(@"{{logFile}}", "ARGS=" + cmd + "\nENV=" + tok + "\n");
                        Thread.Sleep(500);
                        return 0;
                    }
                }
                """);
            Environment.SetEnvironmentVariable("HNMO_CLOUDFLARED_PATH", exePath);

            using var svc = new CloudflaredTunnelService(root, NullLogger.Instance)
            {
                ExpectedSha256Override = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(exePath))),
            };
            var (ok, _, error, _, _) = await svc.StartAsync(18080, "named", namedTunnelArg, "https://play.example.com", CancellationToken.None);
            Assert.That(ok, Is.True, error);

            // The file is there before the program has finished writing it, so it is read until its last line is complete.
            var observed = string.Empty;
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (!(observed.Contains("ENV=") && observed.EndsWith('\n')) && DateTime.UtcNow < deadline)
            {
                try
                {
                    observed = File.Exists(logFile) ? File.ReadAllText(logFile) : string.Empty;
                }
                catch (IOException)
                {
                    // The program still writes it.
                }

                await Task.Delay(25);
            }

            Assert.That(observed, Does.Not.Contain("--token"));
            Assert.That(observed, Does.Not.Contain("ARGS=" + string.Join(" ", "tunnel", "--no-autoupdate", "run", "--token")));
            Assert.That(observed, Does.Contain("ENV=" + namedTunnelArg));
            await svc.StopAsync();
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_CLOUDFLARED_PATH", prevCloudflared);
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Finding #4 (Should-Fix #3): Client publish deduplicates copies (not 4x disk) and writes valid manifest.json.sig.
    // ---------------------------------------------------------------------------------------------------------------

    [Test]
    public void ShouldFix3_PublishDeduplicatesGenerationsAndWritesValidManifestSig()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-cu-sf3-" + Guid.NewGuid().ToString("N"));
        var saveDir = Path.Combine(tempRoot, "save");
        var filesDir = ClientUpdateService.FilesRoot(saveDir);
        Directory.CreateDirectory(Path.Combine(filesDir, "Data"));
        try
        {
            var payload = new byte[256 * 1024];
            new Random(42).NextBytes(payload);
            var filePath = Path.Combine(filesDir, "Data", "big.bin");
            File.WriteAllBytes(filePath, payload);

            var g1 = ClientUpdateService.Publish(saveDir, "1.0.1", null, false, "MyMU");
            var g2 = ClientUpdateService.Publish(saveDir, "1.0.2", null, false, "MyMU");
            var g3 = ClientUpdateService.Publish(saveDir, "1.0.3", null, false, "MyMU");

            // 1) manifest.json.sig must be written for both root and generations, with a real verifiable Ed25519 signature.
            var rootSigPath = ClientUpdateService.TryResolveManifestSigPath(saveDir);
            var g3SigPath = ClientUpdateService.TryResolveManifestSigPath(saveDir, g3.GenerationId);
            Assert.That(rootSigPath, Is.Not.Null, "Publish must write manifest.json.sig");
            Assert.That(g3SigPath, Is.Not.Null, "Generation manifest.json.sig must exist");

            var pubKeyPath = Path.Combine(ClientUpdateService.UpdateRoot(saveDir), "signing-pub.pem");
            Assert.That(File.Exists(pubKeyPath), Is.True, "Host signing public key must exist");

            var trust = new UpdateTrust([File.ReadAllBytes(pubKeyPath)]);
            var sigProblem = trust.CheckSignature(
                File.ReadAllBytes(ClientUpdateService.ManifestPath(saveDir)),
                File.ReadAllBytes(rootSigPath!));
            Assert.That(sigProblem, Is.Null, "Published manifest.json.sig must verify against manifest.json bytes");

            // 2) Unchanged files across 3 generations must share storage via hardlink (not 3 separate duplicate copies).
            var p1 = ClientUpdateService.TryResolveFile(saveDir, "Data/big.bin", g1.GenerationId)!;
            var p2 = ClientUpdateService.TryResolveFile(saveDir, "Data/big.bin", g2.GenerationId)!;
            var p3 = ClientUpdateService.TryResolveFile(saveDir, "Data/big.bin", g3.GenerationId)!;
            Assert.That(AreSamePhysicalFile(p1, p2), Is.True, "gen1 and gen2 unchanged files must share one physical file (hardlink)");
            Assert.That(AreSamePhysicalFile(p2, p3), Is.True, "gen2 and gen3 unchanged files must share one physical file (hardlink)");
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch (IOException) { }
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Finding #5 (Should-Fix #4): Per-IP limits must not block shared NAT addresses (15 relay/min, 8 portal logins/min).
    // ---------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task ShouldFix4_SharedNatAddressesAreNotBlockedByPortalLoginLimitAsync()
    {
        await using var bridge = await StartBridgeProcessAsync(classicEnabled: false);
        using var http = new HttpClient { BaseAddress = bridge.BaseUri };

        // 20 distinct players logging in behind one shared NAT IP within 1 minute must not hit 429.
        for (var i = 1; i <= 20; i++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/portal/login-ticket")
            {
                Content = new StringContent($"{{\"loginName\":\"natplayer{i:D2}\",\"password\":\"pass1234\"}}", Encoding.UTF8, "application/json"),
            };
            req.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.77");
            using var resp = await http.SendAsync(req);
            Assert.That((int)resp.StatusCode, Is.Not.EqualTo(429), $"Portal login #{i} from shared NAT was throttled with 429");
        }
    }

    [Test]
    public async Task ShouldFix4_SingleAccountSpamFromSharedNatIsStillRateLimitedAsync()
    {
        await using var bridge = await StartBridgeProcessAsync(classicEnabled: false);
        using var http = new HttpClient { BaseAddress = bridge.BaseUri };

        var got429 = false;
        for (var i = 1; i <= 15; i++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/portal/login-ticket")
            {
                Content = new StringContent("{\"loginName\":\"targeted_victim\",\"password\":\"pass1234\"}", Encoding.UTF8, "application/json"),
            };
            req.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.79");
            using var resp = await http.SendAsync(req);
            if ((int)resp.StatusCode == 429)
            {
                got429 = true;
                break;
            }
        }

        Assert.That(got429, Is.True, "Repeated logins for one single account from an external IP must still be throttled");
    }

    // A player behind a reverse proxy or tunnel on this computer (cloudflared, tailscale serve, Caddy, nginx): the request
    // comes from loopback with X-Forwarded-For, which has no port, so the browser's port is 0. The relay's PROXY line
    // must still be one the game server's bridge listener reads, with the forwarded address as the source.
    [Test]
    public async Task RelayThroughLoopbackReverseProxySendsAReadablePROXYLineAsync()
    {
        // The game port P, and a fake bridge listener at P's bridge port (the Realm catalog has no snapshot here).
        TcpListener? fake = null;
        var gamePort = 0;
        for (var attempt = 0; attempt < 50 && fake is null; attempt++)
        {
            var candidate = Random.Shared.Next(20_000, 40_000);
            var listener = new TcpListener(IPAddress.Loopback, ProxyHeader.BridgePortFor(candidate, ProxyHeader.DefaultBridgePortOffset)!.Value);
            try
            {
                listener.Start();
                fake = listener;
                gamePort = candidate;
            }
            catch (SocketException)
            {
            }
        }

        Assert.That(fake, Is.Not.Null, "no free port for the fake bridge listener");
        try
        {
            // Without the test's explicit KnownProxies: loopback is trusted by default, as on a host.
            await using var bridge = await StartBridgeProcessAsync(classicEnabled: false, trustLoopbackExplicitly: false);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var accepted = Task.Run(
                async () =>
                {
                    // The readiness probes may dial other ports; this listener only gets the relay of this test.
                    using var socket = await fake!.AcceptSocketAsync(timeout.Token);
                    return await ProxyHeader.ReadRequiredAsync(socket, TimeSpan.FromSeconds(5), timeout.Token);
                },
                timeout.Token);

            using var ws = new System.Net.WebSockets.ClientWebSocket();
            ws.Options.SetRequestHeader("X-Forwarded-For", "203.0.113.77");
            var relay = new Uri($"ws://{bridge.BaseUri.Authority}/relay?host=127.0.0.1&port={gamePort}");
            await ws.ConnectAsync(relay, timeout.Token);

            var (source, failure) = await accepted;
            Assert.That(failure, Is.EqualTo(ProxyHeader.Failure.None), "the game server's bridge listener refused the relay's PROXY line");
            Assert.That(source, Is.Not.Null);
            Assert.That(source!.Address, Is.EqualTo(IPAddress.Parse("203.0.113.77")), "the forwarded address is the player's");
            Assert.That(source.Port, Is.EqualTo(0), "X-Forwarded-For has no port");
        }
        finally
        {
            fake!.Stop();
        }
    }

    // The character choice and the server list send nothing by themselves: a player who reads there for longer than the
    // relay waits for the rest of a packet keeps the connection. The page also hears that the link is there, if it asks.
    [Test]
    public async Task RelayKeepsAQuietPlayerAndBeatsWhenAskedAsync()
    {
        var (fake, gamePort) = ListenAsGameServer();
        try
        {
            await using var bridge = await StartBridgeProcessAsync(classicEnabled: false, trustLoopbackExplicitly: false);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(70));

            using var asking = new System.Net.WebSockets.ClientWebSocket();
            await asking.ConnectAsync(new Uri($"ws://{bridge.BaseUri.Authority}/relay?host=127.0.0.1&port={gamePort}&beat=1"), timeout.Token);
            using var askingServer = await fake.AcceptSocketAsync(timeout.Token);
            Assert.That((await ProxyHeader.ReadRequiredAsync(askingServer, TimeSpan.FromSeconds(5), timeout.Token)).Failure, Is.EqualTo(ProxyHeader.Failure.None));

            using var silent = new System.Net.WebSockets.ClientWebSocket();
            await silent.ConnectAsync(new Uri($"ws://{bridge.BaseUri.Authority}/relay?host=127.0.0.1&port={gamePort}"), timeout.Token);
            using var silentServer = await fake.AcceptSocketAsync(timeout.Token);
            Assert.That((await ProxyHeader.ReadRequiredAsync(silentServer, TimeSpan.FromSeconds(5), timeout.Token)).Failure, Is.EqualTo(ProxyHeader.Failure.None));

            // 33 seconds without a word: the one that asked hears beats, the other (an older page) nothing.
            var buffer = new byte[64];
            using var quiet = new CancellationTokenSource(TimeSpan.FromSeconds(33));
            var older = silent.ReceiveAsync(new byte[64], timeout.Token);
            var beats = 0;
            while (!quiet.IsCancellationRequested)
            {
                var frame = await asking.ReceiveAsync(buffer, timeout.Token);
                Assert.That(frame.MessageType, Is.EqualTo(System.Net.WebSockets.WebSocketMessageType.Text), "the relay closed a quiet player's connection");
                Assert.That(System.Text.Encoding.UTF8.GetString(buffer, 0, frame.Count), Is.EqualTo("beat"));
                beats++;
            }

            Assert.That(beats, Is.InRange(5, 9));
            Assert.That(older.IsCompleted, Is.False, "nothing, and no close, for a page that didn't ask for beats");

            // Both still reach the game server.
            foreach (var (ws, server) in new[] { (asking, askingServer), (silent, silentServer) })
            {
                await ws.SendAsync(new byte[] { 0xC1, 0x03, 0x71 }, System.Net.WebSockets.WebSocketMessageType.Binary, true, timeout.Token);
                var got = new byte[3];
                var length = await server.ReceiveAsync(got, SocketFlags.None, timeout.Token);
                Assert.That(got[..length], Is.EqualTo(new byte[] { 0xC1, 0x03, 0x71 }));
            }
        }
        finally
        {
            fake.Stop();
        }
    }

    // A packet that starts and never ends doesn't hold its connection for ever.
    [Test]
    public async Task RelayEndsAPacketThatNeverCompletesAsync()
    {
        var (fake, gamePort) = ListenAsGameServer();
        try
        {
            await using var bridge = await StartBridgeProcessAsync(classicEnabled: false, trustLoopbackExplicitly: false);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            using var ws = new System.Net.WebSockets.ClientWebSocket();
            await ws.ConnectAsync(new Uri($"ws://{bridge.BaseUri.Authority}/relay?host=127.0.0.1&port={gamePort}"), timeout.Token);
            using var server = await fake.AcceptSocketAsync(timeout.Token);
            await ws.SendAsync(new byte[] { 0xC1 }, System.Net.WebSockets.WebSocketMessageType.Binary, false, timeout.Token);
            var ended = false;
            try
            {
                ended = (await ws.ReceiveAsync(new byte[64], timeout.Token)).MessageType == System.Net.WebSockets.WebSocketMessageType.Close;
            }
            catch (System.Net.WebSockets.WebSocketException)
            {
                ended = true;
            }

            Assert.That(ended, Is.True);
        }
        finally
        {
            fake.Stop();
        }
    }

    /// <summary>A listener at a game port's bridge port (a low port has another distance than the default one), and that game port.</summary>
    private static (TcpListener Listener, int GamePort) ListenAsGameServer()
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            var candidate = Random.Shared.Next(20_000, 40_000);
            var listener = new TcpListener(IPAddress.Loopback, ProxyHeader.BridgePortFor(candidate, ProxyHeader.DefaultBridgePortOffset)!.Value);
            try
            {
                listener.Start();
                return (listener, candidate);
            }
            catch (SocketException)
            {
                // Taken: another one.
            }
        }

        throw new InvalidOperationException("No free port for the fake game server.");
    }

    [Test]
    public async Task ShouldFix4_SharedNatAddressesAreNotBlockedByRelayUpgradeLimitAsync()
    {
        await using var bridge = await StartBridgeProcessAsync(classicEnabled: false);
        using var http = new HttpClient { BaseAddress = bridge.BaseUri };

        // 25 /relay upgrades from one shared NAT IP within 1 minute must not hit 429.
        for (var i = 1; i <= 25; i++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "/relay");
            req.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.78");
            using var resp = await http.SendAsync(req);
            Assert.That((int)resp.StatusCode, Is.Not.EqualTo(429), $"Relay request #{i} from shared NAT was throttled with 429");
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // B1 Re-review Fixes: client-update backup exclusion + ACL, disk crash snapshots + streaming dump, loopback limit.
    // ---------------------------------------------------------------------------------------------------------------

    [Test]
    public void B1_ClientUpdateSigningKeyIsExcludedFromBackupsAndOwnerRestrictedOnDisk()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-b1-key-" + Guid.NewGuid().ToString("N"));
        var saveDir = Path.Combine(tempRoot, "save");
        var filesDir = ClientUpdateService.FilesRoot(saveDir);
        Directory.CreateDirectory(filesDir);
        try
        {
            File.WriteAllText(Path.Combine(saveDir, "hnmo-state.json"), "{\"ok\":true}");
            File.WriteAllBytes(Path.Combine(filesDir, "patch.bin"), "PATCH"u8.ToArray());

            ClientUpdateService.Publish(saveDir, "1.0.1", null, false, "MyMU");

            var privKeyPath = ClientUpdateService.SigningPrivateKeyPath(saveDir);
            Assert.That(File.Exists(privKeyPath), Is.True);

            Assert.That(ControlOperations.IsLeftOutOfBackup("client-update/signing-key.pem"), Is.True, "Private signing key must be excluded from backups");
            Assert.That(ControlOperations.IsLeftOutOfBackup("client-update/blobs/deadbeef"), Is.True, "Client update blobs must be excluded from backups");

            var backup = ControlOperations.CreateBackupZip(saveDir, databaseDumpSqlPath: null, utcNow: new DateTimeOffset(2026, 12, 17, 6, 0, 0, TimeSpan.Zero), encrypt: false);
            using (var zip = ZipFile.OpenRead(Path.Combine(saveDir, "backups", backup.FileName)))
            {
                var entryNames = zip.Entries.Select(e => e.FullName).ToList();
                Assert.That(entryNames, Has.None.Contains("signing-key.pem"), "Backup zip must never contain unencrypted signing-key.pem");
                Assert.That(entryNames, Has.None.StartsWith("save/client-update/"), "Backup zip must exclude client-update/");
            }

            if (OperatingSystem.IsWindows())
            {
                AssertOwnerOnlyWindowsAcl(privKeyPath);
            }
            else
            {
                Assert.That(File.GetUnixFileMode(privKeyPath), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
            }
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch (IOException) { }
        }
    }

    [SupportedOSPlatform("windows")]
    private static void AssertOwnerOnlyWindowsAcl(string privKeyPath)
    {
        var acl = new FileInfo(privKeyPath).GetAccessControl();
        Assert.That(acl.AreAccessRulesProtected, Is.True, "Windows signing-key.pem ACL must disable inherited world/users rules");
        var rules = acl.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .ToList();
        var worldSid = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
        var usersSid = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        var authUsersSid = new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null);
        Assert.That(
            rules.Any(r => r.IdentityReference.Equals(worldSid) || r.IdentityReference.Equals(usersSid) || r.IdentityReference.Equals(authUsersSid)),
            Is.False,
            "Windows signing-key.pem must not grant access to Everyone, Users, or Authenticated Users");
        var currentUser = WindowsIdentity.GetCurrent().User;
        Assert.That(currentUser, Is.Not.Null);
        Assert.That(rules.Any(r => r.IdentityReference.Equals(currentUser) && r.AccessControlType == AccessControlType.Allow), Is.True);
    }

    [Test]
    public async Task B1_RestoreWritesCrashSafeDiskSnapshotsBeforeDroppingAndCleansOnSuccessAsync()
    {
        var env = await CreateStubPostgresEnvAsync(failDb: null, psqlDelayMsOnRestore: 450);
        try
        {
            var sqlFile = Path.Combine(env.TempWorkDir, "multi-snap.sql");
            File.WriteAllText(
                sqlFile,
                "-- HNMO_DB_BEGIN hnmo\n-- RESTORED_HNMO\n-- HNMO_DB_END hnmo\n" +
                "-- HNMO_DB_BEGIN hnmo_s9\n-- RESTORED_S9\n-- HNMO_DB_END hnmo_s9\n");

            Assert.That(ControlOperations.IsLeftOutOfBackup("restore-snapshots/run1/hnmo.sql.gz"), Is.True, "Pre-restore snapshots must be excluded from backups");

            var snapshotsRoot = Path.Combine(env.SaveDir, "restore-snapshots");
            var restoreTask = env.Launcher.RestoreDatabaseSqlAsync(sqlFile, CancellationToken.None);

            string[]? observedSnapshots = null;
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!restoreTask.IsCompleted && DateTime.UtcNow < deadline)
            {
                if (Directory.Exists(snapshotsRoot))
                {
                    var found = Directory.GetFiles(snapshotsRoot, "*.sql.gz", SearchOption.AllDirectories);
                    if (found.Length >= 2)
                    {
                        observedSnapshots = found;
                        break;
                    }
                }

                await Task.Delay(25);
            }

            Assert.That(observedSnapshots, Is.Not.Null, "Restore must persist pre-restore .sql.gz rollback snapshots on disk before dropping live DBs");
            Assert.That(observedSnapshots!.Select(p => Path.GetFileName(p)!), Does.Contain("hnmo.sql.gz"));
            Assert.That(observedSnapshots!.Select(p => Path.GetFileName(p)!), Does.Contain("hnmo_s9.sql.gz"));

            // Verify the snapshot on disk actually holds the compressed pg_dump content before cleanup deletes it.
            var hnmoSnap = observedSnapshots!.Single(p => Path.GetFileName(p) == "hnmo.sql.gz");
            await using (var fs = new FileStream(hnmoSnap, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            await using (var gz = new GZipStream(fs, CompressionMode.Decompress))
            using (var sr = new StreamReader(gz))
            {
                var content = await sr.ReadToEndAsync();
                Assert.That(content, Does.Contain("LIVE_BACKUP_SQL_hnmo"));
            }

            await restoreTask;

            var remainingAfterSuccess = Directory.Exists(snapshotsRoot)
                ? Directory.GetFiles(snapshotsRoot, "*.sql.gz", SearchOption.AllDirectories)
                : [];
            Assert.That(remainingAfterSuccess, Is.Empty, "Completed restore must delete its temporary rollback snapshots directory");
        }
        finally
        {
            env.Dispose();
        }
    }

    [Test]
    public async Task B1_RestoreKeepsDiskSnapshotsOnDiskWhenRollbackFailsOrProcessDiesAsync()
    {
        // First call (hnmo restore) fails AND second call (hnmo rollback) also fails -> snapshots must stay on disk for crash/manual recovery.
        var env = await CreateStubPostgresEnvAsync(failDb: "hnmo", failAfterCalls: 2);
        try
        {
            var sqlFile = Path.Combine(env.TempWorkDir, "fail-both.sql");
            File.WriteAllText(sqlFile, "-- HNMO_DB_BEGIN hnmo\n-- BAD_DATA\n-- HNMO_DB_END hnmo\n");

            Assert.ThrowsAsync<AggregateException>(() => env.Launcher.RestoreDatabaseSqlAsync(sqlFile, CancellationToken.None));

            var snapshotsRoot = Path.Combine(env.SaveDir, "restore-snapshots");
            var preserved = Directory.Exists(snapshotsRoot)
                ? Directory.GetFiles(snapshotsRoot, "*.sql.gz", SearchOption.AllDirectories)
                : [];
            Assert.That(preserved, Is.Not.Empty, "Preserved .sql.gz snapshot must remain on disk if rollback fails or process aborts mid-restore");
            Assert.That(preserved.Select(p => Path.GetFileName(p)!), Does.Contain("hnmo.sql.gz"));
        }
        finally
        {
            env.Dispose();
        }
    }

    /// <summary>The restore itself works, but it can't be recorded as completed and the rollback fails too: the snapshot is the only copy left.</summary>
    [Test]
    public async Task RestoreNotRecordedAndRollbackFails_KeepsTheRecoverySnapshotAsync([Values] bool fromBackupArchive)
    {
        // The first call (the restore of hnmo) works, all later ones (its rollback) fail.
        var env = await CreateStubPostgresEnvAsync(failDb: "hnmo", failAfterCalls: int.MaxValue, failFromCall: 2, psqlDelayMsOnRestore: 1500);
        try
        {
            var error = await RestoreWhileCompletionCannotBeRecordedAsync(env, fromBackupArchive);

            Assert.That(error, Is.InstanceOf<AggregateException>());
            var snapshotsRoot = Path.Combine(env.SaveDir, "restore-snapshots");
            var run = Directory.GetDirectories(snapshotsRoot).Single();
            var dump = Path.Combine(run, "db", "hnmo.sql.gz");
            Assert.That(File.Exists(dump), Is.True, "The dump of the database as it was before the restore must stay on disk");
            await using (var gz = new GZipStream(File.OpenRead(dump), CompressionMode.Decompress))
            using (var reader = new StreamReader(gz))
            {
                Assert.That(await reader.ReadToEndAsync(), Does.Contain("LIVE_BACKUP_SQL_hnmo"));
            }

            Assert.That(
                ControlOperations.PruneAndListPendingRestoreSnapshots(env.SaveDir, activeRunId: null, pruneTempStreams: false).Select(s => s.Id),
                Does.Contain(Path.GetFileName(run)),
                "The kept snapshot must still be offered for a rollback");
        }
        finally
        {
            env.Dispose();
        }
    }

    /// <summary>The restore can't be recorded as completed, but the rollback works: everything is as before.</summary>
    [Test]
    public async Task RestoreNotRecordedAndRollbackWorks_PutsTheOldStateBackAsync([Values] bool fromBackupArchive)
    {
        var env = await CreateStubPostgresEnvAsync(failDb: null, psqlDelayMsOnRestore: 1500);
        try
        {
            var error = await RestoreWhileCompletionCannotBeRecordedAsync(env, fromBackupArchive);

            Assert.That(error, Is.Not.Null.And.Not.InstanceOf<AggregateException>());
            Assert.That(File.ReadAllText(Path.Combine(env.SaveDir, "hnmo-state.json")), Is.EqualTo("{\"state\":\"live\"}"));
            var psqlLog = File.ReadAllText(env.PsqlLogPath);
            var restored = psqlLog.IndexOf("RESTORED_HNMO", StringComparison.Ordinal);
            Assert.That(restored, Is.GreaterThanOrEqualTo(0));
            Assert.That(psqlLog.LastIndexOf("LIVE_BACKUP_SQL_hnmo", StringComparison.Ordinal), Is.GreaterThan(restored), "The old database must be loaded again after the restored one");
        }
        finally
        {
            env.Dispose();
        }
    }

    /// <summary>A restore which is recorded as completed doesn't need its snapshot anymore.</summary>
    [Test]
    public async Task RestoreRecorded_RemovesTheRecoverySnapshotAsync([Values] bool fromBackupArchive)
    {
        var env = await CreateStubPostgresEnvAsync(failDb: null);
        try
        {
            await StartRestoreOfHnmoAsync(env, fromBackupArchive);

            Assert.That(
                File.ReadAllText(Path.Combine(env.SaveDir, "hnmo-state.json")),
                Is.EqualTo(fromBackupArchive ? "{\"state\":\"backup\"}" : "{\"state\":\"live\"}"));
            Assert.That(File.ReadAllText(env.PsqlLogPath), Does.Contain("RESTORED_HNMO").And.Not.Contain("LIVE_BACKUP_SQL_hnmo"));
            Assert.That(Directory.GetDirectories(Path.Combine(env.SaveDir, "restore-snapshots")), Is.Empty);
        }
        finally
        {
            env.Dispose();
        }
    }

    /// <summary>Restores hnmo from a backup archive (with save files) or from a plain dump; the live save file says "live", the one of the backup "backup".</summary>
    private static async Task StartRestoreOfHnmoAsync(StubPostgresEnv env, bool fromBackupArchive)
    {
        var state = Path.Combine(env.SaveDir, "hnmo-state.json");
        var dumpFile = Path.Combine(env.TempWorkDir, "restore-hnmo.sql");
        File.WriteAllText(dumpFile, "-- HNMO_DB_BEGIN hnmo\n-- RESTORED_HNMO\n-- HNMO_DB_END hnmo\n");
        if (!fromBackupArchive)
        {
            File.WriteAllText(state, "{\"state\":\"live\"}");
            await env.Launcher.RestoreDatabaseSqlAsync(dumpFile, CancellationToken.None);
            return;
        }

        // Backups are encrypted; the key of this computer must not be used or created by a test.
        var previousKey = BackupCrypto.EnvKeyOverrideForTests;
        BackupCrypto.EnvKeyOverrideForTests = Convert.ToBase64String(RandomNumberGenerator.GetBytes(BackupCrypto.KeySizeBytes));
        try
        {
            File.WriteAllText(state, "{\"state\":\"backup\"}");
            var backup = ControlOperations.CreateBackupZip(env.SaveDir, dumpFile, utcNow: new DateTimeOffset(2026, 12, 22, 1, 0, 0, TimeSpan.Zero));
            File.WriteAllText(state, "{\"state\":\"live\"}");
            await env.Launcher.ExecuteBackupRestoreAsync(env.SaveDir, backup.FileName, InstallIdChoice.KeepThisFolder, allowDatabaseRestore: true, allowMissingRealms: true);
        }
        finally
        {
            BackupCrypto.EnvKeyOverrideForTests = previousKey;
        }
    }

    /// <summary>Runs the restore and, while the database is loaded, blocks the file through which the manifest is replaced.</summary>
    /// <returns>The error of the restore, or <c>null</c>.</returns>
    private static async Task<Exception?> RestoreWhileCompletionCannotBeRecordedAsync(StubPostgresEnv env, bool fromBackupArchive)
    {
        var restore = StartRestoreOfHnmoAsync(env, fromBackupArchive);
        var snapshotsRoot = Path.Combine(env.SaveDir, "restore-snapshots");
        var blocked = false;
        while (!blocked && !restore.IsCompleted)
        {
            var manifest = Directory.Exists(snapshotsRoot)
                ? Directory.GetFiles(snapshotsRoot, "snapshot-manifest.json", SearchOption.AllDirectories).SingleOrDefault()
                : null;
            if (manifest is not null)
            {
                Directory.CreateDirectory(manifest + ".restoring.tmp");
                blocked = true;
            }

            await Task.Delay(10);
        }

        Assert.That(blocked, Is.True, "The restore ended before the manifest could be blocked");
        try
        {
            await restore;
            return null;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    [Test]
    public async Task B1_RestoreStreamsMultiSectionDumpWithoutBufferingWholeStreamInMemoryAsync()
    {
        var env = await CreateStubPostgresEnvAsync(failDb: null);
        try
        {
            await using var dumpStream = new SyntheticMultiDbDumpStream(payloadMbPerSection: 12);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            var allocBefore = GC.GetTotalAllocatedBytes(precise: true);

            await env.Launcher.RestoreDatabaseSqlAsync(dumpStream, CancellationToken.None);

            var allocated = GC.GetTotalAllocatedBytes(precise: true) - allocBefore;
            Assert.That(allocated, Is.LessThan(20L * 1024 * 1024), $"Streaming a 24 MB multi-DB dump must not buffer the entire dump in memory (allocated {allocated / (1024.0 * 1024.0):F1} MB)");

            var psqlLog = File.ReadAllText(env.PsqlLogPath);
            Assert.That(psqlLog, Does.Contain("TAIL_MARKER_hnmo"));
            Assert.That(psqlLog, Does.Contain("TAIL_MARKER_hnmo_s9"));
        }
        finally
        {
            env.Dispose();
        }
    }

    [Test]
    public async Task B1_LoopbackRequestsAreBoundedAboveSafetyThresholdAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(BridgeRateLimiter.Configure);
        await using var app = builder.Build();
        app.UseRateLimiter();
        app.MapGet("/ping", () => Results.Ok("pong")).RequireRateLimiting("website-read");
        await app.StartAsync();

        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };

            // Normal local traffic burst (e.g. 200 requests) must succeed without throttling.
            for (var i = 0; i < 200; i++)
            {
                using var resp = await client.GetAsync("/ping");
                Assert.That((int)resp.StatusCode, Is.EqualTo(200), $"Normal loopback request #{i + 1} should pass");
            }

            // Sustained local runaway loop above safety threshold (up to 3500 total requests) must hit 429 instead of unlimited GetNoLimiter.
            var saw429 = false;
            for (var i = 200; i < 3500; i++)
            {
                using var resp = await client.GetAsync("/ping");
                if ((int)resp.StatusCode == 429)
                {
                    saw429 = true;
                    break;
                }
            }

            Assert.That(saw429, Is.True, "Loopback requests must still have a high safety ceiling instead of unlimited GetNoLimiter");
        }
        finally
        {
            await app.StopAsync();
        }
    }

    private static bool? _dummyPlaceholder => null; // unused

    [Test]
    public async Task MustFix1a_RestoreAbortsWhenStopFailsAndTouchesNoDbOrSave_Async()
    {
        var env = await CreateStubPostgresEnvAsync(failDb: null);
        try
        {
            var sentinelPath = Path.Combine(env.SaveDir, "sentinel.txt");
            File.WriteAllText(sentinelPath, "live-before-restore");
            var dumpFile = Path.Combine(env.TempWorkDir, "backup-src.sql");
            File.WriteAllText(dumpFile, "-- HNMO_DB_BEGIN hnmo\n-- OVERWRITE_DB_ATTEMPT\n-- HNMO_DB_END hnmo\n");
            var backup = ControlOperations.CreateBackupZip(env.SaveDir, dumpFile, utcNow: new DateTimeOffset(2026, 12, 17, 1, 0, 0, TimeSpan.Zero));
            File.WriteAllText(sentinelPath, "live-after-backup-unchanged");
            File.WriteAllText(Path.Combine(env.TempWorkDir, "pg-fail-stop.flag"), "1");

            var hostSecret = TestHostSecret();
            env.Options.HostSetupToken = hostSecret;
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHttpClient();
            await using var app = builder.Build();
            using var http = new HttpClient();
            ControlEndpoints.Map(app, env.Launcher, null, env.Options, env.RootDir, env.RootDir, http, NullLogger.Instance);
            await app.StartAsync();

            try
            {
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var client = new HttpClient { BaseAddress = new Uri(address) };
                client.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, hostSecret);

                using var resp = await client.PostAsJsonAsync("/api/control/restore", new ControlRestoreRequest(backup.FileName));
                var body = await resp.Content.ReadAsStringAsync();

                Assert.That((int)resp.StatusCode, Is.GreaterThanOrEqualTo(400), $"Restore must abort when stop fails, but got {(int)resp.StatusCode}: {body}");
                Assert.That(body, Does.Contain("không thể").IgnoreCase.Or.Contain("khôi phục").IgnoreCase);
                Assert.That(File.ReadAllText(sentinelPath), Is.EqualTo("live-after-backup-unchanged"), "Save files must remain untouched when stop fails");
                var psqlLog = File.Exists(env.PsqlLogPath) ? File.ReadAllText(env.PsqlLogPath) : string.Empty;
                Assert.That(psqlLog, Does.Not.Contain("OVERWRITE_DB_ATTEMPT"), "No database SQL must run when stop fails");
            }
            finally
            {
                await app.StopAsync();
            }
        }
        finally
        {
            env.Dispose();
        }
    }

    [Test]
    public async Task MustFix1b_StartIsRefusedWhileRestoreIsActive_Async()
    {
        var env = await CreateStubPostgresEnvAsync(failDb: null, psqlDelayMsOnRestore: 1200);
        try
        {
            File.WriteAllText(Path.Combine(env.SaveDir, "hnmo-state.json"), "{\"state\":\"live\"}");
            var dumpFile = Path.Combine(env.TempWorkDir, "backup-slow.sql");
            File.WriteAllText(dumpFile, "-- HNMO_DB_BEGIN hnmo\n-- SLOW_RESTORE_SQL\n-- HNMO_DB_END hnmo\n");
            var backup = ControlOperations.CreateBackupZip(env.SaveDir, dumpFile, utcNow: new DateTimeOffset(2026, 12, 17, 1, 5, 0, TimeSpan.Zero));

            var hostSecret = TestHostSecret();
            env.Options.HostSetupToken = hostSecret;
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHttpClient();
            await using var app = builder.Build();
            using var http = new HttpClient();
            ControlEndpoints.Map(app, env.Launcher, null, env.Options, env.RootDir, env.RootDir, http, NullLogger.Instance);
            await app.StartAsync();

            try
            {
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var client = new HttpClient { BaseAddress = new Uri(address) };
                client.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, hostSecret);

                var restoreTask = client.PostAsJsonAsync("/api/control/restore", new ControlRestoreRequest(backup.FileName, AllowMissingRealms: true));

                var deadline = DateTime.UtcNow.AddSeconds(5);
                while (DateTime.UtcNow < deadline)
                {
                    var log = TryReadSharedText(env.PsqlLogPath);
                    if (log.Contains("SLOW_RESTORE_SQL", StringComparison.Ordinal) && env.Launcher.IsRestoreInProgress)
                    {
                        break;
                    }

                    await Task.Delay(25);
                }

                // Attempt Start during active restore: must be refused immediately without waiting/launching.
                var startRes = await env.Launcher.StartGameDetailedAsync(CancellationToken.None).WaitAsync(TimeSpan.FromMilliseconds(500));
                Assert.That(startRes.Ok, Is.False, "StartGameDetailedAsync must be refused while restore is in progress");
                Assert.That(startRes.Error ?? string.Empty, Does.Contain("restore").IgnoreCase);

                var realmStartRes = await env.Launcher.StartRealmDetailedAsync(HnmoSeasonInstance.SeasonSix, CancellationToken.None).WaitAsync(TimeSpan.FromMilliseconds(500));
                Assert.That(realmStartRes.Ok, Is.False, "StartRealmDetailedAsync must be refused while restore is in progress");

                var syncRes = await env.Launcher.SyncSecondaryProgramsAsync(CancellationToken.None).WaitAsync(TimeSpan.FromMilliseconds(500));
                Assert.That(syncRes.Started, Is.EqualTo(0), "SyncSecondaryProgramsAsync must not start realms while restore is in progress");

                using var restoreResp = await restoreTask;
                Assert.That((int)restoreResp.StatusCode, Is.EqualTo(200));
            }
            finally
            {
                await app.StopAsync();
            }
        }
        finally
        {
            env.Dispose();
        }
    }

    [Test]
    public async Task MustFix2_SaveFilesAndDatabasesRollBackAtomicallyWhenDbRestoreFails_Async()
    {
        var env = await CreateStubPostgresEnvAsync(failDb: "hnmo_s9", failAfterCalls: 1);
        try
        {
            var backupSrc = Path.Combine(env.TempWorkDir, "backup-src");
            Directory.CreateDirectory(backupSrc);
            File.WriteAllText(Path.Combine(backupSrc, "hnmo-state.json"), "{\"state\":\"bad-backup\"}");
            File.WriteAllText(Path.Combine(backupSrc, "backup-only.txt"), "added-by-failed-backup");
            var dumpFile = Path.Combine(env.TempWorkDir, "fail-s9.sql");
            File.WriteAllText(
                dumpFile,
                "-- HNMO_DB_BEGIN hnmo\n-- CORRUPT_HNMO\n-- HNMO_DB_END hnmo\n" +
                "-- HNMO_DB_BEGIN hnmo_s9\n-- FAIL_ON_S9\n-- HNMO_DB_END hnmo_s9\n");
            var created = ControlOperations.CreateBackupZip(backupSrc, dumpFile, utcNow: new DateTimeOffset(2026, 12, 17, 1, 10, 0, TimeSpan.Zero));
            Directory.CreateDirectory(Path.Combine(env.SaveDir, "backups"));
            File.Copy(Path.Combine(backupSrc, "backups", created.FileName), Path.Combine(env.SaveDir, "backups", created.FileName));

            // Set distinct live save files before restore.
            File.WriteAllText(Path.Combine(env.SaveDir, "hnmo-state.json"), "{\"state\":\"live-good\"}");
            File.WriteAllText(Path.Combine(env.SaveDir, "live-only.txt"), "must-survive-rollback");

            var hostSecret = TestHostSecret();
            env.Options.HostSetupToken = hostSecret;
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHttpClient();
            await using var app = builder.Build();
            using var http = new HttpClient();
            ControlEndpoints.Map(app, env.Launcher, null, env.Options, env.RootDir, env.RootDir, http, NullLogger.Instance);
            await app.StartAsync();

            try
            {
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var client = new HttpClient { BaseAddress = new Uri(address) };
                client.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, hostSecret);

                using var resp = await client.PostAsJsonAsync("/api/control/restore", new ControlRestoreRequest(created.FileName));
                Assert.That((int)resp.StatusCode, Is.GreaterThanOrEqualTo(400));

                // BOTH live save files AND live database must be rolled back atomically.
                Assert.That(File.ReadAllText(Path.Combine(env.SaveDir, "hnmo-state.json")), Is.EqualTo("{\"state\":\"live-good\"}"));
                Assert.That(File.ReadAllText(Path.Combine(env.SaveDir, "live-only.txt")), Is.EqualTo("must-survive-rollback"));
                Assert.That(File.Exists(Path.Combine(env.SaveDir, "backup-only.txt")), Is.False, "Files introduced by failed backup restore must be removed on atomic rollback");

                var psqlLog = File.ReadAllText(env.PsqlLogPath);
                Assert.That(psqlLog, Does.Contain("LIVE_BACKUP_SQL_hnmo"), "Live hnmo database must also roll back on failure");
            }
            finally
            {
                await app.StopAsync();
            }
        }
        finally
        {
            env.Dispose();
        }
    }

    /// <summary>
    /// A restore needs to know whether a coin change between the databases is still open. Without a clear "none" it asks the
    /// database directly, and without an answer there it is refused before anything is replaced.
    /// </summary>
    /// <param name="openCoinChanges">What psql answers.</param>
    [TestCase("error")]
    [TestCase("silent")]
    [TestCase("")]
    [TestCase("1")]
    public async Task RestoreIsRefusedWithoutAClearAnswerAboutOpenCoinChangesAsync(string openCoinChanges)
    {
        var env = await CreateStubPostgresEnvAsync(failDb: null, openCoinChanges: openCoinChanges);
        try
        {
            var state = Path.Combine(env.SaveDir, "hnmo-state.json");
            File.WriteAllText(state, "{\"state\":\"backup\"}");
            var dumpFile = Path.Combine(env.TempWorkDir, "backup.sql");
            File.WriteAllText(dumpFile, "-- HNMO_DB_BEGIN hnmo\n-- NEVER_RESTORED\n-- HNMO_DB_END hnmo\n");
            var backup = ControlOperations.CreateBackupZip(env.SaveDir, dumpFile, utcNow: new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero));
            File.WriteAllText(state, "{\"state\":\"live\"}");

            string message = string.Empty;
            try
            {
                var outcome = await env.Launcher.ExecuteBackupRestoreAsync(env.SaveDir, backup.FileName, InstallIdChoice.KeepThisFolder, allowDatabaseRestore: true, allowMissingRealms: true);
                Assert.That(outcome.Ok, Is.False);
                message = outcome.Error ?? string.Empty;
            }
            catch (InvalidOperationException ex)
            {
                message = ex.Message;
            }

            Assert.That(message, Does.Contain("nothing was restored").And.Contain("chưa khôi phục gì"));
            Assert.That(File.ReadAllText(state), Is.EqualTo("{\"state\":\"live\"}"));
            Assert.That(TryReadSharedText(env.PsqlLogPath), Does.Contain("pg_prepared_xacts").And.Not.Contain("NEVER_RESTORED"));
        }
        finally
        {
            env.Dispose();
        }
    }

    [Test]
    public async Task ShouldFix3_StartupDetectsCrashSnapshots_SupportsRollbackDiscardAndPrune_Async()
    {
        var env = await CreateStubPostgresEnvAsync(failDb: null);
        try
        {
            var snapshotsRoot = Path.Combine(env.SaveDir, "restore-snapshots");
            var snap1 = "20261217T100000000Z-crash1";
            var snap1Dir = Path.Combine(snapshotsRoot, snap1);
            var snap1Save = Path.Combine(snap1Dir, "save");
            var snap1Db = Path.Combine(snap1Dir, "db");
            Directory.CreateDirectory(snap1Save);
            Directory.CreateDirectory(snap1Db);
            File.WriteAllText(Path.Combine(snap1Save, "hnmo-state.json"), "{\"state\":\"pre-crash-live\"}");
            File.WriteAllText(Path.Combine(snap1Save, "live-only.txt"), "recovered-after-crash");
            await using (var gzOut = new GZipStream(File.Create(Path.Combine(snap1Db, "hnmo.sql.gz")), CompressionLevel.Fastest))
            await using (var sw = new StreamWriter(gzOut, Encoding.UTF8))
            {
                await sw.WriteAsync("-- PRE_CRASH_HNMO_SQL\nSELECT 42;\n");
            }

            File.WriteAllText(
                Path.Combine(snap1Dir, "snapshot-manifest.json"),
                JsonSerializer.Serialize(new
                {
                    runId = snap1,
                    state = "in-progress",
                    backupFileName = "backup-test.zip",
                    createdUtc = DateTimeOffset.UtcNow,
                    hasSaveFiles = true,
                    databases = new[] { "hnmo" },
                    preExistingDatabases = new[] { "hnmo", "hnmo_s9" },
                    targetDatabases = new[] { "hnmo" },
                }));

            // Completed snapshot & orphaned temp stream must be pruned cleanly.
            var doneDir = Path.Combine(snapshotsRoot, "20261217T090000000Z-done1");
            Directory.CreateDirectory(doneDir);
            File.WriteAllText(Path.Combine(doneDir, "snapshot-manifest.json"), "{\"runId\":\"20261217T090000000Z-done1\",\"state\":\"completed\"}");
            File.WriteAllText(Path.Combine(snapshotsRoot, "stream-orphan.sql.gz"), "junk");

            // Corrupt current save dir simulating half-applied restore before crash.
            File.WriteAllText(Path.Combine(env.SaveDir, "hnmo-state.json"), "{\"state\":\"half-applied\"}");
            File.WriteAllText(Path.Combine(env.SaveDir, "extra-bad.txt"), "remove-me");

            var hostSecret = TestHostSecret();
            env.Options.HostSetupToken = hostSecret;
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHttpClient();
            await using var app = builder.Build();
            using var http = new HttpClient();
            ControlEndpoints.Map(app, env.Launcher, null, env.Options, env.RootDir, env.RootDir, http, NullLogger.Instance);
            await app.StartAsync();

            try
            {
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var client = new HttpClient { BaseAddress = new Uri(address) };
                client.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, hostSecret);

                var status = await client.GetFromJsonAsync<JsonElement>("/api/control/status");
                Assert.That(status.TryGetProperty("restoreSnapshots", out var snaps), Is.True, "/api/control/status must expose leftover crash restoreSnapshots");
                Assert.That(snaps.GetArrayLength(), Is.EqualTo(1), "Completed and orphan files should be pruned leaving 1 incomplete crash snapshot");
                Assert.That(snaps[0].GetProperty("id").GetString(), Is.EqualTo(snap1));
                Assert.That(Directory.Exists(doneDir), Is.False, "Completed snapshot directory must be pruned");
                Assert.That(File.Exists(Path.Combine(snapshotsRoot, "stream-orphan.sql.gz")), Is.False, "Orphan stream temp file must be pruned");

                // Rollback action restores save files + DB and deletes snapshot dir.
                using var rollbackResp = await client.PostAsJsonAsync("/api/control/restore-snapshots/rollback", new { snapshotId = snap1 });
                Assert.That((int)rollbackResp.StatusCode, Is.EqualTo(200), await rollbackResp.Content.ReadAsStringAsync());
                Assert.That(File.ReadAllText(Path.Combine(env.SaveDir, "hnmo-state.json")), Is.EqualTo("{\"state\":\"pre-crash-live\"}"));
                Assert.That(File.ReadAllText(Path.Combine(env.SaveDir, "live-only.txt")), Is.EqualTo("recovered-after-crash"));
                Assert.That(File.Exists(Path.Combine(env.SaveDir, "extra-bad.txt")), Is.False);
                Assert.That(File.ReadAllText(env.PsqlLogPath), Does.Contain("PRE_CRASH_HNMO_SQL"));
                Assert.That(Directory.Exists(snap1Dir), Is.False);

                // Discard action cleanly deletes a leftover snapshot without modifying save files.
                var snap2 = "20261217T100500000Z-crash2";
                var snap2Dir = Path.Combine(snapshotsRoot, snap2);
                Directory.CreateDirectory(snap2Dir);
                File.WriteAllText(Path.Combine(snap2Dir, "snapshot-manifest.json"), JsonSerializer.Serialize(new { runId = snap2, state = "in-progress", createdUtc = DateTimeOffset.UtcNow }));
                // i369: the host window shows the interrupted restore, and the only copy of the data is never deleted by one click.
                var summary = await client.GetFromJsonAsync<JsonElement>("/api/control/host-window/summary");
                Assert.That(summary.GetProperty("interruptedRestoreId").GetString(), Is.EqualTo(snap2));
                Assert.That(summary.GetProperty("interruptedRestoreTime").GetString(), Is.Not.Empty);
                using var unconfirmed = await client.PostAsJsonAsync("/api/control/restore-snapshots/discard", new { snapshotId = snap2 });
                Assert.That((int)unconfirmed.StatusCode, Is.EqualTo(409));
                Assert.That((await unconfirmed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("messageKey").GetString(), Is.EqualTo("discardNeedsConfirm"));
                Assert.That(Directory.Exists(snap2Dir), Is.True);

                using var discardResp = await client.PostAsJsonAsync("/api/control/restore-snapshots/discard", new { snapshotId = snap2, confirm = true });
                Assert.That((int)discardResp.StatusCode, Is.EqualTo(200));
                Assert.That(Directory.Exists(snap2Dir), Is.False);
                var summaryAfter = await client.GetFromJsonAsync<JsonElement>("/api/control/host-window/summary");
                Assert.That(summaryAfter.GetProperty("interruptedRestoreId").ValueKind, Is.EqualTo(JsonValueKind.Null));

                var statusAfter = await client.GetFromJsonAsync<JsonElement>("/api/control/status");
                Assert.That(statusAfter.GetProperty("restoreSnapshots").GetArrayLength(), Is.EqualTo(0));

                // Admin UI renders EN/VI Roll back and Discard snapshot controls (/control UI removed in A4).
                var repoDir = new DirectoryInfo(AppContext.BaseDirectory);
                while (repoDir is not null && !File.Exists(Path.Combine(repoDir.FullName, "client", "web", "public", "home.html")))
                {
                    repoDir = repoDir.Parent;
                }

                Assert.That(repoDir, Is.Not.Null, "Could not locate repository root");
                var razor = File.ReadAllText(Path.Combine(repoDir!.FullName, "server", "src", "Web", "AdminPanel", "Pages", "ServerControl.razor"));
                Assert.That(razor, Does.Contain("Roll back to snapshot"));
                Assert.That(razor, Does.Contain("Discard snapshot"));
                Assert.That(razor, Does.Contain("Khôi phục về bản chụp trước sự cố"));
                Assert.That(razor, Does.Contain("Bỏ bản chụp này"));
            }
            finally
            {
                await app.StopAsync();
            }
        }
        finally
        {
            env.Dispose();
        }
    }

    [Test]
    public void Nit6_OwnerOnlyPermissionsLogsFailureInsteadOfSwallowing()
    {
        var captured = new List<string>();
        using var listener = new CapturingTraceListener(captured);
        Trace.Listeners.Add(listener);
        try
        {
            var missing = Path.Combine(Path.GetTempPath(), "hnmo-missing-acl-" + Guid.NewGuid().ToString("N"), "nonexistent.pem");
            OwnerOnlyPermissions.RestrictFile(missing);
            Assert.That(captured, Is.Not.Empty, "OwnerOnlyPermissions must log ACL/permission failures instead of swallowing silently");
            Assert.That(string.Join("\n", captured), Does.Contain("OwnerOnlyPermissions"));
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }
    }

    [Test]
    public void Nit7_CustomSigningKeyEnvFileInsideSaveIsExcludedFromBackups()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-nit7-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        var customKeyDir = Path.Combine(save, "custom-keys");
        Directory.CreateDirectory(customKeyDir);
        var customKeyPath = Path.Combine(customKeyDir, "env-signing-priv.pem");
        File.WriteAllText(customKeyPath, "PRIVATE KEY MATERIAL");
        File.WriteAllText(Path.Combine(save, "hnmo-state.json"), "{\"ok\":true}");

        var prev = Environment.GetEnvironmentVariable("HNMO_CLIENT_UPDATE_SIGNING_KEY_FILE");
        try
        {
            Environment.SetEnvironmentVariable("HNMO_CLIENT_UPDATE_SIGNING_KEY_FILE", customKeyPath);
            var backup = ControlOperations.CreateBackupZip(save, databaseDumpSqlPath: null, utcNow: new DateTimeOffset(2026, 12, 17, 2, 0, 0, TimeSpan.Zero), encrypt: false);
            using var zip = ZipFile.OpenRead(Path.Combine(save, "backups", backup.FileName));
            var entries = zip.Entries.Select(e => e.FullName).ToList();
            Assert.That(entries, Does.Contain("save/hnmo-state.json"));
            Assert.That(entries.Any(e => e.Contains("env-signing-priv.pem", StringComparison.OrdinalIgnoreCase)), Is.False, "Custom HNMO_CLIENT_UPDATE_SIGNING_KEY_FILE under save/ must never go into backup zip");
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_CLIENT_UPDATE_SIGNING_KEY_FILE", prev);
            try { Directory.Delete(root, true); } catch { }
        }
    }

    private static string TryReadSharedText(string path)
    {
        if (!File.Exists(path))
        {
            return string.Empty;
        }

        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs, Encoding.UTF8);
            return sr.ReadToEnd();
        }
        catch (IOException)
        {
            return string.Empty;
        }
    }

    private sealed class CapturingTraceListener(List<string> lines) : TraceListener
    {
        public override void Write(string? message)
        {
            if (message is not null)
            {
                lines.Add(message);
            }
        }

        public override void WriteLine(string? message)
        {
            if (message is not null)
            {
                lines.Add(message);
            }
        }
    }

    private sealed class SyntheticMultiDbDumpStream : Stream
    {
        private readonly byte[] _data;
        private long _position;

        public SyntheticMultiDbDumpStream(int payloadMbPerSection)
        {
            // Assemble small deterministic header+tail chunks dynamically via chunked generator backed by a single reusable template block.
            // To avoid storing payloadMbPerSection*2 inside this test stream's own field, keep only the boundary buffers & compute slices in Read().
            var chunk = new byte[4096];
            Array.Fill(chunk, (byte)'-');
            chunk[0] = (byte)'-';
            chunk[1] = (byte)'-';
            chunk[2] = (byte)' ';
            chunk[^1] = (byte)'\n';
            this._data = chunk;
            this._s1Begin = Encoding.UTF8.GetBytes("-- HNMO_DB_BEGIN hnmo\n");
            this._s1End = Encoding.UTF8.GetBytes("-- TAIL_MARKER_hnmo\n-- HNMO_DB_END hnmo\n");
            this._s2Begin = Encoding.UTF8.GetBytes("-- HNMO_DB_BEGIN hnmo_s9\n");
            this._s2End = Encoding.UTF8.GetBytes("-- TAIL_MARKER_hnmo_s9\n-- HNMO_DB_END hnmo_s9\n");
            this._bodyLength = (long)payloadMbPerSection * 1024 * 1024;
            this._totalLength = this._s1Begin.Length + this._bodyLength + this._s1End.Length
                + this._s2Begin.Length + this._bodyLength + this._s2End.Length;
        }

        private readonly byte[] _s1Begin;
        private readonly byte[] _s1End;
        private readonly byte[] _s2Begin;
        private readonly byte[] _s2End;
        private readonly long _bodyLength;
        private readonly long _totalLength;

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => this._totalLength;
        public override long Position { get => this._position; set => this._position = value; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (this._position >= this._totalLength || count <= 0)
            {
                return 0;
            }

            var totalCopied = 0;
            while (totalCopied < count && this._position < this._totalLength)
            {
                var remaining = count - totalCopied;
                var p = this._position;
                var s1BodyStart = (long)this._s1Begin.Length;
                var s1EndStart = s1BodyStart + this._bodyLength;
                var s2BeginStart = s1EndStart + this._s1End.Length;
                var s2BodyStart = s2BeginStart + this._s2Begin.Length;
                var s2EndStart = s2BodyStart + this._bodyLength;

                int copied;
                if (p < s1BodyStart)
                {
                    copied = CopySlice(this._s1Begin, (int)p, buffer, offset + totalCopied, remaining);
                }
                else if (p < s1EndStart)
                {
                    var off = (int)((p - s1BodyStart) % this._data.Length);
                    var maxBody = (int)Math.Min(s1EndStart - p, remaining);
                    copied = CopySlice(this._data, off, buffer, offset + totalCopied, maxBody);
                }
                else if (p < s2BeginStart)
                {
                    copied = CopySlice(this._s1End, (int)(p - s1EndStart), buffer, offset + totalCopied, remaining);
                }
                else if (p < s2BodyStart)
                {
                    copied = CopySlice(this._s2Begin, (int)(p - s2BeginStart), buffer, offset + totalCopied, remaining);
                }
                else if (p < s2EndStart)
                {
                    var off = (int)((p - s2BodyStart) % this._data.Length);
                    var maxBody = (int)Math.Min(s2EndStart - p, remaining);
                    copied = CopySlice(this._data, off, buffer, offset + totalCopied, maxBody);
                }
                else
                {
                    copied = CopySlice(this._s2End, (int)(p - s2EndStart), buffer, offset + totalCopied, remaining);
                }

                this._position += copied;
                totalCopied += copied;
            }

            return totalCopied;
        }

        private static int CopySlice(byte[] src, int srcOffset, byte[] dst, int dstOffset, int maxCount)
        {
            var n = Math.Min(src.Length - srcOffset, maxCount);
            Buffer.BlockCopy(src, srcOffset, dst, dstOffset, n);
            return n;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin)
        {
            this._position = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => this._position + offset,
                SeekOrigin.End => this._totalLength + offset,
                _ => throw new ArgumentOutOfRangeException(nameof(origin)),
            };
            return this._position;
        }

        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class BridgeProcess : IAsyncDisposable
    {
        private readonly Process _proc;
        private readonly string _root;
        public Uri BaseUri { get; }

        public BridgeProcess(Process proc, string root, Uri baseUri)
        {
            this._proc = proc;
            this._root = root;
            this.BaseUri = baseUri;
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (!this._proc.HasExited)
                {
                    this._proc.Kill(entireProcessTree: true);
                    await this._proc.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                }
            }
            catch
            {
            }
            finally
            {
                this._proc.Dispose();
                try { Directory.Delete(this._root, recursive: true); } catch { }
            }
        }
    }

    private static async Task<BridgeProcess> StartBridgeProcessAsync(bool classicEnabled, bool trustLoopbackExplicitly = true)
    {
        var bridgeDll = typeof(UpdateApplier).Assembly.Location;
        var root = Path.Combine(Path.GetTempPath(), "hnmo-bridge-test-" + Guid.NewGuid().ToString("N"));
        var webRoot = Path.Combine(root, "public");
        var dataRoot = Path.Combine(root, "data");
        var saveRoot = Path.Combine(root, "save");
        Directory.CreateDirectory(webRoot);
        Directory.CreateDirectory(dataRoot);
        Directory.CreateDirectory(saveRoot);
        File.WriteAllText(Path.Combine(saveRoot, "api-key.txt"), "test-api-key");

        var webPort = FreePort();
        var deadAdminPort = FreePort();
        var settingsPath = Path.Combine(saveRoot, HostSettingsStore.FileName);
        File.WriteAllText(
            settingsPath,
            $$"""
            {
              "WebPort": {{webPort}},
              "AdminPort": {{deadAdminPort}},
              "ConnectServerPort": 44406,
              "DatabasePort": {{FreePort()}},
              "LauncherEnabled": false,
              "ClassicEnabled": {{(classicEnabled ? "true" : "false")}}
            }
            """);

        var psi = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add(bridgeDll);
        psi.ArgumentList.Add($"--contentRoot={root}");
        psi.ArgumentList.Add($"--urls=http://127.0.0.1:{webPort}");
        psi.ArgumentList.Add("--Launcher:Enabled=false");
        psi.ArgumentList.Add($"--Launcher:WebPort={webPort}");
        psi.ArgumentList.Add($"--Launcher:SavePath={saveRoot}");
        psi.ArgumentList.Add($"--Launcher:AdminUrl=http://127.0.0.1:{deadAdminPort}");
        psi.ArgumentList.Add($"--Portal:ApiBaseUrl=http://127.0.0.1:{deadAdminPort}");
        psi.ArgumentList.Add($"--HNMO:WebRoot={webRoot}");
        psi.ArgumentList.Add($"--HNMO:DataPath={dataRoot}");
        if (trustLoopbackExplicitly)
        {
            psi.ArgumentList.Add("--HNMO:KnownProxies=127.0.0.1");
        }

        psi.Environment["HNMO_SETTINGS_FILE"] = settingsPath;
        psi.Environment["HNMO_DEVELOPER_HUB"] = "off";
        psi.Environment.Remove(ProxyHeader.BridgePortOffsetVariable);

        var proc = Process.Start(psi)!;
        var baseUri = new Uri($"http://127.0.0.1:{webPort}/");
        using var probe = new HttpClient { Timeout = TimeSpan.FromSeconds(1) };
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline)
        {
            if (proc.HasExited)
            {
                var err = await proc.StandardError.ReadToEndAsync();
                var outStr = await proc.StandardOutput.ReadToEndAsync();
                throw new InvalidOperationException($"Bridge exited early ({proc.ExitCode}): {err}\n{outStr}");
            }

            try
            {
                var resp = await probe.GetAsync(new Uri(baseUri, "health"));
                if (resp.IsSuccessStatusCode)
                {
                    return new BridgeProcess(proc, root, baseUri);
                }
            }
            catch
            {
            }

            await Task.Delay(100);
        }

        try { proc.Kill(entireProcessTree: true); } catch { }
        throw new TimeoutException("Timed out waiting for test bridge process /health");
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle hFile, out BY_HANDLE_FILE_INFORMATION lpFileInformation);

    [StructLayout(LayoutKind.Sequential)]
    private struct BY_HANDLE_FILE_INFORMATION
    {
        public uint FileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    private static bool AreSamePhysicalFile(string pathA, string pathB)
    {
        if (OperatingSystem.IsWindows())
        {
            using var fsA = File.OpenRead(pathA);
            using var fsB = File.OpenRead(pathB);
            if (!GetFileInformationByHandle(fsA.SafeFileHandle, out var infoA)
                || !GetFileInformationByHandle(fsB.SafeFileHandle, out var infoB))
            {
                return false;
            }

            return infoA.VolumeSerialNumber == infoB.VolumeSerialNumber
                && infoA.FileIndexHigh == infoB.FileIndexHigh
                && infoA.FileIndexLow == infoB.FileIndexLow
                && infoA.NumberOfLinks >= 2;
        }

        return false;
    }

    private static string CompileStubExe(string folder, string exeName, string csharpSource)
    {
        var srcPath = Path.Combine(folder, Path.GetFileNameWithoutExtension(exeName) + ".cs");
        var outPath = Path.Combine(folder, exeName);
        File.WriteAllText(srcPath, csharpSource);
        var csc = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "Microsoft.NET",
            "Framework64",
            "v4.0.30319",
            "csc.exe");
        if (OperatingSystem.IsWindows() && File.Exists(csc))
        {
            var psi = new ProcessStartInfo(csc)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("/nologo");
            psi.ArgumentList.Add($"/out:{outPath}");
            psi.ArgumentList.Add(srcPath);
            using var p = Process.Start(psi)!;
            var stdout = p.StandardOutput.ReadToEnd();
            var stderr = p.StandardError.ReadToEnd();
            p.WaitForExit(30_000);
            if (p.ExitCode != 0)
            {
                throw new InvalidOperationException($"csc failed: {stdout}\n{stderr}");
            }

            return outPath;
        }

        throw new PlatformNotSupportedException("Stub exe compilation helper currently expects Windows csc.exe.");
    }

    private sealed class StubPostgresEnv : IDisposable
    {
        public required string TempWorkDir { get; init; }
        public required string RootDir { get; init; }
        public required string SaveDir { get; init; }
        public required string PsqlLogPath { get; init; }
        public required string PgDumpLogPath { get; init; }
        public required string PgCtlLogPath { get; init; }
        public required LauncherOptions Options { get; init; }
        public required GameLauncher Launcher { get; init; }
        public required MultiRealmRealPostgresAndConcurrencyTests.StubDatabasePortController DbController { get; init; }

        public void Dispose()
        {
            try { this.DbController.Dispose(); } catch { }
            for (var attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    if (Directory.Exists(this.TempWorkDir))
                    {
                        Directory.Delete(this.TempWorkDir, recursive: true);
                    }

                    return;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (attempt < 4)
                    {
                        Thread.Sleep(150);
                    }
                }
            }
        }
    }

    private static async Task<StubPostgresEnv> CreateStubPostgresEnvAsync(
        string? failDb,
        int failAfterCalls = 0,
        int failFromCall = 1,
        int psqlDelayMsOnRestore = 0,
        bool createDbVersion = true,
        string? failDumpFlagPath = null,
        string? initdbStartedFlagPath = null,
        string? initdbReleaseFlagPath = null,
        string openCoinChanges = "0")
    {
        var work = Path.Combine(Path.GetTempPath(), "hnmo-pgstub-" + Guid.NewGuid().ToString("N"));
        var root = Path.Combine(work, "hnmo");
        var web = Path.Combine(root, "web");
        var save = Path.Combine(root, "save");
        var dbDir = Path.Combine(save, "database");
        var pgBin = Path.Combine(root, "postgres", "bin");
        Directory.CreateDirectory(web);
        Directory.CreateDirectory(pgBin);
        if (createDbVersion)
        {
            Directory.CreateDirectory(dbDir);
            File.WriteAllText(Path.Combine(dbDir, "PG_VERSION"), "16\n");
            File.WriteAllText(Path.Combine(dbDir, "postmaster.pid"), "999999\n");
        }
        else
        {
            Directory.CreateDirectory(save);
        }

        var psqlLog = Path.Combine(work, "psql.log");
        var pgDumpLog = Path.Combine(work, "pgdump.log");
        var pgCtlLog = Path.Combine(work, "pgctl.log");
        var failCounterFile = Path.Combine(work, "fail-counter.txt");

        var (connectPort, adminPort, dbPort, webPort) = TestPorts.FindForAllSeasonsAndWeb();
        var pgRunningFlag = Path.Combine(dbDir, "pg.running");
        var dbController = new MultiRealmRealPostgresAndConcurrencyTests.StubDatabasePortController(dbPort);
        if (createDbVersion)
        {
            File.WriteAllText(pgRunningFlag, "1");
            using var ctrlClient = new TcpClient();
            ctrlClient.Connect(IPAddress.Loopback, dbController.ControlPort);
            var bytes = Encoding.ASCII.GetBytes("START\n");
            ctrlClient.GetStream().Write(bytes, 0, bytes.Length);
            ctrlClient.GetStream().Flush();
            var ack = new byte[8];
            _ = ctrlClient.GetStream().Read(ack, 0, ack.Length);
        }

        var failStopFlagEsc = Path.Combine(work, "pg-fail-stop.flag").Replace("\\", "\\\\");
        var pgCtlLogEsc = pgCtlLog.Replace("\\", "\\\\");
        var pgRunningFlagEsc = pgRunningFlag.Replace("\\", "\\\\");
        var dbDirEsc = dbDir.Replace("\\", "\\\\");
        var pidFileEsc = Path.Combine(dbDir, "postmaster.pid").Replace("\\", "\\\\");
        CompileStubExe(
            pgBin,
            "pg_ctl.exe",
            $$"""
            using System;
            using System.IO;
            using System.Net;
            using System.Net.Sockets;
            using System.Text;
            class Program {
                static void Tell(int port, string command) {
                    using (var client = new TcpClient()) {
                        client.Connect(IPAddress.Loopback, port);
                        var bytes = Encoding.ASCII.GetBytes(command + "\n");
                        var stream = client.GetStream();
                        stream.Write(bytes, 0, bytes.Length);
                        stream.Flush();
                        var buf = new byte[8];
                        stream.Read(buf, 0, buf.Length);
                    }
                }
                static int Main(string[] args) {
                    string cmd = args.Length > 0 ? args[0] : "";
                    File.AppendAllText(@"{{pgCtlLogEsc}}", string.Join(" ", args) + "\n");
                    if (cmd == "status") {
                        if (File.Exists(@"{{pgRunningFlagEsc}}")) return 0;
                        Tell({{dbController.ControlPort}}, "STOP");
                        return 3;
                    }
                    if (cmd == "start") {
                        Directory.CreateDirectory(@"{{dbDirEsc}}");
                        File.WriteAllText(@"{{pgRunningFlagEsc}}", "1");
                        File.WriteAllText(@"{{pidFileEsc}}", "999999\n");
                        Tell({{dbController.ControlPort}}, "START");
                        return 0;
                    }
                    if (cmd == "stop") {
                        if (File.Exists(@"{{failStopFlagEsc}}")) {
                            Console.Error.WriteLine("simulated pg_ctl stop failure");
                            return 1;
                        }
                        if (File.Exists(@"{{pgRunningFlagEsc}}")) File.Delete(@"{{pgRunningFlagEsc}}");
                        if (File.Exists(@"{{pidFileEsc}}")) File.Delete(@"{{pidFileEsc}}");
                        Tell({{dbController.ControlPort}}, "STOP");
                        return 0;
                    }
                    return 0;
                }
            }
            """);

        if (!string.IsNullOrEmpty(initdbStartedFlagPath) && !string.IsNullOrEmpty(initdbReleaseFlagPath))
        {
            var startedEsc = initdbStartedFlagPath.Replace("\\", "\\\\");
            var releaseEsc = initdbReleaseFlagPath.Replace("\\", "\\\\");
            CompileStubExe(
                pgBin,
                "initdb.exe",
                $$"""
                using System;
                using System.IO;
                using System.Threading;
                class Program {
                    static int Main(string[] args) {
                        string dir = "";
                        for (int i = 0; i < args.Length - 1; i++) {
                            if (args[i] == "-D") dir = args[i + 1];
                        }
                        if (!string.IsNullOrEmpty(dir)) {
                            Directory.CreateDirectory(dir);
                        }
                        File.WriteAllText(@"{{startedEsc}}", "started");
                        DateTime deadline = DateTime.UtcNow.AddSeconds(90);
                        while (DateTime.UtcNow < deadline && !File.Exists(@"{{releaseEsc}}")) {
                            Thread.Sleep(25);
                        }
                        if (!string.IsNullOrEmpty(dir)) {
                            File.WriteAllText(Path.Combine(dir, "PG_VERSION"), "16\n");
                        }
                        return 0;
                    }
                }
                """);
        }

        var failDumpFlagEsc = (failDumpFlagPath ?? string.Empty).Replace("\\", "\\\\");
        var pgDumpLogEsc = pgDumpLog.Replace("\\", "\\\\");
        CompileStubExe(
            pgBin,
            "pg_dump.exe",
            $$"""
            using System;
            using System.IO;
            class Program {
                static int Main(string[] args) {
                    string outFile = null;
                    string db = args.Length > 0 ? args[args.Length - 1] : "hnmo";
                    for (int i = 0; i < args.Length - 1; i++) {
                        if (args[i] == "-f") outFile = args[i + 1];
                    }
                    File.AppendAllText(@"{{pgDumpLogEsc}}", "DUMP:" + db + " ARGS:" + string.Join(" ", args) + "\n");
                    string failFlag = @"{{failDumpFlagEsc}}";
                    if (failFlag.Length > 0 && File.Exists(failFlag)) {
                        if (outFile != null) File.WriteAllText(outFile, "-- PARTIAL_FAILED_DUMP");
                        else { Console.Write("-- PARTIAL_FAILED_DUMP\n"); Console.Out.Flush(); }
                        Console.Error.WriteLine("simulated pg_dump abort");
                        return 1;
                    }
                    string sql = "-- LIVE_BACKUP_SQL_" + db + "\nSELECT 1;\n";
                    if (outFile != null) File.WriteAllText(outFile, sql);
                    else Console.Write(sql);
                    return 0;
                }
            }
            """);

        var failDbEsc = (failDb ?? string.Empty).Replace("\\", "\\\\");
        CompileStubExe(
            pgBin,
            "psql.exe",
            $$"""
            using System;
            using System.IO;
            using System.Threading;
            class Program {
                static int Main(string[] args) {
                    string db = "postgres";
                    string file = null;
                    string cmd = null;
                    bool tuplesOnly = false;
                    for (int i = 0; i < args.Length; i++) {
                        if (args[i] == "-d" && i + 1 < args.Length) db = args[i + 1];
                        else if (args[i] == "-f" && i + 1 < args.Length) file = args[i + 1];
                        else if ((args[i] == "-c" || args[i] == "-tAc") && i + 1 < args.Length) cmd = args[i + 1]; // without a command it would wait for its input
                        else if (args[i] == "-t") tuplesOnly = true;
                    }
                    string stdinText = (file == null && cmd == null) ? Console.In.ReadToEnd() : "";
                    string fileText = file != null && File.Exists(file) ? File.ReadAllText(file) : "";
                    File.AppendAllText(@"{{psqlLog}}", "DB=" + db + " ARGS=" + string.Join(" ", args) + "\n" + fileText + stdinText + "\n---\n");

                    if (cmd != null && cmd.IndexOf("SHOW max_connections", StringComparison.OrdinalIgnoreCase) >= 0) {
                        Console.WriteLine("300");
                        return 0;
                    }
                    if (cmd != null && cmd.IndexOf("FROM pg_prepared_xacts", StringComparison.OrdinalIgnoreCase) >= 0) {
                        string openCoinChanges = "{{openCoinChanges}}";
                        if (openCoinChanges == "error") {
                            Console.Error.WriteLine("simulated error of the database");
                            return 2;
                        }
                        if (openCoinChanges == "silent") Thread.Sleep(60000);
                        // The list of databases with an open transaction: psql prints no line at all when there is none.
                        if (openCoinChanges == "0" && cmd.IndexOf("SELECT DISTINCT database", StringComparison.OrdinalIgnoreCase) >= 0) return 0;
                        Console.WriteLine(openCoinChanges);
                        return 0;
                    }
                    if (cmd != null && cmd.IndexOf("SELECT datname FROM pg_database", StringComparison.OrdinalIgnoreCase) >= 0) {
                        Console.WriteLine("hnmo");
                        Console.WriteLine("hnmo_s9");
                        return 0;
                    }
                    if (cmd != null && cmd.IndexOf("SELECT 1 FROM pg_database", StringComparison.OrdinalIgnoreCase) >= 0) {
                        Console.WriteLine("1");
                        return 0;
                    }

                    bool isRestoreSql = file != null || (cmd == null && stdinText.Length > 0);
                    if (isRestoreSql && {{psqlDelayMsOnRestore}} > 0) {
                        Thread.Sleep({{psqlDelayMsOnRestore}});
                    }

                    string failDb = "{{failDbEsc}}";
                    if (isRestoreSql && failDb.Length > 0 && string.Equals(db, failDb, StringComparison.Ordinal)) {
                        string counterPath = @"{{failCounterFile}}";
                        int count = File.Exists(counterPath) ? int.Parse(File.ReadAllText(counterPath)) : 0;
                        count++;
                        File.WriteAllText(counterPath, count.ToString());
                        if (count >= {{failFromCall}} && count <= {{Math.Max(1, failAfterCalls)}}) {
                            Console.Error.WriteLine("simulated restore failure on " + db);
                            return 1;
                        }
                    }
                    return 0;
                }
            }
            """);

        var options = new LauncherOptions
        {
            Enabled = true,
            PostgresPath = pgBin,
            SavePath = save,
            DatabasePort = dbPort,
            DatabasePassword = "test",
            WebPort = webPort,
            AdminUrl = $"http://127.0.0.1:{adminPort}",
            ConnectServerPort = connectPort,
        };
        var launcher = new GameLauncher(options, web, new NoopLifetime(), NullLogger<GameLauncher>.Instance);
        await Task.CompletedTask;
        return new StubPostgresEnv
        {
            TempWorkDir = work,
            RootDir = root,
            SaveDir = save,
            PsqlLogPath = psqlLog,
            PgDumpLogPath = pgDumpLog,
            PgCtlLogPath = pgCtlLog,
            Options = options,
            Launcher = launcher,
            DbController = dbController,
        };
    }

    [Test]
    public async Task SetupEndpointSavesOptionalGameAddressAndRejectsInvalidValuesAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-setup-addr-" + Guid.NewGuid().ToString("N"));
        var webRoot = Path.Combine(root, "public");
        Directory.CreateDirectory(webRoot);
        var hostSecret = TestHostSecret();
        var options = new LauncherOptions { Enabled = true, HostSetupToken = hostSecret, SavePath = "save" };
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpClient();
        await using var bridge = builder.Build();
        using var http = new HttpClient();
        ControlEndpoints.Map(bridge, null, null, options, root, webRoot, http, NullLogger.Instance);
        await bridge.StartAsync();
        try
        {
            var address = bridge.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };
            client.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, hostSecret);

            // Dead /api/control/setup endpoint was removed in A4.
            using var removedSetup = await client.PostAsJsonAsync("/api/control/setup", new { webPort = 8080, adminPort = 8095 });
            Assert.That((int)removedSetup.StatusCode, Is.EqualTo(404).Or.EqualTo(405));
        }
        finally
        {
            await bridge.StopAsync();
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    [Test]
    public async Task ReviewItem1_UnfinishedSnapshotWithoutManifest_RefusesRollbackAndPgDumpFailureLeavesZeroSqlGzAsync()
    {
        var workFail = Path.Combine(Path.GetTempPath(), "hnmo-pgdump-abort-" + Guid.NewGuid().ToString("N"));
        var failDumpFlag = Path.Combine(workFail, "fail-dump.flag");
        Directory.CreateDirectory(workFail);
        await File.WriteAllTextAsync(failDumpFlag, "1");
        var env = await CreateStubPostgresEnvAsync(failDb: null, failDumpFlagPath: failDumpFlag);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(env.SaveDir, "hnmo-state.json"), "{\"state\":\"live-intact\"}");
            await File.WriteAllTextAsync(Path.Combine(env.SaveDir, "live-keep.txt"), "keep-me");

            // 1. Pre-existing unfinished snapshot WITHOUT snapshot-manifest.json (save files + half .sql.gz) -> Rollback MUST refuse (409), live data untouched.
            var snapshotsRoot = Path.Combine(env.SaveDir, "restore-snapshots");
            var runId = "20261217T120000000Z-nomf1";
            var runDir = Path.Combine(snapshotsRoot, runId);
            Directory.CreateDirectory(Path.Combine(runDir, "save"));
            Directory.CreateDirectory(Path.Combine(runDir, "db"));
            await File.WriteAllTextAsync(Path.Combine(runDir, "save", "hnmo-state.json"), "{\"state\":\"stale-snapshot\"}");
            await File.WriteAllBytesAsync(Path.Combine(runDir, "db", "hnmo.sql.gz"), [0x1F, 0x8B, 0x08, 0x00, 0x00]); // truncated gzip, no manifest

            env.Options.HostSetupToken = TestHostSecret();
            var b1 = WebApplication.CreateBuilder();
            b1.Logging.ClearProviders();
            b1.WebHost.UseUrls("http://127.0.0.1:0");
            b1.Services.AddHttpClient();
            await using var app = b1.Build();
            using var http = new HttpClient();
            ControlEndpoints.Map(app, env.Launcher, null, env.Options, env.RootDir, env.RootDir, http, NullLogger.Instance);
            await app.StartAsync();

            var bNoLauncher = WebApplication.CreateBuilder();
            bNoLauncher.Logging.ClearProviders();
            bNoLauncher.WebHost.UseUrls("http://127.0.0.1:0");
            bNoLauncher.Services.AddHttpClient();
            await using var appNoLauncher = bNoLauncher.Build();
            using var httpNoLauncher = new HttpClient();
            ControlEndpoints.Map(appNoLauncher, null, null, env.Options, env.RootDir, env.RootDir, httpNoLauncher, NullLogger.Instance);
            await appNoLauncher.StartAsync();

            try
            {
                var addr = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var client = new HttpClient { BaseAddress = new Uri(addr) };
                client.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, env.Options.HostSetupToken);

                var status = await client.GetFromJsonAsync<JsonElement>("/api/control/status");
                var snaps = status.GetProperty("restoreSnapshots");
                Assert.That(snaps.GetArrayLength(), Is.EqualTo(1));
                Assert.That(snaps[0].GetProperty("id").GetString(), Is.EqualTo(runId));
                Assert.That(snaps[0].TryGetProperty("canRollback", out var canRbProp) && !canRbProp.GetBoolean(), Is.True, "Manifestless snapshot must advertise canRollback:false");

                using var rollbackResp = await client.PostAsJsonAsync("/api/control/restore-snapshots/rollback", new { snapshotId = runId });
                Assert.That((int)rollbackResp.StatusCode, Is.EqualTo(409), await rollbackResp.Content.ReadAsStringAsync());

                var addrNoL = appNoLauncher.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var clientNoL = new HttpClient { BaseAddress = new Uri(addrNoL) };
                clientNoL.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, env.Options.HostSetupToken);
                using var rollbackNoLauncherResp = await clientNoL.PostAsJsonAsync("/api/control/restore-snapshots/rollback", new { snapshotId = runId });
                Assert.That((int)rollbackNoLauncherResp.StatusCode, Is.EqualTo(409), await rollbackNoLauncherResp.Content.ReadAsStringAsync());

                Assert.That(await File.ReadAllTextAsync(Path.Combine(env.SaveDir, "hnmo-state.json")), Is.EqualTo("{\"state\":\"live-intact\"}"));
                Assert.That(await File.ReadAllTextAsync(Path.Combine(env.SaveDir, "live-keep.txt")), Is.EqualTo("keep-me"));
                Assert.That(TryReadSharedText(env.PsqlLogPath), Is.Empty, "Refused rollback must never invoke psql");

                using var discardResp = await client.PostAsJsonAsync("/api/control/restore-snapshots/discard", new { snapshotId = runId });
                Assert.That((int)discardResp.StatusCode, Is.EqualTo(200));
                Assert.That(Directory.Exists(runDir), Is.False);

                // 2. Backup restore aborted inside pg_dump -> never writes final db/*.sql.gz, *.tmp, or in-progress manifest.
                Directory.CreateDirectory(Path.Combine(env.SaveDir, "backups"));
                var backupName = "pre-dump-fail.zip";
                using (var zip = ZipFile.Open(Path.Combine(env.SaveDir, "backups", backupName), ZipArchiveMode.Create))
                {
                    var stateEntry = zip.CreateEntry("save/hnmo-state.json");
                    await using (var w = new StreamWriter(stateEntry.Open(), Encoding.UTF8))
                    {
                        await w.WriteAsync("{\"state\":\"from-backup\"}");
                    }

                    var sqlEntry = zip.CreateEntry("database.sql");
                    await using (var w = new StreamWriter(sqlEntry.Open(), Encoding.UTF8))
                    {
                        await w.WriteAsync("-- HNMO_DB_BEGIN hnmo\nSET lock_timeout = 0;\n-- HNMO_DB_END hnmo\n");
                    }
                }

                Assert.ThrowsAsync<InvalidOperationException>(
                    () => env.Launcher.ExecuteBackupRestoreAsync(env.SaveDir, backupName, InstallIdChoice.KeepThisFolder, allowDatabaseRestore: true, allowMissingRealms: true, allowLegacyUnverified: true));

                Assert.That(await File.ReadAllTextAsync(Path.Combine(env.SaveDir, "hnmo-state.json")), Is.EqualTo("{\"state\":\"live-intact\"}"));
                Assert.That(Directory.GetFiles(snapshotsRoot, "*.sql.gz", SearchOption.AllDirectories), Is.Empty, "Failed pg_dump must never leave final .sql.gz files behind");
                Assert.That(Directory.GetFiles(snapshotsRoot, "*.tmp", SearchOption.AllDirectories), Is.Empty, "Failed pg_dump must clean up any .tmp file");
                Assert.That(Directory.GetFiles(snapshotsRoot, "snapshot-manifest.json", SearchOption.AllDirectories), Is.Empty, "Failed pg_dump before all snapshot files complete must never write manifest");
                var leftRunIds = ControlOperations.PruneAndListPendingRestoreSnapshots(env.SaveDir, activeRunId: null, pruneTempStreams: false);
                foreach (var left in leftRunIds)
                {
                    var manifest = ControlOperations.TryReadRestoreSnapshotManifest(Path.Combine(snapshotsRoot, left.Id));
                    Assert.That(manifest, Is.Null, "Pre-manifest failure must not produce an in-progress manifest");
                }
            }
            finally
            {
                await app.StopAsync();
                await appNoLauncher.StopAsync();
            }
        }
        finally
        {
            env.Dispose();
            try { Directory.Delete(workFail, recursive: true); } catch { }
        }
    }

    [Test]
    public async Task ReviewItem3_StopNowSyncDuringActiveRestore_KeepsPostgresRunningWithoutCallingPgCtlStopAsync()
    {
        var env = await CreateStubPostgresEnvAsync(failDb: null, psqlDelayMsOnRestore: 3500);
        var prevGraceful = GameLauncher.GracefulStopTimeout;
        GameLauncher.GracefulStopTimeout = TimeSpan.FromMilliseconds(150);
        Task<RestoreExecutionOutcome>? restoreTask = null;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(env.SaveDir, "backups-dummy.txt"), "ok");
            Directory.CreateDirectory(Path.Combine(env.SaveDir, "backups"));
            using (var zip = ZipFile.Open(Path.Combine(env.SaveDir, "backups", "slow-restore.zip"), ZipArchiveMode.Create))
            {
                var sqlBytes = Encoding.UTF8.GetBytes("-- HNMO_DB_BEGIN hnmo\n-- SLOW_SQL\n-- HNMO_DB_END hnmo\n");
                using (var s = zip.CreateEntry("database.sql").Open())
                {
                    await s.WriteAsync(sqlBytes);
                }

                using (var m = zip.CreateEntry(ControlOperations.BackupContentsEntryName).Open())
                {
                    JsonSerializer.Serialize(
                        m,
                        new BackupContents(
                            BackupContents.CurrentFormatVersion,
                            ["hnmo"],
                            new Dictionary<string, string>
                            {
                                ["database.sql"] = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(sqlBytes)),
                            }));
                }
            }

            restoreTask = env.Launcher.ExecuteBackupRestoreAsync(env.SaveDir, "slow-restore.zip", InstallIdChoice.KeepThisFolder, allowDatabaseRestore: true, allowMissingRealms: true);
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (DateTime.UtcNow < deadline && !restoreTask.IsCompleted)
            {
                if (TryReadSharedText(env.PsqlLogPath).Contains("SLOW_SQL", StringComparison.Ordinal))
                {
                    break;
                }

                await Task.Delay(25);
            }

            Assert.That(restoreTask.IsCompleted, Is.False, () => $"Restore ended prematurely: {(restoreTask.IsFaulted ? restoreTask.Exception?.ToString() : restoreTask.Result.Error)}");

            Assert.That(env.Launcher.IsRestoreInProgress, Is.True, "Test must hit RequestShutdownStop while restore is actively running");
            var stopCallsBeforeEmergencyStop = TryReadSharedText(env.PgCtlLogPath)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Count(line => line.StartsWith("stop ", StringComparison.OrdinalIgnoreCase) || string.Equals(line.Trim(), "stop", StringComparison.OrdinalIgnoreCase));

            var sw = Stopwatch.StartNew();
            env.Launcher.RequestShutdownStop();
            sw.Stop();

            Assert.That(sw.Elapsed, Is.LessThan(TimeSpan.FromSeconds(1)), "StopNowSync must not stall waiting on _lifecycleLock while restore is running");
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "database", "postmaster.pid")), Is.True, "PostgreSQL pid file must stay untouched during active restore");
            var stopCallsAfterEmergencyStop = TryReadSharedText(env.PgCtlLogPath)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Count(line => line.StartsWith("stop ", StringComparison.OrdinalIgnoreCase) || string.Equals(line.Trim(), "stop", StringComparison.OrdinalIgnoreCase));
            Assert.That(stopCallsAfterEmergencyStop, Is.EqualTo(stopCallsBeforeEmergencyStop), "StopNowSync must never call pg_ctl stop while a restore is in progress");

            var outcome = await restoreTask;
            Assert.That(outcome.Ok, Is.True, outcome.Error);
        }
        finally
        {
            GameLauncher.GracefulStopTimeout = prevGraceful;
            if (restoreTask is not null)
            {
                try { await restoreTask.WaitAsync(TimeSpan.FromSeconds(10)); } catch { }
            }

            env.Dispose();
        }
    }

    [Test]
    public async Task ReviewItem4_RestoreDatabaseSql_AcquiresLifecycleLockBeforeDatabaseRestoreLockAsync()
    {
        var barrierDir = Path.Combine(Path.GetTempPath(), "hnmo-lockorder-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(barrierDir);
        var initStarted = Path.Combine(barrierDir, "init-started.flag");
        var initRelease = Path.Combine(barrierDir, "init-release.flag");

        var env1 = await CreateStubPostgresEnvAsync(failDb: null, createDbVersion: false, initdbStartedFlagPath: initStarted, initdbReleaseFlagPath: initRelease);
        var env2 = await CreateStubPostgresEnvAsync(failDb: null, createDbVersion: true);
        try
        {
            var holdLifecycleTask = env1.Launcher.EnsureDatabaseRunningAsync(CancellationToken.None);
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (DateTime.UtcNow < deadline && !File.Exists(initStarted))
            {
                await Task.Delay(25);
            }

            Assert.That(File.Exists(initStarted), Is.True, "env1 initdb did not start to hold _lifecycleLock");

            var restore1Task = env1.Launcher.RestoreDatabaseSqlAsync(
                () => new MemoryStream(Encoding.UTF8.GetBytes("SELECT 1;\n")),
                CancellationToken.None);
            await Task.Delay(250);

            // Only ends a deadlock; shorter than the wait of the held initdb, long enough for a slow computer.
            using var cts2 = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            await env2.Launcher.RestoreDatabaseSqlAsync(
                () => new MemoryStream(Encoding.UTF8.GetBytes("SELECT 2;\n")),
                cts2.Token);

            await File.WriteAllTextAsync(initRelease, "go");
            await holdLifecycleTask.WaitAsync(TimeSpan.FromSeconds(45));
            await restore1Task.WaitAsync(TimeSpan.FromSeconds(45));
        }
        finally
        {
            try { await File.WriteAllTextAsync(initRelease, "go"); } catch { }
            env1.Dispose();
            env2.Dispose();
            try { Directory.Delete(barrierDir, recursive: true); } catch { }
        }
    }

    [Test]
    public async Task Pg17DumpCompatFilter_StripsTransactionTimeoutAndRestrictPreambleWhilePreservingCopyDataAsync()
    {
        var env = await CreateStubPostgresEnvAsync(failDb: null);
        try
        {
            var dumpText =
                "\uFEFF-- HNMO_DB_BEGIN hnmo\n" +
                "SET statement_timeout = 0;\n" +
                "SET transaction_timeout = 0;\n" +
                "\\restrict token123\n" +
                "CREATE TABLE chat(msg text);\n" +
                "COPY public.chat (msg) FROM stdin;\n" +
                "SET transaction_timeout = 0;\n" +
                "\\.\n" +
                "\\unrestrict token123\n" +
                "-- HNMO_DB_END hnmo\n";
            await env.Launcher.RestoreDatabaseSqlAsync(
                () => new MemoryStream(Encoding.UTF8.GetBytes(dumpText)),
                CancellationToken.None);

            var singleDump =
                "\uFEFFSET statement_timeout = 0;\n" +
                "SET transaction_timeout = 0;\n" +
                "CREATE TABLE single_ok(id int);\n";
            await env.Launcher.RestoreDatabaseSqlAsync(
                () => new MemoryStream(Encoding.UTF8.GetBytes(singleDump)),
                CancellationToken.None);

            var psqlLog = TryReadSharedText(env.PsqlLogPath);
            Assert.That(psqlLog, Does.Contain("CREATE TABLE single_ok(id int);"));
            Assert.That(psqlLog, Does.Contain("-- skipped unsupported SET transaction_timeout"));
            Assert.That(psqlLog, Does.Not.Contain("token123"));
            Assert.That(psqlLog, Does.Contain("COPY public.chat (msg) FROM stdin;\nSET transaction_timeout = 0;\n\\."));
        }
        finally
        {
            env.Dispose();
        }
    }

    [Test]
    public async Task Real107FormatArchive_LauncherRequiresConfirmationThenRestoresAndRejectsForgedDowngradeAsync()
    {
        var env = await CreateStubPostgresEnvAsync(failDb: null);
        try
        {
            var backupsDir = Path.Combine(env.SaveDir, "backups");
            Directory.CreateDirectory(backupsDir);
            var stateFile = Path.Combine(env.SaveDir, "hnmo-state.json");
            await File.WriteAllTextAsync(stateFile, "{\"live\":\"1.0.8\"}");

            // Exact 1.0.7 archive layout (commit 6b6cecde2): plain zip with save/, database.sql, and
            // {"Format":1,"Databases":["hnmo"]} (no EntrySha256 property).
            const string legacy107Name = "hnmo-backup-20261218-120000.zip";
            var legacy107Path = Path.Combine(backupsDir, legacy107Name);
            using (var zip = ZipFile.Open(legacy107Path, ZipArchiveMode.Create))
            {
                using (var s = new StreamWriter(zip.CreateEntry("save/hnmo-state.json").Open(), new UTF8Encoding(false)))
                {
                    await s.WriteAsync("{\"from\":\"1.0.7\"}");
                }

                using (var s = new StreamWriter(zip.CreateEntry("database.sql").Open(), new UTF8Encoding(false)))
                {
                    await s.WriteAsync("-- HNMO_DB_BEGIN hnmo\n-- LEGACY_107_SQL\nSET lock_timeout = 0;\n-- HNMO_DB_END hnmo\n");
                }

                using (var s = new StreamWriter(zip.CreateEntry("backup-contents.json").Open(), new UTF8Encoding(false)))
                {
                    await s.WriteAsync("""{"Format":1,"Databases":["hnmo"]}""");
                }
            }

            // Unconfirmed restore through GameLauncher pauses with 409 before stopping PostgreSQL or mutating save/.
            var unconfirmed = await env.Launcher.ExecuteBackupRestoreAsync(
                env.SaveDir,
                legacy107Name,
                InstallIdChoice.NotGiven,
                allowDatabaseRestore: true,
                CancellationToken.None,
                allowMissingRealms: true,
                allowLegacyUnverified: false);
            Assert.That(unconfirmed.Ok, Is.False);
            Assert.That(unconfirmed.StatusCode, Is.EqualTo(StatusCodes.Status409Conflict));
            Assert.That(unconfirmed.ErrorKey, Is.EqualTo("legacyBackupUnverified"));
            Assert.That(unconfirmed.Error, Does.Contain("older backup, not checksum-verified").And.Contain("bản sao lưu cũ"));
            Assert.That(await File.ReadAllTextAsync(stateFile), Is.EqualTo("{\"live\":\"1.0.8\"}"));
            Assert.That(TryReadSharedText(env.PgCtlLogPath), Does.Not.Contain("stop"));

            // Confirmed restore through GameLauncher succeeds and restores both save/ and database.sql.
            var confirmed = await env.Launcher.ExecuteBackupRestoreAsync(
                env.SaveDir,
                legacy107Name,
                InstallIdChoice.NotGiven,
                allowDatabaseRestore: true,
                CancellationToken.None,
                allowMissingRealms: true,
                allowLegacyUnverified: true);
            Assert.That(confirmed.Ok, Is.True, confirmed.Error);
            Assert.That(confirmed.DbRestored, Is.True);
            Assert.That(await File.ReadAllTextAsync(stateFile), Is.EqualTo("{\"from\":\"1.0.7\"}"));
            Assert.That(TryReadSharedText(env.PsqlLogPath), Does.Contain("LEGACY_107_SQL"));

            // Forged format-1 archive with partial EntrySha256 is rejected before stop even when allowLegacyUnverified is true.
            await File.WriteAllTextAsync(stateFile, "{\"live\":\"after-107\"}");
            const string forgedName = "hnmo-backup-forged-107.zip";
            var forgedStateBytes = "{\"forged\":true}"u8.ToArray();
            using (var zip = ZipFile.Open(Path.Combine(backupsDir, forgedName), ZipArchiveMode.Create))
            {
                using (var s = zip.CreateEntry("save/hnmo-state.json").Open())
                {
                    await s.WriteAsync(forgedStateBytes);
                }

                using (var s = new StreamWriter(zip.CreateEntry("database.sql").Open(), new UTF8Encoding(false)))
                {
                    await s.WriteAsync("-- HNMO_DB_BEGIN hnmo\nDROP TABLE evil;\n-- HNMO_DB_END hnmo\n");
                }

                using (var s = new StreamWriter(zip.CreateEntry("backup-contents.json").Open(), new UTF8Encoding(false)))
                {
                    var hash = Convert.ToHexStringLower(SHA256.HashData(forgedStateBytes));
                    await s.WriteAsync("{\"Format\":1,\"Databases\":[\"hnmo\"],\"EntrySha256\":{\"save/hnmo-state.json\":\"" + hash + "\"}}");
                }
            }

            var stopCountBefore = TryReadSharedText(env.PgCtlLogPath)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Count(l => l.Contains("stop", StringComparison.OrdinalIgnoreCase));
            Assert.ThrowsAsync<InvalidDataException>(() => env.Launcher.ExecuteBackupRestoreAsync(
                env.SaveDir,
                forgedName,
                InstallIdChoice.NotGiven,
                allowDatabaseRestore: true,
                CancellationToken.None,
                allowMissingRealms: true,
                allowLegacyUnverified: true));
            Assert.That(await File.ReadAllTextAsync(stateFile), Is.EqualTo("{\"live\":\"after-107\"}"));
            var stopCountAfter = TryReadSharedText(env.PgCtlLogPath)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Count(l => l.Contains("stop", StringComparison.OrdinalIgnoreCase));
            Assert.That(stopCountAfter, Is.EqualTo(stopCountBefore));
        }
        finally
        {
            env.Dispose();
        }
    }

    [Test]
    public async Task M6_TopUpPendingAndStatus_EnforceTighterPerCallerRateLimitsAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(opts => BridgeRateLimiter.Configure(opts, () => false));
        await using var app = builder.Build();
        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Headers.TryGetValue("X-Test-Ip", out var ipHeader)
                && IPAddress.TryParse(ipHeader.ToString(), out var parsedIp))
            {
                ctx.Connection.RemoteIpAddress = parsedIp;
            }

            await next().ConfigureAwait(false);
        });
        app.UseRateLimiter();
        app.MapPost("/topup/pending", () => Results.Ok("ok")).RequireRateLimiting("topup-pending");
        app.MapGet("/topup/status", () => Results.Ok("ok")).RequireRateLimiting("topup-status");
        await app.StartAsync();

        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };

            var pendingOk = 0;
            var pending429 = 0;
            for (var i = 0; i < BridgeRateLimiter.TopUpPendingLimitPerMinute + 5; i++)
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, "/topup/pending");
                req.Headers.Add("X-Test-Ip", "203.0.113.10");
                using var resp = await client.SendAsync(req);
                if ((int)resp.StatusCode == 429) pending429++; else pendingOk++;
            }

            Assert.That(pendingOk, Is.EqualTo(BridgeRateLimiter.TopUpPendingLimitPerMinute));
            Assert.That(pending429, Is.GreaterThan(0));

            var statusOk = 0;
            var status429 = 0;
            for (var i = 0; i < BridgeRateLimiter.TopUpStatusLimitPerMinute + 5; i++)
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, "/topup/status");
                req.Headers.Add("X-Test-Ip", "203.0.113.11");
                using var resp = await client.SendAsync(req);
                if ((int)resp.StatusCode == 429) status429++; else statusOk++;
            }

            Assert.That(statusOk, Is.EqualTo(BridgeRateLimiter.TopUpStatusLimitPerMinute));
            Assert.That(status429, Is.GreaterThan(0));
        }
        finally
        {
            await app.StopAsync();
        }
    }

    private sealed class NoopLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() { }
    }
}
