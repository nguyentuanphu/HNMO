using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using HNMO.Interfaces;

internal sealed record ControlAutoStartRequest(bool Enabled);

internal sealed record ControlServiceRequest(string Action);

// InstallId: the host's choice for a backup from another HNMO folder, "takeBackup" or "keepThisFolder" (none: a backup of
// this folder; a backup from another folder is then refused with 409 installIdChoiceRequired).
internal sealed record ControlRestoreRequest(string FileName, string? InstallId = null);

internal sealed record ControlClientUpdatePublishRequest(
    string Version,
    string? MinVersion,
    bool ForceUpdate,
    string? BrandName);

// AdminPassword: sent by older control pages and ignored; the first admin user is made on the admin panel's /users page.
internal sealed record ControlSetupRequest(
    string? AdminPassword,
    string GameName,
    string PublicAddress,
    int WebPort,
    int AdminPort,
    int ConnectServerPort,
    int DatabasePort,
    string Language);

internal static class ControlEndpoints
{
    public static void Map(
        WebApplication app,
        GameLauncher? launcher,
        ControlMaintenanceService? maintenance,
        LauncherOptions options,
        string contentRoot,
        string webRoot,
        HttpClient http,
        ILogger logger,
        PortalOptions? portalOptions = null,
        RealmReadiness? readiness = null)
    {
        var saveDir = Path.GetFullPath(Path.Combine(contentRoot, options.SavePath));
        var setupMarker = Path.Combine(saveDir, "setup-complete.json");

        static bool IsLoopback(HttpContext ctx) => HostOnly.IsHostRequest(ctx);

        bool HasHostToken(HttpContext ctx) => HostOnly.HasHostToken(ctx, options.HostSetupToken);

        static IResult Forbidden() => Results.StatusCode(StatusCodes.Status403Forbidden);

        async Task<IResult> SendControlAsync(HttpContext ctx, string fileName = "control.html")
        {
            var path = Path.Combine(webRoot, fileName);
            if (!File.Exists(path))
            {
                return Results.NotFound();
            }

            ctx.Response.Headers.CacheControl = "no-store";
            ctx.Response.ContentType = "text/html; charset=utf-8";
            await ctx.Response.SendFileAsync(path, ctx.RequestAborted).ConfigureAwait(false);
            return Results.Empty;
        }

        app.MapGet("/control", async (HttpContext ctx) =>
        {
            if (!IsLoopback(ctx))
            {
                return Forbidden();
            }

            ctx.Response.Headers.ContentSecurityPolicy = "frame-ancestors 'none'";
            return await SendControlAsync(ctx, options.Enabled && File.Exists(setupMarker) ? "control-recovery.html" : "control.html").ConfigureAwait(false);
        });

        // The host's way in (i072). HNMO's own window, tray and start scripts open /control#host=<secret> (the part after
        // # never reaches a server or a log); the page sends the secret here and gets it back as a cookie. A page load never
        // hands the secret out, so a reverse proxy on this computer, through which every visitor looks local, gives nothing away.
        app.MapPost("/api/control/claim", (HttpContext ctx) =>
        {
            if (!IsLoopback(ctx)
                || !HostSetupSecret.Matches(ctx.Request.Headers[HostSetupSecret.HeaderName].ToString(), options.HostSetupToken))
            {
                return Forbidden();
            }

            HostOnly.IssueHostTokenCookie(ctx, options.HostSetupToken);
            return Results.Ok(new { ok = true });
        });

        app.MapGet("/control/console", async (HttpContext ctx) =>
        {
            if (!Uri.TryCreate(options.AdminUrl, UriKind.Absolute, out var admin) || !HostOnly.IsAdminFrame(ctx, admin))
            {
                return Forbidden();
            }

            var origin = admin.GetLeftPart(UriPartial.Authority);
            var alternate = new UriBuilder(admin) { Host = admin.Host == "localhost" ? "127.0.0.1" : "localhost" };
            ctx.Response.Headers.ContentSecurityPolicy = $"frame-ancestors {origin} {alternate.Uri.GetLeftPart(UriPartial.Authority)}";
            return await SendControlAsync(ctx).ConfigureAwait(false);
        });

        app.MapGet("/api/control/status", async (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            var dbUp = await ProbeTcpAsync("127.0.0.1", options.DatabasePort, ctx.RequestAborted).ConfigureAwait(false);
            var gameUp = await ProbeTcpAsync("127.0.0.1", options.ConnectServerPort, ctx.RequestAborted).ConfigureAwait(false);
            var adminUp = await ProbeHttpAsync(http, options.AdminUrl, ctx.RequestAborted).ConfigureAwait(false);
            var settings = MaintenanceSettings.Load(saveDir);
            var safeSettings = new MaintenanceSettings
            {
                MaxLogDays = settings.MaxLogDays,
                MaxLogTotalMb = settings.MaxLogTotalMb,
                MaxLogFileMb = settings.MaxLogFileMb,
                DbLogRetentionDays = settings.DbLogRetentionDays,
                AutoBackupEnabled = settings.AutoBackupEnabled,
                AutoBackupHourSydney = settings.AutoBackupHourSydney,
                BackupKeepDaily = settings.BackupKeepDaily,
                BackupKeepWeekly = settings.BackupKeepWeekly,
                BackupKeepMonthly = settings.BackupKeepMonthly,
                VacuumIntervalHours = settings.VacuumIntervalHours,
                LowDiskWarningMb = settings.LowDiskWarningMb,
                AutoRestartOnCrash = settings.AutoRestartOnCrash,
                MaxCrashRestartsPerHour = settings.MaxCrashRestartsPerHour,
                CrashRestartDelaySeconds = settings.CrashRestartDelaySeconds,
                CrashDiscordWebhookUrl = string.Empty,
            };
            var backups = ControlOperations.ListBackups(saveDir);
            var disk = ControlOperations.GetDiskUsage(saveDir, settings.LowDiskWarningMb);
            var incidents = CrashWatchStore.ListIncidents(saveDir);
            var websiteAdminPath = AdminGateway.Current is { } gateway ? await gateway.PathAsync(ctx.RequestAborted).ConfigureAwait(false) : string.Empty;

            // webGame: Season 6.3's web readiness (its server list and game servers' greetings through /relay), not
            // only "the web server runs"; desktopReady: the players' listeners of its endpoint snapshot are bound.
            var s6Readiness = readiness?.Get(HnmoSeasonInstance.SeasonSix);
            var tailscaleIp = HNMO.Web.TailscaleHelper.DetectLocalTailscaleIpv4();
            var tailscaleUrl = tailscaleIp is null ? null : $"http://{tailscaleIp}:{options.WebPort}/";
            var tailscaleQrSvg = tailscaleUrl is null ? null : HNMO.Web.TailscaleHelper.BuildQrSvg(tailscaleUrl);
            return Results.Ok(new
            {
                webGame = s6Readiness?.WebReady ?? true,
                webGameState = s6Readiness?.State,
                webGameReason = s6Readiness?.Reason,
                desktopReady = s6Readiness?.DesktopReady,
                realms = readiness?.All() ?? [],
                realmStatuses = launcher?.RealmStatusSnapshots() ?? [],
                tailscaleUrl,
                tailscaleQrSvg,
                database = dbUp,
                gameServer = gameUp,
                gameServerDownReason = gameUp ? null : launcher?.DownReason,
                secondaryServers = launcher?.SecondaryStatusSnapshots() ?? [],
                adminPanel = adminUp,
                launcherEnabled = options.Enabled,
                isLaunching = launcher?.IsLaunching ?? false,
                lastError = launcher?.LastError,
                setupNeeded = !File.Exists(setupMarker),
                autoStartEnabled = IsAutoStartEnabled(),
                serviceInstalled = IsServiceInstalled(),
                backups,
                backupTotalBytes = backups.Sum(b => b.SizeBytes),
                disk,
                maintenanceSettings = safeSettings,
                crashWatch = new
                {
                    autoRestartOnCrash = settings.AutoRestartOnCrash,
                    maxRestartsPerHour = settings.MaxCrashRestartsPerHour,
                    delaySeconds = settings.CrashRestartDelaySeconds,
                    hasDiscordWebhook = !string.IsNullOrWhiteSpace(settings.CrashDiscordWebhookUrl),
                    unacknowledgedCount = incidents.Count(i => !i.Acknowledged),
                    incidents = incidents.Take(20).ToList(),
                },
                lastAutoBackupSydney = maintenance?.LastAutoBackupSydney,
                lastVacuumSydney = maintenance?.LastVacuumSydney,
                adminUrl = options.AdminUrl,
                websiteAdminPath,
                gameUrl = options.OpenBrowserUrl ?? $"http://localhost:{options.WebPort}/",
                os = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux",
                ports = new
                {
                    web = options.WebPort,
                    admin = Uri.TryCreate(options.AdminUrl, UriKind.Absolute, out var adminUri) ? adminUri.Port : 8095,
                    connectServer = options.ConnectServerPort,
                    database = options.DatabasePort,
                },
            });
        });

        app.MapGet("/api/control/ports", (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            var admin = Uri.TryCreate(options.AdminUrl, UriKind.Absolute, out var address) ? address.Port : 8095;
            var ports = new List<(string Service, int Port)>
            {
                ("web", options.WebPort),
                ("admin", admin),
                ("game", options.ConnectServerPort),
                ("database", options.DatabasePort),
            };
            if (options.ConnectServerPort != 44405)
            {
                ports.Insert(3, ("classic", 44405));
            }

            // The effective endpoints of every Realm (their snapshots): the players' port and the bridge port of each.
            foreach (var realm in readiness?.All() ?? [])
            {
                foreach (var endpoint in realm.Endpoints)
                {
                    var name = $"{realm.Realm} {endpoint.Role}{(endpoint.ServerId is { } id ? " " + id : string.Empty)}";
                    if (!ports.Any(p => p.Port == endpoint.PrimaryPort))
                    {
                        ports.Add((name, endpoint.PrimaryPort));
                    }

                    if (endpoint.BridgePort is { } bridgePort)
                    {
                        ports.Add((name + " bridge", bridgePort));
                    }
                }
            }

            var listeners = System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties()
                .GetActiveTcpListeners().Select(listener => listener.Port).ToHashSet();
            return Results.Ok(ports.Select(port => new
            {
                port.Service,
                port.Port,
                Listening = listeners.Contains(port.Port),
                Owner = listeners.Contains(port.Port) ? PortOwner.Describe(port.Port) : null,
            }));
        });

        app.MapPost("/api/control/start", (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            if (launcher is null)
            {
                return Results.BadRequest(new { message = "Launcher is disabled.", messageKey = "launcherDisabled" });
            }

            _ = Task.Run(() => launcher.StartGameAsync(CancellationToken.None));
            return Results.Ok(new { ok = true });
        });

        app.MapPost("/api/control/seasons/sync", async (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            if (launcher is null)
            {
                return Results.BadRequest(new { message = "Launcher is disabled.", messageKey = "launcherDisabled" });
            }

            var sync = await launcher.SyncSecondaryProgramsAsync(ctx.RequestAborted).ConfigureAwait(false);
            if (readiness is not null)
            {
                _ = Task.Run(() => readiness.ProbeAllAsync(CancellationToken.None));
            }

            // ok: the settings are applied. Whether a started Realm is playable yet is its readiness (it starts as
            // "starting" and isn't offered to web players until its probe passes).
            return Results.Ok(new { ok = true, started = sync.Started, stopped = sync.Stopped, realms = readiness?.All() ?? [], realmStatuses = launcher.RealmStatusSnapshots() });
        });

        app.MapPost("/api/control/realms/{season}/restart", (string season, HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            if (launcher is null)
            {
                return Results.BadRequest(new { message = "Launcher is disabled.", messageKey = "launcherDisabled" });
            }

            var normalized = season.Trim().ToLowerInvariant();
            if (normalized is not ("s6" or "s9" or "arena"))
            {
                return Results.BadRequest(new { message = "Unknown realm.", messageKey = "unknownRealm" });
            }

            _ = Task.Run(() => launcher.RestartRealmAsync(normalized, CancellationToken.None));
            return Results.Ok(new { ok = true, season = normalized });
        });

        app.MapPost("/api/control/stop", async (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            if (launcher is null)
            {
                return Results.BadRequest(new { message = "Launcher is disabled.", messageKey = "launcherDisabled" });
            }

            await launcher.StopGameAsync(ctx.RequestAborted).ConfigureAwait(false);
            return Results.Ok(new { ok = true });
        });

        // "Stop HNMO" (owner's choice 2026-11-21: no console window to close): stops the game, the database and this program.
        app.MapPost("/api/control/shutdown", (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            logger.LogInformation("Stopping HNMO (asked from {Page}).", ctx.Request.Headers.Referer.ToString());
            _ = Task.Run(async () =>
            {
                await Task.Delay(250).ConfigureAwait(false); // let the HTTP response go out first
                launcher?.RequestShutdownStop();
                app.Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();
            });
            return Results.Ok(new { ok = true });
        });

        // HNMO updates (owner's choice, 2026-11-21: the host presses "Update"; Updater.cs). The HNMO folder is the one
        // above the web folder; a folder without manifest.json (a developer's checkout) can't update itself.
        var adminPort = Uri.TryCreate(options.AdminUrl, UriKind.Absolute, out var adminUri) ? adminUri.Port : 8095;
        // The build this launcher runs (version.json when it started), kept apart from what is installed later.
        PackageBuildInfo.CaptureRunning(Path.GetFullPath(Path.Combine(contentRoot, "..")));
        var updater = new HnmoUpdater(Path.GetFullPath(Path.Combine(contentRoot, "..")), saveDir, options.WebPort, adminPort, app.Services.GetRequiredService<IHttpClientFactory>(), logger);

        // The host update flow (owner, 12 Dec 2026; HostUpdateService.cs): a weekly look at the latest file, the banners and
        // the popup, and the install by itself at the host's quiet time through this updater.
        HostUpdateWiring.Map(app, updater, options, saveDir, HasHostToken, logger);
        app.MapGet("/api/control/update", async (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            var check = ctx.Request.Query.ContainsKey("check");
            return Results.Ok(await updater.StatusAsync(check, ctx.RequestAborted).ConfigureAwait(false));
        });

        app.MapPost("/api/control/update", (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            var (ok, message) = updater.Start(() =>
            {
                logger.LogInformation("Stopping HNMO for the update.");
                app.Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();
                return Task.CompletedTask;
            });
            if (!ok)
            {
                logger.LogWarning("Could not start the update: {Reason}", message);
                return Results.BadRequest(new { message, messageKey = "updateFailed" });
            }

            return Results.Ok(new { ok, message });
        });

        app.MapPost("/api/control/restart", (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            if (launcher is null)
            {
                return Results.BadRequest(new { message = "Launcher is disabled.", messageKey = "launcherDisabled" });
            }

            _ = Task.Run(() => launcher.RestartGameAsync(CancellationToken.None));
            return Results.Ok(new { ok = true });
        });

        app.MapGet("/api/control/logs", (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            var logDir = Path.Combine(saveDir, "logs");
            var file = ctx.Request.Query["file"].ToString();
            var q = ctx.Request.Query["q"].ToString();
            var maxLines = int.TryParse(ctx.Request.Query["lines"].ToString(), out var parsed) ? parsed : 200;
            var files = RollingLogWriter.ListLogFiles(logDir);
            if (!string.IsNullOrWhiteSpace(file) || !string.IsNullOrWhiteSpace(q))
            {
                var matched = RollingLogWriter.SearchLines(logDir, string.IsNullOrWhiteSpace(file) ? "all" : file, q, maxLines);
                return Results.Ok(new { files, lines = matched, server = Array.Empty<string>(), database = Array.Empty<string>() });
            }

            var serverLines = ControlOperations.ReadTailLines(Path.Combine(logDir, "server.log"), 120);
            var dbLines = ControlOperations.ReadTailLines(Path.Combine(logDir, "database.log"), 60);
            return Results.Ok(new { files, lines = serverLines.Concat(dbLines).ToArray(), server = serverLines, database = dbLines });
        });

        app.MapGet("/api/control/logs/download", (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            var fileName = ctx.Request.Query["file"].ToString();
            if (string.IsNullOrWhiteSpace(fileName) || fileName.Contains('/') || fileName.Contains('\\') || fileName.Contains("..", StringComparison.Ordinal))
            {
                return Results.BadRequest(new { message = "Invalid log file name.", messageKey = "invalidLog" });
            }

            var path = Path.Combine(saveDir, "logs", fileName);
            if (!File.Exists(path))
            {
                return Results.NotFound(new { message = "Log file not found.", messageKey = "logMissing" });
            }

            var contentType = fileName.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) ? "application/gzip" : "text/plain; charset=utf-8";
            return Results.File(path, contentType, fileName);
        });

