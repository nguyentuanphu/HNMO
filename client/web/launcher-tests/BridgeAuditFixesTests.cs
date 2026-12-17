// <copyright file="BridgeAuditFixesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HNMO.Interfaces;
using HNMO.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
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
}
