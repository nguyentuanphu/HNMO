using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using HNMO.Interfaces;

internal sealed record HostWindowMessageDto(string? Season, string? PlayerName, string Message);

internal sealed record HostWindowKickDto(string? Season, string PlayerName);

internal sealed record HostWindowToggleDto(bool Enabled);

internal sealed record HostWindowCountdownDto(int Minutes);

internal sealed record HostRecentEvent(string Time, string Message);

internal static class HostRecentEvents
{
    private const int MaxEntries = 24;
    private static readonly object Gate = new();
    private static readonly List<HostRecentEvent> Entries = [];

    public static TimeZoneInfo ResolveTimeZone(string? settingsFilePath, TimeZoneInfo? fallbackTimeZone = null)
    {
        if (!string.IsNullOrWhiteSpace(settingsFilePath))
        {
            var settings = HostSettingsStore.TryLoad(settingsFilePath);
            if (!string.IsNullOrWhiteSpace(settings?.TimeZoneId))
            {
                return HostSettings.ResolveTimeZone(settings.TimeZoneId);
            }
        }

        return fallbackTimeZone ?? TimeZoneInfo.Local;
    }

    public static void Record(
        string message,
        string? settingsFilePath = null,
        DateTimeOffset? utcNow = null,
        TimeZoneInfo? fallbackTimeZone = null)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        var tz = ResolveTimeZone(settingsFilePath, fallbackTimeZone);
        var localTime = TimeZoneInfo.ConvertTime(utcNow ?? DateTimeOffset.UtcNow, tz);
        var hhmm = localTime.ToString("HH:mm", CultureInfo.InvariantCulture);
        lock (Gate)
        {
            Entries.Insert(0, new HostRecentEvent(hhmm, message.Trim()));
            if (Entries.Count > MaxEntries)
            {
                Entries.RemoveRange(MaxEntries, Entries.Count - MaxEntries);
            }
        }
    }

    public static void ClearForTests()
    {
        lock (Gate)
        {
            Entries.Clear();
        }
    }

    public static IReadOnlyList<object> Snapshot(string saveDir, int max = 8)
    {
        List<HostRecentEvent> items;
        lock (Gate)
        {
            items = Entries.Take(max).ToList();
        }

        if (items.Count < max)
        {
            var restoreLog = Path.Combine(saveDir, ControlOperations.RestoreLogRelativePath);
            if (File.Exists(restoreLog))
            {
                foreach (var line in ControlOperations.ReadTailLines(restoreLog, max - items.Count).Reverse())
                {
                    if (line.Length >= 16 && line[10] == ' ')
                    {
                        items.Add(new HostRecentEvent(line.Substring(11, 5), line));
                    }
                    else
                    {
                        items.Add(new HostRecentEvent("--:--", line));
                    }
                }
            }
        }

        return items.Take(max).Select(e => (object)new { time = e.Time, message = e.Message }).ToList();
    }
}

internal static class HostRestartCountdown
{
    private static readonly object Gate = new();
    private static CancellationTokenSource? _cts;
    private static DateTimeOffset? _targetUtc;
    private static int? _totalMinutes;

    public static object Status()
    {
        lock (Gate)
        {
            var active = _cts is not null && _targetUtc is not null;
            return new
            {
                active,
                minutes = active ? _totalMinutes : null,
                targetUtc = _targetUtc,
                remainingSeconds = _targetUtc is { } t ? Math.Max(0, (int)(t - DateTimeOffset.UtcNow).TotalSeconds) : (int?)null,
            };
        }
    }

    public static IReadOnlyList<int> NoticeMinutesFor(int totalMinutes) => totalMinutes switch
    {
        30 => [30, 15, 10, 5, 1, 0],
        10 => [10, 5, 1, 0],
        _ => [5, 1, 0],
    };

    public static void Cancel()
    {
        lock (Gate)
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;
            _targetUtc = null;
            _totalMinutes = null;
        }
    }

    public static void Start(
        int totalMinutes,
        Func<int, CancellationToken, Task> sendNoticeAsync,
        Func<CancellationToken, Task> restartAllAsync)
    {
        CancellationToken token;
        CancellationTokenSource myCts;
        lock (Gate)
        {
            _cts?.Cancel();
            _cts?.Dispose();
            myCts = new CancellationTokenSource();
            _cts = myCts;
            _totalMinutes = totalMinutes;
            _targetUtc = DateTimeOffset.UtcNow.AddMinutes(totalMinutes);
            token = myCts.Token;
        }

        var schedule = NoticeMinutesFor(totalMinutes);
        _ = Task.Run(async () =>
        {
            try
            {
                for (var i = 0; i < schedule.Count; i++)
                {
                    var min = schedule[i];
                    await sendNoticeAsync(min, token).ConfigureAwait(false);
                    if (i + 1 < schedule.Count)
                    {
                        var waitMinutes = min - schedule[i + 1];
                        if (waitMinutes > 0)
                        {
                            await Task.Delay(TimeSpan.FromMinutes(waitMinutes), token).ConfigureAwait(false);
                        }
                    }
                }

                await restartAllAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                lock (Gate)
                {
                    if (ReferenceEquals(_cts, myCts))
                    {
                        _cts = null;
                        _targetUtc = null;
                        _totalMinutes = null;
                    }
                }

                myCts.Dispose();
            }
        });
    }
}

internal sealed record ControlAutoStartRequest(bool Enabled);

internal sealed record ControlServiceRequest(string Action);

// InstallId: the host's choice for a backup from another HNMO folder, "takeBackup" or "keepThisFolder" (none: a backup of
// this folder; a backup from another folder is then refused with 409 installIdChoiceRequired).
internal sealed record ControlRestoreRequest(string FileName, string? InstallId = null, bool AllowMissingRealms = false);

internal sealed record ControlSnapshotActionRequest(string SnapshotId);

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
    string Language,
    string? GameAddress = null,
    int? GameAddressRefreshSeconds = null);

internal sealed record ControlRouteDecision(string? RedirectUrl, string? HtmlFile);

internal static class ControlEndpoints
{
    internal static string? ResolveInternetPlayUrl(
        HostSettings? hostSettings,
        int webPort,
        IReadOnlyList<JsonElement> snapshots,
        string? openBrowserUrl = null)
    {
        var scheme = !string.IsNullOrWhiteSpace(openBrowserUrl)
            && openBrowserUrl.TrimStart().StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                ? "https"
                : "http";

        static bool IsLocalOrPlaceholder(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return true;
            }

            var v = value.Trim();
            return v.Equals("public", StringComparison.OrdinalIgnoreCase)
                || v.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                || v.Equals("::1", StringComparison.OrdinalIgnoreCase)
                || v.Equals("0.0.0.0", StringComparison.Ordinal)
                || v.Equals("::", StringComparison.Ordinal)
                || v.Equals("127.127.127.127", StringComparison.Ordinal)
                || v.StartsWith("127.", StringComparison.Ordinal);
        }

        var gameAddr = hostSettings?.GameAddress?.Trim();
        if (!IsLocalOrPlaceholder(gameAddr))
        {
            return $"{scheme}://{gameAddr}:{webPort}/";
        }

        var pubRaw = hostSettings?.PublicAddress?.Trim();
        if (!string.IsNullOrWhiteSpace(pubRaw))
        {
            if (Uri.TryCreate(pubRaw, UriKind.Absolute, out var pubUri)
                && (pubUri.Scheme == Uri.UriSchemeHttp || pubUri.Scheme == Uri.UriSchemeHttps)
                && !IsLocalOrPlaceholder(pubUri.Host))
            {
                return $"{pubUri.Scheme}://{pubUri.Authority}/";
            }

            if (!IsLocalOrPlaceholder(pubRaw))
            {
                return $"{scheme}://{pubRaw}:{webPort}/";
            }
        }

        if (string.Equals(gameAddr, "public", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var snap in snapshots)
            {
                if (snap.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                if (snap.TryGetProperty("endpoints", out var endpointsEl) && endpointsEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var ep in endpointsEl.EnumerateArray())
                    {
                        if (ep.ValueKind == JsonValueKind.Object
                            && ep.TryGetProperty("advertisedHost", out var hostEl)
                            && hostEl.ValueKind == JsonValueKind.String)
                        {
                            var advertised = hostEl.GetString()?.Trim();
                            if (!IsLocalOrPlaceholder(advertised))
                            {
                                return $"{scheme}://{advertised}:{webPort}/";
                            }
                        }
                    }
                }
            }
        }