        app.MapGet("/api/control/maintenance-settings", (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            return Results.Ok(MaintenanceSettings.Load(saveDir));
        });

        app.MapPost("/api/control/maintenance-settings", (HttpContext ctx, MaintenanceSettings req) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            if (string.Equals(req.CrashDiscordWebhookUrl, "__KEEP__", StringComparison.Ordinal))
            {
                req.CrashDiscordWebhookUrl = MaintenanceSettings.Load(saveDir).CrashDiscordWebhookUrl;
            }

            MaintenanceSettings.Save(saveDir, req);
            launcher?.RotateLogsIfNeeded();
            var cfg = MaintenanceSettings.Load(saveDir);
            ControlOperations.ApplyBackupRetention(saveDir, cfg.BackupKeepDaily, cfg.BackupKeepWeekly, cfg.BackupKeepMonthly);
            return Results.Ok(new
            {
                cfg.MaxLogDays,
                cfg.MaxLogTotalMb,
                cfg.MaxLogFileMb,
                cfg.DbLogRetentionDays,
                cfg.AutoBackupEnabled,
                cfg.AutoBackupHourSydney,
                cfg.BackupKeepDaily,
                cfg.BackupKeepWeekly,
                cfg.BackupKeepMonthly,
                cfg.VacuumIntervalHours,
                cfg.LowDiskWarningMb,
                cfg.AutoRestartOnCrash,
                cfg.MaxCrashRestartsPerHour,
                cfg.CrashRestartDelaySeconds,
                hasDiscordWebhook = !string.IsNullOrWhiteSpace(cfg.CrashDiscordWebhookUrl),
            });
        });

        app.MapPost("/api/control/crash-watch/ack", (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            var cleared = CrashWatchStore.AcknowledgeAll(saveDir);
            return Results.Ok(new { ok = true, cleared });
        });

        app.MapPost("/api/control/vacuum", async (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            if (maintenance is null)
            {
                return Results.BadRequest(new { message = "Maintenance service is unavailable.", messageKey = "maintenanceUnavailable" });
            }

            var result = await maintenance.RunMaintenanceCycleAsync(forceBackup: false, forceVacuum: true, ctx.RequestAborted).ConfigureAwait(false);
            return Results.Ok(result);
        });

        app.MapPost("/api/control/autostart", (HttpContext ctx, ControlAutoStartRequest req) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            try
            {
                SetAutoStart(req.Enabled, contentRoot);
                return Results.Ok(new { enabled = IsAutoStartEnabled() });
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not update auto-start setting.");
                return Results.BadRequest(new { message = ex.Message, messageKey = "autoStartFailed" });
            }
        });

        app.MapPost("/api/control/service", (HttpContext ctx, ControlServiceRequest req) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            try
            {
                ConfigureService(string.Equals(req.Action, "install", StringComparison.OrdinalIgnoreCase), contentRoot);
                return Results.Ok(new { installed = IsServiceInstalled() });
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not configure system service.");
                return Results.BadRequest(new { message = ex.Message, messageKey = "serviceFailed" });
            }
        });

        app.MapPost("/api/control/backup", async (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            Directory.CreateDirectory(saveDir);
            var dumpPath = Path.Combine(saveDir, "backup-db.sql.tmp");
            try
            {
                var dumped = false;
                if (launcher is not null && await ProbeTcpAsync("127.0.0.1", options.DatabasePort, ctx.RequestAborted).ConfigureAwait(false))
                {
                    dumped = await DumpDatabaseAsync(
                        dumpPath,
                        () => RunPgDumpAsync(launcher.PostgresToolPath("pg_dump"), options.DatabasePort, options.DatabasePassword, dumpPath, ctx.RequestAborted),
                        logger).ConfigureAwait(false);
                }
                else
                {
                    TryDeleteFile(dumpPath); // a stale file from a crash is no dump of now
                }

                var cfg = MaintenanceSettings.Load(saveDir);
                var databaseDump = dumped && File.Exists(dumpPath); // the updater starts no update without it (SF1)
                var backup = ControlOperations.CreateBackupZip(saveDir, databaseDump ? dumpPath : null);
                var summary = ControlOperations.ApplyBackupRetention(saveDir, cfg.BackupKeepDaily, cfg.BackupKeepWeekly, cfg.BackupKeepMonthly);
                return Results.Ok(new { backup, summary, databaseDump });
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Backup failed.");
                return Results.BadRequest(new { message = ex.Message, messageKey = "backupFailed" });
            }
            finally
            {
                if (File.Exists(dumpPath))
                {
                    File.Delete(dumpPath);
                }
            }
        });

        app.MapGet("/api/control/backup-origin", (HttpContext ctx, string file) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            try
            {
                var origin = ControlOperations.InspectBackupOrigin(saveDir, file);
                return Results.Ok(new { fromOtherFolder = origin.FromOtherFolder, backupHasInstallId = origin.BackupHasInstallId, thisFolderHasInstallId = origin.ThisFolderHasInstallId });
            }
            catch (Exception ex) when (ex is ArgumentException or FileNotFoundException or InvalidDataException or IOException)
            {
                return Results.BadRequest(new { message = ex.Message, messageKey = "restoreFailed" });
            }
        });

        app.MapPost("/api/control/restore", async (HttpContext ctx, ControlRestoreRequest req) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            InstallIdChoice choice;
            switch (req.InstallId)
            {
                case null or "":
                    choice = InstallIdChoice.NotGiven;
                    break;
                case "takeBackup":
                    choice = InstallIdChoice.TakeBackup;
                    break;
                case "keepThisFolder":
                    choice = InstallIdChoice.KeepThisFolder;
                    break;
                default:
                    return Results.BadRequest(new { message = "installId must be takeBackup or keepThisFolder.", messageKey = "installIdChoiceInvalid" });
            }

            try
            {
                // Asked before anything stops: a backup from another folder needs the host's choice of install id. Looked at
                // before the restore, which may take the backup's install id (an update waiting for its save game asks; SF2).
                var fromOtherFolder = ControlOperations.InspectBackupOrigin(saveDir, req.FileName).FromOtherFolder;
                if (choice == InstallIdChoice.NotGiven && fromOtherFolder)
                {
                    return Results.Conflict(new { message = new InstallIdChoiceRequiredException().Message, messageKey = "installIdChoiceRequired", fromOtherFolder = true });
                }

                if (launcher is not null)
                {
                    await launcher.StopGameAsync(ctx.RequestAborted).ConfigureAwait(false);
                }

                var sqlPath = ControlOperations.RestoreBackupZip(saveDir, req.FileName, choice);
                logger.LogInformation("Restored {File} (install id choice: {Choice}).", req.FileName, choice);
                SyncLiveOptionsFromSavedSettings(saveDir, options, portalOptions);
                var dbRestored = false;
                if (sqlPath is not null && File.Exists(sqlPath))
                {
                    try
                    {
                        if (launcher is not null && options.Enabled)
                        {
                            await launcher.RestoreDatabaseSqlAsync(sqlPath, ctx.RequestAborted).ConfigureAwait(false);
                            dbRestored = true;
                        }
                    }
                    finally
                    {
                        File.Delete(sqlPath);
                    }
                }

                if (dbRestored)
                {
                    // An update waiting for its save game from before takes this one only if it is that save game (SF2); then
                    // its game server may start (nit a: marked here, so no Start runs it on the newer database before).
                    UpdateApplier.SaveRestored(Path.GetFullPath(Path.Combine(contentRoot, "..")), req.FileName, fromOtherFolder);
                }

                return Results.Ok(new { ok = true, dbRestored, message = dbRestored ? "Backup and database restored. Start HNMO to play." : "Save files restored. Start HNMO to use the restored save." });
            }
            catch (Exception ex)
            {
                return RestoreFailure(ex, logger);
            }
        });

        app.MapGet("/api/control/updates", async (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            try
            {
                // The newest release as the HNMO developer published it on the hub (no link to where HNMO is built).
                if (DeveloperHubAddress.LatestRelease is not { Length: > 0 } latestUrl)
                {
                    return Results.BadRequest(new { message = "Update checks are off on this server.", messageKey = "updateDisabled" });
                }

                using var request = new HttpRequestMessage(HttpMethod.Get, latestUrl);
                request.Headers.UserAgent.ParseAdd("HNMO-Control");
                using var response = await http.SendAsync(request, ctx.RequestAborted).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    logger.LogWarning("Release check returned HTTP {StatusCode}.", (int)response.StatusCode);
                    return Results.BadRequest(new
                    {
                        message = response.StatusCode == System.Net.HttpStatusCode.NotFound ? "No release published yet." : $"The update check answered {(int)response.StatusCode}.",
                        messageKey = response.StatusCode == System.Net.HttpStatusCode.NotFound ? "noRelease" : "releaseCheckFailed",
                    });
                }

                var json = await response.Content.ReadAsStringAsync(ctx.RequestAborted).ConfigureAwait(false);
                var stampFile = Path.Combine(webRoot, ".hnmo-build");
                var localStamp = File.Exists(stampFile) ? File.ReadAllText(stampFile).Trim() : null;
                return Results.Ok(ControlOperations.ParseRelease(json, localStamp));
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { message = ex.Message, messageKey = "releaseCheckFailed" });
            }
        });

        app.MapPost("/api/control/setup", async (HttpContext ctx, ControlSetupRequest req) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            int[] ports = [req.WebPort, req.AdminPort, req.ConnectServerPort, req.DatabasePort];
            if (ports.Any(p => p is < 1 or > 65535) || ports.Distinct().Count() != ports.Length)
            {
                return Results.BadRequest(new { message = "Ports must be unique numbers between 1 and 65535.", messageKey = "invalidPorts" });
            }

            Directory.CreateDirectory(saveDir);
            var publicAddr = string.IsNullOrWhiteSpace(req.PublicAddress) ? "localhost" : req.PublicAddress.Trim();
            // Only the wizard's own fields change: whatever else the host has set before (database password,
            // relay hosts, paths) stays in the file.
            var settingsPath = Path.Combine(saveDir, "hnmo-settings.json");
            System.Text.Json.Nodes.JsonObject settings;
            try
            {
                settings = File.Exists(settingsPath)
                    ? System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(settingsPath, ctx.RequestAborted).ConfigureAwait(false)) as System.Text.Json.Nodes.JsonObject ?? []
                    : [];
            }
            catch (JsonException)
            {
                settings = [];
            }

            settings["WebPort"] = req.WebPort;
            settings["AdminPort"] = req.AdminPort;
            settings["ConnectServerPort"] = req.ConnectServerPort;
            settings["DatabasePort"] = req.DatabasePort;
            settings["PublicAddress"] = publicAddr;
            settings["WebUrls"] = $"http://0.0.0.0:{req.WebPort}";
            settings["OpenBrowserUrl"] = $"http://{publicAddr}:{req.WebPort}/";
            settings["LauncherEnabled"] = true;
            var settingsJson = settings.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(settingsPath, settingsJson, ctx.RequestAborted).ConfigureAwait(false);
            options.SettingsFilePath = settingsPath;
            options.WebPort = req.WebPort;
            options.AdminUrl = $"http://127.0.0.1:{req.AdminPort}";
            options.ConnectServerPort = req.ConnectServerPort;
            options.DatabasePort = req.DatabasePort;
            options.OpenBrowserUrl = $"http://{publicAddr}:{req.WebPort}/";
            if (portalOptions is not null)
            {
                portalOptions.ConnectServerPort = req.ConnectServerPort;
                portalOptions.ApiBaseUrl = options.AdminUrl;
            }

            var setupPayload = JsonSerializer.Serialize(new
            {
                gameName = string.IsNullOrWhiteSpace(req.GameName) ? "HNMO" : req.GameName.Trim(),
                language = req.Language is "vi" ? "vi" : "en",
                completedUtc = DateTimeOffset.UtcNow,
            });
            await File.WriteAllTextAsync(setupMarker, setupPayload, ctx.RequestAborted).ConfigureAwait(false);

            if (launcher is not null)
            {
                _ = Task.Run(() => launcher.StartGameAsync(CancellationToken.None));
            }

            return Results.Ok(new { ok = true });
        });

        // Public host-branded desktop client update endpoints (i130).
        app.MapGet("/api/client-update/manifest.json", () =>
        {
            var manifest = HNMO.Web.ClientUpdateService.ReadManifest(saveDir);
            return manifest is null ? Results.NotFound() : Results.Ok(manifest);
        });

        app.MapGet("/api/client-update/files/{**path}", (string? path) =>
        {
            var resolved = HNMO.Web.ClientUpdateService.TryResolveFile(saveDir, path);
            return resolved is null
                ? Results.NotFound()
                : Results.File(resolved, "application/octet-stream");
        });

        // Host control endpoints for managing published desktop client updates (i130).
        app.MapGet("/api/control/client-update", (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            var filesRoot = HNMO.Web.ClientUpdateService.FilesRoot(saveDir);
            var stagedFileCount = Directory.Exists(filesRoot)
                ? Directory.EnumerateFiles(filesRoot, "*", SearchOption.AllDirectories).Count()
                : 0;
            var manifest = HNMO.Web.ClientUpdateService.ReadManifest(saveDir);
            return Results.Ok(new
            {
                filesDir = filesRoot,
                stagedFileCount,
                manifest,
            });
        });

        app.MapPost("/api/control/client-update/publish", (HttpContext ctx, ControlClientUpdatePublishRequest req) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            if (req is null || string.IsNullOrWhiteSpace(req.Version))
            {
                return Results.BadRequest(new { error = "Version is required." });
            }

            var manifest = HNMO.Web.ClientUpdateService.Publish(
                saveDir,
                req.Version,
                req.MinVersion,
                req.ForceUpdate,
                req.BrandName);
            return Results.Ok(new
            {
                ok = true,
                filesDir = HNMO.Web.ClientUpdateService.FilesRoot(saveDir),
                manifest,
            });
        });

        app.MapPost("/api/auto-error", async (HttpContext ctx) =>
        {
            if (ctx.Request.ContentLength is > 512)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }

            using var reader = new StreamReader(ctx.Request.Body, leaveOpen: true);
            var buffer = new char[513];
            var read = await reader.ReadBlockAsync(buffer, 0, buffer.Length).ConfigureAwait(false);
            if (read <= 0 || read > 512)
            {
                return Results.BadRequest();
            }

            try
            {
                using var doc = JsonDocument.Parse(new string(buffer, 0, read));
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    return Results.BadRequest();
                }

                var kind = root.TryGetProperty("kind", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : null;
                var fingerprint = root.TryGetProperty("fingerprint", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : null;
                var version = root.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : string.Empty;
                var browser = root.TryGetProperty("browser", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() : string.Empty;
                var os = root.TryGetProperty("os", out var o) && o.ValueKind == JsonValueKind.String ? o.GetString() : string.Empty;
                if (kind is not ("webgl" or "error" or "rejection" or "packet" or "disconnect") || string.IsNullOrWhiteSpace(fingerprint) || fingerprint.Length > 200)
                {
                    return Results.BadRequest();
                }

                app.Logger.LogWarning(
                    "Web client pre-auth auto-error: kind={Kind} fingerprint={Fingerprint} version={Version} browser={Browser} os={Os}",
                    kind,
                    fingerprint,
                    version,
                    browser,
                    os);
                return Results.NoContent();
            }
            catch (JsonException)
            {
                return Results.BadRequest();
            }
        });
    }

    /// <summary>
    /// The answer to a restore that failed. A backup that turns out to need the host's choice of install id only once the
    /// game is stopped (it changed, or this folder lost its install id, between the check and the restore) is 409
    /// <c>installIdChoiceRequired</c>, like the check before; anything else is 400 <c>restoreFailed</c>.
    /// </summary>
    /// <param name="ex">The failure.</param>
    /// <param name="logger">The log.</param>
    /// <returns>The answer.</returns>
    internal static IResult RestoreFailure(Exception ex, ILogger logger)
    {
        if (ex is InstallIdChoiceRequiredException)
        {
            return Results.Conflict(new { message = ex.Message, messageKey = "installIdChoiceRequired", fromOtherFolder = true });
        }

        logger.LogError(ex, "Restore failed.");
        return Results.BadRequest(new { message = ex.Message, messageKey = "restoreFailed" });
    }

    private static async Task<bool> ProbeTcpAsync(string host, int port, CancellationToken cancellationToken)
    {
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(host, port, cancellationToken).AsTask().WaitAsync(TimeSpan.FromMilliseconds(500), cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void SyncLiveOptionsFromSavedSettings(string saveDir, LauncherOptions options, PortalOptions? portalOptions)
    {
        var settingsPath = Path.Combine(saveDir, "hnmo-settings.json");
        if (!File.Exists(settingsPath))
        {
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(settingsPath));
            var root = doc.RootElement;
            options.SettingsFilePath = settingsPath;
            if (root.TryGetProperty("WebPort", out var wp) && wp.TryGetInt32(out var webPort) && webPort > 0)
            {
                options.WebPort = webPort;
            }

            if (root.TryGetProperty("AdminPort", out var ap) && ap.TryGetInt32(out var adminPort) && adminPort > 0)
            {
                options.AdminUrl = $"http://127.0.0.1:{adminPort}";
                if (portalOptions is not null)
                {
                    portalOptions.ApiBaseUrl = options.AdminUrl;
                }
            }

            if (root.TryGetProperty("ConnectServerPort", out var cp) && cp.TryGetInt32(out var connectPort) && connectPort > 0)
            {
                options.ConnectServerPort = connectPort;
                if (portalOptions is not null)
                {
                    portalOptions.ConnectServerPort = connectPort;
                }
            }

            if (root.TryGetProperty("DatabasePort", out var dp) && dp.TryGetInt32(out var dbPort) && dbPort > 0)
            {
                options.DatabasePort = dbPort;
            }

            if (root.TryGetProperty("OpenBrowserUrl", out var ob) && ob.GetString() is { Length: > 0 } openUrl)
            {
                options.OpenBrowserUrl = openUrl;
            }
        }
        catch
        {
            // Keep existing in-memory options if a restored file is malformed.
        }
    }

    private static async Task<bool> ProbeHttpAsync(HttpClient http, string url, CancellationToken cancellationToken)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken).WaitAsync(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
            return (int)res.StatusCode < 500;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Runs a database dump into <paramref name="dumpPath"/>: true only when it ended without error. pg_dump creates its file
    /// before it is done, so a file that exists proves nothing (SF1): an old file goes first and a failed run's partial file is deleted.
    /// </summary>
    internal static async Task<bool> DumpDatabaseAsync(string dumpPath, Func<Task> run, ILogger logger)
    {
        TryDeleteFile(dumpPath);
        try
        {
            await run().ConfigureAwait(false);
            return File.Exists(dumpPath);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Skipping pg_dump during backup.");
            TryDeleteFile(dumpPath);
            return false;
        }
    }

    internal static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a file that stays is not counted as a dump: the caller goes by DumpDatabaseAsync's answer
        }
    }

    internal static async Task RunPgDumpAsync(string pgDumpPath, int port, string password, string outFile, CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo(pgDumpPath)
        {
            UseShellExecute = false,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("-h");
        psi.ArgumentList.Add("127.0.0.1");
        psi.ArgumentList.Add("-p");
        psi.ArgumentList.Add(port.ToString());
        psi.ArgumentList.Add("-U");
        psi.ArgumentList.Add("postgres");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add(outFile);
        psi.ArgumentList.Add("hnmo");
        psi.Environment["PGPASSWORD"] = password;
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("pg_dump could not start.");
        await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        if (proc.ExitCode != 0)
        {
            var err = await proc.StandardError.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException($"pg_dump failed: {err}");
        }
    }

    private static bool IsAutoStartEnabled()
    {
        if (OperatingSystem.IsLinux())
        {
            return File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "autostart", "hnmo.desktop"));
        }

        if (OperatingSystem.IsMacOS())
        {
            return File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents", "com.hnmo.launcher.plist"));
        }

        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var proc = Process.Start(new ProcessStartInfo("reg.exe", "query \"HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run\" /v HNMO")
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                });
                proc?.WaitForExit(3000);
                return proc?.ExitCode == 0;
            }
            catch
            {
                return false;
            }
        }

        return false;
    }

    private static void SetAutoStart(bool enabled, string contentRoot)
    {
        var exe = Environment.ProcessPath ?? Path.Combine(contentRoot, "HNMO");
        if (OperatingSystem.IsWindows())
        {
            var args = enabled
                ? $"add \"HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run\" /v HNMO /t REG_SZ /d \"\\\"{exe}\\\"\" /f"
                : "delete \"HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run\" /v HNMO /f";
            RunSystemTool("reg.exe", args);
        }
        else if (OperatingSystem.IsLinux())
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "autostart");
            var desktop = Path.Combine(dir, "hnmo.desktop");
            if (enabled)
            {
                Directory.CreateDirectory(dir);
                File.WriteAllText(desktop, $"[Desktop Entry]\nType=Application\nName=HNMO\nExec=\"{exe}\"\nPath={contentRoot}\nTerminal=false\n");
            }
            else if (File.Exists(desktop))
            {
                File.Delete(desktop);
            }
        }
        else if (OperatingSystem.IsMacOS())
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents");
            var plist = Path.Combine(dir, "com.hnmo.launcher.plist");
            if (enabled)
            {
                Directory.CreateDirectory(dir);
                File.WriteAllText(plist, $"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n<plist version=\"1.0\"><dict><key>Label</key><string>com.hnmo.launcher</string><key>ProgramArguments</key><array><string>{exe}</string></array><key>WorkingDirectory</key><string>{contentRoot}</string><key>RunAtLoad</key><true/></dict></plist>\n");
            }
            else if (File.Exists(plist))
            {
                File.Delete(plist);
            }
        }
    }

    private static bool IsServiceInstalled()
    {
        if (OperatingSystem.IsLinux())
        {
            return File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "systemd", "user", "hnmo.service"));
        }

        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var proc = Process.Start(new ProcessStartInfo("sc.exe", "query HNMO")
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                });
                proc?.WaitForExit(3000);
                return proc?.ExitCode == 0;
            }
            catch
            {
                return false;
            }
        }

        return false;
    }

    internal static (string Exe, string ArgsPrefix) BuildLaunchTarget(string contentRoot, string? processPath = null)
    {
        var exe = processPath ?? Environment.ProcessPath ?? Path.Combine(contentRoot, "HNMO");
        var fileName = Path.GetFileNameWithoutExtension(exe);
        if (string.Equals(fileName, "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            var dll = Path.Combine(contentRoot, "HNMO.dll");
            return (exe, $"\"{dll}\" ");
        }

        return (exe, string.Empty);
    }

    internal static string BuildWindowsServiceBinPath(string contentRoot, string? processPath = null)
    {
        var (exe, argsPrefix) = BuildLaunchTarget(contentRoot, processPath);
        return $"\\\"{exe}\\\" {argsPrefix}--contentRoot \\\"{contentRoot}\\\" --service";
    }

    private static void ConfigureService(bool install, string contentRoot)
    {
        var (exe, argsPrefix) = BuildLaunchTarget(contentRoot);
        if (OperatingSystem.IsWindows())
        {
            if (install)
            {
                var binPath = BuildWindowsServiceBinPath(contentRoot);
                RunElevatedSystemTool("sc.exe", $"create HNMO binPath= \"{binPath}\" start= auto");
            }
            else
            {
                RunElevatedSystemTool("sc.exe", "delete HNMO");
            }
        }
        else if (OperatingSystem.IsLinux())
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "systemd", "user");
            var unit = Path.Combine(dir, "hnmo.service");
            if (install)
            {
                Directory.CreateDirectory(dir);
                File.WriteAllText(unit, $"[Unit]\nDescription=HNMO Game Server & Web Bridge\nAfter=network.target\n\n[Service]\nWorkingDirectory={contentRoot}\nExecStart=\"{exe}\" {argsPrefix}--contentRoot \"{contentRoot}\" --service\nRestart=on-failure\n\n[Install]\nWantedBy=default.target\n");
                RunSystemTool("systemctl", "--user daemon-reload");
                RunSystemTool("systemctl", "--user enable hnmo.service");
            }
            else
            {
                if (File.Exists(unit))
                {
                    RunSystemTool("systemctl", "--user disable hnmo.service");
                    File.Delete(unit);
                    RunSystemTool("systemctl", "--user daemon-reload");
                }
            }
        }
        else
        {
            throw new PlatformNotSupportedException("System service installation is supported on Windows and Linux.");
        }
    }

    private static void RunElevatedSystemTool(string fileName, string arguments)
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo(fileName, arguments)
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            }) ?? throw new InvalidOperationException($"{fileName} could not start.");
            proc.WaitForExit(15_000);
            if (proc.ExitCode != 0)
            {
                throw new InvalidOperationException($"{fileName} exited with code {proc.ExitCode}.");
            }
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new InvalidOperationException("Administrator permission prompt was cancelled.", ex);
        }
    }

    private static void RunSystemTool(string fileName, string arguments)
    {
        using var proc = Process.Start(new ProcessStartInfo(fileName, arguments)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        }) ?? throw new InvalidOperationException($"{fileName} could not start.");
        proc.WaitForExit(10_000);
        if (proc.ExitCode != 0)
        {
            var err = proc.StandardError.ReadToEnd();
            var output = proc.StandardOutput.ReadToEnd();
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(err) ? output : err);
        }
    }
}
