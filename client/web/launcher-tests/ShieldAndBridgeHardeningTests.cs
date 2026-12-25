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
            [IPAddress.Parse("192.168.1.50"), IPAddress.Parse("203.0.113.8")],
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
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
                ClassicEnabled = true,
            };
            File.WriteAllText(Path.Combine(save, "hnmo-settings.json"), JsonSerializer.Serialize(settings));

            var (tcp, admin) = UpdateApplier.ResolveExtraHostPorts(save, 18095);
            Assert.That(admin, Is.EqualTo(new[] { 18096, 18097, 18098 }));
            Assert.That(tcp, Does.Contain(44406));
            Assert.That(tcp, Does.Contain(44506));
            Assert.That(tcp, Does.Contain(44606));
            Assert.That(tcp, Does.Contain(44706));
            Assert.That(tcp, Does.Contain(55432));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestCase(true, false, false, false, new int[0], new[] { 44406, 55432 })]
    [TestCase(false, true, false, false, new int[0], new[] { 44506, 55432 })]
    [TestCase(true, false, true, false, new[] { 18097 }, new[] { 44406, 44606, 55432 })]
    [TestCase(false, false, false, true, new int[0], new[] { 44706, 55432 })]
    public void UpdaterResolvesExtraSeasonPortsPerSingleSeasonConfiguration(
        bool s6,
        bool s9,
        bool arena,
        bool classic,
        int[] expectedAdminPorts,
        int[] expectedTcpPorts)
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-ports-single-" + Guid.NewGuid().ToString("N"));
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
                SeasonSixEnabled = s6,
                SeasonNineEnabled = s9,
                ArenaEnabled = arena,
                ClassicEnabled = classic,
            };
            File.WriteAllText(Path.Combine(save, "hnmo-settings.json"), JsonSerializer.Serialize(settings));

            // Without Season 6.3 the first season which is on has the main panel; the update checks that one on its own,
            // so it isn't among the extra ones. Together they are every season's panel.
            var topology = UpdateApplier.TryResolveHostPortTopology(save, 18095)!;
            Assert.That(topology.PrimaryAdminPort, Is.EqualTo(s6 ? 18095 : s9 ? 18096 : 18098));
            Assert.That(topology.ExtraAdminPorts.Append(topology.PrimaryAdminPort), Is.EquivalentTo(topology.Realms.Select(r => r.AdminPort)));

            var (tcp, admin) = UpdateApplier.ResolveExtraHostPorts(save, 18095);
            Assert.That(admin, Is.EqualTo(expectedAdminPorts));
            Assert.That(tcp, Is.EquivalentTo(expectedTcpPorts));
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
                Is.EqualTo(new[] { "tunnel", "--no-autoupdate", "run" }));
            var namedStartInfo = CloudflaredTunnelService.BuildStartInfo("cloudflared", 18080, "named", "tok123");
            Assert.That(namedStartInfo.Environment["TUNNEL_TOKEN"], Is.EqualTo("tok123"));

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
        var wscriptMarker = Path.Combine(root, "wscript-ran.flag");
        var shMarker = Path.Combine(root, "sh-ran.flag");
        Directory.CreateDirectory(backupFolder);

        Process? proc = null;
        try
        {
            // Canary scripts: if StartHnmo ever ran wscript.exe or start-hnmo.sh in tests, these markers would appear.
            Directory.CreateDirectory(Path.Combine(root, "launcher"));
            File.WriteAllText(
                Path.Combine(root, "launcher", "start-hidden.vbs"),
                "Set fso = CreateObject(\"Scripting.FileSystemObject\")\r\nfso.CreateTextFile(fso.GetParentFolderName(fso.GetParentFolderName(WScript.ScriptFullName)) & \"\\wscript-ran.flag\", True).Close\r\nWScript.Quit 0\r\n");
            File.WriteAllText(Path.Combine(root, "start-hnmo.sh"), "#!/bin/sh\n: > \"$(dirname \"$0\")/sh-ran.flag\"\nexit 0\n");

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
            psi.Environment["HNMO_DEVELOPER_HUB"] = "off";
            psi.Environment["HNMO_TEST_SKIP_START_HNMO"] = "1";
            proc = Process.Start(psi)!;
            await proc.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));

            Assert.That(proc.ExitCode, Is.EqualTo(1));
            Assert.That(File.Exists(Path.Combine(updateFolder, UpdateApplier.VerifyFileName)), Is.False, "verify marker must be deleted BEFORE StartHnmo on ApplyFiles error");
            Assert.That(File.Exists(Path.Combine(updateFolder, "journal.jsonl")), Is.False);
            Assert.That(File.ReadAllText(Path.Combine(save, "updates", "last.json")), Does.Contain("\"failed\""));
            Assert.That(File.Exists(wscriptMarker), Is.False, "out-of-process updater test must never launch wscript.exe");
            Assert.That(File.Exists(shMarker), Is.False, "out-of-process updater test must never launch start-hnmo.sh");
        }
        finally
        {
            if (proc is not null)
            {
                try
                {
                    if (!proc.HasExited)
                    {
                        proc.Kill(entireProcessTree: true);
                    }

                    proc.WaitForExit(5000);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                }
                finally
                {
                    proc.Dispose();
                }
            }

            for (var attempt = 0; attempt < 5 && Directory.Exists(root); attempt++)
            {
                try
                {
                    Directory.Delete(root, recursive: true);
                }
                catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < 4)
                {
                    Thread.Sleep(50);
                }
            }
        }

        Assert.That(Directory.Exists(root), Is.False, "out-of-process updater test must not leave temp directory behind");
    }

    [Test]
    public void SkipStartHnmoForTestsGuardIgnoresPackagedBuilds()
    {
        var previous = Environment.GetEnvironmentVariable("HNMO_TEST_SKIP_START_HNMO");
        try
        {
            Environment.SetEnvironmentVariable("HNMO_TEST_SKIP_START_HNMO", "1");
            Assert.That(UpdateApplier.ShouldSkipStartHnmoForTests(isPackagedBuildOverride: false), Is.True);
            Assert.That(UpdateApplier.ShouldSkipStartHnmoForTests(isPackagedBuildOverride: true), Is.False);

            Environment.SetEnvironmentVariable("HNMO_TEST_SKIP_START_HNMO", null);
            Assert.That(UpdateApplier.ShouldSkipStartHnmoForTests(isPackagedBuildOverride: false), Is.False);
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_TEST_SKIP_START_HNMO", previous);
        }
    }

    [Test]
    public async Task OversizedPortalLoginTicketReturns413BeforeAccountGuessGuardRunsAsync()
    {
        var guard = new AccountGuessGuard(TimeProvider.System);
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseKestrel();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var app = builder.Build();
        app.Use((ctx, next) => AccountGuessGuard.InvokeWithBodyLimitAsync(ctx, next, app.Logger, guard));
        app.MapPost("/portal/login-ticket", () => Results.Unauthorized());
        await app.StartAsync();

        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        using var client = new HttpClient { BaseAddress = new Uri(address) };

        // 70 KB unauthenticated JSON body with Content-Length -> must fail with 413 (not reach endpoint or bypass guard).
        var padded = new string('x', 70_000);
        var payload = $"{{\"loginName\":\"attacker1\",\"password\":\"wrong\",\"pad\":\"{padded}\"}}";
        using (var content = new StringContent(payload, Encoding.UTF8, "application/json"))
        {
            using var resp = await client.PostAsync("/portal/login-ticket", content);
            Assert.That((int)resp.StatusCode, Is.EqualTo(413));
        }

        // Same 70 KB payload sent chunked (Transfer-Encoding: chunked, ContentLength == null) -> still 413!
        using (var chunkedContent = new PushStreamContentCompat(payload))
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/portal/login-ticket") { Content = chunkedContent };
            req.Headers.TransferEncodingChunked = true;
            using var resp = await client.SendAsync(req);
            Assert.That((int)resp.StatusCode, Is.EqualTo(413));
        }

        // Normal <=64 KB unauthenticated POST reaches AccountGuessGuard and locks after 10 failures.
        for (var i = 0; i < AccountGuessGuard.MaximumFailures; i++)
        {
            using var okSized = new StringContent("{\"loginName\":\"victim42\",\"password\":\"bad\"}", Encoding.UTF8, "application/json");
            using var resp = await client.PostAsync("/portal/login-ticket", okSized);
            Assert.That((int)resp.StatusCode, Is.EqualTo(401));
        }

        using var lockedReq = new StringContent("{\"loginName\":\"victim42\",\"password\":\"bad\"}", Encoding.UTF8, "application/json");
        using var lockedResp = await client.PostAsync("/portal/login-ticket", lockedReq);
        Assert.That((int)lockedResp.StatusCode, Is.EqualTo(429));
    }

    [Test]
    public async Task PortalAndWebsitePostEndpointsRouteBySeasonAndRejectDisabledS9Async()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-season-post-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var keyFile = Path.Combine(tempRoot, "api.key");
        File.WriteAllText(keyFile, "test-api-key");

        var handler = new RecordingUpstreamHandler();
        string? s9Url = "http://s9.local:55091/";
        string? arenaUrl = "http://arena.local:55092/";

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseKestrel();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(options =>
            options.AddPolicy("per-visitor", _ => System.Threading.RateLimiting.RateLimitPartition.GetNoLimiter("test")));
        builder.Services.AddSingleton<IHttpClientFactory>(new SingleHandlerClientFactory(handler));
        await using var app = builder.Build();
        app.UseRateLimiter();

        var portalOptions = new PortalOptions
        {
            ApiBaseUrl = "http://s6.local:55090/",
            ApiKeyFile = keyFile,
            SeasonNineApiBaseUrl = () => s9Url,
            ArenaApiBaseUrl = () => arenaUrl,
        };
        var portal = new Portal(portalOptions, tempRoot, new HttpClient(handler), NullLogger<Portal>.Instance);
        Website.Map(app, portalOptions, app.Services.GetRequiredService<IHttpClientFactory>(), () => s9Url, () => arenaUrl);
        Portal.Map(app, portal);

        await app.StartAsync();
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            using var client = new HttpClient { BaseAddress = new Uri(address) };

            await AssertSeasonTargetAsync(client, handler, "/portal/resets/account?season=s9", "{\"loginName\":\"a\",\"password\":\"b\"}", "http://s9.local:55091/api/website/resets/account");
            await AssertSeasonTargetAsync(client, handler, "/portal/safety/account?season=s9", "{\"loginName\":\"a\",\"password\":\"b\"}", "http://s9.local:55091/api/website/account-safety/account");
            await AssertSeasonTargetAsync(client, handler, "/website/build-calculator?season=s9", "{\"level\":400}", "http://s9.local:55091/api/website/build-calculator");
            await AssertSeasonTargetAsync(client, handler, "/website/escrow/direct/webhook/c1?season=s9", "{\"event\":\"paid\"}", "http://s9.local:55091/api/website/escrow/direct/webhook/c1");
            await AssertSeasonTargetAsync(client, handler, "/website/event-alerts/subscribe?season=s9", "{\"token\":\"t\"}", "http://s9.local:55091/api/website/event-alerts/subscribe");
            await AssertSeasonTargetAsync(client, handler, "/website/event-alerts/unsubscribe?season=s9", "{\"token\":\"t\"}", "http://s9.local:55091/api/website/event-alerts/unsubscribe");

            using (var stripeReq = new HttpRequestMessage(HttpMethod.Post, "/test-topup/stripe/webhook?season=s9")
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            })
            {
                stripeReq.Headers.TryAddWithoutValidation("Stripe-Signature", "t=1,v1=abc");
                using var stripeResp = await client.SendAsync(stripeReq);
                Assert.That((int)stripeResp.StatusCode, Is.EqualTo(200));
                Assert.That(handler.LastRequestUri, Is.EqualTo("http://s9.local:55091/api/website/test-topup/stripe/webhook"));
            }

            // Disable S9 and verify fail-closed 404 (season-not-connected) on interactive routes and 503 (retryable season_disabled) on webhooks.
            s9Url = null;
            foreach (var getRoute in new[] { "/website/data?season=s9", "/website/server-guide?season=s9", "/website/market/s9" })
            {
                using var getResp = await client.GetAsync(getRoute);
                Assert.That((int)getResp.StatusCode, Is.EqualTo(404), $"Disabled S9 must return 404 for GET {getRoute}");
            }

            foreach (var route in new[]
            {
                "/portal/resets/account?season=s9",
                "/portal/safety/account?season=s9",
                "/website/build-calculator?season=s9",
                "/website/event-alerts/subscribe?season=s9",
                "/website/event-alerts/unsubscribe?season=s9",
            })
            {
                using var content = new StringContent("{\"loginName\":\"a\",\"password\":\"b\"}", Encoding.UTF8, "application/json");
                using var resp = await client.PostAsync(route, content);
                Assert.That((int)resp.StatusCode, Is.EqualTo(404), $"Disabled S9 must return 404 for {route}");
            }

            foreach (var webhookRoute in new[]
            {
                "/website/escrow/direct/webhook/c1?season=s9",
                "/test-topup/stripe/webhook?season=s9",
            })
            {
                using var content = new StringContent("{\"loginName\":\"a\",\"password\":\"b\"}", Encoding.UTF8, "application/json");
                using var resp = await client.PostAsync(webhookRoute, content);
                Assert.That((int)resp.StatusCode, Is.EqualTo(503), $"Disabled S9 must return 503 for webhook {webhookRoute}");
            }
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    private static async Task AssertSeasonTargetAsync(
        HttpClient client,
        RecordingUpstreamHandler handler,
        string path,
        string json,
        string expectedUpstream)
    {
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var resp = await client.PostAsync(path, content);
        Assert.That((int)resp.StatusCode, Is.EqualTo(200), $"POST {path}");
        Assert.That(handler.LastRequestUri, Is.EqualTo(expectedUpstream), $"POST {path}");
    }

    private sealed class PushStreamContentCompat(string text) : HttpContent
    {
        private readonly byte[] _bytes = Encoding.UTF8.GetBytes(text);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            for (var offset = 0; offset < this._bytes.Length; offset += 4096)
            {
                var len = Math.Min(4096, this._bytes.Length - offset);
                await stream.WriteAsync(this._bytes.AsMemory(offset, len)).ConfigureAwait(false);
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private sealed class RecordingUpstreamHandler : HttpMessageHandler
    {
        public string? LastRequestUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.LastRequestUri = request.RequestUri?.AbsoluteUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"ok\":true}", Encoding.UTF8, "application/json"),
            });
        }
    }

    private sealed class SingleHandlerClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
