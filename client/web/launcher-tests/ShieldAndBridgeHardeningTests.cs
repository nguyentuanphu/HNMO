using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using HNMO.Interfaces;
using HNMO.Network;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class ShieldAndBridgeHardeningTests
{
    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    [Test]
    public void AccountGuessGuardLocksCaseInsensitivelyAndBoundsEntries()
    {
        var guard = new AccountGuessGuard(TimeProvider.System);
        for (var i = 0; i < 10; i++)
        {
            guard.RecordFailure("PlayerOne");
        }

        Assert.That(guard.IsLocked("playerone"), Is.True);
        Assert.That(guard.IsLocked("PLAYERONE"), Is.True);

        for (var i = 0; i < AccountGuessGuard.MaximumTrackedEntries + 50; i++)
        {
            guard.RecordFailure($"user_{i}");
        }

        Assert.That(guard.TrackedCount, Is.LessThanOrEqualTo(AccountGuessGuard.MaximumTrackedEntries));
    }

    [Test]
    public void WebsiteSessionsEnforcesEscrowReceiptCapAndDesktopTicketPath()
    {
        Assert.That(WebsiteSessions.IsAccountPath(new PathString("/portal/desktop-ticket")), Is.True);
        Assert.That(WebsiteSessions.MaxBodyLengthFor(new PathString("/portal/escrow/direct/receipt")), Is.EqualTo(1_048_576));
        Assert.That(WebsiteSessions.MaxBodyLengthFor(new PathString("/portal/escrow/account")), Is.EqualTo(65_536));
        Assert.That(WebsiteSessions.MaxBodyLengthFor(new PathString("/portal/account/overview")), Is.EqualTo(65_536));

        var sessions = new WebsiteSessions(TimeProvider.System);
        var token = sessions.Create("alice", "oldpass");
        Assert.That(token, Is.Not.Null);
        Assert.That(sessions.TryGet(token, out var s1), Is.True);
        Assert.That(s1!.Password, Is.EqualTo("oldpass"));

        sessions.UpdatePassword(token, "newpass");
        Assert.That(sessions.TryGet(token, out var s2), Is.True);
        Assert.That(s2!.Password, Is.EqualTo("newpass"));
    }

    [Test]
    public void RelayOriginChecksRejectCrossSiteAndPortMismatch()
    {
        var crossSite = new DefaultHttpContext();
        crossSite.Request.Host = new HostString("127.0.0.1", 8080);
        crossSite.Request.Headers.Origin = "http://127.0.0.1:8080";
        crossSite.Request.Headers["Sec-Fetch-Site"] = "cross-site";
        Assert.That(HNMO.Web.TailscaleHelper.IsRelayOriginAllowed(crossSite), Is.False);

        var wrongPort = new DefaultHttpContext();
        wrongPort.Request.Host = new HostString("127.0.0.1", 8080);
        wrongPort.Request.Headers.Origin = "http://127.0.0.1:9999";
        Assert.That(HNMO.Web.TailscaleHelper.IsRelayOriginAllowed(wrongPort), Is.False);

        var sameOrigin = new DefaultHttpContext();
        sameOrigin.Request.Scheme = "https";
        sameOrigin.Request.Host = new HostString("play.example.com", 443);
        sameOrigin.Request.Headers.Origin = "https://play.example.com:443";
        Assert.That(HNMO.Web.TailscaleHelper.IsRelayOriginAllowed(sameOrigin), Is.True);
    }

    [Test]
    public void RelayRoutingRejectsTailscaleSpoofedPublicIpAndLowPorts()
    {
        var spoofed = RelayRouting.PickAddress(
            "my-host.tail99.ts.net",
            [IPAddress.Parse("192.168.1.50"), IPAddress.Parse("8.8.8.8")],
            [],
            allowLoopback: false);
        Assert.That(spoofed, Is.Null);

        var valid = RelayRouting.PickAddress(
            "my-host.tail99.ts.net",
            [IPAddress.Parse("100.80.1.2")],
            [],
            allowLoopback: false);
        Assert.That(valid, Is.EqualTo(IPAddress.Parse("100.80.1.2")));

        var lowPort = RelayRouting.Decide(
            IPAddress.Parse("100.80.1.2"),
            80,
            true,
            true,
            new ProxyHeader.OffsetSetting(10_000, null),
            null,
            _ => false);
        Assert.That(lowPort.Target, Is.Null);
    }

    [Test]
    public void MultiDbDumpSplitterParsesPerSeasonSectionsSafely()
    {
        Assert.That(GameLauncher.IsSafeDatabaseIdentifier("hnmo"), Is.True);
        Assert.That(GameLauncher.IsSafeDatabaseIdentifier("hnmo_s9"), Is.True);
        Assert.That(GameLauncher.IsSafeDatabaseIdentifier("hnmo_arena"), Is.True);
        Assert.That(GameLauncher.IsSafeDatabaseIdentifier("hnmo; DROP TABLE users;"), Is.False);

        var multiSql =
            "-- HNMO_DB_BEGIN hnmo\n" +
            "CREATE TABLE t1 (id int);\n" +
            "-- HNMO_DB_END hnmo\n" +
            "-- HNMO_DB_BEGIN hnmo_s9\n" +
            "CREATE TABLE t2 (id int);\n" +
            "-- HNMO_DB_END hnmo_s9\n";
        var sections = GameLauncher.SplitDatabaseDumpSections(multiSql);
        Assert.That(sections, Is.Not.Null);
        Assert.That(sections!.Count, Is.EqualTo(2));
        Assert.That(sections[0].Database, Is.EqualTo("hnmo"));
        Assert.That(sections[0].Sql, Does.Contain("CREATE TABLE t1"));
        Assert.That(sections[1].Database, Is.EqualTo("hnmo_s9"));
        Assert.That(sections[1].Sql, Does.Contain("CREATE TABLE t2"));
    }

    [Test]
    public void UpdaterResolvesExtraSeasonAndDatabasePortsFromHostSettings()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-ports-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(save);
        try
        {
            var settings = new HostSettings
            {
                WebUrls = "http://0.0.0.0:18080",
                AdminPort = 18095,
                ConnectServerPort = 44406,
                DatabasePort = 55432,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
            };
            File.WriteAllText(Path.Combine(save, "hnmo-settings.json"), JsonSerializer.Serialize(settings));

            var (tcp, admin) = UpdateApplier.ResolveExtraHostPorts(save, 18095);
            Assert.That(admin, Is.EqualTo(new[] { 18096, 18097 }));
            Assert.That(tcp, Does.Contain(44406));
            Assert.That(tcp, Does.Contain(44506));
            Assert.That(tcp, Does.Contain(44606));
            Assert.That(tcp, Does.Contain(55432));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public void CloudflaredTunnelServiceValidatesArgumentsAndExtractsQuickUrl()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-cf-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Assert.That(
                CloudflaredTunnelService.BuildArguments(18080, "quick", null),
                Is.EqualTo(new[] { "tunnel", "--no-autoupdate", "--url", "http://127.0.0.1:18080" }));
            Assert.That(
                CloudflaredTunnelService.BuildArguments(18080, "named", "tok123"),
                Is.EqualTo(new[] { "tunnel", "--no-autoupdate", "run", "--token", "tok123" }));

            Assert.That(
                CloudflaredTunnelService.TryExtractQuickTunnelUrl("2026-12-16 INF | https://golden-mu-realm.trycloudflare.com |"),
                Is.EqualTo("https://golden-mu-realm.trycloudflare.com"));

            Assert.That(CloudflaredTunnelService.ValidateStartRequest("named", "", null, out _), Is.Not.Null);
            Assert.That(CloudflaredTunnelService.ValidateStartRequest("named", "bad token", null, out _), Is.Not.Null);
            Assert.That(CloudflaredTunnelService.ValidateStartRequest("named", "valid_token_123", "play.example.com", out var normalized), Is.Null);
            Assert.That(normalized, Is.EqualTo("https://play.example.com"));

            Assert.That(CloudflaredTunnelService.FindBinaryPath(root, _ => false, pathEnv: string.Empty, overridePath: string.Empty), Is.Null);
            using var svc = new CloudflaredTunnelService(root, NullLogger.Instance);
            var st = svc.GetStatus();
            Assert.That(st.Running, Is.False);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public async Task TrueHostUpdateRunnerSwapsFilesRollsBackFailingRestartAndRestoresPreUpdateSaveAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-e2e-rollback-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        var webDir = Path.Combine(root, "web");
        var backupsDir = Path.Combine(save, "backups");
        var updateFolder = Path.Combine(save, "updates", "1.0.9-test");
        var backupFolder = Path.Combine(updateFolder, "backup");
        var stageDir = Path.Combine(updateFolder, "stage");
        Directory.CreateDirectory(webDir);
        Directory.CreateDirectory(backupsDir);
        Directory.CreateDirectory(backupFolder);
        Directory.CreateDirectory(stageDir);

        var webPort = FreePort();
        var adminPort = FreePort();
        var previousTimeout = UpdateApplier.StartTimeout;
        var previousStartHook = UpdateApplier.StartHnmoForTests;
        var startedCount = 0;

        try
        {
            // Seed old 1.0.8 state + file + pre-update backup archive containing the original save state.
            File.WriteAllText(Path.Combine(root, "version.json"), "{\"version\":\"1.0.8\"}");
            File.WriteAllText(Path.Combine(webDir, "HNMO.runtime.txt"), "v1.0.8");
            File.WriteAllText(Path.Combine(save, "hnmo-state.json"), "{\"epoch\":\"before-update\"}");
            var createdBackup = ControlOperations.CreateBackupZip(save, utcNow: new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero));
            // Simulate a newer version mutating save/hnmo-state.json before it crashed.
            File.WriteAllText(Path.Combine(save, "hnmo-state.json"), "{\"epoch\":\"corrupted-by-bad-1.0.9\"}");

            // Prepare staged replacement files keyed by SHA-256 for UpdateApplier.RunAsync.
            var newRuntimeBytes = Encoding.UTF8.GetBytes("v1.0.9");
            var newVersionBytes = Encoding.UTF8.GetBytes("{\"version\":\"1.0.9\"}");
            var runtimeSha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(newRuntimeBytes));
            var versionSha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(newVersionBytes));
            File.WriteAllBytes(Path.Combine(stageDir, runtimeSha), newRuntimeBytes);
            File.WriteAllBytes(Path.Combine(stageDir, versionSha), newVersionBytes);

            var plan = new UpdatePlan(
                Root: root,
                FromVersion: "1.0.8",
                ToVersion: "1.0.9-test",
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
                AdminPort: adminPort);
            var planPath = Path.Combine(updateFolder, "plan.json");
            File.WriteAllText(planPath, JsonSerializer.Serialize(plan));

            // Stand up a tiny real HTTP listener ONLY on rollback (2nd StartHnmo invocation), returning /health 200 and performing real restore!
            WebApplication? rollbackServer = null;
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls($"http://127.0.0.1:{webPort}", $"http://127.0.0.1:{adminPort}");
            rollbackServer = builder.Build();
            rollbackServer.MapGet("/health", () => "ok");
            rollbackServer.MapGet("/", () => "ok");
            rollbackServer.MapPost("/api/control/restore", async (HttpContext ctx) =>
            {
                var req = await ctx.Request.ReadFromJsonAsync<ControlRestoreRequest>(ctx.RequestAborted);
                var extractedSql = ControlOperations.RestoreBackupZip(save, req!.FileName, InstallIdChoice.TakeBackup);
                UpdateApplier.SaveRestored(root, req.FileName, fromOtherFolder: false);
                return Results.Ok(new { dbRestored = true, extractedSql });
            });
            rollbackServer.MapPost("/api/control/start", () => Results.Ok(new { ok = true }));

            UpdateApplier.StartTimeout = TimeSpan.FromMilliseconds(500);
            UpdateApplier.StartHnmoForTests = _ =>
            {
                startedCount++;
                if (startedCount == 1)
                {
                    // Simulate newly updated 1.0.9 failing to boot / never binding ports!
                    return;
                }

                // 2nd call: rolled back 1.0.8 starts its control endpoints to accept automatic save restore!
                rollbackServer.StartAsync().GetAwaiter().GetResult();
            };

            // Also verify out-of-process invocation with --apply-update works for ApplyFiles failure / cleanup before start.
            using var exitedParent = Process.Start(new ProcessStartInfo("dotnet", "--version")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
            })!;
            await exitedParent.WaitForExitAsync();

            var exitCode = await UpdateApplier.RunAsync(planPath, exitedParent.Id);
            await rollbackServer.StopAsync();
            await rollbackServer.DisposeAsync();

            Assert.That(exitCode, Is.EqualTo(2));
            Assert.That(startedCount, Is.EqualTo(2));
            Assert.That(File.ReadAllText(Path.Combine(webDir, "HNMO.runtime.txt")), Is.EqualTo("v1.0.8"), "files must roll back to 1.0.8");
            Assert.That(File.ReadAllText(Path.Combine(save, "hnmo-state.json")), Is.EqualTo("{\"epoch\":\"before-update\"}"), "pre-update backup must be restored");
            Assert.That(File.Exists(Path.Combine(updateFolder, UpdateApplier.VerifyFileName)), Is.False, "verify marker must be deleted after rollback");
            Assert.That(File.ReadAllText(Path.Combine(save, "updates", "last.json")), Does.Contain("\"rolled-back\""));
        }
        finally
        {
            UpdateApplier.StartTimeout = previousTimeout;
            UpdateApplier.StartHnmoForTests = previousStartHook;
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
    public async Task OutOfProcessUpdateRunnerCleansVerifyStateWhenStageApplyFailsAsync()
    {
        var bridgeDll = typeof(UpdateApplier).Assembly.Location;
        Assert.That(File.Exists(bridgeDll), Is.True);

        var root = Path.Combine(Path.GetTempPath(), "hnmo-oop-updater-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        var updateFolder = Path.Combine(save, "updates", "1.0.9-fail");
        var backupFolder = Path.Combine(updateFolder, "backup");
        Directory.CreateDirectory(backupFolder);

        try
        {
            // Provide a harmless no-op start script so StartHnmo succeeds cleanly after DeleteVerifyState.
            Directory.CreateDirectory(Path.Combine(root, "launcher"));
            File.WriteAllText(Path.Combine(root, "launcher", "start-hidden.vbs"), "WScript.Quit 0\r\n");
            File.WriteAllText(Path.Combine(root, "start-hnmo.sh"), "#!/bin/sh\nexit 0\n");

            // Spawn a short-lived dummy process so wait-pid exits immediately.
            using var dummy = Process.Start(new ProcessStartInfo("dotnet", "--version")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
            })!;
            await dummy.WaitForExitAsync();

            var stageDir = Path.Combine(updateFolder, "stage");
            Directory.CreateDirectory(stageDir);
            var plan = new UpdatePlan(
                Root: root,
                FromVersion: "1.0.8",
                ToVersion: "1.0.9-fail",
                StagingFolder: stageDir,
                BackupFolder: backupFolder,
                Copies: [new UpdateFile("web/missing.dll", 10, "0000000000000000000000000000000000000000000000000000000000000000")],
                Removes: [],
                BackupZip: null,
                WebPort: FreePort(),
                AdminPort: FreePort());
            var planPath = Path.Combine(updateFolder, "plan.json");
            File.WriteAllText(planPath, JsonSerializer.Serialize(plan));

            var psi = new ProcessStartInfo("dotnet", $"\"{bridgeDll}\" --apply-update \"{planPath}\" --wait-pid {dummy.Id}")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.Environment["HNMO_UPDATE_START_SECONDS"] = "1";
            using var proc = Process.Start(psi)!;
            await proc.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));

            Assert.That(proc.ExitCode, Is.EqualTo(1));
            Assert.That(File.Exists(Path.Combine(updateFolder, UpdateApplier.VerifyFileName)), Is.False, "verify marker must be deleted BEFORE StartHnmo on ApplyFiles error");
            Assert.That(File.Exists(Path.Combine(updateFolder, "journal.jsonl")), Is.False);
            Assert.That(File.ReadAllText(Path.Combine(save, "updates", "last.json")), Does.Contain("\"failed\""));
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
