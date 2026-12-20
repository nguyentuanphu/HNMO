// <copyright file="ControlV2Endpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Http;

namespace HNMO.Web;

/// <summary>Per-realm status row exposed by <c>GET /api/control/v2/status</c>.</summary>
internal sealed record ControlV2RealmStatus(
    string Realm,
    string DisplayName,
    bool Enabled,
    bool Running,
    bool WebReady,
    bool DesktopReady,
    string State,
    int OnlineCount,
    int ConnectServerPort,
    int AdminPort);

/// <summary>Crash-watch summary inside <c>GET /api/control/v2/status</c>.</summary>
internal sealed record ControlV2CrashWatchSummary(
    bool AutoRestartOnCrash,
    int UnacknowledgedCount,
    int TotalIncidents);

/// <summary>Disk usage summary inside <c>GET /api/control/v2/status</c>.</summary>
internal sealed record ControlV2DiskSummary(
    long FreeBytes,
    long TotalBytes,
    long SaveBytes,
    bool LowDiskWarning);

/// <summary>Top-level payload for <c>GET /api/control/v2/status</c>.</summary>
internal sealed record ControlV2StatusResponse(
    string ApiVersion,
    string Version,
    string AdminUrl,
    bool Healthy,
    long UptimeSeconds,
    ControlV2DiskSummary Disk,
    DateTimeOffset? LastBackupUtc,
    ControlV2CrashWatchSummary CrashWatch,
    bool UpdateAvailable,
    IReadOnlyList<ControlV2RealmStatus> Realms);

/// <summary>Single online player entry inside <c>GET /api/control/v2/players</c>.</summary>
internal sealed record ControlV2PlayerEntry(
    string Realm,
    string Name,
    string Account,
    string Map,
    int ServerId);

/// <summary>Top-level payload for <c>GET /api/control/v2/players</c>.</summary>
internal sealed record ControlV2PlayersResponse(
    string ApiVersion,
    IReadOnlyList<string> Realms,
    IReadOnlyList<ControlV2PlayerEntry> Players);

/// <summary>Top-level payload for <c>GET /api/control/v2/logs</c>.</summary>
internal sealed record ControlV2LogsResponse(
    string ApiVersion,
    string Realm,
    IReadOnlyList<LogFileEntry> Files,
    IReadOnlyList<string> Lines);

/// <summary>Backup archive entry inside <c>GET /api/control/v2/backups</c>.</summary>
internal sealed record ControlV2BackupEntry(
    string FileName,
    long SizeBytes,
    DateTimeOffset CreatedUtc,
    bool HasDatabaseDump,
    IReadOnlyList<string> Databases,
    IReadOnlyList<string> Realms);

/// <summary>Top-level payload for <c>GET /api/control/v2/backups</c>.</summary>
internal sealed record ControlV2BackupsResponse(
    string ApiVersion,
    long TotalBytes,
    IReadOnlyList<ControlV2BackupEntry> Backups);

/// <summary>Request body for <c>POST /api/control/v2/emergency-lock</c>.</summary>
internal sealed record ControlV2EmergencyLockRequest(bool Confirm = false, string? ConfirmText = null);

/// <summary>Request body for <c>POST /api/control/v2/update</c>.</summary>
internal sealed record ControlV2UpdateRequest(bool Confirm = false);

/// <summary>Request body for <c>POST /api/control/v2/restore</c>.</summary>
internal sealed record ControlV2RestoreRequest(
    string? FileName = null,
    string? ConfirmText = null,
    string? InstallId = null,
    bool AllowMissingRealms = false);

/// <summary>
/// Versioned <c>/api/control/v2/*</c> management API covering all four realms (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>),
/// authorized exclusively through <see cref="ControlAccessPolicy"/>.
/// </summary>
internal static class ControlV2Endpoints
{
    public const string ApiVersion = "v2";
    private static readonly DateTimeOffset ProcessStartUtc = DateTimeOffset.UtcNow;

    public static bool TryNormalizeRealmFilter(string? raw, out string normalized)
    {
        if (string.IsNullOrWhiteSpace(raw) || string.Equals(raw.Trim(), "all", StringComparison.OrdinalIgnoreCase))
        {
            normalized = "all";
            return true;
        }

        if (HnmoSeasonInstance.TryParse(raw, out var canonical))
        {
            normalized = canonical;
            return true;
        }

        normalized = string.Empty;
        return false;
    }

