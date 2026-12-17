// <copyright file="BridgeAuditFixesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HNMO.Interfaces;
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
public sealed class BridgeAuditFixesTests
{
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

            const string Secret = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
            env.Options.HostSetupToken = Secret;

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
                client.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, Secret);

                // Warm up Kestrel & routing before starting the timed disconnect check.
                var warmup = await client.GetAsync($"/api/control/backup-origin?file={Uri.EscapeDataString(backup.FileName)}");
                Assert.That((int)warmup.StatusCode, Is.EqualTo(200));

                using var browserCts = new CancellationTokenSource();
                var postTask = client.PostAsJsonAsync("/api/control/restore", new ControlRestoreRequest(backup.FileName), browserCts.Token);

                // Wait until psql starts restoring hnmo, then abort the browser connection mid-restore.
                var startDeadline = DateTime.UtcNow.AddSeconds(5);
                while (DateTime.UtcNow < startDeadline)
                {
                    var currentLog = File.Exists(env.PsqlLogPath) ? File.ReadAllText(env.PsqlLogPath) : string.Empty;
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
                    var log = File.Exists(env.PsqlLogPath) ? File.ReadAllText(env.PsqlLogPath) : string.Empty;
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
        const string SecretToken = "eyJhIjoiMTIzNDU2Nzg5MCIsInQiOiJzZWNyZXRfdG9rZW5fOTk5In0=";
        var args = CloudflaredTunnelService.BuildArguments(18080, "named", SecretToken);
        Assert.That(args, Does.Not.Contain("--token"), "Named tunnel must never pass --token on command line");
        Assert.That(args, Does.Not.Contain(SecretToken), "Named tunnel must never leak token in command line args");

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

            using var svc = new CloudflaredTunnelService(root, NullLogger.Instance);
            var (ok, _, error, _) = await svc.StartAsync(18080, "named", SecretToken, "https://play.example.com", CancellationToken.None);
            Assert.That(ok, Is.True, error);

            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!File.Exists(logFile) && DateTime.UtcNow < deadline)
            {
                await Task.Delay(25);
            }

            var observed = File.ReadAllText(logFile);
            Assert.That(observed, Does.Not.Contain("--token"));
            Assert.That(observed, Does.Not.Contain("ARGS=" + string.Join(" ", "tunnel", "--no-autoupdate", "run", "--token")));
            Assert.That(observed, Does.Contain("ENV=" + SecretToken));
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
    // Finding #6: Classic 0.97d /download/client BuildDownloadSeasons fallback when config enables ClassicEnabled.
    // ---------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task Classic097d_DownloadClientFallbackIncludesClassicWhenEnabledInSettingsAsync()
    {
        await using (var classicBridge = await StartBridgeProcessAsync(classicEnabled: true))
        {
            using var http = new HttpClient { BaseAddress = classicBridge.BaseUri };
            var html = await http.GetStringAsync("/download/client");
            Assert.That(html, Does.Contain("/download/client?season=classic"), "Fallback BuildDownloadSeasons must advertise classic when ClassicEnabled is true");
            Assert.That(html, Does.Contain("Classic 0.97d"));

            var profile = await http.GetStringAsync("/download/hnmo-server.json?season=classic");
            using var doc = JsonDocument.Parse(profile);
            Assert.That(doc.RootElement.GetProperty("season").GetString(), Is.EqualTo("classic"));
            Assert.That(doc.RootElement.GetProperty("port").GetInt32(), Is.EqualTo(44706));
        }

        await using (var defaultBridge = await StartBridgeProcessAsync(classicEnabled: false))
        {
            using var http = new HttpClient { BaseAddress = defaultBridge.BaseUri };
            var html = await http.GetStringAsync("/download/client");
            Assert.That(html, Does.Not.Contain("/download/client?season=classic"), "Classic must not appear in season switcher when disabled");
        }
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

    private static async Task<BridgeProcess> StartBridgeProcessAsync(bool classicEnabled)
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
        psi.ArgumentList.Add("--HNMO:KnownProxies=127.0.0.1");
        psi.Environment["HNMO_SETTINGS_FILE"] = settingsPath;
        psi.Environment["HNMO_DEVELOPER_HUB"] = "off";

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
        var csc = @"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe";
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
        public required LauncherOptions Options { get; init; }
        public required GameLauncher Launcher { get; init; }
        public required TcpListener Listener { get; init; }

        public void Dispose()
        {
            try { this.Listener.Stop(); } catch { }
            try { Directory.Delete(this.TempWorkDir, recursive: true); } catch (IOException) { }
        }
    }

    private static async Task<StubPostgresEnv> CreateStubPostgresEnvAsync(string? failDb, int failAfterCalls = 0, int psqlDelayMsOnRestore = 0)
    {
        var work = Path.Combine(Path.GetTempPath(), "hnmo-pgstub-" + Guid.NewGuid().ToString("N"));
        var root = Path.Combine(work, "hnmo");
        var web = Path.Combine(root, "web");
        var save = Path.Combine(root, "save");
        var dbDir = Path.Combine(save, "database");
        var pgBin = Path.Combine(root, "postgres", "bin");
        Directory.CreateDirectory(web);
        Directory.CreateDirectory(dbDir);
        Directory.CreateDirectory(pgBin);

        File.WriteAllText(Path.Combine(dbDir, "PG_VERSION"), "16\n");
        File.WriteAllText(Path.Combine(dbDir, "postmaster.pid"), "12345\n");

        var psqlLog = Path.Combine(work, "psql.log");
        var pgDumpLog = Path.Combine(work, "pgdump.log");
        var failCounterFile = Path.Combine(work, "fail-counter.txt");

        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var dbPort = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = Task.Run(async () =>
        {
            while (true)
            {
                try
                {
                    using var c = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                }
                catch
                {
                    break;
                }
            }
        });

        CompileStubExe(pgBin, "pg_ctl.exe", "class Program { static int Main() { return 0; } }");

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
                    File.AppendAllText(@"{{pgDumpLog}}", "DUMP:" + db + " ARGS:" + string.Join(" ", args) + "\n");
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
                        else if (args[i] == "-c" && i + 1 < args.Length) cmd = args[i + 1];
                        else if (args[i] == "-t") tuplesOnly = true;
                    }
                    string stdinText = (file == null && cmd == null) ? Console.In.ReadToEnd() : "";
                    string fileText = file != null && File.Exists(file) ? File.ReadAllText(file) : "";
                    File.AppendAllText(@"{{psqlLog}}", "DB=" + db + " ARGS=" + string.Join(" ", args) + "\n" + fileText + stdinText + "\n---\n");

                    if (cmd != null && cmd.IndexOf("SHOW max_connections", StringComparison.OrdinalIgnoreCase) >= 0) {
                        Console.WriteLine("300");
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
                        if (count <= {{Math.Max(1, failAfterCalls)}}) {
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
            WebPort = FreePort(),
            AdminUrl = $"http://127.0.0.1:{FreePort()}",
            ConnectServerPort = FreePort(),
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
            Options = options,
            Launcher = launcher,
            Listener = listener,
        };
    }

    private sealed class NoopLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() { }
    }
}
