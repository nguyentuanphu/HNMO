// <copyright file="SmartDiagnostics.razor.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Code-behind for <see cref="SmartDiagnostics"/>.
/// </summary>
public partial class SmartDiagnostics
{
    private async Task<(string PayloadJson, int Score, int Passed, int Measured, int NotChecked)> BuildRealPayloadAsync()
    {
        var hostSettings = this.Services.GetService<IHostSettingsService>();
        var saveDir = hostSettings is not null && !string.IsNullOrWhiteSpace(hostSettings.SettingsFilePath)
            ? Path.GetDirectoryName(hostSettings.SettingsFilePath)
            : null;
        var hasSaveDir = !string.IsNullOrWhiteSpace(saveDir) && Directory.Exists(saveDir);

        // 1. Database answers (real connection check with a 2 s limit)
        string dbStatus = "not checked";
        var dbProvider = this.Services.GetService<IPersistenceContextProvider>();
        if (dbProvider is IMigratableDatabaseContextProvider migratableDb)
        {
            try
            {
                using var dbCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                var canConnect = await migratableDb.CanConnectToDatabaseAsync(dbCts.Token)
                    .WaitAsync(TimeSpan.FromSeconds(2))
                    .ConfigureAwait(false);
                dbStatus = canConnect ? "pass" : "fail";
            }
            catch
            {
                dbStatus = "fail";
            }
        }
        else if (dbProvider is not null)
        {
            try
            {
                using var ctx = dbProvider.CreateNewContext();
                dbStatus = ctx is not null ? "pass" : "fail";
            }
            catch
            {
                dbStatus = "fail";
            }
        }

        // 2. Free disk space vs LowDiskWarningMb
        string diskStatus = "not checked";
        if (hasSaveDir)
        {
            try
            {
                var root = Path.GetPathRoot(Path.GetFullPath(saveDir!));
                if (!string.IsNullOrWhiteSpace(root))
                {
                    var drive = new DriveInfo(root);
                    var freeMb = drive.AvailableFreeSpace / (1024L * 1024L);
                    var minMb = MaintenanceSettings.Load(saveDir!).LowDiskWarningMb;
                    diskStatus = freeMb >= minMb ? "pass" : "fail";
                }
            }
            catch
            {
                diskStatus = "not checked";
            }
        }

        // 3. Newest backup age
        string backupStatus = "not checked";
        if (hasSaveDir)
        {
            var backupDir = Path.Combine(saveDir!, "backups");
            if (Directory.Exists(backupDir))
            {
                var newest = new DirectoryInfo(backupDir)
                    .EnumerateFiles()
                    .OrderByDescending(f => f.LastWriteTimeUtc)
                    .FirstOrDefault();
                backupStatus = newest is not null && (DateTime.UtcNow - newest.LastWriteTimeUtc) <= TimeSpan.FromDays(7)
                    ? "pass"
                    : "fail";
            }
            else
            {
                backupStatus = "fail";
            }
        }

        // 4. Each season's game server running
        string serversStatus = "not checked";
        var serverProvider = this.Services.GetService<IServerProvider>();
        if (serverProvider is not null)
        {
            var servers = serverProvider.Servers;
            serversStatus = servers.Count > 0 && servers.All(s => s.ServerState == ServerState.Started)
                ? "pass"
                : "fail";
        }

        // 5. Website reachable
        string websiteStatus = "not checked";
        var config = this.Services.GetService<IConfiguration>();
        var urlsRaw = config?["Urls"];
        var firstUrl = urlsRaw?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        if (Uri.TryCreate(firstUrl?.Replace("://*:", "://localhost:").Replace("://0.0.0.0:", "://localhost:"), UriKind.Absolute, out var webUri)
            && webUri.Port > 0)
        {
            try
            {
                using var tcp = new TcpClient();
                using var webCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
                await tcp.ConnectAsync(webUri.Host, webUri.Port, webCts.Token).ConfigureAwait(false);
                websiteStatus = tcp.Connected ? "pass" : "fail";
            }
            catch
            {
                websiteStatus = "fail";
            }
        }

        var results = new[] { dbStatus, diskStatus, backupStatus, serversStatus, websiteStatus };
        var measured = results.Count(r => r != "not checked");
        var notChecked = results.Count(r => r == "not checked");
        var passed = results.Count(r => r == "pass");
        var score = measured == 0 ? 0 : (int)Math.Round(100.0 * passed / measured);

        var payloadJson = JsonSerializer.Serialize(
            new
            {
                schemaVersion = 1,
                redacted = true,
                checksPassed = passed,
                checksMeasured = measured,
                checksNotChecked = notChecked,
                databaseAnswers = dbStatus,
                freeDiskSpace = diskStatus,
                newestBackup = backupStatus,
                gameServersRunning = serversStatus,
                websiteReachable = websiteStatus,
            },
            new JsonSerializerOptions { WriteIndented = true });
        return (payloadJson, score, passed, measured, notChecked);
    }
}