    public static IReadOnlyList<string> MapDatabasesToRealms(IReadOnlyList<string>? databases)
    {
        if (databases is null || databases.Count == 0)
        {
            return [];
        }

        var result = new List<string>();
        foreach (var season in HnmoSeasonInstance.AllSeasons)
        {
            if (databases.Any(db => string.Equals(db, season.DatabaseName, StringComparison.OrdinalIgnoreCase))
                || (season.Key == HnmoSeasonInstance.SeasonSix
                    && databases.Any(db => string.Equals(db, "hnmo_s6", StringComparison.OrdinalIgnoreCase))))
            {
                result.Add(season.Key);
            }
        }

        return result;
    }

    public static bool IsSafeLogFileName(string? fileName)
        => RollingLogWriter.IsSafeLogFileName(fileName?.Trim());

    public static bool IsLogFileForRealm(string fileName, string realmLogFileName)
    {
        if (string.Equals(fileName, realmLogFileName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var baseName = Path.GetFileNameWithoutExtension(realmLogFileName);
        return !string.IsNullOrEmpty(baseName)
            && fileName.StartsWith(baseName + ".", StringComparison.OrdinalIgnoreCase)
            && fileName.EndsWith(".log.gz", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsSafeBackupFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) || fileName.Length > 200)
        {
            return false;
        }

        if (fileName.Contains("..", StringComparison.Ordinal)
            || fileName.Contains('/', StringComparison.Ordinal)
            || fileName.Contains('\\', StringComparison.Ordinal)
            || fileName.Contains('\0')
            || fileName.Any(char.IsControl))
        {
            return false;
        }

        return string.Equals(Path.GetFileName(fileName), fileName, StringComparison.Ordinal)
            && fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsEmergencyLockConfirmed(ControlV2EmergencyLockRequest? request, string? hostLabel)
    {
        if (request is null)
        {
            return false;
        }

        if (request.Confirm)
        {
            return true;
        }

        var text = request.ConfirmText?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        return string.Equals(text, "LOCK", StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrWhiteSpace(hostLabel) && string.Equals(text, hostLabel.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsRestoreConfirmed(ControlV2RestoreRequest? request, string fileName, string? hostLabel)
    {
        if (request is null)
        {
            return false;
        }

        var text = request.ConfirmText?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        return string.Equals(text, fileName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(text, "RESTORE", StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrWhiteSpace(hostLabel) && string.Equals(text, hostLabel.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public static ControlV2BackupsResponse BuildBackupsResponse(string saveDir)
    {
        var backups = ControlOperations.ListBackups(saveDir);
        var backupsDir = Path.Combine(saveDir, "backups");
        var entries = new List<ControlV2BackupEntry>(backups.Count);
        foreach (var b in backups)
        {
            var fullPath = Path.Combine(backupsDir, b.FileName);
            var createdUtc = File.Exists(fullPath)
                ? new DateTimeOffset(File.GetLastWriteTimeUtc(fullPath), TimeSpan.Zero)
                : DateTimeOffset.UtcNow;
            var dbs = b.Databases ?? [];
            entries.Add(new ControlV2BackupEntry(
                b.FileName,
                b.SizeBytes,
                createdUtc,
                b.HasDatabaseDump,
                dbs,
                MapDatabasesToRealms(dbs)));
        }

        return new ControlV2BackupsResponse(ApiVersion, entries.Sum(e => e.SizeBytes), entries);
    }

    public static ControlV2StatusResponse BuildStatusResponse(
        string version,
        string adminUrl,
        bool healthy,
        long uptimeSeconds,
        ControlV2DiskSummary disk,
        DateTimeOffset? lastBackupUtc,
        ControlV2CrashWatchSummary crashWatch,
        bool updateAvailable,
        IReadOnlyList<ControlV2RealmStatus> realms)
        => new(ApiVersion, version, adminUrl, healthy, uptimeSeconds, disk, lastBackupUtc, crashWatch, updateAvailable, realms);

    public static ControlV2PlayersResponse BuildPlayersResponse(
        IReadOnlyList<string> realms,
        IReadOnlyList<ControlV2PlayerEntry> players)
        => new(ApiVersion, realms, players);

    public static ControlV2LogsResponse BuildLogsResponse(
        string realm,
        IReadOnlyList<LogFileEntry> files,
        IReadOnlyList<string> lines)
        => new(ApiVersion, realm, files, lines);

    public static void Map(
        WebApplication app,
        GameLauncher? launcher,
        LauncherOptions options,
        string saveDir,
        HttpClient http,
        HnmoUpdater updater,
        RealmReadiness? readiness,
        PairedDeviceStore pairedDevices,
        Func<IReadOnlyCollection<string>?> getTrustedProxies,
        ILogger logger,
        PortalOptions? portalOptions = null)
    {
        IResult? RequireRole(HttpContext ctx, ControlDeviceRole minimumRole)
        {
            var access = ControlAccessPolicy.Authorize(ctx, options.HostSetupToken, pairedDevices, getTrustedProxies(), minimumRole);
            return access.Allowed ? null : Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        string ResolveHostLabel(HostSettings? settings)
            => !string.IsNullOrWhiteSpace(settings?.PublicAddress) ? settings.PublicAddress.Trim() : "HNMO";

        app.MapGet("/api/control/v2/status", async (HttpContext ctx) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Viewer) is { } denied)
            {
                return denied;
            }

            var hostSettings = !string.IsNullOrWhiteSpace(options.SettingsFilePath)
                ? HostSettingsStore.TryLoad(options.SettingsFilePath)
                : null;
            var maint = MaintenanceSettings.Load(saveDir);
            var disk = ControlOperations.GetDiskUsage(saveDir, maint.LowDiskWarningMb);
            var incidents = CrashWatchStore.ListIncidents(saveDir);
            var backups = BuildBackupsResponse(saveDir);
            var onlineByRealm = await FetchOnlineCountsAsync(http, options, hostSettings, launcher, ctx.RequestAborted).ConfigureAwait(false);
            var realmRows = BuildFourRealmStatuses(options, hostSettings, launcher, readiness, onlineByRealm);
            var updateStatus = await updater.StatusAsync(check: false, ctx.RequestAborted).ConfigureAwait(false);
            var uptime = Math.Max(0, (long)(DateTimeOffset.UtcNow - ProcessStartUtc).TotalSeconds);
            var healthy = realmRows.Any(r => r.Enabled && r.Running) || !realmRows.Any(r => r.Enabled);

            var payload = BuildStatusResponse(
                version: updateStatus.Current,
                adminUrl: launcher?.PrimaryAdminUrl ?? options.PrimaryAdminUrl,
                healthy: healthy,
                uptimeSeconds: uptime,
                disk: new ControlV2DiskSummary(disk.FreeDriveBytes, disk.TotalDriveBytes, disk.SaveBytes, disk.IsLowDisk),
                lastBackupUtc: backups.Backups.Count > 0 ? backups.Backups[0].CreatedUtc : null,
                crashWatch: new ControlV2CrashWatchSummary(
                    maint.AutoRestartOnCrash,
                    incidents.Count(i => !i.Acknowledged),
                    incidents.Count),
                updateAvailable: updateStatus.Available,
                realms: realmRows);

            return Results.Ok(payload);
        });

        app.MapGet("/api/control/v2/players", async (HttpContext ctx) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Viewer) is { } denied)
            {
                return denied;
            }

            if (!TryNormalizeRealmFilter(ctx.Request.Query["realm"].ToString(), out var filter))
            {
                return Results.BadRequest(new { error = "invalid_realm" });
            }

            var hostSettings = !string.IsNullOrWhiteSpace(options.SettingsFilePath)
                ? HostSettingsStore.TryLoad(options.SettingsFilePath)
                : null;
            var targets = ResolveAdminTargetsByRealm(options, hostSettings, launcher)
                .Where(t => filter == "all" || string.Equals(t.Realm, filter, StringComparison.OrdinalIgnoreCase))
                .ToList();

            var players = new List<ControlV2PlayerEntry>();
            foreach (var (realm, baseUrl) in targets)
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl.TrimEnd('/')}/api/internal/host-window/snapshot");
                    if (options.HostSetupToken.Length > 0)
                    {
                        req.Headers.TryAddWithoutValidation(HostSetupSecret.HeaderName, options.HostSetupToken);
                    }

                    using var resp = await http.SendAsync(req, ctx.RequestAborted).ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode)
                    {
                        continue;
                    }

                    await using var stream = await resp.Content.ReadAsStreamAsync(ctx.RequestAborted).ConfigureAwait(false);
                    using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ctx.RequestAborted).ConfigureAwait(false);
                    if (doc.RootElement.TryGetProperty("players", out var playersEl) && playersEl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var p in playersEl.EnumerateArray())
                        {
                            var name = p.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? string.Empty : string.Empty;
                            var account = p.TryGetProperty("account", out var aEl) ? aEl.GetString() ?? string.Empty : string.Empty;
                            var map = p.TryGetProperty("map", out var mEl) ? mEl.GetString() ?? string.Empty : string.Empty;
                            var serverId = p.TryGetProperty("serverId", out var sEl) && sEl.TryGetInt32(out var sid) ? sid : 0;
                            players.Add(new ControlV2PlayerEntry(realm, name, account, map, serverId));
                        }
                    }
                }
                catch
                {
                }
            }

            var realms = filter == "all"
                ? HnmoSeasonInstance.AllSeasons.Select(s => s.Key).ToArray()
                : [filter];
            return Results.Ok(BuildPlayersResponse(realms, players));
        });

        app.MapGet("/api/control/v2/logs", (HttpContext ctx) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Viewer) is { } denied)
            {
                return denied;
            }

            if (!TryNormalizeRealmFilter(ctx.Request.Query["realm"].ToString(), out var realm))
            {
                return Results.BadRequest(new { error = "invalid_realm" });
            }

            var logDir = Path.Combine(saveDir, "logs");
            var file = ctx.Request.Query["file"].ToString();
            var q = ctx.Request.Query["q"].ToString();
            var maxLines = int.TryParse(ctx.Request.Query["lines"].ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? Math.Clamp(parsed, 1, 1000)
                : 200;

            var allFiles = RollingLogWriter.ListLogFiles(logDir);
            string targetFile;
            if (!string.IsNullOrWhiteSpace(file))
            {
                var trimmedFile = file.Trim();
                if (!IsSafeLogFileName(trimmedFile))
                {
                    return Results.BadRequest(new { error = "invalid_log_file" });
                }

                targetFile = trimmedFile;
            }
            else if (realm == "all")
            {
                targetFile = "all";
            }
            else
            {
                var descriptor = HnmoSeasonInstance.AllSeasons.First(s => s.Key == realm);
                targetFile = descriptor.LogFileName;
            }

            var filteredFiles = realm == "all"
                ? allFiles
                : allFiles.Where(f => IsLogFileForRealm(f.FileName, HnmoSeasonInstance.AllSeasons.First(s => s.Key == realm).LogFileName)).ToList();

            var lines = RollingLogWriter.SearchLines(logDir, targetFile, q, maxLines);
            return Results.Ok(BuildLogsResponse(realm, filteredFiles, lines));
        });

        app.MapPost("/api/control/v2/emergency-lock", async (HttpContext ctx, ControlV2EmergencyLockRequest? body) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Operator) is { } denied)
            {
                return denied;
            }

            var hostSettings = !string.IsNullOrWhiteSpace(options.SettingsFilePath)
                ? HostSettingsStore.TryLoad(options.SettingsFilePath)
                : null;
            if (!IsEmergencyLockConfirmed(body, ResolveHostLabel(hostSettings)))
            {
                return Results.BadRequest(new { error = "confirmation_required" });
            }

            var targets = ResolveAdminTargetsByRealm(options, hostSettings, launcher);
            var maintenanceSet = new List<string>();
            var stopErrors = new List<string>();
            foreach (var (realm, baseUrl) in targets)
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl.TrimEnd('/')}/api/internal/host-window/maintenance")
                    {
                        Content = JsonContent.Create(new { enabled = true }),
                    };
                    if (options.HostSetupToken.Length > 0)
                    {
                        req.Headers.TryAddWithoutValidation(HostSetupSecret.HeaderName, options.HostSetupToken);
                    }

                    // Decouple emergency-lock propagation from caller disconnect while keeping each call bounded.
                    using var callCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                    using var resp = await http.SendAsync(req, callCts.Token).ConfigureAwait(false);
                    if (resp.IsSuccessStatusCode)
                    {
                        maintenanceSet.Add(realm);
                    }
                    else
                    {
                        stopErrors.Add($"{realm}: maintenance HTTP {(int)resp.StatusCode}");
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidOperationException)
                {
                    stopErrors.Add($"{realm}: maintenance failed ({ex.Message})");
                }
            }

            var stoppedRealms = new List<string>();
            if (launcher is not null)
            {
                // Stop game server realms cleanly while keeping PostgreSQL and the Bridge alive.
                foreach (var season in HnmoSeasonInstance.AllSeasons)
                {
                    var (ok, err) = await launcher.StopRealmDetailedAsync(season.Key, CancellationToken.None).ConfigureAwait(false);
                    if (ok)
                    {
                        stoppedRealms.Add(season.Key);
                    }
                    else if (!string.IsNullOrWhiteSpace(err))
                    {
                        stopErrors.Add($"{season.Key}: {err}");
                    }
                }
            }

            HostRecentEvents.Record("Emergency lock activated via /api/control/v2/emergency-lock.", options.SettingsFilePath);
            return Results.Ok(new
            {
                apiVersion = ApiVersion,
                locked = true,
                databaseKeptUp = true,
                maintenanceRealms = maintenanceSet,
                stoppedRealms,
                errors = stopErrors,
            });
        });

        app.MapGet("/api/control/v2/update", async (HttpContext ctx) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Viewer) is { } denied)
            {
                return denied;
            }

            var check = ctx.Request.Query.ContainsKey("check");
            var status = await updater.StatusAsync(check, ctx.RequestAborted).ConfigureAwait(false);
            return Results.Ok(new
            {
                apiVersion = ApiVersion,
                available = status.Available,
                currentVersion = status.Current,
                targetVersion = status.Latest,
                notesEn = status.Notes,
                notesVi = status.Notes,
                state = status.State,
                percent = status.Percent,
                message = status.Message,
                offerSigned = status.OfferSigned,
            });
        });

        app.MapPost("/api/control/v2/update", (HttpContext ctx, ControlV2UpdateRequest? body) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Administrator) is { } denied)
            {
                return denied;
            }

            if (body?.Confirm != true)
            {
                return Results.BadRequest(new { error = "confirmation_required" });
            }

            var (ok, message) = updater.Start(() =>
            {
                logger.LogInformation("Stopping HNMO for v2 update.");
                app.Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();
                return Task.CompletedTask;
            });
            if (!ok)
            {
                var restoreBlocked = (launcher?.IsRestoreInProgress ?? false) || GameLauncher.IsAnyRestoreInProgress;
                return restoreBlocked
                    ? Results.Conflict(new { apiVersion = ApiVersion, ok = false, message })
                    : Results.BadRequest(new { apiVersion = ApiVersion, ok = false, message });
            }

            return Results.Ok(new { apiVersion = ApiVersion, ok = true, message });
        });

        app.MapGet("/api/control/v2/backups", (HttpContext ctx) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Viewer) is { } denied)
            {
                return denied;
            }

            return Results.Ok(BuildBackupsResponse(saveDir));
        });

        app.MapGet("/api/control/v2/backups/{fileName}", (HttpContext ctx, string fileName) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Operator) is { } denied)
            {
                return denied;
            }

            if (!IsSafeBackupFileName(fileName))
            {
                return Results.BadRequest(new { error = "invalid_backup_filename" });
            }

            var listed = ControlOperations.ListBackups(saveDir)
                .FirstOrDefault(b => string.Equals(b.FileName, fileName, StringComparison.OrdinalIgnoreCase));
            if (listed is null)
            {
                return Results.NotFound(new { error = "backup_not_found" });
            }

            var backupsDir = Path.GetFullPath(Path.Combine(saveDir, "backups"));
            var zipPath = Path.GetFullPath(Path.Combine(backupsDir, listed.FileName));
            if (!zipPath.StartsWith(backupsDir + Path.DirectorySeparatorChar, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
                || !File.Exists(zipPath))
            {
                return Results.NotFound(new { error = "backup_not_found" });
            }

            return Results.File(zipPath, "application/zip", listed.FileName, enableRangeProcessing: true);
        });

        app.MapPost("/api/control/v2/restore", async (HttpContext ctx, ControlV2RestoreRequest? body) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Administrator) is { } denied)
            {
                return denied;
            }

            if (body is null || !IsSafeBackupFileName(body.FileName))
            {
                return Results.BadRequest(new { error = "invalid_backup_filename" });
            }

            var hostSettings = !string.IsNullOrWhiteSpace(options.SettingsFilePath)
                ? HostSettingsStore.TryLoad(options.SettingsFilePath)
                : null;
            if (!IsRestoreConfirmed(body, body.FileName!, ResolveHostLabel(hostSettings)))
            {
                return Results.BadRequest(new { error = "confirmation_required" });
            }

            if (updater.IsBusy)
            {
                return Results.Conflict(new { apiVersion = ApiVersion, ok = false, error = "update_in_progress" });
            }

            var listed = ControlOperations.ListBackups(saveDir)
                .FirstOrDefault(b => string.Equals(b.FileName, body.FileName, StringComparison.OrdinalIgnoreCase));
            if (listed is null)
            {
                return Results.NotFound(new { error = "backup_not_found" });
            }

            var choice = body.InstallId switch
            {
                "takeBackup" => InstallIdChoice.TakeBackup,
                "keepThisFolder" => InstallIdChoice.KeepThisFolder,
                _ => InstallIdChoice.NotGiven,
            };

            try
            {
                var fromOtherFolder = ControlOperations.InspectBackupOrigin(saveDir, listed.FileName).FromOtherFolder;
                if (choice == InstallIdChoice.NotGiven && fromOtherFolder)
                {
                    return Results.Conflict(new { apiVersion = ApiVersion, error = "install_id_choice_required", fromOtherFolder = true });
                }

                bool dbRestored;
                if (launcher is not null)
                {
                    var outcome = await launcher.ExecuteBackupRestoreAsync(
                        saveDir,
                        listed.FileName,
                        choice,
                        allowDatabaseRestore: options.Enabled,
                        CancellationToken.None,
                        allowMissingRealms: body.AllowMissingRealms).ConfigureAwait(false);
                    if (!outcome.Ok)
                    {
                        return Results.Json(new { apiVersion = ApiVersion, ok = false, error = outcome.Error }, statusCode: outcome.StatusCode);
                    }

                    dbRestored = outcome.DbRestored;
                }
                else
                {
                    dbRestored = false;
                    await ControlOperations.RestoreBackupFilesAndStreamSqlAsync(
                        saveDir,
                        listed.FileName,
                        choice,
                        onOpenDatabaseSql: null).ConfigureAwait(false);
                }

                HostRecentEvents.Record($"Restored {listed.FileName} via /api/control/v2/restore.", options.SettingsFilePath);
                return Results.Ok(new { apiVersion = ApiVersion, ok = true, fileName = listed.FileName, dbRestored });
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "v2 restore failed for {FileName}.", listed.FileName);
                return Results.BadRequest(new { apiVersion = ApiVersion, ok = false, error = ex.Message });
            }
        });
    }

    private static List<(string Realm, string BaseUrl)> ResolveAdminTargetsByRealm(
        LauncherOptions options,
        HostSettings? hostSettings,
        GameLauncher? launcher)
    {
        var s6On = hostSettings?.SeasonSixEnabled ?? launcher?.IsSeasonSixEnabled() ?? options.SeasonSixEnabled;
        var s9On = hostSettings?.SeasonNineEnabled ?? launcher?.IsSeasonNineEnabled() ?? options.SeasonNineEnabled;
        var arenaOn = (hostSettings?.ArenaEnabled ?? launcher?.IsArenaEnabled() ?? options.ArenaEnabled) && s6On && s9On;
        var classicOn = hostSettings?.ClassicEnabled ?? launcher?.IsClassicEnabled() ?? options.ClassicEnabled;

        var list = new List<(string Realm, string BaseUrl)>();
        if (s6On)
        {
            list.Add((HnmoSeasonInstance.SeasonSix, options.AdminUrl));
        }

        if (s9On)
        {
            list.Add((HnmoSeasonInstance.SeasonNine, options.SeasonNineAdminUrl));
        }

        if (arenaOn)
        {
            list.Add((HnmoSeasonInstance.Arena, options.ArenaAdminUrl));
        }

        if (classicOn)
        {
            list.Add((HnmoSeasonInstance.Classic, options.ClassicAdminUrl));
        }

        return list;
    }

    private static async Task<Dictionary<string, int>> FetchOnlineCountsAsync(
        HttpClient http,
        LauncherOptions options,
        HostSettings? hostSettings,
        GameLauncher? launcher,
        CancellationToken cancellationToken)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (realm, baseUrl) in ResolveAdminTargetsByRealm(options, hostSettings, launcher))
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl.TrimEnd('/')}/api/internal/host-window/snapshot");
                if (options.HostSetupToken.Length > 0)
                {
                    req.Headers.TryAddWithoutValidation(HostSetupSecret.HeaderName, options.HostSetupToken);
                }

                using var resp = await http.SendAsync(req, cancellationToken).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    continue;
                }

                await using var stream = await resp.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
                if (doc.RootElement.TryGetProperty("onlineCount", out var ocEl) && ocEl.TryGetInt32(out var oc))
                {
                    counts[realm] = oc;
                }
            }
            catch
            {
            }
        }

        return counts;
    }

    private static List<ControlV2RealmStatus> BuildFourRealmStatuses(
        LauncherOptions options,
        HostSettings? hostSettings,
        GameLauncher? launcher,
        RealmReadiness? readiness,
        IReadOnlyDictionary<string, int> onlineByRealm)
    {
        var baseConnectPort = hostSettings?.ConnectServerPort ?? options.ConnectServerPort;
        var baseAdminPort = hostSettings?.AdminPort ?? (Uri.TryCreate(options.AdminUrl, UriKind.Absolute, out var u) ? u.Port : 8095);
        var s6On = hostSettings?.SeasonSixEnabled ?? launcher?.IsSeasonSixEnabled() ?? options.SeasonSixEnabled;
        var s9On = hostSettings?.SeasonNineEnabled ?? launcher?.IsSeasonNineEnabled() ?? options.SeasonNineEnabled;
        var arenaOn = (hostSettings?.ArenaEnabled ?? launcher?.IsArenaEnabled() ?? options.ArenaEnabled) && s6On && s9On;
        var classicOn = hostSettings?.ClassicEnabled ?? launcher?.IsClassicEnabled() ?? options.ClassicEnabled;

        var rawSnapshots = launcher?.RealmStatusSnapshots(onlineByRealm) ?? [];
        var rows = new List<ControlV2RealmStatus>(HnmoSeasonInstance.AllSeasons.Count);
        foreach (var descriptor in HnmoSeasonInstance.AllSeasons)
        {
            var enabled = descriptor.Key switch
            {
                HnmoSeasonInstance.SeasonSix => s6On,
                HnmoSeasonInstance.SeasonNine => s9On,
                HnmoSeasonInstance.Arena => arenaOn,
                HnmoSeasonInstance.Classic => classicOn,
                _ => false,
            };

            var snap = readiness?.Get(descriptor.Key);
            var running = false;
            var webReady = snap?.WebReady ?? false;
            var desktopReady = snap?.DesktopReady ?? false;
            var state = enabled ? "stopped" : "off";

            foreach (var obj in rawSnapshots)
            {
                var json = JsonSerializer.SerializeToElement(obj);
                if (json.TryGetProperty("season", out var sEl)
                    && string.Equals(sEl.GetString(), descriptor.Key, StringComparison.OrdinalIgnoreCase))
                {
                    running = json.TryGetProperty("running", out var rEl) && rEl.ValueKind == JsonValueKind.True;
                    webReady = json.TryGetProperty("webReady", out var wEl) && wEl.ValueKind == JsonValueKind.True;
                    state = json.TryGetProperty("state", out var stEl) ? stEl.GetString() ?? state : state;
                    break;
                }
            }

            onlineByRealm.TryGetValue(descriptor.Key, out var online);
            rows.Add(new ControlV2RealmStatus(
                descriptor.Key,
                descriptor.Name,
                enabled,
                running,
                webReady,
                desktopReady,
                state,
                online,
                baseConnectPort + descriptor.ConnectPortOffset,
                baseAdminPort + descriptor.AdminPortOffset));
        }

        return rows;
    }
}