        return null;
    }
    internal static async Task<ControlRouteDecision> ResolveControlPageAsync(
        bool launcherEnabled,
        bool setupMarkerExists,
        string adminUrl,
        Func<string, Task<bool>> probeAdminAsync)
    {
        if (launcherEnabled && setupMarkerExists)
        {
            if (await probeAdminAsync(adminUrl).ConfigureAwait(false)
                && Uri.TryCreate(adminUrl, UriKind.Absolute, out var adminUri))
            {
                var target = new UriBuilder(adminUri) { Path = "/server-control" }.Uri.AbsoluteUri;
                return new ControlRouteDecision(target, null);
            }

            return new ControlRouteDecision(null, "control-recovery.html");
        }

        return new ControlRouteDecision(null, "control.html");
    }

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
        RealmReadiness? readiness = null,
        HubLinkService? hubLinkService = null)
    {
        var saveDir = Path.GetFullPath(Path.Combine(contentRoot, options.SavePath));
        var setupMarker = Path.Combine(saveDir, "setup-complete.json");
        var hostStopping = app.Services.GetService<IHostApplicationLifetime>()?.ApplicationStopping ?? CancellationToken.None;
        var tunnel = new CloudflaredTunnelService(contentRoot, logger);
        app.Lifetime.ApplicationStopping.Register(tunnel.Dispose);

        static IEnumerable<string> ActiveAdminTargets(LauncherOptions opts)
        {
            var live = !string.IsNullOrWhiteSpace(opts.SettingsFilePath)
                ? HostSettingsStore.TryLoad(opts.SettingsFilePath)
                : null;
            static string UrlAt(string baseUrl, int offset, int? overridePort)
            {
                var p = overridePort is > 0 ? overridePort.Value : (Uri.TryCreate(baseUrl, UriKind.Absolute, out var u) ? u.Port : 8095);
                return new UriBuilder(baseUrl) { Port = p + offset }.Uri.ToString().TrimEnd('/');
            }

            var s6 = live?.SeasonSixEnabled ?? opts.SeasonSixEnabled;
            var s9 = live?.SeasonNineEnabled ?? opts.SeasonNineEnabled;
            var arena = (live?.ArenaEnabled ?? opts.ArenaEnabled) && s6 && s9;
            if (s6)
            {
                yield return UrlAt(opts.AdminUrl, 0, live?.AdminPort);
            }

            if (s9)
            {
                yield return UrlAt(opts.AdminUrl, 1, live?.AdminPort);
            }

            if (arena)
            {
                yield return UrlAt(opts.AdminUrl, 2, live?.AdminPort);
            }

            if (live?.ClassicEnabled ?? opts.ClassicEnabled)
            {
                yield return opts.ClassicAdminUrl;
            }
        }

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

            var decision = await ResolveControlPageAsync(
                options.Enabled,
                File.Exists(setupMarker),
                launcher?.PrimaryAdminUrl ?? options.PrimaryAdminUrl,
                url => ProbeHttpAsync(http, url, ctx.RequestAborted)).ConfigureAwait(false);
            if (decision.RedirectUrl is not null)
            {
                ctx.Response.Headers.CacheControl = "no-store";
                return Results.Redirect(decision.RedirectUrl);
            }

            ctx.Response.Headers.ContentSecurityPolicy = "frame-ancestors 'none'";
            return await SendControlAsync(ctx, decision.HtmlFile!).ConfigureAwait(false);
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

        app.MapGet("/api/control/status", async (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            var primaryConnectPort = launcher?.PrimaryConnectServerPort ?? options.PrimaryConnectServerPort;
            var primaryAdminUrl = launcher?.PrimaryAdminUrl ?? options.PrimaryAdminUrl;
            var primarySeason = (launcher?.IsSeasonSixEnabled() ?? options.SeasonSixEnabled)
                ? HnmoSeasonInstance.SeasonSix
                : (launcher?.IsSeasonNineEnabled() ?? options.SeasonNineEnabled)
                    ? HnmoSeasonInstance.SeasonNine
                    : (launcher?.IsClassicEnabled() ?? options.ClassicEnabled)
                        ? HnmoSeasonInstance.Classic
                        : HnmoSeasonInstance.SeasonSix;
            var liveStatusSettings = string.IsNullOrWhiteSpace(options.SettingsFilePath) ? null : HostSettingsStore.TryLoad(options.SettingsFilePath);
            var statusDb = GameLauncher.ResolveDatabaseSettings(options, liveStatusSettings);
            var dbUp = await ProbeTcpAsync(statusDb.Host, statusDb.Port, ctx.RequestAborted).ConfigureAwait(false);
            var gameUp = await ProbeTcpAsync("127.0.0.1", primaryConnectPort, ctx.RequestAborted).ConfigureAwait(false);
            var adminUp = await ProbeHttpAsync(http, primaryAdminUrl, ctx.RequestAborted).ConfigureAwait(false);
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

            // webGame: active primary realm's web readiness (its server list and game servers' greetings through /relay), not
            // only "the web server runs"; desktopReady: the players' listeners of its endpoint snapshot are bound.
            var s6Readiness = readiness?.Get(primarySeason);
            var tailscaleIp = HNMO.Web.TailscaleHelper.DetectLocalTailscaleIpv4();
            var tailscaleUrl = tailscaleIp is null ? null : $"http://{tailscaleIp}:{options.WebPort}/";
            var tailscaleQrSvg = tailscaleUrl is null ? null : HNMO.Web.TailscaleHelper.BuildQrSvg(tailscaleUrl);
            var hubLinked = launcher?.IsHubAccountLinked()
                ?? new HNMO.Integrity.SeasonAdmissionService(saveDir).GetLinkStatus().IsLinked;
            return Results.Ok(new
            {
                webGame = s6Readiness?.WebReady ?? true,
                webGameState = s6Readiness?.State,
                webGameReason = s6Readiness?.Reason,
                desktopReady = s6Readiness?.DesktopReady,
                hubLinked,
                maxConcurrentSeasons = SeasonAdmissionRules.MaxPlayableSeasons(hubLinked),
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
                lastShutdown = launcher?.LastShutdown ?? GameLauncher.TryReadLastShutdown(saveDir),
                operations = launcher?.RecentOperations() ?? [],
                restoreSnapshots = launcher?.PruneAndListPendingSnapshots()
                    ?? ControlOperations.PruneAndListPendingRestoreSnapshots(saveDir),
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
                adminUrl = primaryAdminUrl,
                websiteAdminPath,
                gameUrl = options.OpenBrowserUrl ?? $"http://localhost:{options.WebPort}/",
                os = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux",
                ports = new
                {
                    web = options.WebPort,
                    admin = Uri.TryCreate(primaryAdminUrl, UriKind.Absolute, out var adminUri) ? adminUri.Port : 8095,
                    connectServer = primaryConnectPort,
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

            var primaryAdmin = launcher?.PrimaryAdminUrl ?? options.PrimaryAdminUrl;
            var primaryConnect = launcher?.PrimaryConnectServerPort ?? options.PrimaryConnectServerPort;
            var admin = Uri.TryCreate(primaryAdmin, UriKind.Absolute, out var address) ? address.Port : 8095;
            var ports = new List<(string Service, int Port)>
            {
                ("web", options.WebPort),
                ("admin", admin),
                ("game", primaryConnect),
                ("database", options.DatabasePort),
            };
            if (primaryConnect != 44405)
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

        static IResult ToOperationHttpResult(ControlOperationResult op) => op.State switch
        {
            "done" => Results.Ok(op),
            "accepted" => Results.Accepted($"/api/control/operations/{op.OperationId}", op),
            _ => Results.Json(op, statusCode: op.HttpStatusCode == StatusCodes.Status200OK ? StatusCodes.Status409Conflict : op.HttpStatusCode),
        };

        app.MapGet("/api/control/operations/{operationId}", (string operationId, HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            if (launcher is null)
            {
                return Results.BadRequest(new { message = "Launcher is disabled.", messageKey = "launcherDisabled" });
            }

            return launcher.TryGetOperation(operationId) is { } op
                ? Results.Ok(op)
                : Results.NotFound(new { status = "failed", ok = false, message = "Operation not found.", messageKey = "operationNotFound" });
        });

        app.MapPost("/api/control/start", async (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            if (launcher is null)
            {
                return Results.BadRequest(new { message = "Launcher is disabled.", messageKey = "launcherDisabled" });
            }

            var op = await launcher.BeginControlOperationRichAsync("start", null, ct => launcher.StartGameCoreAsync(ct), waitToken: hostStopping, operationToken: hostStopping).ConfigureAwait(false);
            return ToOperationHttpResult(op);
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

            var live = !string.IsNullOrWhiteSpace(options.SettingsFilePath) && File.Exists(options.SettingsFilePath)
                ? HostSettingsStore.TryLoad(options.SettingsFilePath)
                : null;
            if (live is not null
                && HostSettingsValidator.ValidateRealmCombination(live).FirstOrDefault() is { } realmError)
            {
                return Results.BadRequest(new
                {
                    ok = false,
                    message = $"{realmError.MessageEn} / {realmError.MessageVi}",
                    messageEn = realmError.MessageEn,
                    messageVi = realmError.MessageVi,
                    messageKey = realmError.Key,
                });
            }

            // Do not bind secondary realm sync to ctx.RequestAborted so closing the tab never leaves enabled realms half-stopped.
            var sync = await launcher.SyncSecondaryProgramsDetailedAsync(hostStopping).ConfigureAwait(false);
            if (!sync.Accepted)
            {
                return Results.Json(
                    new
                    {
                        ok = false,
                        accepted = false,
                        started = sync.Started,
                        stopped = sync.Stopped,
                        message = $"{sync.MessageEn} / {sync.MessageVi}",
                        messageEn = sync.MessageEn,
                        messageVi = sync.MessageVi,
                        messageKey = sync.MessageKey,
                        realms = readiness?.All() ?? [],
                        realmStatuses = launcher.RealmStatusSnapshots(),
                    },
                    statusCode: sync.StatusCode);
            }

            if (portalOptions is not null)
            {
                portalOptions.ApiBaseUrl = launcher.PrimaryAdminUrl;
                portalOptions.ConnectServerPort = launcher.PrimaryConnectServerPort;
            }
            if (readiness is not null)
            {
                _ = Task.Run(() => readiness.ProbeAllAsync(CancellationToken.None));
            }

            return Results.Ok(new
            {
                ok = true,
                accepted = true,
                started = sync.Started,
                stopped = sync.Stopped,
                realms = readiness?.All() ?? [],
                realmStatuses = launcher.RealmStatusSnapshots(),
            });
        });

        app.MapPost("/api/control/realms/{season}/restart", async (string season, HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            if (launcher is null)
            {
                return Results.BadRequest(new { message = "Launcher is disabled.", messageKey = "launcherDisabled" });
            }

            if (!HnmoSeasonInstance.TryParse(season, out var normalized))
            {
                return Results.BadRequest(new { status = "failed", ok = false, message = "Unknown realm.", messageKey = "unknownRealm" });
            }

            var op = await launcher.BeginControlOperationRichAsync("restart", normalized, ct => launcher.RestartRealmCoreAsync(normalized, ct), waitToken: hostStopping, operationToken: hostStopping).ConfigureAwait(false);
            if (op.State is "done" or "accepted")
            {
                HostRecentEvents.Record($"Restarting {normalized.ToUpperInvariant()} realm.", options.SettingsFilePath);
            }
            return ToOperationHttpResult(op);
        });

        app.MapPost("/api/control/realms/{season}/start", async (string season, HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            if (launcher is null)
            {
                return Results.BadRequest(new { status = "failed", ok = false, message = "Launcher is disabled.", messageKey = "launcherDisabled" });
            }

            if (!HnmoSeasonInstance.TryParse(season, out var normalized))
            {
                return Results.BadRequest(new { status = "failed", ok = false, message = "Unknown realm.", messageKey = "unknownRealm" });
            }

            var op = await launcher.BeginControlOperationRichAsync("start", normalized, ct => launcher.StartRealmCoreAsync(normalized, ct), waitToken: hostStopping, operationToken: hostStopping).ConfigureAwait(false);
            if (op.State is "done" or "accepted")
            {
                HostRecentEvents.Record($"Starting {normalized.ToUpperInvariant()} realm.", options.SettingsFilePath);
            }
            return ToOperationHttpResult(op);
        });

        app.MapPost("/api/control/realms/{season}/stop", async (string season, HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            if (launcher is null)
            {
                return Results.BadRequest(new { message = "Launcher is disabled.", messageKey = "launcherDisabled" });
            }

            if (!HnmoSeasonInstance.TryParse(season, out var normalized))
            {
                return Results.BadRequest(new { status = "failed", ok = false, message = "Unknown realm.", messageKey = "unknownRealm" });
            }

            var op = await launcher.BeginControlOperationRichAsync("stop", normalized, ct => launcher.StopRealmCoreAsync(normalized, enforceStopRules: true, ct), waitToken: CancellationToken.None, operationToken: CancellationToken.None).ConfigureAwait(false);
            if (op.State is "done" or "accepted")
            {
                HostRecentEvents.Record($"Stopped {normalized.ToUpperInvariant()} realm.", options.SettingsFilePath);
            }
            return ToOperationHttpResult(op);
        });

        app.MapGet("/api/control/host-window/summary", async (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            var hostSettings = !string.IsNullOrWhiteSpace(options.SettingsFilePath)
                ? HostSettingsStore.TryLoad(options.SettingsFilePath)
                : null;
            var tailscaleIp = HNMO.Web.TailscaleHelper.DetectLocalTailscaleIpv4();
            var tailscaleUrl = tailscaleIp is null ? null : $"http://{tailscaleIp}:{options.WebPort}/";
            var tailscaleQrSvg = tailscaleUrl is null ? null : HNMO.Web.TailscaleHelper.BuildQrSvg(tailscaleUrl);
            var lanIp = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up
                    && n.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Select(a => a.Address)
                .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))?.ToString();
            var lanUrl = lanIp is null ? $"http://localhost:{options.WebPort}/" : $"http://{lanIp}:{options.WebPort}/";

            var s6On = hostSettings?.SeasonSixEnabled ?? launcher?.IsSeasonSixEnabled() ?? options.SeasonSixEnabled;
            var s9On = hostSettings?.SeasonNineEnabled ?? launcher?.IsSeasonNineEnabled() ?? options.SeasonNineEnabled;
            var arenaOn = (hostSettings?.ArenaEnabled ?? launcher?.IsArenaEnabled() ?? options.ArenaEnabled) && s6On && s9On;
            var classicOn = hostSettings?.ClassicEnabled ?? launcher?.IsClassicEnabled() ?? options.ClassicEnabled;
            var snapshots = new List<JsonElement>();
            var onlineByRealm = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var adminUrls = new List<(string Season, string Url)>();
            if (s6On)
            {
                adminUrls.Add((HnmoSeasonInstance.SeasonSix, options.AdminUrl));
            }

            if (s9On)
            {
                adminUrls.Add((HnmoSeasonInstance.SeasonNine, options.SeasonNineAdminUrl));
            }

            if (arenaOn)
            {
                adminUrls.Add((HnmoSeasonInstance.Arena, options.ArenaAdminUrl));
            }

            if (classicOn)
            {
                adminUrls.Add((HnmoSeasonInstance.Classic, options.ClassicAdminUrl));
            }
            foreach (var (sName, baseUrl) in adminUrls)
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl.TrimEnd('/')}/api/internal/host-window/snapshot");
                    if (options.HostSetupToken.Length > 0)
                    {
                        req.Headers.TryAddWithoutValidation(HostSetupSecret.HeaderName, options.HostSetupToken);
                    }

                    using var resp = await http.SendAsync(req, ctx.RequestAborted).ConfigureAwait(false);
                    if (resp.IsSuccessStatusCode)
                    {
                        await using var stream = await resp.Content.ReadAsStreamAsync(ctx.RequestAborted).ConfigureAwait(false);
                        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ctx.RequestAborted).ConfigureAwait(false);
                        var clone = doc.RootElement.Clone();
                        snapshots.Add(clone);
                        if (clone.TryGetProperty("onlineCount", out var ocEl) && ocEl.TryGetInt32(out var oc))
                        {
                            var realmKey = clone.TryGetProperty("realm", out var rEl) && rEl.ValueKind == JsonValueKind.String
                                ? rEl.GetString() ?? sName
                                : sName;
                            onlineByRealm[realmKey] = oc;
                        }
                    }
                }
                catch
                {
                }
            }

            var internetUrl = ResolveInternetPlayUrl(hostSettings, options.WebPort, snapshots, options.OpenBrowserUrl);

            var realmStatuses = launcher?.RealmStatusSnapshots(onlineByRealm) ?? [];
            var proc = Process.GetCurrentProcess();
            var workingSetMb = Math.Round(proc.WorkingSet64 / (1024.0 * 1024.0), 1);
            var settings = MaintenanceSettings.Load(saveDir);
            var disk = ControlOperations.GetDiskUsage(saveDir, settings.LowDiskWarningMb);
            var diagDb = GameLauncher.ResolveDatabaseSettings(options, hostSettings);
            var dbUp = await ProbeTcpAsync(diagDb.Host, diagDb.Port, ctx.RequestAborted).ConfigureAwait(false);
            var primaryHostSeason = s6On
                ? HnmoSeasonInstance.SeasonSix
                : s9On
                    ? HnmoSeasonInstance.SeasonNine
                    : classicOn
                        ? HnmoSeasonInstance.Classic
                        : HnmoSeasonInstance.SeasonSix;
            var s6Readiness = readiness?.Get(primaryHostSeason);
            var backups = ControlOperations.ListBackups(saveDir);
            var maintenanceMode = snapshots.Any(s => s.TryGetProperty("maintenanceMode", out var mm) && mm.ValueKind == JsonValueKind.True);
            var weekendBoost = snapshots.Any(s => s.TryGetProperty("weekendBoost", out var wb) && wb.ValueKind == JsonValueKind.True);
            var gameName = ReadConfiguredGameName(setupMarker);

            return Results.Ok(new
            {
                gameName,
                version = PackageBuildInfo.Running?.Version ?? "1.0.7",
                database = dbUp,
                webGame = s6Readiness?.WebReady ?? false,
                webGameState = s6Readiness?.State,
                webGameReason = s6Readiness?.Reason,
                desktopReady = s6Readiness?.DesktopReady,
                maintenanceMode,
                weekendBoost,
                disk,
                ramUsedMb = workingSetMb,
                realmStatuses,
                snapshots,
                backups,
                lastBackup = backups.FirstOrDefault(),
                backupTotalBytes = backups.Sum(b => b.SizeBytes),
                recentEvents = HostRecentEvents.Snapshot(saveDir, 8),
                addresses = new { lanUrl, internetUrl, tailscaleUrl, tailscaleQrSvg },
                scheduledRestart = HostRestartCountdown.Status(),
                lastShutdown = launcher?.LastShutdown ?? GameLauncher.TryReadLastShutdown(saveDir),
            });
        });

        app.MapPost("/api/control/host-window/message", async (HttpContext ctx, HostWindowMessageDto body) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            var hostSettings = !string.IsNullOrWhiteSpace(options.SettingsFilePath)
                ? HostSettingsStore.TryLoad(options.SettingsFilePath)
                : null;
            var targets = new List<string>();
            if (string.IsNullOrWhiteSpace(body.Season) || body.Season.Equals("s6", StringComparison.OrdinalIgnoreCase))
            {
                if (launcher?.IsSeasonSixEnabled() ?? hostSettings?.SeasonSixEnabled ?? options.SeasonSixEnabled)
                {
                    targets.Add(options.AdminUrl);
                }
            }

            if (string.IsNullOrWhiteSpace(body.Season) || body.Season.Equals("s9", StringComparison.OrdinalIgnoreCase))
            {
                if (launcher?.IsSeasonNineEnabled() ?? hostSettings?.SeasonNineEnabled ?? options.SeasonNineEnabled)
                {
                    targets.Add(options.SeasonNineAdminUrl);
                }
            }

            if (string.IsNullOrWhiteSpace(body.Season) || body.Season.Equals("arena", StringComparison.OrdinalIgnoreCase))
            {
                if (launcher?.IsArenaEnabled() ?? ((options.ArenaEnabled && options.SeasonSixEnabled && options.SeasonNineEnabled)))
                {
                    targets.Add(options.ArenaAdminUrl);
                }
            }

            if (string.IsNullOrWhiteSpace(body.Season) || body.Season.Equals("classic", StringComparison.OrdinalIgnoreCase))
            {
                if (launcher?.IsClassicEnabled() ?? hostSettings?.ClassicEnabled ?? options.ClassicEnabled)
                {
                    targets.Add(options.ClassicAdminUrl);
                }
            }

            var sent = 0;
            foreach (var target in targets)
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Post, $"{target.TrimEnd('/')}/api/internal/host-window/message")
                    {
                        Content = JsonContent.Create(new { playerName = body.PlayerName, message = body.Message }),
                    };
                    if (options.HostSetupToken.Length > 0)
                    {
                        req.Headers.TryAddWithoutValidation(HostSetupSecret.HeaderName, options.HostSetupToken);
                    }

                    using var resp = await http.SendAsync(req, ctx.RequestAborted).ConfigureAwait(false);
                    if (resp.IsSuccessStatusCode)
                    {
                        sent++;
                    }
                }
                catch
                {
                }
            }

            return Results.Ok(new { ok = sent > 0, sent });
        });

        app.MapPost("/api/control/host-window/kick", async (HttpContext ctx, HostWindowKickDto body) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            var target = (body.Season ?? "s6").Trim().ToLowerInvariant() switch
            {
                "s9" => options.SeasonNineAdminUrl,
                "arena" => options.ArenaAdminUrl,
                "classic" => options.ClassicAdminUrl,
                _ => options.AdminUrl,
            };
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{target.TrimEnd('/')}/api/internal/host-window/kick")
            {
                Content = JsonContent.Create(new { playerName = body.PlayerName }),
            };
            if (options.HostSetupToken.Length > 0)
            {
                req.Headers.TryAddWithoutValidation(HostSetupSecret.HeaderName, options.HostSetupToken);
            }

            using var resp = await http.SendAsync(req, ctx.RequestAborted).ConfigureAwait(false);
            var text = await resp.Content.ReadAsStringAsync(ctx.RequestAborted).ConfigureAwait(false);
            return Results.Content(text, "application/json", statusCode: (int)resp.StatusCode);
        });

        app.MapPost("/api/control/host-window/maintenance", async (HttpContext ctx, HostWindowToggleDto body) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            foreach (var target in ActiveAdminTargets(options))
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Post, $"{target.TrimEnd('/')}/api/internal/host-window/maintenance")
                    {
                        Content = JsonContent.Create(new { enabled = body.Enabled }),
                    };
                    if (options.HostSetupToken.Length > 0)
                    {
                        req.Headers.TryAddWithoutValidation(HostSetupSecret.HeaderName, options.HostSetupToken);
                    }

                    using var _ = await http.SendAsync(req, ctx.RequestAborted).ConfigureAwait(false);
                }
                catch
                {
                }
            }

            HostRecentEvents.Record(body.Enabled ? "Maintenance mode enabled." : "Maintenance mode disabled.", options.SettingsFilePath);
            return Results.Ok(new { ok = true, enabled = body.Enabled });
        });

        app.MapPost("/api/control/host-window/weekend-boost", async (HttpContext ctx, HostWindowToggleDto body) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            foreach (var target in ActiveAdminTargets(options))
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Post, $"{target.TrimEnd('/')}/api/internal/host-window/weekend-boost")
                    {
                        Content = JsonContent.Create(new { enabled = body.Enabled }),
                    };
                    if (options.HostSetupToken.Length > 0)
                    {
                        req.Headers.TryAddWithoutValidation(HostSetupSecret.HeaderName, options.HostSetupToken);
                    }

                    using var _ = await http.SendAsync(req, ctx.RequestAborted).ConfigureAwait(false);
                }
                catch
                {
                }
            }

            HostRecentEvents.Record(body.Enabled ? "Maintenance mode enabled." : "Maintenance mode disabled.", options.SettingsFilePath);
            return Results.Ok(new { ok = true, enabled = body.Enabled });
        });

        app.MapPost("/api/control/host-window/restart-countdown", (HttpContext ctx, HostWindowCountdownDto body) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            if (launcher is null)
            {
                return Results.BadRequest(new { message = "Launcher is disabled.", messageKey = "launcherDisabled" });
            }

            var minutes = body.Minutes is 5 or 10 or 30 ? body.Minutes : 5;
            HostRestartCountdown.Start(
                minutes,
                async (minLeft, token) =>
                {
                    var text = minLeft == 0
                        ? "Server restarting now! / Máy chủ đang khởi động lại ngay!"
                        : $"Server restarting in {minLeft} min. / Máy chủ sẽ khởi động lại sau {minLeft} phút.";
                    foreach (var target in ActiveAdminTargets(options))
                    {
                        try
                        {
                            using var req = new HttpRequestMessage(HttpMethod.Post, $"{target.TrimEnd('/')}/api/internal/host-window/message")
                            {
                                Content = JsonContent.Create(new { message = text }),
                            };
                            if (options.HostSetupToken.Length > 0)
                            {
                                req.Headers.TryAddWithoutValidation(HostSetupSecret.HeaderName, options.HostSetupToken);
                            }

                            using var _ = await http.SendAsync(req, token).ConfigureAwait(false);
                        }
                        catch
                        {
                        }
                    }
                },
                token => launcher.RestartGameAsync(token));

            HostRecentEvents.Record($"Scheduled restart in {minutes} min.", options.SettingsFilePath);
            return Results.Ok(new { ok = true, minutes, scheduledRestart = HostRestartCountdown.Status() });
        });

        app.MapPost("/api/control/host-window/restart-countdown/cancel", (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            HostRestartCountdown.Cancel();
            HostRecentEvents.Record("Scheduled restart cancelled.", options.SettingsFilePath);
            return Results.Ok(new { ok = true, scheduledRestart = HostRestartCountdown.Status() });
        });

        app.MapPost("/api/control/host-window/test-outside", async (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            var hostSettings = !string.IsNullOrWhiteSpace(options.SettingsFilePath)
                ? HostSettingsStore.TryLoad(options.SettingsFilePath)
                : null;
            var primaryConnectPort = ResolvePrimaryConnectServerPort(launcher, options, hostSettings);
            var addr = hostSettings?.GameAddress?.Trim();
            if (string.IsNullOrWhiteSpace(addr) || addr.Equals("public", StringComparison.OrdinalIgnoreCase))
            {
                return Results.Ok(new
                {
                    reachable = false,
                    en = "No public address is set. Players on your home Wi-Fi or Tailscale can join, or set your public IP/domain in Host Settings and forward TCP ports " + options.WebPort + " and " + primaryConnectPort + " on your router.",
                    vi = "Chưa đặt địa chỉ công khai. Người chơi trong Wi-Fi nhà hoặc Tailscale có thể vào ngay, hoặc hãy đặt IP/tên miền công khai trong Cài đặt và mở cổng TCP " + options.WebPort + ", " + primaryConnectPort + " trên router.",
                });
            }

            var webOk = await ProbeTcpAsync(addr, options.WebPort, ctx.RequestAborted).ConfigureAwait(false);
            var csOk = await ProbeTcpAsync(addr, primaryConnectPort, ctx.RequestAborted).ConfigureAwait(false);
            var reachable = webOk && csOk;
            return Results.Ok(new
            {
                reachable,
                en = reachable
                    ? $"Outside players can join at {addr}:{options.WebPort} (game port {primaryConnectPort} is open)."
                    : $"Outside players cannot reach {addr} yet (web {options.WebPort}: {(webOk ? "open" : "closed")}, game {primaryConnectPort}: {(csOk ? "open" : "closed")}). Forward those TCP ports on your router and allow them in Windows Firewall.",
                vi = reachable
                    ? $"Người chơi bên ngoài có thể vào qua {addr}:{options.WebPort} (cổng game {primaryConnectPort} đang mở)."
                    : $"Người chơi bên ngoài chưa kết nối được tới {addr} (web {options.WebPort}: {(webOk ? "mở" : "đóng")}, game {primaryConnectPort}: {(csOk ? "mở" : "đóng")}). Hãy mở chuyển tiếp các cổng TCP này trên router và cho phép qua Windows Firewall.",
            });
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

            var op = await launcher.BeginControlOperationRichAsync("stop", null, ct => launcher.StopGameCoreAsync(ct), waitToken: CancellationToken.None, operationToken: CancellationToken.None, startOnThreadPool: true).ConfigureAwait(false);
            return ToOperationHttpResult(op);
        });

        // "Stop HNMO" (owner's choice 2026-11-21: no console window to close): serializes on GameLauncher's lifecycle lock,
        // saves players across all realms and stops PostgreSQL cleanly, persists the truth to last-shutdown.json, and flushes
        // the real outcome before stopping Kestrel (#569 P1).
        app.MapPost("/api/control/shutdown", async (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            logger.LogInformation("Stopping HNMO (asked from {Page}).", ctx.Request.Headers.Referer.ToString());
            var lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();
            var outcome = launcher is not null
                ? await launcher.RequestShutdownStopAsync(CancellationToken.None).ConfigureAwait(false)
                : GameLauncher.CreateNoLauncherShutdownOutcome();

            ctx.Response.OnCompleted(() =>
            {
                _ = Task.Run(async () =>
                {
                    await Task.Delay(75).ConfigureAwait(false);
                    lifetime.StopApplication();
                });
                return Task.CompletedTask;
            });

            var payload = new
            {
                ok = outcome.Ok,
                state = outcome.State,
                realmsSaved = outcome.RealmsSaved,
                allRealmsExited = outcome.AllRealmsExited,
                databaseStopped = outcome.DatabaseStopped,
                forceKilledRealms = outcome.ForceKilledRealms,
                error = outcome.Error,
                message = outcome.Ok ? outcome.SummaryEn : (outcome.Error ?? outcome.SummaryEn),
                summaryEn = outcome.SummaryEn,
                summaryVi = outcome.SummaryVi,
                completedUtc = outcome.CompletedUtc,
            };
            return outcome.Ok
                ? Results.Ok(payload)
                : Results.Json(payload, statusCode: StatusCodes.Status409Conflict);
        });

        // HNMO updates (owner's choice, 2026-11-21: the host presses "Update"; Updater.cs). The HNMO folder is the one
        // above the web folder; a folder without manifest.json (a developer's checkout) can't update itself.
        var adminPort = ResolveUpdaterAdminPort(launcher, options);
        // The build this launcher runs (version.json when it started), kept apart from what is installed later.
        PackageBuildInfo.CaptureRunning(Path.GetFullPath(Path.Combine(contentRoot, "..")));
        var updater = new HnmoUpdater(
            Path.GetFullPath(Path.Combine(contentRoot, "..")),
            saveDir,
            options.WebPort,
            adminPort,
            app.Services.GetRequiredService<IHttpClientFactory>(),
            logger,
            isRestoreBlocked: () => (launcher?.IsRestoreInProgress ?? false) || GameLauncher.IsAnyRestoreInProgress,
            resolveAdminPort: () => ResolveUpdaterAdminPort(launcher, options));
        if (launcher is not null)
        {
            launcher.IsUpdateInProgress = () => updater.IsBusy;
        }

        // The host update flow (owner, 12 Dec 2026; HostUpdateService.cs): a weekly look at the latest file, the banners and
        // the popup, and the install by itself at the host's quiet time through this updater.
        var hostUpdate = HostUpdateWiring.Map(app, updater, options, saveDir, HasHostToken, logger);
        var activeHubLink = hubLinkService ?? new HubLinkService(saveDir, () => http, logger, loopbackPortProvider: () => options.WebPort);
        HubLinkEndpoints.Map(app, options, activeHubLink);
        app.Lifetime.ApplicationStarted.Register(() => activeHubLink.Start(TimeSpan.FromHours(6), app.Lifetime.ApplicationStopping, initialDelay: TimeSpan.FromMinutes(5)));
        app.MapGet("/api/control/update", async (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            var check = ctx.Request.Query.ContainsKey("check");
            var status = await updater.StatusAsync(check, ctx.RequestAborted).ConfigureAwait(false);
            if (check && string.Equals(updater.LastCheck.Kind, "paused", StringComparison.Ordinal))
            {
                await hostUpdate.ClearPausedOfferAsync(ctx.RequestAborted).ConfigureAwait(false);
            }

            return Results.Ok(status);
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
                var restoreBlocked = (launcher?.IsRestoreInProgress ?? false) || GameLauncher.IsAnyRestoreInProgress;
                return restoreBlocked
                    ? Results.Conflict(new { ok = false, message, messageKey = "restoreInProgress" })
                    : Results.BadRequest(new { message, messageKey = "updateFailed" });
            }

            return Results.Ok(new { ok, message });
        });

        app.MapPost("/api/control/restart", async (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            if (launcher is null)
            {
                return Results.BadRequest(new { message = "Launcher is disabled.", messageKey = "launcherDisabled" });
            }

            var op = await launcher.BeginControlOperationRichAsync("restart", null, ct => launcher.RestartGameCoreAsync(ct), waitToken: hostStopping, operationToken: hostStopping, startOnThreadPool: true).ConfigureAwait(false);
            return ToOperationHttpResult(op);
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

        app.MapGet("/api/control/backups", (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            var backups = ControlOperations.ListBackups(saveDir);
            return Results.Ok(new
            {
                backups,
                totalBytes = backups.Sum(b => b.SizeBytes),
                lastBackup = backups.FirstOrDefault(),
            });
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
                var liveBackupSettings = string.IsNullOrWhiteSpace(options.SettingsFilePath) ? null : HostSettingsStore.TryLoad(options.SettingsFilePath);
                var backupDb = GameLauncher.ResolveDatabaseSettings(options, liveBackupSettings);
                if (launcher is not null && await ProbeTcpAsync(backupDb.Host, backupDb.Port, ctx.RequestAborted).ConfigureAwait(false))
                {
                    dumped = await DumpDatabaseAsync(
                        dumpPath,
                        () => RunPgDumpAsync(
                            launcher.PostgresToolPath("pg_dump"),
                            backupDb.Port,
                            backupDb.Password,
                            dumpPath,
                            ctx.RequestAborted,
                            backupDb.Host,
                            backupDb.User,
                            backupDb.SslMode,
                            backupDb.RootCertPath),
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
                HostRecentEvents.Record(databaseDump ? $"Manual backup completed ({backup.FileName}, DB dump included)." : $"Manual backup completed ({backup.FileName}, config only).", options.SettingsFilePath);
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

            var hnmoRoot = Path.GetFullPath(Path.Combine(contentRoot, ".."));
            if (updater.IsBusy || (launcher?.IsRestoreBlockedByUpdate(req.FileName, saveDir) ?? UpdateApplier.IsForwardUpdateActive(hnmoRoot, req.FileName)))
            {
                return Results.Conflict(new
                {
                    ok = false,
                    messageKey = "restoreBlockedByUpdate",
                    message = "Cannot restore a backup while an update is in progress. Wait for the update to finish and try again. / Không thể khôi phục bản sao lưu trong khi đang cập nhật.",
                });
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

                // Do not bind stop/restore to ctx.RequestAborted after validation so a closed tab never aborts mid-restore.
                bool dbRestored;
                if (launcher is not null)
                {
                    var outcome = await launcher.ExecuteBackupRestoreAsync(
                        saveDir,
                        req.FileName,
                        choice,
                        allowDatabaseRestore: options.Enabled,
                        CancellationToken.None,
                        allowMissingRealms: req.AllowMissingRealms).ConfigureAwait(false);
                    if (!outcome.Ok)
                    {
                        return Results.Json(
                            new { ok = false, message = outcome.Error, messageKey = outcome.ErrorKey ?? "restoreFailed" },
                            statusCode: outcome.StatusCode);
                    }

                    dbRestored = outcome.DbRestored;
                }
                else
                {
                    dbRestored = false;
                    await ControlOperations.RestoreBackupFilesAndStreamSqlAsync(
                        saveDir,
                        req.FileName,
                        choice,
                        onOpenDatabaseSql: null).ConfigureAwait(false);
                }

                logger.LogInformation("Restored {File} (install id choice: {Choice}, dbRestored: {DbRestored}).", req.FileName, choice, dbRestored);
                SyncLiveOptionsFromSavedSettings(saveDir, options, portalOptions);

                if (dbRestored)
                {
                    // An update waiting for its save game from before takes this one only if it is that save game (SF2); then
                    // its game server may start (nit a: marked here, so no Start runs it on the newer database before).
                    UpdateApplier.SaveRestored(Path.GetFullPath(Path.Combine(contentRoot, "..")), req.FileName, fromOtherFolder);
                }

                HostRecentEvents.Record(dbRestored ? $"Restored backup and database from {req.FileName}." : $"Restored configuration files from {req.FileName}.", options.SettingsFilePath);
                return Results.Ok(new { ok = true, dbRestored, message = dbRestored ? "Backup and database restored. Start HNMO to play." : "Save files restored. Start HNMO to use the restored save." });
            }
            catch (Exception ex)
            {
                return RestoreFailure(ex, logger);
            }
        });

        app.MapPost("/api/control/restore-snapshots/rollback", async (HttpContext ctx, ControlSnapshotActionRequest req) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            var hnmoRoot = Path.GetFullPath(Path.Combine(contentRoot, ".."));
            if (updater.IsBusy || (launcher?.IsRestoreBlockedByUpdate(null, saveDir) ?? UpdateApplier.IsForwardUpdateActive(hnmoRoot)))
            {
                return Results.Conflict(new
                {
                    ok = false,
                    messageKey = "restoreBlockedByUpdate",
                    message = "Cannot roll back a restore snapshot while an update is in progress. / Không thể hoàn tác bản chụp trong khi đang cập nhật.",
                });
            }

            try
            {
                if (launcher is not null)
                {
                    var outcome = await launcher.RollbackPendingSnapshotAsync(saveDir, req.SnapshotId, options.Enabled, CancellationToken.None).ConfigureAwait(false);
                    if (!outcome.Ok)
                    {
                        return Results.Json(new { ok = false, message = outcome.Error, messageKey = outcome.ErrorKey ?? "restoreFailed" }, statusCode: outcome.StatusCode);
                    }

                    SyncLiveOptionsFromSavedSettings(saveDir, options, portalOptions);
                    return Results.Ok(new { ok = true, dbRestored = outcome.DbRestored, message = outcome.Error });
                }

                var snapDir = ControlOperations.ResolveRestoreSnapshotDirectory(saveDir, req.SnapshotId);
                if (snapDir is null)
                {
                    return Results.NotFound(new { ok = false, message = "Snapshot not found. / Không tìm thấy bản chụp khôi phục." });
                }

                var manifest = ControlOperations.TryReadRestoreSnapshotManifest(snapDir);
                if (!ControlOperations.IsRollbackEligibleManifest(manifest))
                {
                    return Results.Json(
                        new
                        {
                            ok = false,
                            messageKey = "incompleteSnapshotCannotRollback",
                            message = "This incomplete snapshot has no in-progress manifest (no live data was changed). Roll back is refused; discard this snapshot instead. / Bản chụp này chưa hoàn tất trước khi dữ liệu gốc thay đổi (dữ liệu hiện tại vẫn nguyên vẹn). Không thể hoàn tác; hãy bỏ bản chụp này.",
                        },
                        statusCode: StatusCodes.Status409Conflict);
                }

                ControlOperations.RollbackLiveSaveFilesFromSnapshot(saveDir, snapDir);
                Directory.Delete(snapDir, recursive: true);
                SyncLiveOptionsFromSavedSettings(saveDir, options, portalOptions);
                return Results.Ok(new { ok = true, dbRestored = false, message = "Rolled back save files from crash snapshot. / Đã khôi phục tệp lưu về bản chụp trước sự cố." });
            }
            catch (Exception ex)
            {
                return RestoreFailure(ex, logger);
            }
        });

        app.MapPost("/api/control/restore-snapshots/discard", (HttpContext ctx, ControlSnapshotActionRequest req) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            if (launcher?.IsRestoreInProgress == true)
            {
                return Results.Conflict(new { ok = false, message = "Cannot discard snapshot while restore is in progress. / Không thể xoá bản chụp trong khi đang khôi phục." });
            }

            return ControlOperations.DiscardRestoreSnapshot(saveDir, req.SnapshotId)
                ? Results.Ok(new { ok = true, message = "Snapshot discarded. / Đã xoá bản chụp khôi phục." })
                : Results.NotFound(new { ok = false, message = "Snapshot not found. / Không tìm thấy bản chụp khôi phục." });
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

            var gameAddress = (req.GameAddress ?? string.Empty).Trim();
            if (!HostSettingsValidator.IsValidGameAddress(gameAddress))
            {
                return Results.BadRequest(new { message = "GameAddress must be empty, \"public\", a DNS name or an IPv4 address.", messageKey = "haInvalidGameAddress" });
            }

            var refreshSeconds = req.GameAddressRefreshSeconds ?? 300;
            if (refreshSeconds != 0 && refreshSeconds is < 30 or > 86400)
            {
                return Results.BadRequest(new { message = "GameAddressRefreshSeconds must be 0 or between 30 and 86400.", messageKey = "haInvalidGameAddressRefresh" });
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
            settings["GameAddress"] = gameAddress;
            settings["GameAddressRefreshSeconds"] = refreshSeconds;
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
            options.GameAddress = gameAddress;
            options.GameAddressRefreshSeconds = refreshSeconds;
            options.OpenBrowserUrl = $"http://{publicAddr}:{req.WebPort}/";
            if (portalOptions is not null)
            {
                portalOptions.ConnectServerPort = options.PrimaryConnectServerPort;
                portalOptions.ApiBaseUrl = options.PrimaryAdminUrl;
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
                var op = await launcher.BeginControlOperationRichAsync("start", null, ct => launcher.StartGameCoreAsync(ct), waitToken: hostStopping, operationToken: hostStopping).ConfigureAwait(false);
                return ToOperationHttpResult(op);
            }

            return Results.Ok(new { status = "done", ok = true });
        });

        // Public host-branded desktop client update endpoints (i130).
        app.MapGet("/api/client-update/manifest.json", () =>
        {
            var manifestPath = HNMO.Web.ClientUpdateService.TryResolveManifestPath(saveDir);
            return manifestPath is null
                ? Results.NotFound()
                : Results.File(manifestPath, "application/json; charset=utf-8");
        });

        app.MapGet("/api/client-update/manifest.json.sig", () =>
        {
            var sigPath = HNMO.Web.ClientUpdateService.TryResolveManifestSigPath(saveDir);
            return sigPath is null
                ? Results.NotFound()
                : Results.File(sigPath, "application/octet-stream");
        });

        app.MapGet("/api/client-update/public-key.pem", () =>
        {
            var pubPath = HNMO.Web.ClientUpdateService.SigningPublicKeyPath(saveDir);
            return File.Exists(pubPath)
                ? Results.File(pubPath, "application/x-pem-file; charset=utf-8")
                : Results.NotFound();
        });

        app.MapGet("/api/client-update/files/{**path}", (string? path) =>
        {
            var resolved = HNMO.Web.ClientUpdateService.TryResolveFile(saveDir, path);
            return resolved is null
                ? Results.NotFound()
                : Results.File(resolved, "application/octet-stream");
        });

        app.MapGet("/api/client-update/generations/{generationId}/manifest.json", (string generationId) =>
        {
            var manifestPath = HNMO.Web.ClientUpdateService.TryResolveManifestPath(saveDir, generationId);
            return manifestPath is null
                ? Results.NotFound()
                : Results.File(manifestPath, "application/json; charset=utf-8");
        });

        app.MapGet("/api/client-update/generations/{generationId}/manifest.json.sig", (string generationId) =>
        {
            var sigPath = HNMO.Web.ClientUpdateService.TryResolveManifestSigPath(saveDir, generationId);
            return sigPath is null
                ? Results.NotFound()
                : Results.File(sigPath, "application/octet-stream");
        });

        app.MapGet("/api/client-update/generations/{generationId}/files/{**path}", (string generationId, string? path) =>
        {
            var resolved = HNMO.Web.ClientUpdateService.TryResolveFile(saveDir, path, generationId);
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

        app.MapPost("/api/control/client-update/publish", async (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            ControlClientUpdatePublishRequest? req;
            try
            {
                req = await ctx.Request.ReadFromJsonAsync<ControlClientUpdatePublishRequest>(ctx.RequestAborted).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                return Results.BadRequest(new { error = "Invalid request body." });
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

        app.MapGet("/api/control/tunnel/status", (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            return Results.Ok(tunnel.GetStatus());
        });

        app.MapPost("/api/control/tunnel/start", async (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            CloudflaredStartRequest? body;
            try
            {
                body = await ctx.Request.ReadFromJsonAsync<CloudflaredStartRequest>(ctx.RequestAborted).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                return Results.BadRequest(new { error = "Invalid request body." });
            }

            if (body is null)
            {
                return Results.BadRequest(new { error = "Invalid request body." });
            }

            var (ok, statusCode, error, status) = await tunnel
                .StartAsync(options.WebPort, body.Mode, body.Token, body.PublicUrl, ctx.RequestAborted)
                .ConfigureAwait(false);
            return ok
                ? Results.Ok(status)
                : Results.Json(new { error, status }, statusCode: statusCode);
        });

        app.MapPost("/api/control/tunnel/stop", async (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            return Results.Ok(await tunnel.StopAsync().ConfigureAwait(false));
        });

        app.MapGet("/api/control/ha/status", async (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            ctx.Response.Headers.CacheControl = "no-store";
            var live = HostSettingsStore.TryLoad(options.SettingsFilePath ?? string.Empty);
            var primaryAdmin = launcher?.PrimaryAdminUrl ?? options.PrimaryAdminUrl;
            var fallbackRoleKey = GameLauncher.ResolvePrimaryRoleKey(options, live);
            var fallbackRole = GameLauncher.ResolveNodeRole(options, live);
            var fallbackNodeId = GameLauncher.ResolveNodeId(options, live, fallbackRoleKey);

            var (reachable, statusCode, body) = await CallInternalHostLeaseAsync(
                http,
                HttpMethod.Get,
                $"{primaryAdmin.TrimEnd('/')}/internal/ha/status",
                options.HostSetupToken,
                TimeSpan.FromSeconds(3),
                ctx.RequestAborted).ConfigureAwait(false);
            if (reachable && statusCode is >= 200 and < 300 && !string.IsNullOrWhiteSpace(body))
            {
                try
                {
                    using var doc = JsonDocument.Parse(body);
                    var root = doc.RootElement;
                    return Results.Ok(new
                    {
                        roleKey = root.TryGetProperty("roleKey", out var rk) ? rk.GetString() : fallbackRoleKey,
                        nodeId = root.TryGetProperty("nodeId", out var nid) ? nid.GetString() : fallbackNodeId,
                        role = root.TryGetProperty("role", out var rl) ? rl.GetString() : fallbackRole.ToString().ToLowerInvariant(),
                        canStartListeners = root.TryGetProperty("canStartListeners", out var csl) && csl.ValueKind is JsonValueKind.True or JsonValueKind.False
                            ? csl.GetBoolean()
                            : HostLeaseRules.CanStartGameListeners(fallbackRole),
                        leaseHeld = root.TryGetProperty("leaseHeld", out var lh) && lh.ValueKind is JsonValueKind.True or JsonValueKind.False
                            ? lh.GetBoolean()
                            : (bool?)null,
                        fenceEpoch = root.TryGetProperty("fenceEpoch", out var fe) && fe.TryGetInt64(out var epoch) ? epoch : (long?)null,
                        lease = root.TryGetProperty("lease", out var leaseEl) ? leaseEl.Clone() : (JsonElement?)null,
                        reason = root.TryGetProperty("reason", out var rsn) ? rsn.GetString() : null,
                        databaseMode = live?.DatabaseMode ?? options.DatabaseMode,
                        failoverUrls = live?.FailoverUrls ?? options.FailoverUrls,
                    });
                }
                catch (JsonException)
                {
                }
            }

            return Results.Ok(new
            {
                roleKey = fallbackRoleKey,
                nodeId = fallbackNodeId,
                role = fallbackRole.ToString().ToLowerInvariant(),
                canStartListeners = HostLeaseRules.CanStartGameListeners(fallbackRole),
                leaseHeld = (bool?)null,
                fenceEpoch = (long?)null,
                reason = "server_unreachable",
                databaseMode = live?.DatabaseMode ?? options.DatabaseMode,
                failoverUrls = live?.FailoverUrls ?? options.FailoverUrls,
            });
        });

        app.MapPost("/api/control/ha/promote", async (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            try
            {
                HaActionRequest? req;
                try
                {
                    req = await ctx.Request.ReadFromJsonAsync<HaActionRequest>(ctx.RequestAborted).ConfigureAwait(false);
                }
                catch (JsonException)
                {
                    req = null;
                }

                if (req?.Confirm is not true)
                {
                    return Results.BadRequest(new
                    {
                        error = "Explicit confirmation (confirm: true) is required to promote this node. / Cần xác nhận rõ ràng (confirm: true) để nâng cấp nút này.",
                        messageKey = "haConfirmRequired",
                    });
                }

                var live = HostSettingsStore.TryLoad(options.SettingsFilePath ?? string.Empty);
                var roleKey = GameLauncher.ResolvePrimaryRoleKey(options, live);
                var primaryAdmin = launcher?.PrimaryAdminUrl ?? options.PrimaryAdminUrl;
                var (reachable, statusCode, body) = await CallInternalHostLeaseAsync(
                    http,
                    HttpMethod.Post,
                    $"{primaryAdmin.TrimEnd('/')}/internal/ha/promote",
                    options.HostSetupToken,
                    TimeSpan.FromSeconds(10),
                    ctx.RequestAborted).ConfigureAwait(false);

                if (reachable)
                {
                    if (statusCode is < 200 or >= 300)
                    {
                        // Do NOT mutate local settings or options when lease acquisition is rejected (e.g. 409 held_by_other).
                        return SanitizeHaProxyResponse(body, statusCode, roleKey, GameLauncher.ResolveNodeId(options, live, roleKey));
                    }

                    if (live is not null && !string.IsNullOrWhiteSpace(options.SettingsFilePath))
                    {
                        live.NodeRole = "active";
                        HostSettingsStore.Save(options.SettingsFilePath, live);
                    }

                    options.NodeRole = "active";
                    return !string.IsNullOrWhiteSpace(body)
                        ? SanitizeHaProxyResponse(body, StatusCodes.Status200OK, roleKey, GameLauncher.ResolveNodeId(options, live, roleKey))
                        : Results.Ok(new
                        {
                            ok = true,
                            roleKey,
                            nodeId = GameLauncher.ResolveNodeId(options, live, roleKey),
                            role = "active",
                            canStartListeners = true,
                        });
                }

                if (GameLauncher.IsExternalDatabase(options, live))
                {
                    return Results.Json(
                        new
                        {
                            ok = false,
                            error = "Cannot promote while the server process is unreachable to verify the external database lease. / Không thể nâng cấp khi không liên lạc được tiến trình máy chủ để xác minh lease PostgreSQL ngoài.",
                            messageKey = "haLeaseUnreachable",
                        },
                        statusCode: StatusCodes.Status503ServiceUnavailable);
                }

                if (live is not null && !string.IsNullOrWhiteSpace(options.SettingsFilePath))
                {
                    live.NodeRole = "active";
                    HostSettingsStore.Save(options.SettingsFilePath, live);
                }

                options.NodeRole = "active";
                return Results.Ok(new
                {
                    ok = true,
                    roleKey,
                    nodeId = GameLauncher.ResolveNodeId(options, live, roleKey),
                    role = "active",
                    canStartListeners = true,
                    leaseVerified = false,
                    reason = "server_unreachable",
                });
            }
            catch (InvalidOperationException ex)
            {
                logger.LogWarning(ex, "HA promote failed.");
                return Results.Conflict(new
                {
                    ok = false,
                    reason = "ha_operation_failed",
                    error = "The high-availability operation failed. Check server logs for details. / Thao tác HA thất bại. Vui lòng kiểm tra nhật ký máy chủ.",
                    messageKey = "haOperationFailed",
                });
            }
        });

        app.MapPost("/api/control/ha/demote", async (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            try
            {
                HaActionRequest? req;
                try
                {
                    req = await ctx.Request.ReadFromJsonAsync<HaActionRequest>(ctx.RequestAborted).ConfigureAwait(false);
                }
                catch (JsonException)
                {
                    req = null;
                }

                if (req?.Confirm is not true)
                {
                    return Results.BadRequest(new
                    {
                        error = "Explicit confirmation (confirm: true) is required to demote this node. / Cần xác nhận rõ ràng (confirm: true) để hạ cấp nút này.",
                        messageKey = "haConfirmRequired",
                    });
                }

                var live = HostSettingsStore.TryLoad(options.SettingsFilePath ?? string.Empty);
                var roleKey = GameLauncher.ResolvePrimaryRoleKey(options, live);
                var primaryAdmin = launcher?.PrimaryAdminUrl ?? options.PrimaryAdminUrl;
                var (reachable, statusCode, body) = await CallInternalHostLeaseAsync(
                    http,
                    HttpMethod.Post,
                    $"{primaryAdmin.TrimEnd('/')}/internal/ha/demote",
                    options.HostSetupToken,
                    TimeSpan.FromSeconds(15),
                    ctx.RequestAborted).ConfigureAwait(false);

                if (reachable && statusCode is < 200 or >= 300)
                {
                    return SanitizeHaProxyResponse(body, statusCode, roleKey, GameLauncher.ResolveNodeId(options, live, roleKey));
                }

                if (live is not null && !string.IsNullOrWhiteSpace(options.SettingsFilePath))
                {
                    live.NodeRole = "standby";
                    HostSettingsStore.Save(options.SettingsFilePath, live);
                }

                options.NodeRole = "standby";
                if (!reachable)
                {
                    if (launcher is not null)
                    {
                        await launcher.StopGameCoreAsync(CancellationToken.None).ConfigureAwait(false);
                    }

                    return Results.Ok(new
                    {
                        ok = true,
                        roleKey,
                        nodeId = GameLauncher.ResolveNodeId(options, live, roleKey),
                        role = "standby",
                        canStartListeners = false,
                        leaseReleased = false,
                        reason = "server_unreachable",
                    });
                }

                return !string.IsNullOrWhiteSpace(body)
                    ? SanitizeHaProxyResponse(body, StatusCodes.Status200OK, roleKey, GameLauncher.ResolveNodeId(options, live, roleKey))
                    : Results.Ok(new
                    {
                        ok = true,
                        roleKey,
                        nodeId = GameLauncher.ResolveNodeId(options, live, roleKey),
                        role = "standby",
                        canStartListeners = false,
                    });
            }
            catch (InvalidOperationException ex)
            {
                logger.LogWarning(ex, "HA demote failed.");
                return Results.Conflict(new
                {
                    ok = false,
                    reason = "ha_operation_failed",
                    error = "The high-availability operation failed. Check server logs for details. / Thao tác HA thất bại. Vui lòng kiểm tra nhật ký máy chủ.",
                    messageKey = "haOperationFailed",
                });
            }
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
        }).RequireRateLimiting("per-visitor");
    }

    internal static int ResolveUpdaterAdminPort(GameLauncher? launcher, LauncherOptions options)
    {
        var primary = launcher?.PrimaryAdminUrl ?? options.PrimaryAdminUrl;
        return Uri.TryCreate(primary, UriKind.Absolute, out var adminUri) && adminUri.Port > 0
            ? adminUri.Port
            : 8095;
    }

    internal static int ResolvePrimaryConnectServerPort(GameLauncher? launcher, LauncherOptions options, HostSettings? hostSettings = null) =>
        hostSettings is not null
            ? GameLauncher.ResolveHostConnectPort(options, hostSettings)
            : launcher?.PrimaryConnectServerPort
              ?? GameLauncher.ResolveHostConnectPort(options, null);

    /// <summary>
    /// The answer to a restore that failed. A backup that turns out to need the host's choice of install id only once the
    /// game is stopped (it changed, or this folder lost its install id, between the check and the restore) is 409
    /// <c>installIdChoiceRequired</c>, like the check before; anything else is 400 <c>restoreFailed</c>.
    /// </summary>
    /// <param name="ex">The failure.</param>
    /// <param name="logger">The log.</param>
    /// <returns>The answer.</returns>
    /// <summary>Builds the <c>/data/seasons.json</c> payload from live settings and readiness without exposing disabled S6.3 gameplay.</summary>
    internal static object BuildSeasonsPayload(
        LauncherOptions options,
        GameLauncher? launcher,
        RealmReadiness? readiness,
        bool seasonNineDataAvailable = true)
    {
        _ = launcher;
        var settingsPath = options.SettingsFilePath;
        var live = !string.IsNullOrWhiteSpace(settingsPath) && File.Exists(settingsPath)
            ? HostSettingsStore.LoadOrMigrate(settingsPath, null, null)
            : null;

        var s6Enabled = live?.SeasonSixEnabled ?? options.SeasonSixEnabled;
        var s9Enabled = live?.SeasonNineEnabled ?? options.SeasonNineEnabled;
        var arenaEnabled = (live?.ArenaEnabled ?? options.ArenaEnabled) && s6Enabled && s9Enabled;
        var classicEnabled = live?.ClassicEnabled ?? options.ClassicEnabled;

        var connectBase = live?.ConnectServerPort ?? options.ConnectServerPort;
        var s9Port = connectBase + HnmoSeasonInstance.SeasonNinePortOffset;
        var arenaPort = connectBase + HnmoSeasonInstance.ArenaPortOffset;
        var classicPort = connectBase + HnmoSeasonInstance.ClassicPortOffset;

        var s6 = readiness?.Get(HnmoSeasonInstance.SeasonSix);
        var s9 = readiness?.Get(HnmoSeasonInstance.SeasonNine);
        var arena = readiness?.Get(HnmoSeasonInstance.Arena);
        var classic = readiness?.Get(HnmoSeasonInstance.Classic);

        var s9Ready = readiness is null ? s9Enabled : (s9Enabled && (s9?.WebReady ?? false));
        var arenaReady = readiness is null ? arenaEnabled : (arenaEnabled && (arena?.WebReady ?? false));
        var classicReady = readiness is null ? classicEnabled : (classicEnabled && (classic?.WebReady ?? false));

        return new
        {
            s6 = s6Enabled,
            s9 = seasonNineDataAvailable,
            classic = classicEnabled,
            connect = new
            {
                s6 = s6Enabled ? connectBase : (int?)null,
                s9 = s9Ready ? s9Port : (int?)null,
                arena = arenaReady ? arenaPort : (int?)null,
                classic = classicReady ? classicPort : (int?)null,
            },
            realms = new
            {
                s6 = new { state = s6Enabled ? (s6?.State ?? ReadinessStates.Off) : ReadinessStates.Off, ready = s6Enabled && (s6?.WebReady ?? false) },
                s9 = new { state = s9Enabled ? (s9?.State ?? ReadinessStates.Off) : ReadinessStates.Off, ready = s9Ready },
                arena = new { state = arenaEnabled ? (arena?.State ?? ReadinessStates.Off) : ReadinessStates.Off, ready = arenaReady },
                classic = new { state = classicEnabled ? (classic?.State ?? ReadinessStates.Off) : ReadinessStates.Off, ready = classicReady },
            },
        };
    }

    internal static IResult RestoreFailure(Exception ex, ILogger logger)
    {
        if (ex is InstallIdChoiceRequiredException)
        {
            return Results.Conflict(new { message = ex.Message, messageKey = "installIdChoiceRequired", fromOtherFolder = true });
        }

        if (ex is HNMO.Web.RestoreMissingRealmsException missing)
        {
            logger.LogWarning("Restore refused: the backup has no copy of {Databases}.", string.Join(", ", missing.Databases));
            return Results.Conflict(new { ok = false, message = ex.Message, messageKey = "restoreMissingRealms", missingDatabases = missing.Databases });
        }

        logger.LogError(ex, "Restore failed.");
        return Results.BadRequest(new { message = ex.Message, messageKey = "restoreFailed" });
    }

    private static string ReadConfiguredGameName(string setupMarkerPath)
    {
        if (!File.Exists(setupMarkerPath))
        {
            return "HNMO";
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(setupMarkerPath));
            if (doc.RootElement.TryGetProperty("gameName", out var gn) && gn.ValueKind == JsonValueKind.String)
            {
                var text = gn.GetString()?.Trim();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    return text;
                }
            }
        }
        catch
        {
        }

        return "HNMO";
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

            if (root.TryGetProperty("SeasonSixEnabled", out var s6El) && s6El.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                options.SeasonSixEnabled = s6El.GetBoolean();
            }

            if (root.TryGetProperty("SeasonNineEnabled", out var s9El) && s9El.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                options.SeasonNineEnabled = s9El.GetBoolean();
            }

            if (root.TryGetProperty("ArenaEnabled", out var arEl) && arEl.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                options.ArenaEnabled = arEl.GetBoolean();
            }

            if (root.TryGetProperty("AdminPort", out var ap) && ap.TryGetInt32(out var adminPort) && adminPort > 0)
            {
                options.AdminUrl = $"http://127.0.0.1:{adminPort}";
            }

            if (root.TryGetProperty("ConnectServerPort", out var cp) && cp.TryGetInt32(out var connectPort) && connectPort > 0)
            {
                options.ConnectServerPort = connectPort;
            }

            if (portalOptions is not null)
            {
                portalOptions.ApiBaseUrl = options.PrimaryAdminUrl;
                portalOptions.ConnectServerPort = options.PrimaryConnectServerPort;
            }

            if (root.TryGetProperty("DatabaseMode", out var dm) && dm.ValueKind == JsonValueKind.String)
            {
                options.DatabaseMode = dm.GetString() ?? "local";
            }

            if (root.TryGetProperty("DatabaseHost", out var dh) && dh.ValueKind == JsonValueKind.String && dh.GetString() is { Length: > 0 } dbHost)
            {
                options.DatabaseHost = dbHost;
            }

            if (root.TryGetProperty("DatabasePort", out var dp) && dp.TryGetInt32(out var dbPort) && dbPort > 0)
            {
                options.DatabasePort = dbPort;
            }

            if (root.TryGetProperty("DatabaseUser", out var du) && du.ValueKind == JsonValueKind.String && du.GetString() is { Length: > 0 } dbUser)
            {
                options.DatabaseUser = dbUser;
            }

            if (root.TryGetProperty("DatabasePassword", out var dpw) && dpw.ValueKind == JsonValueKind.String)
            {
                options.DatabasePassword = dpw.GetString() ?? string.Empty;
            }

            if (root.TryGetProperty("StandaloneSharedHostMode", out var shm) && shm.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                options.StandaloneSharedHostMode = shm.GetBoolean();
            }

            if (root.TryGetProperty("DatabaseSslMode", out var dssl) && dssl.ValueKind == JsonValueKind.String)
            {
                options.DatabaseSslMode = dssl.GetString() ?? string.Empty;
            }

            if (root.TryGetProperty("DatabaseRootCertPath", out var drc) && drc.ValueKind == JsonValueKind.String)
            {
                options.DatabaseRootCertPath = drc.GetString() ?? string.Empty;
            }

            if (root.TryGetProperty("SharedHostDatabaseName", out var shdb) && shdb.ValueKind == JsonValueKind.String && shdb.GetString() is { Length: > 0 } sharedDb)
            {
                options.SharedHostDatabaseName = sharedDb;
            }

            if (root.TryGetProperty("NodeId", out var nid) && nid.ValueKind == JsonValueKind.String)
            {
                options.NodeId = nid.GetString() ?? string.Empty;
            }

            if (root.TryGetProperty("NodeRole", out var nrole) && nrole.ValueKind == JsonValueKind.String && nrole.GetString() is { Length: > 0 } nodeRole)
            {
                options.NodeRole = nodeRole;
            }

            if (root.TryGetProperty("FailoverUrls", out var fu) && fu.ValueKind == JsonValueKind.Array)
            {
                options.FailoverUrls = fu.EnumerateArray()
                    .Where(item => item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                    .Select(item => item.GetString()!.Trim())
                    .ToList();
            }

            if (root.TryGetProperty("SeasonNineEnabled", out var s9) && s9.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                options.SeasonNineEnabled = s9.GetBoolean();
            }

            if (root.TryGetProperty("ArenaEnabled", out var ar) && ar.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                options.ArenaEnabled = ar.GetBoolean();
            }

            if (root.TryGetProperty("GameAddress", out var ga) && ga.ValueKind == JsonValueKind.String)
            {
                options.GameAddress = ga.GetString() ?? string.Empty;
            }

            if (root.TryGetProperty("GameAddressRefreshSeconds", out var gr) && gr.TryGetInt32(out var refresh) && refresh > 0)
            {
                options.GameAddressRefreshSeconds = refresh;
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

    internal static async Task RunPgDumpAsync(
        string pgDumpPath,
        int port,
        string password,
        string outFile,
        CancellationToken cancellationToken,
        string host = "127.0.0.1",
        string username = "postgres",
        string? sslMode = null,
        string? rootCertPath = null)
    {
        var psqlPath = Path.Combine(Path.GetDirectoryName(pgDumpPath) ?? string.Empty, Path.GetFileName(pgDumpPath).StartsWith("pg_dump", StringComparison.OrdinalIgnoreCase) && OperatingSystem.IsWindows() ? "psql.exe" : "psql");
        var databases = await HNMO.Web.DatabaseRestoreCoordinator.DiscoverHnmoDatabasesAsync(psqlPath, port, password, cancellationToken, host, username, sslMode, rootCertPath).ConfigureAwait(false);
        if (databases.Count <= 1 && string.Equals(databases.FirstOrDefault() ?? "hnmo", "hnmo", StringComparison.Ordinal))
        {
            await RunSinglePgDumpAsync(pgDumpPath, port, password, "hnmo", outFile, cancellationToken, host, username, sslMode, rootCertPath).ConfigureAwait(false);
            return;
        }

        var tempFiles = new List<string>(databases.Count);
        var tempOut = outFile + ".multi.tmp";
        try
        {
            await using (var combined = new StreamWriter(tempOut, append: false, System.Text.Encoding.UTF8))
            {
                foreach (var db in databases)
                {
                    var part = $"{outFile}.{db}.part.tmp";
                    tempFiles.Add(part);
                    await RunSinglePgDumpAsync(pgDumpPath, port, password, db, part, cancellationToken, host, username, sslMode, rootCertPath).ConfigureAwait(false);
                    await combined.WriteLineAsync($"-- HNMO_DB_BEGIN {db}").ConfigureAwait(false);
                    using (var reader = new StreamReader(part, System.Text.Encoding.UTF8))
                    {
                        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
                        {
                            await combined.WriteLineAsync(line).ConfigureAwait(false);
                        }
                    }

                    await combined.WriteLineAsync($"-- HNMO_DB_END {db}").ConfigureAwait(false);
                }
            }

            File.Move(tempOut, outFile, overwrite: true);
        }
        finally
        {
            TryDeleteFile(tempOut);
            foreach (var part in tempFiles)
            {
                TryDeleteFile(part);
            }
        }
    }

    private static async Task RunSinglePgDumpAsync(
        string pgDumpPath,
        int port,
        string password,
        string database,
        string outFile,
        CancellationToken cancellationToken,
        string host = "127.0.0.1",
        string username = "postgres",
        string? sslMode = null,
        string? rootCertPath = null)
    {
        var psi = new ProcessStartInfo(pgDumpPath)
        {
            UseShellExecute = false,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("-h");
        psi.ArgumentList.Add(host);
        psi.ArgumentList.Add("-p");
        psi.ArgumentList.Add(port.ToString());
        psi.ArgumentList.Add("-U");
        psi.ArgumentList.Add(username);
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add(outFile);
        psi.ArgumentList.Add(database);
        psi.Environment["PGPASSWORD"] = password;
        HNMO.Web.DatabaseRestoreCoordinator.ApplyPgSslEnvironment(psi, sslMode, rootCertPath);
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("pg_dump could not start.");
        await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        if (proc.ExitCode != 0)
        {
            var err = await proc.StandardError.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException($"pg_dump failed ({database}): {err}");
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
        if (OperatingSystem.IsWindows())
        {
            var args = enabled
                ? $"add \"HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run\" /v HNMO /t REG_SZ /d \"{BuildWindowsRunValue(contentRoot).Replace("\"", "\\\"", StringComparison.Ordinal)}\" /f"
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
                File.WriteAllText(desktop, BuildLinuxDesktopEntry(contentRoot));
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
                File.WriteAllText(plist, BuildMacOsLaunchAgentPlist(contentRoot));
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

    private static string? GetBundledDotnetRoot(string exe) =>
        string.Equals(Path.GetFileNameWithoutExtension(exe), "dotnet", StringComparison.OrdinalIgnoreCase)
        && Path.GetDirectoryName(exe) is { Length: > 0 } dir
            ? dir
            : null;

    /// <summary>Builds the command string written to the Windows HKCU Run registry value.</summary>
    internal static string BuildWindowsRunValue(string contentRoot, string? processPath = null)
    {
        var (exe, argsPrefix) = BuildLaunchTarget(contentRoot, processPath);
        return string.IsNullOrEmpty(argsPrefix)
            ? $"\"{exe}\""
            : $"\"{exe}\" {argsPrefix.TrimEnd()}";
    }

    /// <summary>Builds the XDG desktop entry file content for Linux login autostart.</summary>
    internal static string BuildLinuxDesktopEntry(string contentRoot, string? processPath = null)
    {
        var (exe, argsPrefix) = BuildLaunchTarget(contentRoot, processPath);
        var dotnetRoot = GetBundledDotnetRoot(exe);
        var execLine = string.IsNullOrEmpty(argsPrefix)
            ? $"\"{exe}\""
            : dotnetRoot is not null
                ? $"\"/usr/bin/env\" \"DOTNET_ROOT={dotnetRoot}\" \"{exe}\" {argsPrefix.TrimEnd()}"
                : $"\"{exe}\" {argsPrefix.TrimEnd()}";
        return $"[Desktop Entry]\nType=Application\nName=HNMO\nExec={execLine}\nPath={contentRoot}\nTerminal=false\n";
    }

    /// <summary>Builds the launchd agent plist XML content for macOS login autostart.</summary>
    internal static string BuildMacOsLaunchAgentPlist(string contentRoot, string? processPath = null)
    {
        var (exe, argsPrefix) = BuildLaunchTarget(contentRoot, processPath);
        var args = new List<string> { exe };
        if (!string.IsNullOrEmpty(argsPrefix))
        {
            args.Add(Path.Combine(contentRoot, "HNMO.dll"));
        }

        var argsXml = string.Concat(args.Select(a => $"<string>{System.Security.SecurityElement.Escape(a)}</string>"));
        var dotnetRoot = GetBundledDotnetRoot(exe);
        var envXml = dotnetRoot is not null
            ? $"<key>EnvironmentVariables</key><dict><key>DOTNET_ROOT</key><string>{System.Security.SecurityElement.Escape(dotnetRoot)}</string></dict>"
            : string.Empty;
        return $"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n<plist version=\"1.0\"><dict><key>Label</key><string>com.hnmo.launcher</string><key>ProgramArguments</key><array>{argsXml}</array>{envXml}<key>WorkingDirectory</key><string>{System.Security.SecurityElement.Escape(contentRoot)}</string><key>RunAtLoad</key><true/></dict></plist>\n";
    }

    /// <summary>Builds the user systemd service unit content for Linux background execution.</summary>
    internal static string BuildLinuxSystemdUnit(string contentRoot, string? processPath = null)
    {
        var (exe, argsPrefix) = BuildLaunchTarget(contentRoot, processPath);
        var dotnetRoot = GetBundledDotnetRoot(exe);
        var envLine = dotnetRoot is not null ? $"Environment=\"DOTNET_ROOT={dotnetRoot}\"\n" : string.Empty;
        return $"[Unit]\nDescription=HNMO Game Server & Web Bridge\nAfter=network.target\n\n[Service]\nWorkingDirectory={contentRoot}\n{envLine}ExecStart=\"{exe}\" {argsPrefix}--contentRoot \"{contentRoot}\" --service\nRestart=on-failure\n\n[Install]\nWantedBy=default.target\n";
    }

    internal static string BuildWindowsServiceBinPath(string contentRoot, string? processPath = null)
    {
        var (exe, argsPrefix) = BuildLaunchTarget(contentRoot, processPath);
        var escapedPrefix = argsPrefix.Replace("\"", "\\\"", StringComparison.Ordinal);
        return $"\\\"{exe}\\\" {escapedPrefix}--contentRoot \\\"{contentRoot}\\\" --service";
    }

    private static void ConfigureService(bool install, string contentRoot)
    {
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
                File.WriteAllText(unit, BuildLinuxSystemdUnit(contentRoot));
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

    internal static async Task<(bool Reachable, int StatusCode, string Body)> CallInternalHostLeaseAsync(
        HttpClient http,
        HttpMethod method,
        string url,
        string hostSetupToken,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        try
        {
            using var req = new HttpRequestMessage(method, url);
            if (!string.IsNullOrEmpty(hostSetupToken))
            {
                req.Headers.TryAddWithoutValidation(HostSetupSecret.HeaderName, hostSetupToken);
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeout);
            using var res = await http.SendAsync(req, timeoutCts.Token).ConfigureAwait(false);
            var body = await res.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
            return (true, (int)res.StatusCode, body);
        }
        catch (HttpRequestException)
        {
            return (false, 0, string.Empty);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (false, 0, string.Empty);
        }
    }

    /// <summary>
    /// Projects only fixed allowlisted HA fields from the internal server response so raw exception text
    /// or unexpected fields can never leak through bridge HA endpoints.
    /// </summary>
    internal static IResult SanitizeHaProxyResponse(string body, int statusCode, string fallbackRoleKey, string fallbackNodeId)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return statusCode is >= 200 and < 300
                ? Results.Ok(new { ok = true, roleKey = fallbackRoleKey, nodeId = fallbackNodeId })
                : Results.Json(
                    new
                    {
                        ok = false,
                        reason = "ha_operation_failed",
                        error = "The high-availability operation failed. Check server logs for details. / Thao tác HA thất bại. Vui lòng kiểm tra nhật ký máy chủ.",
                    },
                    statusCode: statusCode);
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var ok = root.TryGetProperty("ok", out var okEl) && okEl.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? okEl.GetBoolean()
                : statusCode is >= 200 and < 300;
            var reason = root.TryGetProperty("reason", out var rEl) && rEl.ValueKind == JsonValueKind.String
                ? rEl.GetString()
                : (ok ? null : "ha_operation_failed");
            var safeError = ok ? null : MapSafeHaErrorMessage(reason);
            return Results.Json(
                new
                {
                    ok,
                    roleKey = root.TryGetProperty("roleKey", out var rk) && rk.ValueKind == JsonValueKind.String ? rk.GetString() : fallbackRoleKey,
                    nodeId = root.TryGetProperty("nodeId", out var nid) && nid.ValueKind == JsonValueKind.String ? nid.GetString() : fallbackNodeId,
                    role = root.TryGetProperty("role", out var rl) && rl.ValueKind == JsonValueKind.String ? rl.GetString() : null,
                    canStartListeners = root.TryGetProperty("canStartListeners", out var csl) && csl.ValueKind is JsonValueKind.True or JsonValueKind.False
                        ? csl.GetBoolean()
                        : (bool?)null,
                    leaseHeld = root.TryGetProperty("leaseHeld", out var lh) && lh.ValueKind is JsonValueKind.True or JsonValueKind.False
                        ? lh.GetBoolean()
                        : (bool?)null,
                    fenceEpoch = root.TryGetProperty("fenceEpoch", out var fe) && fe.TryGetInt64(out var epoch) ? epoch : (long?)null,
                    lease = root.TryGetProperty("lease", out var leaseEl) ? leaseEl.Clone() : (JsonElement?)null,
                    reason,
                    error = safeError,
                },
                statusCode: statusCode);
        }
        catch (JsonException)
        {
            return Results.Json(
                new
                {
                    ok = statusCode is >= 200 and < 300,
                    reason = "ha_operation_failed",
                    error = "The high-availability operation failed. Check server logs for details. / Thao tác HA thất bại. Vui lòng kiểm tra nhật ký máy chủ.",
                },
                statusCode: statusCode);
        }
    }

    private static string MapSafeHaErrorMessage(string? reason) => reason switch
    {
        "held_by_other" => "Another node currently holds the active lease. / Một nút khác hiện đang giữ lease hoạt động.",
        "ha_coordinator_unavailable" => "Host lease coordinator is not available. / Bộ điều phối lease máy chủ hiện chưa sẵn sàng.",
        "release_failed" => "Listeners stopped locally, but releasing the database lease failed. / Đã dừng lắng nghe cục bộ nhưng không thể giải phóng lease trong cơ sở dữ liệu.",
        _ => "The high-availability operation failed. Check server logs for details. / Thao tác HA thất bại. Vui lòng kiểm tra nhật ký máy chủ.",
    };

    private sealed record HaActionRequest(bool Confirm);
}
