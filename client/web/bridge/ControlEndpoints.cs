using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using HNMO.Interfaces;
using HNMO.Web;

internal sealed record HostWindowMessageDto(string? Season, string? PlayerName, string Message);

internal sealed record HostWindowKickDto(string? Season, string PlayerName);

internal sealed record HostWindowToggleDto(bool Enabled);

internal sealed record HostWindowThemeDto(string? Theme);

internal sealed record HostWindowCountdownDto(int Minutes);

internal sealed record ControlBackupRequest(bool? Manual = null);

internal sealed record HostRecentEvent(string Time, string Message);

internal sealed record HostWindowStartupInfo(string Stage, int Percent, string Phase, string Text, bool FirstRun, int ElapsedSeconds, string? Error);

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

    public static ControlV2ScheduledRestartStatus StatusSnapshot()
    {
        lock (Gate)
        {
            var active = _cts is not null && _targetUtc is not null;
            return new ControlV2ScheduledRestartStatus(
                active,
                active ? _totalMinutes : null,
                _targetUtc,
                _targetUtc is { } t ? Math.Max(0, (int)(t - DateTimeOffset.UtcNow).TotalSeconds) : null);
        }
    }

    public static object Status() => StatusSnapshot();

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
internal sealed record ControlRestoreRequest(string FileName, string? InstallId = null, bool AllowMissingRealms = false, bool AllowLegacyUnverified = false, bool AllowDatabaseNameRemap = false);

internal sealed record ControlSnapshotActionRequest(string SnapshotId, bool Confirm = false);

internal sealed record ControlConfirmBackupKeyRequest(string? KeyId);


internal static class ControlEndpoints
{
    /// <summary>Gets or sets a test override returning simulated free disk bytes for a save directory.</summary>
    internal static Func<string, long?>? FreeDiskBytesForTests { get; set; }

    internal static long RequiredEncryptedImportDiskBytes(long uploadBytes)
        => checked((Math.Max(0L, uploadBytes) * 2L) + (16L * 1024L * 1024L));

    internal static bool TryGetAvailableFreeDiskBytes(
        string saveDirectory,
        out long freeBytes,
        Func<string, (bool IsReady, long TotalBytes, long AvailableFreeBytes)>? driveInfoProvider = null)
    {
        if (driveInfoProvider is null && FreeDiskBytesForTests is not null)
        {
            if (FreeDiskBytesForTests(saveDirectory) is { } mocked)
            {
                freeBytes = Math.Max(0L, mocked);
                return true;
            }
        }

        return DiskSpaceHelper.TryGetAvailableFreeBytes(saveDirectory, out freeBytes, driveInfoProvider);
    }

    /// <summary>Gets the Tailscale address which is offered to phones; <c>null</c> without Tailscale, or when this host doesn't have the function.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <param name="detect">Finds the address of this computer (tests).</param>
    /// <param name="isAllowed">Whether this host has a function (tests).</param>
    /// <returns>The address.</returns>
    internal static string? FindTailscaleAddress(string saveDirectory, Func<string?>? detect = null, Func<string, bool>? isAllowed = null)
        => isAllowed?.Invoke(HNMO.Integrity.HostFeatureKeys.Tailscale) ?? HNMO.Integrity.SavedHostRules.IsAllowed(HNMO.Integrity.HostFeatureKeys.Tailscale, saveDirectory)
            ? (detect ?? HNMO.Web.TailscaleHelper.DetectLocalTailscaleIpv4)()
            : null;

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

    /// <summary>With this in the query, <c>POST /api/control/start</c> starts nothing while HNMO is locked instead of unlocking it.</summary>
    internal const string KeepLockQueryName = "keepLock";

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
        HubLinkService? hubLinkService = null,
        UpnpPortForwardingEngine? upnpService = null,
        WebPak? webPak = null)
    {
        var saveDir = Path.GetFullPath(Path.Combine(contentRoot, options.SavePath));
        var setupMarker = Path.Combine(saveDir, "setup-complete.json");
        var hostAccountReadyMarker = Path.Combine(saveDir, HostAccountEndpoints.HostAccountReadyFileName);
        var hostStopping = app.Services.GetService<IHostApplicationLifetime>()?.ApplicationStopping ?? CancellationToken.None;
        var tunnel = new CloudflaredTunnelService(contentRoot, logger);
        app.Lifetime.ApplicationStopping.Register(tunnel.Dispose);
        var activeUpnp = upnpService ?? new UpnpPortForwardingEngine(
            () => LoadLiveSettings(options, saveDir) ?? new HostSettings(),
            _ => { },
            () => options.WebPort,
            () => [],
            new DisabledUpnpGatewayTransport(),
            logger);
        if (upnpService is null)
        {
            app.Lifetime.ApplicationStopped.Register(activeUpnp.Dispose);
        }

        static bool IsLoopback(HttpContext ctx) => HostOnly.IsHostRequest(ctx);

        bool HasHostToken(HttpContext ctx) => HostOnly.HasHostToken(ctx, options.HostSetupToken);

        var pairedDevices = new PairedDeviceStore(
            Path.Combine(saveDir, ControlOperations.PairedDevicesFileName),
            isRemoteControlAllowed: () =>
                !HNMO.Integrity.BridgeRuntimeFeaturePolicy.IsHostBlocked(saveDir)
                && HNMO.Integrity.SavedHostRules.IsAllowed(HNMO.Integrity.HostFeatureKeys.RemoteControl, saveDir));

        HostSettings? LoadLiveHostSettings() => LiveHostSettings.Read(options.SettingsFilePath).Settings;

        IReadOnlyCollection<string>? LoadTrustedProxies() => LoadLiveHostSettings()?.TrustedControlProxies;

        IReadOnlyCollection<string>? LoadManagementAllowedPeers() => LoadLiveHostSettings()?.ManagementAllowedPeers;

        int ResolveManagementPort() => LiveHostSettings.ReadManagementPort(options.SettingsFilePath);

        IResult? RequireControlAdmin(HttpContext ctx) => AuthorizeControlAdmin(ctx).Denied;

        var refusalLogger = new ControlRefusalLogger();

        (IResult? Denied, AuthenticatedControlDevice? Device) AuthorizeControlAdmin(HttpContext ctx)
        {
            var access = ControlAccessPolicy.Authorize(
                ctx,
                options.HostSetupToken,
                pairedDevices,
                LoadTrustedProxies(),
                ControlDeviceRole.Administrator,
                LoadManagementAllowedPeers(),
                ResolveManagementPort());
            if (access.Allowed)
            {
                return (null, access.Device);
            }

            refusalLogger.LogRefusal(logger, ctx, access.DenyReason);

            var denied = access.DenyReason switch
            {
                ControlAccessDenyReason.Unauthorized => ControlV2Endpoints.BuildErrorResult(
                    StatusCodes.Status401Unauthorized,
                    "unauthorized",
                    "Authentication is required.",
                    "Cần xác thực thiết bị để truy cập."),
                ControlAccessDenyReason.InsufficientRole => ControlV2Endpoints.BuildErrorResult(
                    StatusCodes.Status403Forbidden,
                    "insufficient_role",
                    "This action requires the Administrator role.",
                    "Thao tác này yêu cầu quyền Administrator.",
                    new Dictionary<string, object?>
                    {
                        ["requiredRole"] = nameof(ControlDeviceRole.Administrator),
                        ["actualRole"] = PairedDeviceStore.RoleName(access.Role),
                    }),
                ControlAccessDenyReason.FunctionLocked => ControlV2Endpoints.BuildNeedsGoogleResult(),
                _ => ControlV2Endpoints.BuildErrorResult(
                    StatusCodes.Status403Forbidden,
                    "forbidden_peer",
                    "Requests must originate from loopback, an allowlisted management peer, a verified Tailscale peer, or a trusted private proxy.",
                    "Yêu cầu phải đến từ máy chạy HNMO cục bộ, thiết bị quản lý được phép, thiết bị Tailscale hợp lệ hoặc proxy riêng đáng tin cậy."),
            };
            return (denied, null);
        }

        static IResult Forbidden() => Results.StatusCode(StatusCodes.Status403Forbidden);

        // The host's way in (i072): a program of this computer sends the secret here and gets it back as a cookie. A page load
        // never hands the secret out, so a reverse proxy on this computer, through which every visitor looks local, gives nothing away.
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

        app.MapGet(HNMO.Interfaces.HostPlayerLink.Path, (HttpContext ctx) => HostOnly.OpenGameAsHost(ctx, options.HostSetupToken));

        app.MapGet("/api/control/status", async (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            var primaryConnectPort = launcher?.PrimaryConnectServerPort ?? options.PrimaryConnectServerPort;
            var primaryAdminUrl = launcher?.PrimaryAdminUrl ?? options.PrimaryAdminUrl;
            var statusSettings = LoadLiveSettings(options, saveDir);
            var primarySeason = launcher?.PrimarySeason ?? options.PrimarySeason();
            var dbUp = await ProbeTcpAsync("127.0.0.1", options.DatabasePort, ctx.RequestAborted).ConfigureAwait(false);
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
            };
            var backups = ControlOperations.ListBackups(saveDir);
            var disk = ControlOperations.GetDiskUsage(saveDir, settings.LowDiskWarningMb);
            var incidents = CrashWatchStore.ListIncidents(saveDir);
            var websiteAdminPath = AdminGateway.Current is { } gateway ? await gateway.PathAsync(ctx.RequestAborted).ConfigureAwait(false) : string.Empty;

            // webGame: active primary realm's web readiness (its server list and game servers' greetings through /relay), not
            // only "the web server runs"; desktopReady: the players' listeners of its endpoint snapshot are bound.
            var s6Readiness = readiness?.Get(primarySeason);
            var tailscaleIp = FindTailscaleAddress(saveDir);
            var tailscaleUrl = tailscaleIp is null ? null : $"http://{tailscaleIp}:{options.WebPort}/";
            var tailscaleQrSvg = tailscaleUrl is null ? null : HNMO.Web.TailscaleHelper.BuildQrSvg(tailscaleUrl);
            var hubLinked = launcher?.IsHubAccountLinked()
                ?? new HNMO.Integrity.SeasonAdmissionService(saveDir).GetLinkStatus().IsLinked;
            var seasonSwitches = ResolveSeasonSwitchBanners(launcher, saveDir);

            // The Seasons page asks for the players only when it has to say that seasons restart; it waits 3 seconds in all.
            var online = ctx.Request.Query["players"] == "1"
                ? (await ReadRealmSnapshotsAsync(http, options, ResolveEnabledRealmTargets(launcher, options, saveDir).Targets, TimeSpan.FromSeconds(1.5), ctx.RequestAborted).ConfigureAwait(false)).Online
                : null;
            return Results.Ok(new
            {
                webGame = s6Readiness?.WebReady ?? true,
                webGameState = s6Readiness?.State,
                webGameReason = s6Readiness?.Reason,
                desktopReady = s6Readiness?.DesktopReady,
                hubLinked,
                maxConcurrentSeasons = SeasonAdmissionRules.MaxPlayableSeasons(hubLinked),
                hubSeasonSwitchActive = seasonSwitches.Count > 0,
                seasonSwitches,
                realms = readiness?.All() ?? [],
                realmStatuses = launcher?.RealmStatusSnapshots(online) ?? [],
                worldDataMove = launcher?.DescribeWorldDataMove(),
                databaseMaxConnections = launcher?.DatabaseMaxConnections,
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
                setupNeeded = !File.Exists(hostAccountReadyMarker),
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
            var hostSettings = !string.IsNullOrWhiteSpace(options.SettingsFilePath)
                ? HostSettingsStore.TryLoad(options.SettingsFilePath)
                : null;
            var s6Enabled = hostSettings?.SeasonSixEnabled ?? options.SeasonSixEnabled;
            var s9Enabled = hostSettings?.SeasonNineEnabled ?? options.SeasonNineEnabled;
            var classicEnabled = hostSettings?.ClassicEnabled ?? options.ClassicEnabled;
            var arenaEnabled = (hostSettings?.ArenaEnabled ?? options.ArenaEnabled)
                && HnmoSeasonInstance.HasArenaDependencies(s6Enabled, s9Enabled, classicEnabled);
            var connectBase = hostSettings?.ConnectServerPort is >= 1 and <= 65535
                ? DeveloperFolderPortPlanner.ApplyOffset(hostSettings.ConnectServerPort, options.FolderPortOffset)
                : (options.ConnectServerPort is >= 1 and <= 65535 ? options.ConnectServerPort : DeveloperFolderPortPlanner.ApplyOffset(44406, options.FolderPortOffset));

            void AddConfiguredRealmPort(string seasonKey, bool enabled)
            {
                if (!enabled)
                {
                    return;
                }

                var readyPort = readiness?.Get(seasonKey).ConnectServerPort;
                var port = readyPort is >= 1 and <= 65535
                    ? readyPort.Value
                    : HnmoSeasonInstance.ConnectPortFor(seasonKey, connectBase);
                if (!ports.Any(p => p.Port == port))
                {
                    ports.Add((seasonKey, port));
                }
            }

            AddConfiguredRealmPort(HnmoSeasonInstance.SeasonSix, s6Enabled);
            AddConfiguredRealmPort(HnmoSeasonInstance.SeasonNine, s9Enabled);
            AddConfiguredRealmPort(HnmoSeasonInstance.Arena, arenaEnabled);
            AddConfiguredRealmPort(HnmoSeasonInstance.Classic, classicEnabled);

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

            if (HNMO.Integrity.BridgeRuntimeFeaturePolicy.IsHostBlocked(saveDir))
            {
                return Results.Json(new { ok = false, status = "failed", messageKey = "hostBlocked", message = "Server is blocked by the Hub. / Server đang bị Hub khóa." }, statusCode: 403);
            }

            // The host's own Start removes the emergency lock; the updater asks to keep it.
            var keepLock = ctx.Request.Query.ContainsKey(KeepLockQueryName);
            var op = await launcher.BeginControlOperationRichAsync("start", null, ct => keepLock ? launcher.StartGameCoreAsync(ct) : launcher.UnlockAndStartGameAsync(ct), waitToken: hostStopping, operationToken: hostStopping).ConfigureAwait(false);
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

            // Delegate directly to SyncSecondaryProgramsDetailedAsync so validation, locking, and response schema stay unified.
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

            if (HNMO.Integrity.BridgeRuntimeFeaturePolicy.IsHostBlocked(saveDir))
            {
                return Results.Json(new { ok = false, status = "failed", messageKey = "hostBlocked", message = "Server is blocked by the Hub. / Server đang bị Hub khóa." }, statusCode: 403);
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

            if (HNMO.Integrity.BridgeRuntimeFeaturePolicy.IsHostBlocked(saveDir))
            {
                return Results.Json(new { ok = false, status = "failed", messageKey = "hostBlocked", message = "Server is blocked by the Hub. / Server đang bị Hub khóa." }, statusCode: 403);
            }

            var op = await launcher.BeginControlOperationRichAsync("start", normalized, ct => launcher.UnlockAndStartRealmAsync(normalized, ct), waitToken: hostStopping, operationToken: hostStopping).ConfigureAwait(false);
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

        app.MapPost("/api/control/realms/{season}/visibility", async (string season, HttpContext ctx) =>
        {
            if (!IsLoopback(ctx) || !HasHostToken(ctx))
            {
                return Forbidden();
            }

            if (!HnmoSeasonInstance.TryParse(season, out var normalized))
            {
                return Results.BadRequest(new { status = "failed", ok = false, message = "Unknown realm.", messageKey = "unknownRealm" });
            }

            var (tooLarge, bodyBytes) = await ReadBoundedRequestBodyAsync(ctx.Request, 1024, ctx.RequestAborted).ConfigureAwait(false);
            if (tooLarge)
            {
                return ControlV2Endpoints.BuildErrorResult(
                    StatusCodes.Status413PayloadTooLarge,
                    "payload_too_large",
                    "Request body is too large.",
                    "Nội dung yêu cầu quá lớn.");
            }

            bool visible = true;
            if (bodyBytes.Length > 0 && !bodyBytes.All(b => b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n'))
            {
                try
                {
                    using var doc = JsonDocument.Parse(bodyBytes);
                    if (doc.RootElement.ValueKind != JsonValueKind.Object)
                    {
                        return ControlV2Endpoints.BuildErrorResult(
                            StatusCodes.Status400BadRequest,
                            "invalid_json",
                            "Request body must be a JSON object.",
                            "Nội dung yêu cầu phải là JSON hợp lệ.");
                    }

                    if (doc.RootElement.TryGetProperty("visible", out var visEl))
                    {
                        if (visEl.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                        {
                            return ControlV2Endpoints.BuildErrorResult(
                                StatusCodes.Status400BadRequest,
                                "invalid_visibility",
                                "Set visible to true or false.",
                                "Hãy đặt visible là true hoặc false.");
                        }

                        visible = visEl.GetBoolean();
                    }
                }
                catch (JsonException)
                {
                    return ControlV2Endpoints.BuildErrorResult(
                        StatusCodes.Status400BadRequest,
                        "invalid_json",
                        "Request body must be a JSON object.",
                        "Nội dung yêu cầu phải là JSON hợp lệ.");
                }
            }

            var settingsPath = !string.IsNullOrWhiteSpace(options.SettingsFilePath)
                ? options.SettingsFilePath
                : Path.Combine(saveDir, HostSettingsStore.FileName);
            return ControlV2Endpoints.SetRealmVisibility(settingsPath, options.SettingsFilePath, normalized, visible, logger, "host window");
        });

        app.MapGet("/api/control/host-window/summary", async (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            var hostSettingsPath = !string.IsNullOrWhiteSpace(options.SettingsFilePath)
                ? options.SettingsFilePath
                : Path.Combine(saveDir, "hnmo-settings.json");
            var hostSettings = HostSettingsStore.TryLoad(hostSettingsPath);

            // The host window polls this every few seconds: network cards, the Tailscale address (and its QR code) and the
            // save folder size change rarely and are slow to read, so they are cached for a minute (H2, 21 Dec 2026).
            var (lanUrl, tailscaleUrl, tailscaleQrSvg) = HostWindowSupport.Cached(
                $"addresses|{options.WebPort}",
                TimeSpan.FromSeconds(60),
                () =>
                {
                    var tailscaleIp = FindTailscaleAddress(saveDir);
                    var tsUrl = tailscaleIp is null ? null : $"http://{tailscaleIp}:{options.WebPort}/";
                    var tsQr = tsUrl is null ? null : HNMO.Web.TailscaleHelper.BuildQrSvg(tsUrl);
                    var lanIp = HomeNetwork.FindAddress();
                    var lan = lanIp is null ? $"http://localhost:{options.WebPort}/" : $"http://{lanIp}:{options.WebPort}/";
                    return (lan, tsUrl, tsQr);
                });

            var (s6On, s9On, _, classicOn, adminUrls) = ResolveEnabledRealmTargets(launcher, options, saveDir, hostSettings);
            var (snapshots, onlineByRealm) = await ReadRealmSnapshotsAsync(http, options, adminUrls, TimeSpan.FromSeconds(3), ctx.RequestAborted).ConfigureAwait(false);

            var internetUrl = ResolveInternetPlayUrl(hostSettings, options.WebPort, snapshots, options.OpenBrowserUrl);

            var realmStatuses = launcher?.RealmStatusSnapshots(onlineByRealm) ?? [];
            var proc = Process.GetCurrentProcess();
            var workingSetMb = Math.Round(proc.WorkingSet64 / (1024.0 * 1024.0), 1);
            var settings = MaintenanceSettings.Load(saveDir);
            var disk = HostWindowSupport.Cached(
                $"disk|{saveDir}|{settings.LowDiskWarningMb}",
                TimeSpan.FromSeconds(60),
                () => ControlOperations.GetDiskUsage(saveDir, settings.LowDiskWarningMb));
            var dbUp = await ProbeTcpAsync("127.0.0.1", options.DatabasePort, ctx.RequestAborted).ConfigureAwait(false);
            var realmSwitches = BuildRealmSwitches(launcher, options, saveDir, hostSettings);
            var hostAccountReady = await HostAccountEndpoints.ProbeHostAccountReadyAsync(http, options, launcher?.PrimaryAdminUrl ?? options.PrimaryAdminUrl, saveDir, logger, ctx.RequestAborted).ConfigureAwait(false);
            var primaryHostSeason = launcher?.PrimarySeason ?? options.PrimarySeason();
            var s6Readiness = readiness?.Get(primaryHostSeason);
            var backups = ControlOperations.ListBackups(saveDir);
            var maintenanceMode = snapshots.Any(s => s.TryGetProperty("maintenanceMode", out var mm) && mm.ValueKind == JsonValueKind.True);
            var weekendBoost = snapshots.Any(s => s.TryGetProperty("weekendBoost", out var wb) && wb.ValueKind == JsonValueKind.True);
            var whiteLabelAllowed = HNMO.Integrity.BridgeRuntimeFeaturePolicy.IsFeatureAllowed("whitelabel-classic:whitelabel-client", saveDir);
            var hostBrand = whiteLabelAllowed ? (hostSettings?.Brand ?? new HostBrandSettings()) : new HostBrandSettings();
            var windowColours = HostWindowColours.Of(hostSettings, saveDir);
            var gameName = !whiteLabelAllowed
                ? HostBrandSettings.DefaultName
                : !string.IsNullOrWhiteSpace(hostBrand.Name)
                    ? hostBrand.EffectiveName
                    : (TryReadConfiguredGameName(setupMarker) is { Length: > 0 } legacyName
                        ? legacyName
                        : hostBrand.EffectiveName);

            var snap = launcher?.GetStartupSnapshot();
            var seasonSwitches = ResolveSeasonSwitchBanners(launcher, saveDir);
            var interruptedRestore = launcher is { IsRestoreInProgress: false }
                ? launcher.PruneAndListPendingSnapshots().FirstOrDefault(static s => s.CanRollback)
                : null;
            return Results.Ok(new
            {
                interruptedRestoreId = interruptedRestore?.Id,
                interruptedRestoreTime = interruptedRestore?.CreatedSydney,
                gameName,
                logoUrl = hostBrand.EffectiveWebsiteLogoUrl,
                windowTheme = HostWindowColours.ThemeOf(hostSettings),
                hasCustomBrand = HostWindowColours.BrandOf(hostSettings, saveDir) is not null,
                accentColor = windowColours.Accent ?? string.Empty,
                backgroundColor = windowColours.Background ?? string.Empty,
                panelColor = windowColours.Surface ?? string.Empty,
                textColor = windowColours.Text ?? string.Empty,
                classicEnabled = hostSettings?.ClassicEnabled ?? false,
                version = PackageBuildInfo.Running?.Version is { Length: > 0 } runningVersion
                    ? runningVersion
                    : typeof(ControlEndpoints).Assembly.GetName().Version?.ToString(3) ?? string.Empty,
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
                hubSeasonSwitchActive = seasonSwitches.Count > 0,
                seasonSwitches,
                snapshots,
                backups,
                lastBackup = backups.FirstOrDefault(),
                backupFailure = BackupAlarm.Read(saveDir) is { } failed ? new { at = failed.At, automatic = failed.Automatic, reason = failed.Reason.ToString(), messageEn = BackupAlarm.Describe(failed).MessageEn, messageVi = BackupAlarm.Describe(failed).MessageVi } : null,
                backupTotalBytes = backups.Sum(b => b.SizeBytes),
                recentEvents = HostRecentEvents.Snapshot(saveDir, 8),
                addresses = new { lanUrl, internetUrl, tailscaleUrl, tailscaleQrSvg },
                phonePlay = PhonePlay.ForHost(options.WebPort, saveDir).Select(address => new { kind = address.Kind, url = address.Url, qrPng = address.QrPng }).ToArray(),
                phonePlayAllowed = HNMO.Integrity.SavedHostRules.IsAllowed(HNMO.Integrity.HostFeatureKeys.PhonePlay, saveDir),
                tailscaleAllowed = HNMO.Integrity.SavedHostRules.IsAllowed(HNMO.Integrity.HostFeatureKeys.Tailscale, saveDir),
                showTailscaleToPlayers = hostSettings?.ShowTailscaleToPlayers is true,
                scheduledRestart = HostRestartCountdown.Status(),
                lastShutdown = launcher?.LastShutdown ?? GameLauncher.TryReadLastShutdown(saveDir),
                realmSwitches,
                hostAccountReady,
                startup = snap is null
                    ? null
                    : new HostWindowStartupInfo(
                        snap.Stage.ToString().ToLowerInvariant(),
                        snap.Stage is StartupStage.Ready or StartupStage.Idle ? 100 : Math.Clamp(snap.Percent, 0, 99),
                        snap.Stage is StartupStage.Ready or StartupStage.Idle ? "ready" : GameLauncher.PhaseKey(snap.Phase),
                        snap.Text,
                        snap.FirstRun,
                        (int)Math.Max(0, snap.Elapsed.TotalSeconds),
                        snap.Error),
            });
        });

        // The launcher's season panel: figures the season's own server measured. Asked only while a panel is open.
        app.MapGet("/api/control/host-window/season-diagnostics", async (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            if (!HnmoSeasonInstance.TryParse(ctx.Request.Query["realm"].ToString(), out var season))
            {
                return Results.BadRequest(new { ok = false, messageKey = "unknownSeason" });
            }

            // HNMO knows the seasons it starts itself; when the servers are started by hand, only the season itself can tell.
            var running = options.Enabled ? launcher?.RunningRealmsForControl().Contains(season) : null;
            JsonElement? measured = null;
            if (running is not false)
            {
                var url = RealmAdminUrl(options, LoadLiveSettings(options, saveDir), season);
                measured = await ReadSeasonDiagnosticsAsync(http, options, season, url, TimeSpan.FromSeconds(3), ctx.RequestAborted).ConfigureAwait(false);
            }

            return Results.Ok(new { realm = season, running = running ?? measured is not null, measured });
        });

        // Host window "Starts with HNMO" switch per realm (owner 21 Dec 2026, H7): the same checks and the same save + sync
        // as the admin panel's Seasons page, so the window can never turn on a realm the admin panel would refuse.
        app.MapPost("/api/control/host-window/realm-enabled", async (HttpContext ctx, HostWindowRealmEnabledDto body) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            var settingsPath = !string.IsNullOrWhiteSpace(options.SettingsFilePath)
                ? options.SettingsFilePath
                : Path.Combine(saveDir, "hnmo-settings.json");
            var admission = launcher?.AdmissionServiceForControl() ?? new HNMO.Integrity.SeasonAdmissionService(saveDir);
            // Read inside the switch lock (HostWindowSupport.ApplyAsync), so concurrent switch changes see the live list.
            Func<IReadOnlySet<string>> running = () => launcher?.RunningRealmsForControl() ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Func<CancellationToken, Task<RealmActionOutcome>>? sync = launcher is null
                ? null
                : _ => launcher.SyncSecondaryProgramsDetailedAsync(hostStopping);
            var decision = await HostWindowSupport.ApplyAsync(
                settingsPath,
                body.Season,
                body.Enabled,
                admission,
                running,
                options.SeasonNineDataAvailable,
                sync,
                hostStopping).ConfigureAwait(false);
            if (!decision.Allowed)
            {
                logger.LogWarning("Host window refused turning {Season} {State}: {Reason}", body.Season, body.Enabled ? "on" : "off", decision.ReasonEn);
                return Results.Json(
                    new
                    {
                        ok = false,
                        message = $"{decision.ReasonEn} / {decision.ReasonVi}",
                        messageEn = decision.ReasonEn,
                        messageVi = decision.ReasonVi,
                        messageKey = decision.ReasonKey,
                    },
                    statusCode: decision.StatusCode);
            }

            if (HnmoSeasonInstance.TryParse(body.Season, out var normalizedSeason))
            {
                HostRecentEvents.Record(
                    body.Enabled ? $"{normalizedSeason.ToUpperInvariant()} now starts with HNMO." : $"{normalizedSeason.ToUpperInvariant()} no longer starts with HNMO.",
                    options.SettingsFilePath);
            }

            if (readiness is not null)
            {
                _ = Task.Run(() => readiness.ProbeAllAsync(CancellationToken.None));
            }

            var after = HostSettingsStore.TryLoad(settingsPath);
            return Results.Ok(new
            {
                ok = true,
                season = normalizedSeason,
                enabled = body.Enabled,
                realmSwitches = after is null ? [] : HostWindowSupport.EvaluateSwitches(
                    after,
                    launcher?.AdmissionServiceForControl() ?? admission,
                    running(),
                    options.SeasonNineDataAvailable,
                    startedForPrograms: launcher?.StartedForPrograms(),
                    maxConnections: launcher?.DatabaseMaxConnections),
                realmStatuses = launcher?.RealmStatusSnapshots() ?? [],
            });
        });

        app.MapPost("/api/control/host-window/message", async (HttpContext ctx, HostWindowMessageDto body) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            var (_, _, _, _, allTargets) = ResolveEnabledRealmTargets(launcher, options, saveDir);
            var targets = string.IsNullOrWhiteSpace(body.Season)
                ? allTargets.Select(t => t.Url).ToList()
                : allTargets.Where(t => string.Equals(t.Season, HnmoSeasonInstance.Parse(body.Season), StringComparison.OrdinalIgnoreCase)).Select(t => t.Url).ToList();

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

            var liveKick = LoadLiveSettings(options, saveDir);
            var target = RealmAdminUrl(options, liveKick, HnmoSeasonInstance.Parse(body.Season));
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

            var (_, _, _, _, maintTargets) = ResolveEnabledRealmTargets(launcher, options, saveDir);
            foreach (var (_, target) in maintTargets)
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

        app.MapPost("/api/control/host-window/show-tailscale", (HttpContext ctx, HostWindowToggleDto body) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            var settingsPath = !string.IsNullOrWhiteSpace(options.SettingsFilePath)
                ? options.SettingsFilePath
                : Path.Combine(saveDir, "hnmo-settings.json");
            try
            {
                var settings = HostSettingsStore.LoadToSave(settingsPath);
                settings.ShowTailscaleToPlayers = body.Enabled;
                HostSettingsStore.Save(settingsPath, settings);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HostSettingsUnreadableException)
            {
                logger.LogError(ex, "Could not save whether players see the Tailscale address.");
                const string messageEn = "This wasn't saved: the settings file can't be written now. Try again.";
                const string messageVi = "Chưa lưu được: tệp cài đặt đang không ghi được. Hãy thử lại.";
                return Results.Json(new { ok = false, message = $"{messageEn} / {messageVi}", messageEn, messageVi }, statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            HostRecentEvents.Record(body.Enabled ? "Players see the Tailscale address." : "Players no longer see the Tailscale address.", options.SettingsFilePath);
            return Results.Ok(new { ok = true, enabled = body.Enabled });
        });

        app.MapPost("/api/control/host-window/theme", (HttpContext ctx, HostWindowThemeDto body) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            var theme = body.Theme?.Trim().ToLowerInvariant() ?? string.Empty;
            if (!HostWindowColours.IsTheme(theme))
            {
                const string invalidEn = "There is no such colour theme.";
                const string invalidVi = "Không có bộ màu này.";
                return Results.Json(new { ok = false, error = "invalid_theme", message = $"{invalidEn} / {invalidVi}", messageEn = invalidEn, messageVi = invalidVi }, statusCode: StatusCodes.Status400BadRequest);
            }

            var settingsPath = !string.IsNullOrWhiteSpace(options.SettingsFilePath)
                ? options.SettingsFilePath
                : Path.Combine(saveDir, "hnmo-settings.json");
            HostSettings savedSettings;
            try
            {
                var settings = HostSettingsStore.LoadToSave(settingsPath);
                settings.WindowTheme = theme;
                HostSettingsStore.Save(settingsPath, settings);
                savedSettings = settings;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HostSettingsUnreadableException)
            {
                logger.LogError(ex, "Could not save the theme of the server launcher.");
                const string messageEn = "This wasn't saved: the settings file can't be written now. Try again.";
                const string messageVi = "Chưa lưu được: tệp cài đặt đang không ghi được. Hãy thử lại.";
                return Results.Json(new { ok = false, error = "settings_not_saved", message = $"{messageEn} / {messageVi}", messageEn, messageVi }, statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            var windowColours = HostWindowColours.Of(savedSettings, saveDir);
            var hasCustomBrand = HostWindowColours.BrandOf(savedSettings, saveDir) is not null;
            HostRecentEvents.Record($"Changed launcher theme to {theme}.", options.SettingsFilePath);
            return Results.Ok(new
            {
                ok = true,
                theme,
                hasCustomBrand,
                accentColor = windowColours.Accent ?? string.Empty,
                backgroundColor = windowColours.Background ?? string.Empty,
                panelColor = windowColours.Surface ?? string.Empty,
                textColor = windowColours.Text ?? string.Empty,
            });
        });

        app.MapPost("/api/control/host-window/weekend-boost", async (HttpContext ctx, HostWindowToggleDto body) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            var (_, _, _, _, boostTargets) = ResolveEnabledRealmTargets(launcher, options, saveDir);
            foreach (var (_, target) in boostTargets)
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

            HostRecentEvents.Record(body.Enabled ? "Weekend boost (2x EXP) enabled." : "Weekend boost (2x EXP) disabled.", options.SettingsFilePath);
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
                        ? "Server restarting now! / Server đang khởi động lại ngay!"
                        : $"Server restarting in {minLeft} min. / Server sẽ khởi động lại sau {minLeft} phút.";
                    var (_, _, _, _, countdownTargets) = ResolveEnabledRealmTargets(launcher, options, saveDir);
                    foreach (var (_, target) in countdownTargets)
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

            var hostSettingsPath = !string.IsNullOrWhiteSpace(options.SettingsFilePath)
                ? options.SettingsFilePath
                : Path.Combine(saveDir, "hnmo-settings.json");
            var hostSettings = HostSettingsStore.TryLoad(hostSettingsPath);
            var primaryConnectPort = ResolvePrimaryConnectServerPort(launcher, options, hostSettings);
            var addr = hostSettings?.GameAddress?.Trim();
            if (string.IsNullOrWhiteSpace(addr) || addr.Equals("public", StringComparison.OrdinalIgnoreCase))
            {
                return Results.Ok(new
                {
                    reachable = false,
                    en = "No public address is set. Home PC: friends on Wi-Fi or Tailscale can join (in Tailscale, use \"Share\" on this single game computer only — never invite friends to your whole tailnet). VPS with a public IP/domain: set it in Host Settings and open TCP ports " + options.WebPort + " and " + primaryConnectPort + " — friends connect directly with no Tailscale needed.",
                    vi = "Chưa đặt địa chỉ công khai. Máy nhà: bạn bè cùng Wi-Fi hoặc qua Tailscale vào được (trên Tailscale chỉ dùng \"Share\" cho riêng máy game này — không mời vào toàn bộ tailnet). VPS có IP/tên miền công khai: nhập trong Cài đặt server và mở cổng TCP " + options.WebPort + ", " + primaryConnectPort + " — bạn bè vào thẳng, không cần Tailscale.",
                });
            }

            var formattedWebEndpoint = FormatHostPort(addr, options.WebPort);
            if (await IsNonPublicHostAsync(addr, ctx.RequestAborted).ConfigureAwait(false))
            {
                return Results.Ok(new
                {
                    reachable = false,
                    lanOnly = true,
                    en = $"{addr} is a home network only address (private LAN, CGNAT, or Tailscale). Outside players cannot join directly over the internet with this address. Friends on the same Wi-Fi/LAN or Tailscale can join at {formattedWebEndpoint} (game port {primaryConnectPort}). For direct internet play, set your public IP or domain in Host Settings.",
                    vi = $"{addr} là địa chỉ chỉ dùng trong mạng nhà (LAN nội bộ, CGNAT hoặc Tailscale). Người chơi bên ngoài không thể vào thẳng qua internet bằng địa chỉ này. Bạn bè cùng Wi-Fi/LAN hoặc qua Tailscale có thể vào tại {formattedWebEndpoint} (cổng game {primaryConnectPort}). Để chơi thẳng qua internet, hãy đặt IP hoặc tên miền công khai trong Cài đặt server.",
                });
            }

            if (!HNMO.Integrity.SavedHostRules.IsAllowed(HNMO.Integrity.HostFeatureKeys.OpenPorts, saveDir))
            {
                return Results.Ok(new
                {
                    reachable = false,
                    locked = true,
                    en = "Checking ports from the internet is off for this server until opening ports in the router is enabled.",
                    vi = "Kiểm tra cổng từ Internet đang tắt cho server này cho đến khi bật mở cổng trên router.",
                });
            }

            var webOk = await ProbeTcpAsync(addr, options.WebPort, ctx.RequestAborted).ConfigureAwait(false);
            var csOk = await ProbeTcpAsync(addr, primaryConnectPort, ctx.RequestAborted).ConfigureAwait(false);
            var reachable = webOk && csOk;
            return Results.Ok(new
            {
                reachable,
                en = reachable
                    ? $"Outside players can join directly at {formattedWebEndpoint} (game port {primaryConnectPort} is open; no Tailscale needed)."
                    : $"Outside players cannot reach {addr} yet (web {options.WebPort}: {(webOk ? "open" : "closed")}, game {primaryConnectPort}: {(csOk ? "open" : "closed")}). Forward those TCP ports on your router/VPS firewall and allow them in Windows Firewall.",
                vi = reachable
                    ? $"Người chơi bên ngoài có thể vào thẳng qua {formattedWebEndpoint} (cổng game {primaryConnectPort} đang mở; không cần Tailscale)."
                    : $"Người chơi bên ngoài chưa kết nối được tới {addr} (web {options.WebPort}: {(webOk ? "mở" : "đóng")}, game {primaryConnectPort}: {(csOk ? "mở" : "đóng")}). Hãy mở các cổng TCP này trên router/tường lửa VPS và cho phép qua Windows Firewall.",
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
            if (ctx.Request.Query["update"] == "1")
            {
                launcher?.MarkStopForUpdate();
            }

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
                realmsSavedCount = outcome.RealmsSavedCount,
                realmsExitedCount = outcome.RealmsExitedCount,
                unconfirmedRealms = outcome.UnconfirmedRealms ?? [],
                stillStartingRealms = outcome.StillStartingRealms ?? [],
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
            updater.IsHostLocked = () => launcher.IsHostLocked;
            updater.OnFeaturePolicyUpdated = () => _ = Task.Run(async () =>
            {
                try
                {
                    await launcher.ApplyActiveSeasonSwitchesAsync(hostStopping).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (hostStopping.IsCancellationRequested)
                {
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Applying active Hub season switches failed.");
                }
            });
        }

        // The host update flow (owner, 12 Dec 2026; daily since 1.1.0; HostUpdateService.cs): a daily look at the latest file, the banners and
        // the popup, and the install by itself at the host's quiet time through this updater.
        var hostUpdate = HostUpdateWiring.Map(app, updater, options, saveDir, HasHostToken, logger);
        var activeHubLink = hubLinkService ?? new HubLinkService(saveDir, () => http, logger, loopbackPortProvider: () => options.WebPort);
        HubLinkEndpoints.Map(app, options, activeHubLink);
        app.Lifetime.ApplicationStarted.Register(() => activeHubLink.Start(TimeSpan.FromHours(6), app.Lifetime.ApplicationStopping, initialDelay: TimeSpan.FromMinutes(5)));
        app.MapPost("/api/control/pairing/start", async (HttpContext ctx) =>
        {
            var (denied, issuer) = AuthorizeControlAdmin(ctx);
            if (denied is not null)
            {
                return denied;
            }

            if (!pairedDevices.IsRemoteControlAllowed)
            {
                return ControlV2Endpoints.BuildNeedsGoogleResult();
            }

            const int MaxPairingBodyBytes = 4 * 1024;
            var (bodyTooLarge, bodyBytes) = await ReadBoundedRequestBodyAsync(ctx.Request, MaxPairingBodyBytes, ctx.RequestAborted).ConfigureAwait(false);
            if (bodyTooLarge)
            {
                return ControlV2Endpoints.BuildErrorResult(
                    StatusCodes.Status413PayloadTooLarge,
                    "payload_too_large",
                    "Request body exceeds the 4 KB limit.",
                    "Nội dung yêu cầu vượt quá giới hạn 4 KB.",
                    new Dictionary<string, object?> { ["maxBytes"] = MaxPairingBodyBytes });
            }

            string? role = null;
            int? ttlSeconds = null;
            try
            {
                if (bodyBytes.Length > 0 && !bodyBytes.All(b => b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n'))
                {
                    using var doc = JsonDocument.Parse(bodyBytes);
                    if (doc.RootElement.ValueKind != JsonValueKind.Object)
                    {
                        return ControlV2Endpoints.BuildErrorResult(
                            StatusCodes.Status400BadRequest,
                            "invalid_json",
                            "Request body must be a valid JSON object.",
                            "Nội dung yêu cầu phải là JSON hợp lệ.");
                    }

                    if (doc.RootElement.TryGetProperty("role", out var roleEl) && roleEl.ValueKind != JsonValueKind.Null)
                    {
                        if (roleEl.ValueKind != JsonValueKind.String)
                        {
                            return ControlV2Endpoints.BuildErrorResult(
                                StatusCodes.Status400BadRequest,
                                "invalid_json",
                                "role must be a string.",
                                "Trường role phải là chuỗi văn bản.");
                        }

                        role = roleEl.GetString();
                    }

                    if (doc.RootElement.TryGetProperty("ttlSeconds", out var ttlEl) && ttlEl.ValueKind != JsonValueKind.Null)
                    {
                        if (ttlEl.ValueKind != JsonValueKind.Number || !ttlEl.TryGetInt32(out var secs))
                        {
                            return ControlV2Endpoints.BuildErrorResult(
                                StatusCodes.Status400BadRequest,
                                "invalid_json",
                                "ttlSeconds must be an integer.",
                                "Trường ttlSeconds phải là số nguyên.");
                        }

                        ttlSeconds = secs;
                    }
                }
            }
            catch (JsonException)
            {
                return ControlV2Endpoints.BuildErrorResult(
                    StatusCodes.Status400BadRequest,
                    "invalid_json",
                    "Request body must be a valid JSON object.",
                    "Nội dung yêu cầu phải là JSON hợp lệ.");
            }

            var effectiveRole = string.IsNullOrWhiteSpace(role) ? nameof(ControlDeviceRole.Viewer) : role!;
            if (!PairedDeviceStore.TryParseRole(effectiveRole, out _, out var canonicalRole))
            {
                return ControlV2Endpoints.BuildErrorResult(
                    StatusCodes.Status400BadRequest,
                    "invalid_role",
                    "Role must be Viewer, Operator, or Administrator.",
                    "Vai trò phải là Viewer, Operator hoặc Administrator.");
            }

            TimeSpan? ttl = ttlSeconds is > 0 ? TimeSpan.FromSeconds(Math.Min(ttlSeconds.Value, 900)) : null;
            if (pairedDevices.TryStartPairing(canonicalRole, ttl, issuer) is not { } started)
            {
                return ControlV2Endpoints.BuildErrorResult(
                    StatusCodes.Status401Unauthorized,
                    "unauthorized",
                    "Authentication is required.",
                    "Cần xác thực thiết bị để truy cập.");
            }

            var qrSvg = TailscaleHelper.BuildQrSvg($"hnmo-pair://{started.Code}");
            return Results.Ok(new
            {
                code = started.Code,
                role = started.Role,
                expiresUtc = started.ExpiresUtc,
                qrSvg,
            });
        });

        const int MaxPairingRedeemBodyBytes = 4 * 1024;
        const int MaxGlobalPairingRedeemAttemptsPerWindow = 20;
        var globalRedeemGate = new object();
        var globalRedeemAttempts = new Queue<DateTimeOffset>();

        bool TryConsumeGlobalRedeemAttempt()
        {
            var now = DateTimeOffset.UtcNow;
            var cutoff = now - PairedDeviceStore.RedeemRateLimitWindow;
            lock (globalRedeemGate)
            {
                while (globalRedeemAttempts.Count > 0 && globalRedeemAttempts.Peek() <= cutoff)
                {
                    globalRedeemAttempts.Dequeue();
                }

                if (globalRedeemAttempts.Count >= MaxGlobalPairingRedeemAttemptsPerWindow)
                {
                    return false;
                }

                globalRedeemAttempts.Enqueue(now);
                return true;
            }
        }

        app.MapPost("/api/control/pairing/redeem", async (HttpContext ctx) =>
        {
            if (!ControlAccessPolicy.IsManagementPortAllowed(ctx, ResolveManagementPort())
                || !ControlAccessPolicy.IsPrivateNetworkPeer(ctx, LoadTrustedProxies(), LoadManagementAllowedPeers()))
            {
                return ControlV2Endpoints.BuildErrorResult(
                    StatusCodes.Status403Forbidden,
                    "forbidden_peer",
                    "This peer is not permitted to redeem pairing codes.",
                    "Thiết bị này không được phép sử dụng mã ghép nối.");
            }

            var (bodyTooLarge, bodyBytes) = await ReadBoundedRequestBodyAsync(ctx.Request, MaxPairingRedeemBodyBytes, ctx.RequestAborted).ConfigureAwait(false);
            if (bodyTooLarge)
            {
                return ControlV2Endpoints.BuildErrorResult(
                    StatusCodes.Status413PayloadTooLarge,
                    "payload_too_large",
                    "Request body exceeds the 4 KB limit.",
                    "Nội dung yêu cầu vượt quá giới hạn 4 KB.",
                    new Dictionary<string, object?> { ["maxBytes"] = MaxPairingRedeemBodyBytes });
            }

            // Enforce per-IP rate limit before consuming the global quota so one noisy peer cannot starve others.
            var rateKey = ResolvePairingRedeemRateKey(ctx);
            if (!pairedDevices.TryConsumeRedeemAttemptForPeer(rateKey))
            {
                return ControlV2Endpoints.BuildErrorResult(
                    StatusCodes.Status429TooManyRequests,
                    "rate_limited",
                    "Too many pairing attempts from this peer. Please wait and try again.",
                    "Quá nhiều lượt thử ghép nối từ thiết bị này. Vui lòng chờ rồi thử lại.");
            }

            if (!TryConsumeGlobalRedeemAttempt())
            {
                return ControlV2Endpoints.BuildErrorResult(
                    StatusCodes.Status429TooManyRequests,
                    "rate_limited",
                    "Too many pairing attempts. Please wait and try again.",
                    "Quá nhiều lượt thử ghép nối. Vui lòng chờ rồi thử lại.");
            }

            if (!pairedDevices.IsRemoteControlAllowed)
            {
                return ControlV2Endpoints.BuildNeedsGoogleResult();
            }

            string? code = null;
            string? name = null;
            try
            {
                if (bodyBytes.Length == 0)
                {
                    return ControlV2Endpoints.BuildErrorResult(
                        StatusCodes.Status400BadRequest,
                        "invalid_json",
                        "Request body must be a valid JSON object.",
                        "Nội dung yêu cầu phải là JSON hợp lệ.");
                }

                using var doc = JsonDocument.Parse(bodyBytes);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return ControlV2Endpoints.BuildErrorResult(
                        StatusCodes.Status400BadRequest,
                        "invalid_json",
                        "Request body must be a valid JSON object.",
                        "Nội dung yêu cầu phải là JSON hợp lệ.");
                }

                if (doc.RootElement.TryGetProperty("code", out var codeEl) && codeEl.ValueKind == JsonValueKind.String)
                {
                    code = codeEl.GetString();
                }

                if (doc.RootElement.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String)
                {
                    name = nameEl.GetString();
                }
            }
            catch (JsonException)
            {
                return ControlV2Endpoints.BuildErrorResult(
                    StatusCodes.Status400BadRequest,
                    "invalid_json",
                    "Request body must be a valid JSON object.",
                    "Nội dung yêu cầu phải là JSON hợp lệ.");
            }

            var redeemed = pairedDevices.RedeemPairing(code, name, rateKey, rateLimitAlreadyChecked: true);
            var backupKey = redeemed.Status == PairingRedeemStatus.Ok ? RemoteBackupExport.TryReadKey(saveDir, logger) : null;
            return redeemed.Status switch
            {
                PairingRedeemStatus.Ok when redeemed.Device is { } d => Results.Ok(new
                {
                    deviceId = d.DeviceId,
                    name = d.Name,
                    role = d.Role,
                    token = d.Token,
                    createdUtc = d.CreatedUtc,
                    backupKeyId = backupKey?.Id,
                    backupKeySaved = backupKey?.IsSaved,
                    serverName = GameLauncher.TryReadSetupGameName(saveDir),
                }),
                PairingRedeemStatus.RateLimited => ControlV2Endpoints.BuildErrorResult(
                    StatusCodes.Status429TooManyRequests,
                    "rate_limited",
                    "Too many pairing attempts from this peer. Please wait and try again.",
                    "Quá nhiều lượt thử ghép nối từ thiết bị này. Vui lòng chờ rồi thử lại."),
                PairingRedeemStatus.InvalidName => ControlV2Endpoints.BuildErrorResult(
                    StatusCodes.Status400BadRequest,
                    "invalid_name",
                    "Device name is required and must be valid.",
                    "Cần nhập tên thiết bị hợp lệ."),
                PairingRedeemStatus.Expired => ControlV2Endpoints.BuildErrorResult(
                    StatusCodes.Status401Unauthorized,
                    "pairing_expired",
                    "This pairing code has expired. Start a new pairing on the host.",
                    "Mã ghép nối đã hết hạn. Vui lòng tạo mã mới trên máy chạy HNMO."),
                _ => ControlV2Endpoints.BuildErrorResult(
                    StatusCodes.Status401Unauthorized,
                    "invalid_pairing_code",
                    "Invalid pairing code.",
                    "Mã ghép nối không hợp lệ."),
            };
        });

        app.MapGet("/api/control/devices", (HttpContext ctx) =>
        {
            if (RequireControlAdmin(ctx) is { } denied)
            {
                return denied;
            }

            return Results.Ok(new { devices = pairedDevices.ListDevices() });
        });

        app.MapPost("/api/control/devices/{deviceId}/revoke", (HttpContext ctx, string deviceId) =>
        {
            if (RequireControlAdmin(ctx) is { } denied)
            {
                return denied;
            }

            return pairedDevices.RevokeDevice(deviceId)
                ? Results.Ok(new { revoked = true, deviceId })
                : ControlV2Endpoints.BuildErrorResult(
                    StatusCodes.Status404NotFound,
                    "device_not_found",
                    "Paired device not found.",
                    "Không tìm thấy thiết bị đã ghép nối.");
        });

        app.MapGet("/api/control/remote-backup-key/status", (HttpContext ctx) =>
        {
            if (!IsLoopback(ctx) || !HasHostToken(ctx))
            {
                return Forbidden();
            }

            var state = RemoteBackup.GetOrCreateKey(saveDir);
            return Results.Ok(new
            {
                keyId = RemoteBackup.GetKeyId(state.RecoveryKey),
                saved = state.IsSaved,
            });
        });

        app.MapGet("/api/control/remote-backup-key", (HttpContext ctx) =>
        {
            if (!IsLoopback(ctx) || !HasHostToken(ctx))
            {
                return Forbidden();
            }

            var state = RemoteBackup.GetOrCreateKey(saveDir);
            HostRecentEvents.Record("Recovery key viewed in Admin Panel.", options.SettingsFilePath);
            return Results.Ok(new
            {
                key = state.RecoveryKey,
                keyId = RemoteBackup.GetKeyId(state.RecoveryKey),
                saved = state.IsSaved,
            });
        });

        app.MapPost("/api/control/remote-backup-key/saved", async (HttpContext ctx) =>
        {
            if (!IsLoopback(ctx) || !HasHostToken(ctx))
            {
                return Forbidden();
            }

            ControlConfirmBackupKeyRequest? req = null;
            try
            {
                req = await ctx.Request.ReadFromJsonAsync<ControlConfirmBackupKeyRequest>(ctx.RequestAborted).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                return Results.BadRequest(new
                {
                    ok = false,
                    messageKey = "invalidJson",
                    message = "Request body must be valid JSON.",
                    messageEn = "Request body must be valid JSON.",
                    messageVi = "Nội dung yêu cầu phải là JSON hợp lệ.",
                });
            }

            if (!RemoteBackup.ConfirmKeySaved(saveDir, req?.KeyId))
            {
                return Results.Conflict(new
                {
                    ok = false,
                    messageKey = "keyMismatch",
                    message = "The recovery key changed. Reload this page and save the current key.",
                    messageEn = "The recovery key changed. Reload this page and save the current key.",
                    messageVi = "Khóa khôi phục đã thay đổi. Hãy tải lại trang và lưu khóa hiện tại.",
                });
            }

            var state = RemoteBackup.GetOrCreateKey(saveDir);
            return Results.Ok(new
            {
                ok = true,
                keyId = RemoteBackup.GetKeyId(state.RecoveryKey),
                saved = state.IsSaved,
            });
        });

        ControlV2Endpoints.Map(
            app,
            launcher,
            options,
            saveDir,
            contentRoot,
            http,
            updater,
            readiness,
            pairedDevices,
            LoadTrustedProxies,
            logger,
            portalOptions,
            hostStopping,
            hostUpdate,
            getManagementAllowedPeers: LoadManagementAllowedPeers,
            getManagementPort: ResolveManagementPort);

        async Task<UpdateReadinessCheck> EvaluateUpdateReadinessAsync(CancellationToken ct)
        {
            var status = await updater.StatusAsync(check: false, ct).ConfigureAwait(false);
            var liveSettings = string.IsNullOrWhiteSpace(options.SettingsFilePath) ? null : HostSettingsStore.TryLoad(options.SettingsFilePath);
            var adminUrls = HostUpdateWiring.ResolveAdminUrls(options, liveSettings);
            var probeClient = app.Services.GetRequiredService<IHttpClientFactory>().CreateClient();
            var dbDir = Path.Combine(saveDir, "database");
            return await UpdateReadiness.EvaluateAsync(
                saveDir,
                status.DownloadBytes,
                () => (TryGetAvailableFreeDiskBytes(saveDir, out var free), free),
                databaseDirectory: dbDir,
                token => UpdateReadiness.ProbeDatabaseTcpAsync(options.DatabasePort, token),
                token => UpdateReadiness.ProbeRunningPlayersAsync(probeClient, adminUrls, options.HostSetupToken, token),
                restoreInProgress: (launcher?.IsRestoreInProgress ?? false) || GameLauncher.IsAnyRestoreInProgress || ControlOperations.IsRestoreInProgress,
                backupInProgress: ControlOperations.IsBackupInProgress,
                isHostLocked: launcher?.IsHostLocked ?? false,
                ct,
                databaseFreeSpaceProbe: Directory.Exists(dbDir)
                    ? () => (TryGetAvailableFreeDiskBytes(dbDir, out var dbFree), dbFree)
                    : null).ConfigureAwait(false);
        }

        app.MapGet("/api/control/update/readiness", async (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            var readiness = await EvaluateUpdateReadinessAsync(ctx.RequestAborted).ConfigureAwait(false);
            return Results.Ok(readiness);
        });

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

        app.MapPost("/api/control/update", async (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            var readiness = await EvaluateUpdateReadinessAsync(ctx.RequestAborted).ConfigureAwait(false);
            if (readiness.Blocked)
            {
                var combined = $"{readiness.MessageEn} / {readiness.MessageVi}";
                var statusCode = string.Equals(readiness.MessageKey, "insufficientDiskSpace", StringComparison.Ordinal)
                    ? StatusCodes.Status507InsufficientStorage
                    : StatusCodes.Status409Conflict;
                return Results.Json(new { ok = false, message = combined, messageKey = readiness.MessageKey, readiness }, statusCode: statusCode);
            }

            var (ok, message) = updater.Start(() =>
            {
                logger.LogInformation("Stopping HNMO for the update.");
                launcher?.MarkStopForUpdate();
                app.Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();
                return Task.CompletedTask;
            });
            if (!ok)
            {
                logger.LogWarning("Could not start the update: {Reason}", message);
                var restoreBlocked = (launcher?.IsRestoreInProgress ?? false) || GameLauncher.IsAnyRestoreInProgress || ControlOperations.IsRestoreInProgress;
                if (restoreBlocked)
                {
                    return Results.Conflict(new { ok = false, message, messageKey = "restoreInProgress" });
                }

                if (ControlOperations.IsBackupInProgress)
                {
                    return Results.Conflict(new { ok = false, message, messageKey = "backupInProgress" });
                }

                if (launcher?.IsHostLocked ?? false)
                {
                    return Results.Conflict(new { ok = false, message, messageKey = GameLauncher.HostLockedMessageKey });
                }

                return Results.BadRequest(new { message, messageKey = "updateFailed" });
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

        // The Seasons page's "Try again" after HNMO gave up moving the Season 6.3 data: the move is part of a start.
        // Only the command of WorldDataMoveBackCli.cs asks for this: there's no button for it.
        app.MapPost("/api/control/world-data-move/back", async (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            if (launcher is null)
            {
                return Results.BadRequest(new { message = "Launcher is disabled.", messageKey = "launcherDisabled" });
            }

            var op = await launcher.BeginControlOperationRichAsync("restart", null, ct => launcher.BringWorldDataBackAsync(ct), waitToken: hostStopping, operationToken: hostStopping, startOnThreadPool: true).ConfigureAwait(false);
            return ToOperationHttpResult(op);
        });

        app.MapPost("/api/control/world-data-move/try-again", async (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            if (launcher is null)
            {
                return Results.BadRequest(new { message = "Launcher is disabled.", messageKey = "launcherDisabled" });
            }

            if (!launcher.AllowWorldDataMoveAgain())
            {
                return Results.Conflict(new
                {
                    message = "There is nothing to try again. / Không có gì để thử lại.",
                    messageEn = "There is nothing to try again.",
                    messageVi = "Không có gì để thử lại.",
                    messageKey = "nothingToTryAgain",
                });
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

            // Whether error reports are sent is only decided on the Crash Watch page: an older copy must not turn them on.
            var existing = MaintenanceSettings.Load(saveDir, out var readFailed);
            if (readFailed)
            {
                return Results.Json(
                    new { error = "The settings file can't be read; nothing was changed.", errorVi = "Không đọc được tệp cài đặt; chưa thay đổi gì." },
                    statusCode: StatusCodes.Status409Conflict);
            }

            req.AutoIncidentReportEnabled = existing.AutoIncidentReportEnabled;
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
                cfg.AutoIncidentReportEnabled,
            });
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

            if ((launcher?.IsRestoreInProgress ?? false) || GameLauncher.IsAnyRestoreInProgress || ControlOperations.IsRestoreInProgress)
            {
                return Results.Conflict(new { ok = false, messageKey = "restoreInProgress", message = "Cannot create a backup while a restore is in progress." });
            }

            if (!ControlOperations.TryBeginBackup(out var backupLease))
            {
                return Results.Conflict(new { ok = false, messageKey = ControlOperations.IsRestoreInProgress ? "restoreInProgress" : "backupInProgress", message = "Another backup or restore operation is already in progress." });
            }

            using var heldBackupLease = backupLease;
            var isManual = await ReadManualBackupFlagAsync(ctx).ConfigureAwait(false);
            Directory.CreateDirectory(saveDir);
            var dumpPath = Path.Combine(saveDir, $"backup-db-{Guid.NewGuid():N}.sql.tmp");
            using var files = new HNMO.Web.BackupFilesCopy(saveDir, logger);
            try
            {
                var dumped = false;
                var coinsAgree = false;
                Exception? dumpError = null;
                if (launcher is not null && await ProbeTcpAsync("127.0.0.1", options.DatabasePort, ctx.RequestAborted).ConfigureAwait(false))
                {
                    (dumped, dumpError) = await DumpDatabaseWithErrorAsync(
                        dumpPath,
                        async () => { coinsAgree = await RunPgDumpAsync(launcher.PostgresToolPath("pg_dump"), options.DatabasePort, launcher.CurrentDatabasePassword(), dumpPath, ctx.RequestAborted, stateFixed: files.Take, baseDatabaseName: launcher.SharedDatabaseName()).ConfigureAwait(false); },
                        logger).ConfigureAwait(false);
                }
                else
                {
                    TryDeleteFile(dumpPath); // a stale file from a crash is no dump of now
                }

                var cfg = MaintenanceSettings.Load(saveDir);
                var databaseDump = dumped && File.Exists(dumpPath); // the updater starts no update without it (SF1)
                var backup = ControlOperations.CreateBackupZip(saveDir, databaseDump ? dumpPath : null, isManual: isManual, filesDirectory: files.GetDirectory());
                var summary = ControlOperations.ApplyBackupRetention(saveDir, cfg.BackupKeepDaily, cfg.BackupKeepWeekly, cfg.BackupKeepMonthly);
                if (databaseDump)
                {
                    BackupAlarm.Worked(saveDir);
                }
                else if (launcher is not null)
                {
                    BackupAlarm.Failed(saveDir, automatic: false, reason: BackupAlarm.Classify(dumpError));
                }

                var backupKind = isManual ? "Manual backup" : "Backup";
                HostRecentEvents.Record(databaseDump ? $"{backupKind} completed ({backup.FileName}, DB dump included)." : $"{backupKind} without the players' data ({backup.FileName}): the database could not be saved.", options.SettingsFilePath);
                if (databaseDump && !coinsAgree)
                {
                    ReportCoinsMayDiffer(backup.FileName, options.SettingsFilePath, logger);
                }

                return Results.Ok(new { backup, summary, databaseDump, coinsAgree = databaseDump ? coinsAgree : (bool?)null });
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Backup failed.");
                var reason = BackupAlarm.Classify(ex);
                BackupAlarm.Failed(saveDir, automatic: false, reason: reason);
                var described = BackupAlarm.Describe(new BackupFailure(DateTimeOffset.UtcNow, false, reason));

                return Results.BadRequest(new { message = ex.Message, messageKey = "backupFailed", reason = reason.ToString(), messageEn = described.MessageEn, messageVi = described.MessageVi });
            }
            finally
            {
                if (File.Exists(dumpPath))
                {
                    File.Delete(dumpPath);
                }
            }
        });

        app.MapPost("/api/control/backups/import-encrypted", async (HttpContext ctx) =>
        {
            if (!IsLoopback(ctx) || !HasHostToken(ctx))
            {
                return Forbidden();
            }

            if (ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } bodyLimit)
            {
                bodyLimit.MaxRequestBodySize = null;
            }

            var hnmoRoot = Path.GetFullPath(Path.Combine(contentRoot, ".."));
            if (updater.IsBusy || (launcher?.IsRestoreBlockedByUpdate(null, saveDir) ?? UpdateApplier.IsForwardUpdateActive(hnmoRoot)))
            {
                return Results.Conflict(new
                {
                    ok = false,
                    messageKey = "restoreBlockedByUpdate",
                    messageEn = "Cannot restore an encrypted backup while an update is in progress.",
                    messageVi = "Không thể khôi phục bản sao lưu mã hóa trong khi đang cập nhật.",
                    message = "Cannot restore an encrypted backup while an update is in progress. / Không thể khôi phục bản sao lưu mã hóa trong khi đang cập nhật.",
                });
            }

            if (ControlOperations.IsRestoreInProgress || ControlOperations.IsBackupInProgress)
            {
                var backupBusy = ControlOperations.IsBackupInProgress;
                return Results.Conflict(new
                {
                    ok = false,
                    messageKey = backupBusy ? "backupInProgress" : "restoreInProgress",
                    messageEn = backupBusy
                        ? "Another backup is in progress. Wait for it to finish and try again."
                        : "Another restore is already in progress.",
                    messageVi = backupBusy
                        ? "Đang có một tiến trình sao lưu khác. Hãy chờ xong rồi thử lại."
                        : "Đang có một tiến trình khôi phục khác.",
                    message = backupBusy
                        ? "Another backup is in progress. / Đang có một tiến trình sao lưu khác."
                        : "Another restore is already in progress. / Đang có một tiến trình khôi phục khác.",
                });
            }

            if (!Microsoft.Net.Http.Headers.MediaTypeHeaderValue.TryParse(ctx.Request.ContentType, out var mediaType)
                || !mediaType.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase))
            {
                return Results.BadRequest(new
                {
                    ok = false,
                    messageKey = "missingBackupFile",
                    messageEn = "Choose an encrypted backup file (.enc) and enter the recovery key.",
                    messageVi = "Hãy chọn tệp sao lưu mã hóa (.enc) và nhập khóa khôi phục.",
                    message = "Choose an encrypted backup file (.enc) and enter the recovery key. / Hãy chọn tệp sao lưu mã hóa (.enc) và nhập khóa khôi phục.",
                });
            }

            var boundary = Microsoft.Net.Http.Headers.HeaderUtilities.RemoveQuotes(mediaType.Boundary).Value;
            if (string.IsNullOrWhiteSpace(boundary))
            {
                return Results.BadRequest(new
                {
                    ok = false,
                    messageKey = "encryptedBackupInvalid",
                    messageEn = "Could not read the uploaded encrypted backup file.",
                    messageVi = "Không đọc được tệp sao lưu mã hóa đã tải lên.",
                    message = "Could not read the uploaded encrypted backup file. / Không đọc được tệp sao lưu mã hóa đã tải lên.",
                });
            }

            static IResult InsufficientDiskResult(long requiredBytes, long availableBytes)
            {
                var neededGb = Math.Max(0.1, requiredBytes / (1024.0 * 1024.0 * 1024.0));
                var freeGb = Math.Max(0.0, availableBytes / (1024.0 * 1024.0 * 1024.0));
                var en = $"Not enough free disk space on this drive ({freeGb:0.0} GB free; about {neededGb:0.0} GB needed). Free up some space and try again.";
                var vi = $"Ổ đĩa không còn đủ dung lượng trống (còn {freeGb:0.0} GB; cần khoảng {neededGb:0.0} GB). Hãy dọn bớt dung lượng rồi thử lại.";
                return Results.Json(
                    new
                    {
                        ok = false,
                        messageKey = "insufficientDiskSpace",
                        messageEn = en,
                        messageVi = vi,
                        message = $"{en} / {vi}",
                    },
                    statusCode: StatusCodes.Status507InsufficientStorage);
            }

            var hasDiskInfo = TryGetAvailableFreeDiskBytes(saveDir, out var freeDiskBytes);
            if (hasDiskInfo && ctx.Request.ContentLength is > 0)
            {
                var required = RequiredEncryptedImportDiskBytes(ctx.Request.ContentLength.Value);
                if (freeDiskBytes < required)
                {
                    return InsufficientDiskResult(required, freeDiskBytes);
                }
            }

            var backupsDir = Path.Combine(saveDir, "backups");
            Directory.CreateDirectory(backupsDir);
            var tempEncPath = Path.Combine(backupsDir, $".hnmo-enc-upload-{Guid.NewGuid():N}.tmp");
            try
            {
                var reader = new Microsoft.AspNetCore.WebUtilities.MultipartReader(boundary, ctx.Request.Body)
                {
                    BodyLengthLimit = null,
                    HeadersLengthLimit = 16 * 1024,
                };

                var recoveryKey = string.Empty;
                long fileBytesWritten = 0;
                var buffer = new byte[81_920];
                Microsoft.AspNetCore.WebUtilities.MultipartSection? section;
                while ((section = await reader.ReadNextSectionAsync(ctx.RequestAborted).ConfigureAwait(false)) is not null)
                {
                    if (!Microsoft.Net.Http.Headers.ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var cd))
                    {
                        continue;
                    }

                    var fieldName = Microsoft.Net.Http.Headers.HeaderUtilities.RemoveQuotes(cd.Name).Value;
                    if (string.Equals(fieldName, "recoveryKey", StringComparison.OrdinalIgnoreCase))
                    {
                        using var limitReader = new StreamReader(section.Body, leaveOpen: true);
                        var keyBuf = new char[1025];
                        var totalChars = 0;
                        while (totalChars < keyBuf.Length)
                        {
                            var readChars = await limitReader.ReadAsync(
                                keyBuf.AsMemory(totalChars, keyBuf.Length - totalChars),
                                ctx.RequestAborted).ConfigureAwait(false);
                            if (readChars == 0)
                            {
                                break;
                            }

                            totalChars += readChars;
                        }

                        if (totalChars > 1024)
                        {
                            return Results.BadRequest(new
                            {
                                ok = false,
                                messageKey = "invalidRecoveryKey",
                                messageEn = "Invalid recovery key format. Check every character and try again.",
                                messageVi = "Định dạng khóa khôi phục không hợp lệ. Hãy kiểm tra lại từng ký tự rồi thử lại.",
                                message = "Invalid recovery key format. / Định dạng khóa khôi phục không hợp lệ.",
                            });
                        }

                        recoveryKey = new string(keyBuf, 0, totalChars).Trim();
                    }
                    else if (string.Equals(fieldName, "file", StringComparison.OrdinalIgnoreCase) && fileBytesWritten == 0)
                    {
                        await using var target = new FileStream(tempEncPath, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: buffer.Length, useAsync: true);
                        int read;
                        while ((read = await section.Body.ReadAsync(buffer.AsMemory(0, buffer.Length), ctx.RequestAborted).ConfigureAwait(false)) > 0)
                        {
                            fileBytesWritten += read;
                            if (hasDiskInfo)
                            {
                                var needed = RequiredEncryptedImportDiskBytes(fileBytesWritten);
                                if (needed > freeDiskBytes)
                                {
                                    return InsufficientDiskResult(needed, freeDiskBytes);
                                }
                            }

                            await target.WriteAsync(buffer.AsMemory(0, read), ctx.RequestAborted).ConfigureAwait(false);
                        }

                        await target.FlushAsync(ctx.RequestAborted).ConfigureAwait(false);
                    }
                }

                if (RemoteBackup.ParseKey(recoveryKey) is null)
                {
                    return Results.BadRequest(new
                    {
                        ok = false,
                        messageKey = "invalidRecoveryKey",
                        messageEn = "Invalid recovery key format. Check every character and try again.",
                        messageVi = "Định dạng khóa khôi phục không hợp lệ. Hãy kiểm tra lại từng ký tự rồi thử lại.",
                        message = "Invalid recovery key format. / Định dạng khóa khôi phục không hợp lệ.",
                    });
                }

                if (fileBytesWritten <= 0)
                {
                    return Results.BadRequest(new
                    {
                        ok = false,
                        messageKey = "missingBackupFile",
                        messageEn = "Choose a non-empty encrypted backup file (.enc).",
                        messageVi = "Hãy chọn tệp sao lưu mã hóa (.enc) hợp lệ và không rỗng.",
                        message = "Choose a non-empty encrypted backup file (.enc). / Hãy chọn tệp sao lưu mã hóa (.enc) hợp lệ.",
                    });
                }

                if (TryGetAvailableFreeDiskBytes(saveDir, out var liveFreeBytes))
                {
                    var requiredNow = RequiredEncryptedImportDiskBytes(fileBytesWritten);
                    if (liveFreeBytes < requiredNow)
                    {
                        return InsufficientDiskResult(requiredNow, liveFreeBytes);
                    }
                }

                var imported = ControlOperations.ImportEncryptedBackup(saveDir, tempEncPath, recoveryKey);
                HostRecentEvents.Record($"Imported encrypted backup {imported.Backup.FileName} in Admin Panel.", options.SettingsFilePath);
                return Results.Ok(new
                {
                    ok = true,
                    fileName = imported.Backup.FileName,
                    databases = imported.Backup.Databases,
                    hasDatabaseDump = imported.Backup.HasDatabaseDump,
                    fromOtherFolder = imported.Origin.FromOtherFolder,
                    backupHasInstallId = imported.Origin.BackupHasInstallId,
                    thisFolderHasInstallId = imported.Origin.ThisFolderHasInstallId,
                    isLegacyUnverified = imported.IsLegacyUnverified,
                });
            }
            catch (Exception ex) when (ex is InvalidDataException or Microsoft.AspNetCore.Http.BadHttpRequestException)
            {
                if (ex is InvalidDataException)
                {
                    return Results.BadRequest(new
                    {
                        ok = false,
                        messageKey = "encryptedBackupInvalid",
                        messageEn = "This file is not a valid or intact HNMO encrypted backup.",
                        messageVi = "Tệp này không phải bản sao lưu mã hóa HNMO hợp lệ hoặc đã bị hỏng.",
                        message = "This file is not a valid or intact HNMO encrypted backup. / Tệp này không phải bản sao lưu mã hóa HNMO hợp lệ hoặc đã bị hỏng.",
                    });
                }

                return Results.BadRequest(new
                {
                    ok = false,
                    messageKey = "encryptedBackupInvalid",
                    messageEn = "Could not read the uploaded encrypted backup file.",
                    messageVi = "Không đọc được tệp sao lưu mã hóa đã tải lên.",
                    message = "Could not read the uploaded encrypted backup file. / Không đọc được tệp sao lưu mã hóa đã tải lên.",
                });
            }
            catch (System.Security.Cryptography.CryptographicException)
            {
                return Results.BadRequest(new
                {
                    ok = false,
                    messageKey = "encryptedBackupDecryptFailed",
                    messageEn = "Could not open this encrypted backup. Check that the recovery key is right and the file is complete (not cut off).",
                    messageVi = "Không thể mở bản sao lưu mã hóa này. Hãy kiểm tra lại khóa khôi phục có đúng không và tệp có đầy đủ, không bị cắt dở hay không.",
                    message = "Could not open this encrypted backup. Check that the recovery key is right and the file is complete (not cut off).",
                });
            }
            finally
            {
                TryDeleteFile(tempEncPath);
            }
        }).WithMetadata(new Microsoft.AspNetCore.Mvc.DisableRequestSizeLimitAttribute());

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

            if (!ControlOperations.TryBeginRestore(out var restoreLease))
            {
                var backupBusy = ControlOperations.IsBackupInProgress;
                return Results.Conflict(new
                {
                    ok = false,
                    messageKey = backupBusy ? "backupInProgress" : "restoreInProgress",
                    message = backupBusy
                        ? "Cannot restore a backup while a backup is in progress."
                        : "Another backup restore is already in progress.",
                });
            }

            using var heldRestoreLease = restoreLease;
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
                        allowMissingRealms: req.AllowMissingRealms,
                        allowLegacyUnverified: req.AllowLegacyUnverified,
                        allowDatabaseNameRemap: req.AllowDatabaseNameRemap).ConfigureAwait(false);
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
                        onOpenDatabaseSql: null,
                        externalSnapshotRunDirectory: null,
                        encryptionKey: null,
                        allowLegacyUnverified: req.AllowLegacyUnverified).ConfigureAwait(false);
                }

                logger.LogInformation("Restored {File} (install id choice: {Choice}, dbRestored: {DbRestored}).", req.FileName, choice, dbRestored);
                var (restarted, message, _) = await FinishRestoreAsync(launcher, options, portalOptions, saveDir, contentRoot, req.FileName, fromOtherFolder, dbRestored).ConfigureAwait(false);
                HostRecentEvents.Record(dbRestored ? $"Restored backup and database from {req.FileName}." : $"Restored configuration files from {req.FileName}.", options.SettingsFilePath);
                return Results.Ok(new { ok = true, dbRestored, restarted, message });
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

            if (!ControlOperations.TryBeginRestore(out var restoreLease))
            {
                var backupBusy = ControlOperations.IsBackupInProgress;
                return Results.Conflict(new
                {
                    ok = false,
                    messageKey = backupBusy ? "backupInProgress" : "restoreInProgress",
                    message = backupBusy
                        ? "Cannot roll back a restore snapshot while a backup is in progress. / Không thể hoàn tác bản chụp trong khi đang sao lưu."
                        : "Another backup restore is already in progress. / Đang có một tiến trình khôi phục khác.",
                });
            }

            using var heldRestoreLease = restoreLease;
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

            // It can be the only complete copy of the game data (i369), so it is never deleted by one click.
            if (!req.Confirm
                && ControlOperations.ResolveRestoreSnapshotDirectory(saveDir, req.SnapshotId) is { } rescueDir
                && ControlOperations.IsRollbackEligibleManifest(ControlOperations.TryReadRestoreSnapshotManifest(rescueDir)))
            {
                return Results.Conflict(new
                {
                    ok = false,
                    messageKey = "discardNeedsConfirm",
                    message = "This is the copy of your game data from before the restore. Confirm that you want to delete it for good. / Đây là bản dữ liệu game trước khi khôi phục. Hãy xác nhận nếu muốn xóa hẳn.",
                });
            }

            return ControlOperations.DiscardRestoreSnapshot(saveDir, req.SnapshotId)
                ? Results.Ok(new { ok = true, message = "Snapshot discarded. / Đã xoá bản chụp khôi phục." })
                : Results.NotFound(new { ok = false, message = "Snapshot not found. / Không tìm thấy bản chụp khôi phục." });
        });

        app.MapGet("/api/control/old-worlds", async (HttpContext ctx) => HasHostToken(ctx)
            ? Results.Ok(new { oldWorlds = launcher is null ? [] : await launcher.ListOldWorldsAsync(ctx.RequestAborted).ConfigureAwait(false) })
            : Forbidden());

        app.MapPost("/api/control/old-worlds/delete", async (HttpContext ctx, OldWorldDeleteRequest req) =>
        {
            if (!HasHostToken(ctx))
            {
                return Forbidden();
            }

            try
            {
                return launcher is not null && await launcher.DeleteOldWorldAsync(req.Name, hostStopping).ConfigureAwait(false)
                    ? Results.Ok(new { ok = true, message = "The old copy was deleted. / Đã xoá bản cũ." })
                    : Results.NotFound(new { ok = false, message = "There's no such old copy. / Không có bản cũ này.", messageEn = "There's no such old copy.", messageVi = "Không có bản cũ này." });
            }
            catch (InvalidOperationException ex)
            {
                logger.LogWarning(ex, "The old copy {Name} couldn't be deleted.", req.Name);
                return Results.Conflict(new { ok = false, message = "The old copy couldn't be deleted; the log says why. / Chưa xoá được bản cũ; nhật ký có ghi lý do.", messageEn = "The old copy couldn't be deleted; the log says why.", messageVi = "Chưa xoá được bản cũ; nhật ký có ghi lý do." });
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
                var stampFile = Path.Combine(webRoot, WebPak.BuildStampName);
                var localStamp = (webPak?.ReadText(WebPak.BuildStampName) ?? (File.Exists(stampFile) ? File.ReadAllText(stampFile) : null))?.Trim();
                return Results.Ok(ControlOperations.ParseRelease(json, localStamp));
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { message = ex.Message, messageKey = "releaseCheckFailed" });
            }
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
                // The game's data is one file of about 800 MB: a broken download goes on where it stopped.
                : Results.File(resolved, "application/octet-stream", enableRangeProcessing: true);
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
                // The game's data is one file of about 800 MB: a broken download goes on where it stopped.
                : Results.File(resolved, "application/octet-stream", enableRangeProcessing: true);
        });

        // Host control endpoints for published desktop client updates (i130) and the Cloudflare tunnel.
        var clientUpdates = new ClientUpdateOperations(
            () => HNMO.Web.ClientUpdateService.FilesRoot(saveDir),
            () => HNMO.Web.ClientUpdateService.ReadManifest(saveDir),
            req => HNMO.Web.ClientUpdateService.Publish(saveDir, req.Version, req.MinVersion, req.ForceUpdate, req.BrandName));
        ControlIpcEndpoints.MapClientUpdateAndTunnel(app, HasHostToken, clientUpdates, options.WebPort, tunnel);

        static IResult UpnpHostOnlyResult() => Results.Json(
            new UpnpStatusSnapshot(
                Enabled: false,
                State: UpnpServiceState.Error,
                ActiveProtocol: UpnpProtocolKind.None,
                GatewayAddress: null,
                ExternalIpAddress: null,
                IsCgnatOrDoubleNat: false,
                LastSyncUtc: null,
                ErrorCode: UpnpErrorCodes.HostOnly,
                MessageEn: "UPnP / NAT-PMP settings can only be changed directly on the host computer.",
                MessageVi: "Chỉ có thể thay đổi cài đặt UPnP / NAT-PMP trực tiếp trên máy chạy HNMO.",
                Mappings: []),
            statusCode: StatusCodes.Status403Forbidden);

        static IResult UpnpInvalidBodyResult() => Results.BadRequest(
            new UpnpStatusSnapshot(
                Enabled: false,
                State: UpnpServiceState.Error,
                ActiveProtocol: UpnpProtocolKind.None,
                GatewayAddress: null,
                ExternalIpAddress: null,
                IsCgnatOrDoubleNat: false,
                LastSyncUtc: null,
                ErrorCode: UpnpErrorCodes.UnknownError,
                MessageEn: "Invalid request body.",
                MessageVi: "Dữ liệu yêu cầu không hợp lệ.",
                Mappings: []));

        app.MapGet("/api/control/upnp/status", async (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return UpnpHostOnlyResult();
            }

            return Results.Ok(await activeUpnp.GetStatusAsync(ctx.RequestAborted).ConfigureAwait(false));
        });

        app.MapGet("/api/control/upnp/ports", async (HttpContext ctx) =>
        {
            if (!HasHostToken(ctx))
            {
                return UpnpHostOnlyResult();
            }

            return Results.Ok(await activeUpnp.ResolveEligiblePortsAsync(ctx.RequestAborted).ConfigureAwait(false));
        });

        app.MapPost("/api/control/upnp/apply", async (HttpContext ctx) =>
        {
            if (!IsLoopback(ctx) || !HasHostToken(ctx))
            {
                return UpnpHostOnlyResult();
            }

            UpnpApplyOptions? body;
            try
            {
                body = await ctx.Request.ReadFromJsonAsync<UpnpApplyOptions>(ctx.RequestAborted).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                return UpnpInvalidBodyResult();
            }

            if (body is null)
            {
                return UpnpInvalidBodyResult();
            }

            // Decouple gateway mutation from client disconnect so half-finished mapping loops do not leave inconsistent state.
            using var opCts = CancellationTokenSource.CreateLinkedTokenSource(hostStopping);
            opCts.CancelAfter(TimeSpan.FromSeconds(30));
            return Results.Ok(await activeUpnp.ApplyAsync(body, opCts.Token).ConfigureAwait(false));
        });

        app.MapPost("/api/control/upnp/refresh", async (HttpContext ctx) =>
        {
            if (!IsLoopback(ctx) || !HasHostToken(ctx))
            {
                return UpnpHostOnlyResult();
            }

            using var opCts = CancellationTokenSource.CreateLinkedTokenSource(hostStopping);
            opCts.CancelAfter(TimeSpan.FromSeconds(30));
            return Results.Ok(await activeUpnp.RefreshAsync(opCts.Token).ConfigureAwait(false));
        });

        app.MapPost("/api/control/upnp/clear", async (HttpContext ctx) =>
        {
            if (!IsLoopback(ctx) || !HasHostToken(ctx))
            {
                return UpnpHostOnlyResult();
            }

            using var opCts = CancellationTokenSource.CreateLinkedTokenSource(hostStopping);
            opCts.CancelAfter(TimeSpan.FromSeconds(30));
            return Results.Ok(await activeUpnp.ClearMappingsAsync(opCts.Token).ConfigureAwait(false));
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
        GameLauncher.ResolveHostConnectPort(options, hostSettings, launcher?.PrimarySeason);

    /// <summary>
    /// The answer to a restore that failed. A backup that turns out to need the host's choice of install id only once the
    /// game is stopped (it changed, or this folder lost its install id, between the check and the restore) is 409
    /// <c>installIdChoiceRequired</c>, like the check before; anything else is 400 <c>restoreFailed</c>.
    /// </summary>
    /// <param name="ex">The failure.</param>
    /// <param name="logger">The log.</param>
    /// <returns>The answer.</returns>
    /// <summary>
    /// The seasons which are on and may run: not the ones the start left off because the host has no Hub link. The web
    /// game's season list and the web readiness follow the same answer.
    /// </summary>
    /// <param name="options">The launcher options, used without saved settings.</param>
    /// <param name="live">The saved host settings, if there are any.</param>
    /// <param name="launcher">The launcher, if there is one.</param>
    /// <param name="seasonNineDataAvailable">Whether Season 9's game data is there.</param>
    /// <returns>For each season, whether it should run.</returns>
    internal static (bool SeasonSix, bool SeasonNine, bool Arena, bool Classic) SeasonsWhichShouldRun(
        LauncherOptions options,
        HostSettings? live,
        GameLauncher? launcher,
        bool seasonNineDataAvailable)
    {
        var s6Enabled = live?.SeasonSixEnabled ?? options.SeasonSixEnabled;
        var s9Enabled = live?.SeasonNineEnabled ?? options.SeasonNineEnabled;
        var s9Effective = s9Enabled && seasonNineDataAvailable;
        var classicEnabled = live?.ClassicEnabled ?? options.ClassicEnabled;

        // Season 6.3 is on but stays off (no Hub link, empty): another season is the primary one. The game would call it
        // first and never reach the season which runs. While its program runs it stays in the list, also when the host has
        // unlinked the Hub since its start.
        if (s6Enabled && (s9Effective || classicEnabled) && launcher?.IsSeasonSixRunning != true)
        {
            s6Enabled = (launcher?.PrimarySeason ?? options.PrimarySeason(live)) == HnmoSeasonInstance.SeasonSix;
        }

        var arenaEnabled = (live?.ArenaEnabled ?? options.ArenaEnabled) && HnmoSeasonInstance.HasArenaDependencies(s6Enabled, s9Effective, classicEnabled);

        // A season which is on but which the start left off (no Hub link or Hub turned several-seasons off) doesn't run, so the list doesn't call it on. The
        // launcher's note may be older than the settings: a season which may run by now counts as on.
        var saveDir = !string.IsNullOrWhiteSpace(options.SettingsFilePath)
            ? Path.GetDirectoryName(Path.GetFullPath(options.SettingsFilePath))
            : null;
        var isLinked = !string.IsNullOrWhiteSpace(saveDir) && new HNMO.Integrity.SeasonAdmissionService(saveDir).GetLinkStatus().IsLinked;
        bool KeptOff(string season) => launcher?.IsLeftOffAndDown(season) == true
            && (live is null || !(saveDir is not null
                ? HNMO.Integrity.SavedHostRules.IsPlayableSeason(saveDir, live, isLinked, season)
                : HnmoSeasonInstance.IsPlayableSeason(live, season)));
        s9Effective = s9Effective && !KeptOff(HnmoSeasonInstance.SeasonNine);
        classicEnabled = classicEnabled && !KeptOff(HnmoSeasonInstance.Classic);
        arenaEnabled = arenaEnabled && !KeptOff(HnmoSeasonInstance.Arena);
        return (s6Enabled, s9Effective, arenaEnabled, classicEnabled);
    }

    /// <summary>Builds the <c>/data/seasons.json</c> payload from live settings and readiness without exposing disabled S6.3 gameplay.</summary>
    internal static object BuildSeasonsPayload(
        LauncherOptions options,
        GameLauncher? launcher,
        RealmReadiness? readiness,
        bool seasonNineDataAvailable = true)
    {
        // Players see only that the games open later, no host details.
        var closedForMove = launcher?.DescribeWorldDataMove() is { State: "moving", AllGamesClosed: true } move ? move.Percent : (int?)null;
        var settingsPath = options.SettingsFilePath;
        var live = !string.IsNullOrWhiteSpace(settingsPath) && File.Exists(settingsPath)
            ? HostSettingsStore.TryLoad(settingsPath)
            : null;

        var (s6Enabled, s9Effective, arenaEnabled, classicEnabled) = SeasonsWhichShouldRun(options, live, launcher, seasonNineDataAvailable);

        var connectBase = live?.ConnectServerPort is >= 1 and <= 65535
            ? DeveloperFolderPortPlanner.ApplyOffset(live.ConnectServerPort, options.FolderPortOffset)
            : options.ConnectServerPort;
        var s9Port = connectBase + HnmoSeasonInstance.SeasonNinePortOffset;
        var arenaPort = connectBase + HnmoSeasonInstance.ArenaPortOffset;
        var classicPort = connectBase + HnmoSeasonInstance.ClassicPortOffset;

        var s6 = readiness?.Get(HnmoSeasonInstance.SeasonSix);
        var s9 = readiness?.Get(HnmoSeasonInstance.SeasonNine);
        var arena = readiness?.Get(HnmoSeasonInstance.Arena);
        var classic = readiness?.Get(HnmoSeasonInstance.Classic);

        var s6Ready = readiness is null ? s6Enabled : (s6Enabled && (s6?.WebReady ?? false));
        var s9Ready = readiness is null ? s9Effective : (s9Effective && (s9?.WebReady ?? false));
        var arenaReady = readiness is null ? arenaEnabled : (arenaEnabled && (arena?.WebReady ?? false));
        var classicReady = readiness is null ? classicEnabled : (classicEnabled && (classic?.WebReady ?? false));

        const int DefaultChatServerPortBase = 45980;
        int? ResolveChatPort(string realm, bool ready)
        {
            if (!ready)
            {
                return null;
            }

            if (readiness is null)
            {
                return DeveloperFolderPortPlanner.ApplyOffset(DefaultChatServerPortBase + HnmoSeasonInstance.PortOffsetFor(realm), options.FolderPortOffset);
            }

            return readiness.GetChatServerPort(realm) is { } livePort and > 0
                ? livePort
                : null;
        }

        return new
        {
            s6 = s6Enabled,
            s9 = s9Effective,
            arena = arenaEnabled,
            classic = classicEnabled,
            movingData = closedForMove,
            connect = new
            {
                s6 = s6Enabled ? connectBase : (int?)null,
                s9 = s9Ready ? s9Port : (int?)null,
                arena = arenaReady ? arenaPort : (int?)null,
                classic = classicReady ? classicPort : (int?)null,
            },
            chat = new
            {
                s6 = ResolveChatPort(HnmoSeasonInstance.SeasonSix, s6Ready),
                s9 = ResolveChatPort(HnmoSeasonInstance.SeasonNine, s9Ready),
                arena = ResolveChatPort(HnmoSeasonInstance.Arena, arenaReady),
                classic = ResolveChatPort(HnmoSeasonInstance.Classic, classicReady),
            },
            realms = new
            {
                s6 = new { state = s6Enabled ? (s6?.State ?? ReadinessStates.Off) : ReadinessStates.Off, ready = s6Enabled && (s6?.WebReady ?? false) },
                s9 = new { state = s9Effective ? (s9?.State ?? ReadinessStates.Off) : ReadinessStates.Off, ready = s9Ready },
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

        if (ex is LegacyBackupUnverifiedException)
        {
            logger.LogWarning("Restore awaiting confirmation for older unverified backup: {Message}", ex.Message);
            return Results.Conflict(new { ok = false, message = ex.Message, messageKey = "legacyBackupUnverified", legacyUnverified = true });
        }

        if (ex is HNMO.Web.RestoreMissingRealmsException missing)
        {
            logger.LogWarning("Restore refused: the backup has no copy of {Databases}.", string.Join(", ", missing.Databases));
            return Results.Conflict(new { ok = false, message = ex.Message, messageKey = "restoreMissingRealms", missingDatabases = missing.Databases });
        }

        logger.LogError(ex, "Restore failed.");
        return Results.BadRequest(new { message = ex.Message, messageKey = "restoreFailed" });
    }

    private static string? TryReadConfiguredGameName(string setupMarkerPath)
    {
        if (!File.Exists(setupMarkerPath))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(setupMarkerPath));
            if (doc.RootElement.TryGetProperty("gameName", out var gn) && gn.ValueKind == JsonValueKind.String)
            {
                var clean = HostBrandSettings.SanitizeName(gn.GetString());
                if (clean.Length > 0)
                {
                    return clean;
                }
            }
        }
        catch
        {
        }

        return null;
    }

    private static IReadOnlyList<HostWindowRealmSwitch> BuildRealmSwitches(GameLauncher? launcher, LauncherOptions options, string saveDir, HostSettings? hostSettings)
    {
        if (hostSettings is null)
        {
            return [];
        }

        try
        {
            var admission = launcher?.AdmissionServiceForControl() ?? new HNMO.Integrity.SeasonAdmissionService(saveDir);
            var running = launcher?.RunningRealmsForControl() ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return HostWindowSupport.EvaluateSwitches(hostSettings, admission, running, options.SeasonNineDataAvailable, startedForPrograms: launcher?.StartedForPrograms(), maxConnections: launcher?.DatabaseMaxConnections);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or JsonException)
        {
            return [];
        }
    }

    internal static Func<string, int, CancellationToken, Task<bool>>? ProbeTcpForTests { get; set; }

    internal static Func<string, CancellationToken, Task<IPAddress[]>>? ResolveDnsForTests { get; set; }

    internal static string FormatHostPort(string host, int port)
    {
        var trimmed = host.Trim();
        if (trimmed.StartsWith('[') && trimmed.EndsWith(']') && trimmed.Length > 2)
        {
            return $"{trimmed}:{port}";
        }

        return IPAddress.TryParse(trimmed, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6
            ? $"[{trimmed}]:{port}"
            : $"{trimmed}:{port}";
    }

    internal static async Task<bool> IsNonPublicHostAsync(string? address, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return false;
        }

        var trimmed = address.Trim();
        if (trimmed.StartsWith('[') && trimmed.EndsWith(']') && trimmed.Length > 2)
        {
            trimmed = trimmed[1..^1];
        }

        if (trimmed.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (IPAddress.TryParse(trimmed, out var parsed))
        {
            return IsNonPublicIp(parsed);
        }

        try
        {
            var resolver = ResolveDnsForTests ?? ((h, ct) => Dns.GetHostAddressesAsync(h, ct));
            var ips = await resolver(trimmed, cancellationToken).ConfigureAwait(false);
            if (ips.Length > 0 && ips.Any(IsNonPublicIp))
            {
                return true;
            }
        }
        catch
        {
            if (trimmed.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
                || trimmed.EndsWith(".ts.net", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool IsNonPublicAddress(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return false;
        }

        var trimmed = address.Trim();
        if (trimmed.StartsWith('[') && trimmed.EndsWith(']') && trimmed.Length > 2)
        {
            trimmed = trimmed[1..^1];
        }

        if (trimmed.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return IPAddress.TryParse(trimmed, out var ip) && IsNonPublicIp(ip);
    }

    internal static bool IsNonPublicIp(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return b[0] == 10                                      // 10.0.0.0/8
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)       // 172.16.0.0/12
                || (b[0] == 192 && b[1] == 168)                    // 192.168.0.0/16
                || (b[0] == 100 && b[1] >= 64 && b[1] <= 127)      // 100.64.0.0/10 (CGNAT)
                || b[0] == 127                                     // 127.0.0.0/8 (loopback)
                || (b[0] == 169 && b[1] == 254)                    // 169.254.0.0/16 (link-local)
                || b[0] == 0;                                      // 0.0.0.0/8
        }

        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.IPv6None))
            {
                return true;
            }

            var b = ip.GetAddressBytes();
            return (b[0] & 0xfe) == 0xfc                           // fc00::/7 (unique local)
                || (b[0] == 0xfe && (b[1] & 0xc0) == 0x80);        // fe80::/10 (link-local)
        }

        return false;
    }

    internal static string ResolvePairingRedeemRateKey(HttpContext context)
    {
        var remoteIp = context.Items.TryGetValue(ControlAccessPolicy.RawRemoteIpItemKey, out var rawObj) && rawObj is IPAddress rawIp
            ? rawIp
            : context.Connection.RemoteIpAddress;
        if (remoteIp is null)
        {
            return "unknown";
        }

        var normalized = remoteIp.IsIPv4MappedToIPv6 ? remoteIp.MapToIPv4() : remoteIp;
        return normalized.ToString();
    }

    internal static Task<bool> ProbeTcpAsync(string host, int port, CancellationToken cancellationToken)
        => ProbeTcpAsync(host, port, TimeSpan.FromMilliseconds(500), cancellationToken);

    internal static async Task<bool> ProbeTcpAsync(string host, int port, TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (port is < 1 or > 65535)
        {
            return false;
        }

        var probeHost = host.Trim();
        if (probeHost.StartsWith('[') && probeHost.EndsWith(']') && probeHost.Length > 2)
        {
            probeHost = probeHost[1..^1];
        }

        if (ProbeTcpForTests is { } hook)
        {
            return await hook(probeHost, port, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            return await LocalPortProbe.IsOpenAsync(probeHost, port, timeout, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// What follows a restore, for the admin panel and the remote manager alike: takes over the restored settings, tells a
    /// waiting update that its save game is back, and starts the games again.
    /// </summary>
    internal static async Task<(bool Restarted, string Message, string MessageVi)> FinishRestoreAsync(
        GameLauncher? launcher,
        LauncherOptions options,
        PortalOptions? portalOptions,
        string saveDir,
        string contentRoot,
        string fileName,
        bool fromOtherFolder,
        bool dbRestored)
    {
        SyncLiveOptionsFromSavedSettings(saveDir, options, portalOptions);
        if (dbRestored)
        {
            // An update waiting for its save game from before takes this one only if it is that save game (SF2); then
            // its game server may start (nit a: marked here, so no Start runs it on the newer database before).
            UpdateApplier.SaveRestored(Path.GetFullPath(Path.Combine(contentRoot, "..")), fileName, fromOtherFolder);
        }

        var what = dbRestored ? "Backup and database restored" : "Save files restored";
        var whatVi = dbRestored ? "Đã khôi phục bản sao lưu và cơ sở dữ liệu" : "Đã khôi phục các tệp lưu";
        if (launcher is null || !launcher.HasServerBinary())
        {
            return dbRestored
                ? (false, $"{what}. Restart HNMO to play.", $"{whatVi}. Hãy khởi động lại HNMO để chơi.")
                : (false, $"{what}. Restart HNMO to use the restored save.", $"{whatVi}. Hãy khởi động lại HNMO để dùng bản lưu này.");
        }

        var startOutcome = await launcher.StartGameCoreAsync(CancellationToken.None).ConfigureAwait(false);
        if (!startOutcome.Ok)
        {
            var reason = string.IsNullOrWhiteSpace(startOutcome.MessageEn) ? startOutcome.Error : startOutcome.MessageEn;
            var reasonVi = string.IsNullOrWhiteSpace(startOutcome.MessageVi) ? reason : startOutcome.MessageVi;
            return (
                false,
                $"{what}, but realms could not be restarted automatically ({reason}). Restart HNMO to play.",
                $"{whatVi}, nhưng không thể tự khởi động lại các server ({reasonVi}). Hãy khởi động lại HNMO để chơi.");
        }

        var stoppedRealms = launcher.GetStoppedPermittedRealms();
        if (stoppedRealms.Count == 0)
        {
            return (true, $"{what}. Realms restarted.", $"{whatVi}. Các server đã chạy lại.");
        }

        var missingNames = string.Join(", ", stoppedRealms);
        return (
            false,
            $"{what}, but some realms did not stay up ({missingNames}). Check status and restart the stopped realm(s).",
            $"{whatVi}, nhưng một số server không chạy được ({missingNames}). Hãy xem trạng thái và khởi động lại các server đó.");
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
            if (HostAccountCli.TryReadWebPort(root, out var webPort))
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

            if (root.TryGetProperty("ClassicEnabled", out var clEl) && clEl.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                options.ClassicEnabled = clEl.GetBoolean();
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

            if (root.TryGetProperty("DatabasePort", out var dp) && dp.TryGetInt32(out var dbPort) && dbPort > 0)
            {
                options.DatabasePort = dbPort;
            }

            if (root.TryGetProperty("DatabasePassword", out var dpw) && dpw.ValueKind == JsonValueKind.String && dpw.GetString() is { Length: > 0 } dbPassword)
            {
                options.DatabasePassword = dbPassword;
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

    private static HostSettings? LoadLiveSettings(LauncherOptions options, string saveDir)
    {
        var path = string.IsNullOrWhiteSpace(options.SettingsFilePath)
            ? Path.Combine(saveDir, HostSettingsStore.FileName)
            : options.SettingsFilePath;
        return HostSettingsStore.TryLoad(path);
    }

    private static IReadOnlyList<HNMO.Integrity.SeasonSwitchBanner> ResolveSeasonSwitchBanners(GameLauncher? launcher, string saveDir)
    {
        if (launcher is not null)
        {
            return launcher.GetSeasonSwitchBanners();
        }

        var machineId = HostMachineIdentity.MachineId;
        var legacyMachineId = HostMachineIdentity.LegacyMachineId;
        var nowUtc = DateTimeOffset.UtcNow;
        var policy = HNMO.Integrity.BridgeRuntimeFeaturePolicy.EvaluatePersistedPolicy(
            Path.Combine(saveDir, HubFolderLimits.StateFileName),
            nowUtc,
            machineId,
            legacyMachineId);
        return HNMO.Integrity.SeasonSwitchEvaluator.BuildBanners(
            policy,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            nowUtc,
            machineId,
            legacyMachineId);
    }

    internal static string RealmAdminUrl(LauncherOptions options, HostSettings? live, string season)
    {
        var basePort = live?.AdminPort is > 0 and <= 65535
            ? live.AdminPort
            : (Uri.TryCreate(options.AdminUrl, UriKind.Absolute, out var u) ? u.Port : 8095);
        var offset = HnmoSeasonInstance.AdminPortOffsetFor(season, live?.StandaloneSharedHostMode ?? options.StandaloneSharedHostMode);
        return new UriBuilder(options.AdminUrl) { Port = Math.Min(basePort + offset, 65535) }.Uri.ToString().TrimEnd('/');
    }

    /// <summary>Asks every season at once for its host window snapshot, each only for a while, so one starting or stuck season can't hold the answer.</summary>
    /// <param name="http">The client.</param>
    /// <param name="options">The launcher options.</param>
    /// <param name="targets">The seasons and their admin addresses.</param>
    /// <param name="limit">How long one season may take.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The snapshots and the players online, of the seasons which answered.</returns>
    private static async Task<(List<JsonElement> Snapshots, Dictionary<string, int> Online)> ReadRealmSnapshotsAsync(
        HttpClient http,
        LauncherOptions options,
        IReadOnlyList<(string Season, string Url)> targets,
        TimeSpan limit,
        CancellationToken cancellationToken)
    {
        var snapshots = new List<JsonElement>();
        var online = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var tasks = targets.Select(async target =>
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(limit);
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, $"{target.Url.TrimEnd('/')}/api/internal/host-window/snapshot");
                if (options.HostSetupToken.Length > 0)
                {
                    req.Headers.TryAddWithoutValidation(HostSetupSecret.HeaderName, options.HostSetupToken);
                }

                using var resp = await http.SendAsync(req, timeout.Token).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    return ((string Name, JsonElement Doc)?)null;
                }

                await using var stream = await resp.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token).ConfigureAwait(false);
                return (target.Season, doc.RootElement.Clone());
            }
            catch
            {
                return null;
            }
        }).ToList();
        foreach (var result in await Task.WhenAll(tasks).ConfigureAwait(false))
        {
            if (result is not { } got)
            {
                continue;
            }

            snapshots.Add(got.Doc);
            if (got.Doc.TryGetProperty("onlineCount", out var countElement) && countElement.TryGetInt32(out var count))
            {
                var season = got.Doc.TryGetProperty("realm", out var realmElement) && realmElement.ValueKind == JsonValueKind.String
                    ? realmElement.GetString() ?? got.Name
                    : got.Name;
                online[season] = count;
            }
        }

        return (snapshots, online);
    }

    /// <summary>Asks one season's server for its measured figures.</summary>
    /// <param name="http">The client.</param>
    /// <param name="options">The launcher options.</param>
    /// <param name="season">The season.</param>
    /// <param name="adminUrl">Its admin address.</param>
    /// <param name="limit">How long it may take.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The figures, or <see langword="null"/> if that season didn't answer.</returns>
    private static async Task<JsonElement?> ReadSeasonDiagnosticsAsync(
        HttpClient http,
        LauncherOptions options,
        string season,
        string adminUrl,
        TimeSpan limit,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(limit);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{adminUrl.TrimEnd('/')}/api/internal/host-window/diagnostics");
            if (options.HostSetupToken.Length > 0)
            {
                request.Headers.TryAddWithoutValidation(HostSetupSecret.HeaderName, options.HostSetupToken);
            }

            using var response = await http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token).ConfigureAwait(false);
            var root = document.RootElement;

            // Another program on that port must not pass for this season.
            return root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("realm", out var realm)
                && realm.ValueKind == JsonValueKind.String
                && string.Equals(realm.GetString(), season, StringComparison.OrdinalIgnoreCase)
                    ? root.Clone()
                    : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    internal static (bool S6On, bool S9On, bool ArenaOn, bool ClassicOn, List<(string Season, string Url)> Targets) ResolveEnabledRealmTargets(
        GameLauncher? launcher,
        LauncherOptions options,
        string saveDir,
        HostSettings? preloaded = null)
    {
        var live = preloaded ?? LoadLiveSettings(options, saveDir);
        var s6On = live?.SeasonSixEnabled ?? launcher?.IsSeasonSixEnabled() ?? options.SeasonSixEnabled;
        var s9On = (live?.SeasonNineEnabled ?? launcher?.IsSeasonNineEnabled() ?? options.SeasonNineEnabled) && options.SeasonNineDataAvailable;
        var classicOn = live?.ClassicEnabled ?? launcher?.IsClassicEnabled() ?? options.ClassicEnabled;
        var arenaOn = (live?.ArenaEnabled ?? launcher?.IsArenaEnabled() ?? options.ArenaEnabled)
            && HnmoSeasonInstance.HasArenaDependencies(s6On, s9On, classicOn);
        var targets = new List<(string Season, string Url)>(4);
        if (s6On)
        {
            targets.Add((HnmoSeasonInstance.SeasonSix, RealmAdminUrl(options, live, HnmoSeasonInstance.SeasonSix)));
        }

        if (s9On)
        {
            targets.Add((HnmoSeasonInstance.SeasonNine, RealmAdminUrl(options, live, HnmoSeasonInstance.SeasonNine)));
        }

        if (arenaOn)
        {
            targets.Add((HnmoSeasonInstance.Arena, RealmAdminUrl(options, live, HnmoSeasonInstance.Arena)));
        }

        if (classicOn)
        {
            targets.Add((HnmoSeasonInstance.Classic, RealmAdminUrl(options, live, HnmoSeasonInstance.Classic)));
        }

        return (s6On, s9On, arenaOn, classicOn, targets);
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
        => (await DumpDatabaseWithErrorAsync(dumpPath, run, logger).ConfigureAwait(false)).Dumped;

    internal static async Task<(bool Dumped, Exception? Error)> DumpDatabaseWithErrorAsync(string dumpPath, Func<Task> run, ILogger logger)
    {
        TryDeleteFile(dumpPath);
        try
        {
            await run().ConfigureAwait(false);
            return (File.Exists(dumpPath), null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Skipping pg_dump during backup.");
            TryDeleteFile(dumpPath);
            return (false, ex);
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

    /// <summary>Tells the host, in both languages, that the backup was made without holding the coins.</summary>
    /// <param name="fileName">The file name of the backup.</param>
    /// <param name="settingsFilePath">The host settings, for the time shown.</param>
    /// <param name="logger">The logger.</param>
    internal static void ReportCoinsMayDiffer(string fileName, string? settingsFilePath, ILogger logger)
    {
        logger.LogWarning("Backup {FileName} was made, but coin purchases could not be held meanwhile: after a restore, coins and items of a purchase made at that moment may not match.", fileName);
        HostRecentEvents.Record(
            $"{fileName}: coins and items of a purchase made during this backup may not match after a restore. / {fileName}: xu và vật phẩm của giao dịch diễn ra trong lúc sao lưu có thể không khớp sau khi khôi phục.",
            settingsFilePath);
    }

    /// <summary>Dumps all HNMO databases as of one moment, while the games run.</summary>
    /// <param name="pgDumpPath">The path of pg_dump.</param>
    /// <param name="port">The port of PostgreSQL.</param>
    /// <param name="password">The password of the database user.</param>
    /// <param name="outFile">The file to write.</param>
    /// <param name="cancellationToken">Ends the dump.</param>
    /// <param name="limits">The time limits for holding the coins; <c>null</c> for the normal ones.</param>
    /// <param name="stateFixed">Runs once, as soon as the moment of the databases is fixed and before they are written.</param>
    /// <param name="baseDatabaseName">Optional configured host base database name (defaults to <c>hnmo</c>).</param>
    /// <returns><c>true</c> when coins and items agree in the dump; <c>false</c> when the coins couldn't be held, so a purchase made meanwhile may be in it by half.</returns>
    internal static async Task<bool> RunPgDumpAsync(string pgDumpPath, int port, string password, string outFile, CancellationToken cancellationToken, HNMO.Web.BackupBarrierLimits? limits = null, Action? stateFixed = null, string? baseDatabaseName = null)
    {
        var psqlPath = Path.Combine(Path.GetDirectoryName(pgDumpPath) ?? string.Empty, Path.GetFileName(pgDumpPath).StartsWith("pg_dump", StringComparison.OrdinalIgnoreCase) && OperatingSystem.IsWindows() ? "psql.exe" : "psql");
        var databases = await GameLauncher.DiscoverHnmoDatabasesAsync(psqlPath, port, password, cancellationToken, baseDatabaseName).ConfigureAwait(false);
        var mainDb = HNMO.Interfaces.HnmoSeasonInstance.NormalizeBaseDatabaseName(baseDatabaseName);
        if (databases.Count <= 1 && string.Equals(databases.FirstOrDefault() ?? mainDb, mainDb, StringComparison.Ordinal))
        {
            // One database: pg_dump alone reads it as of one moment.
            stateFixed?.Invoke();
            await RunSinglePgDumpAsync(pgDumpPath, port, password, mainDb, outFile, cancellationToken).ConfigureAwait(false);
            return true;
        }

        await using var snapshots = await HNMO.Web.BackupSnapshots.TakeAsync(port, password, databases, limits, cancellationToken, sharedDatabase: mainDb).ConfigureAwait(false);
        stateFixed?.Invoke();
        var coinsAgree = snapshots.CoinsAgree;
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
                    try
                    {
                        await RunSinglePgDumpAsync(pgDumpPath, port, password, db, part, cancellationToken, snapshots.IdFor(db)).ConfigureAwait(false);
                    }
                    catch (InvalidOperationException) when (snapshots.IdFor(db) is not null)
                    {
                        // The fixed state is gone (its connection broke): a dump of now is better than none.
                        coinsAgree = false;
                        await RunSinglePgDumpAsync(pgDumpPath, port, password, db, part, cancellationToken).ConfigureAwait(false);
                    }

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
            return coinsAgree;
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

    private static async Task RunSinglePgDumpAsync(string pgDumpPath, int port, string password, string database, string outFile, CancellationToken cancellationToken, string? snapshot = null)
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
        psi.ArgumentList.Add("--no-privileges");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add(DatabasePath.For(outFile));
        if (snapshot is not null)
        {
            psi.ArgumentList.Add($"--snapshot={snapshot}");
        }

        psi.ArgumentList.Add(database);
        psi.Environment["PGPASSWORD"] = password;
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("pg_dump could not start.");
        try
        {
            await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            TryKillProcessTree(proc);
            try
            {
                using var graceCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await proc.WaitForExitAsync(graceCts.Token).ConfigureAwait(false);
            }
            catch
            {
                // Best-effort wait so file handles are released before deleting the partial dump.
            }

            TryDeleteFile(outFile);
            throw;
        }

        if (proc.ExitCode != 0)
        {
            var err = await proc.StandardError.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException($"pg_dump failed ({database}): {err}");
        }
    }

    private static void TryKillProcessTree(Process proc)
    {
        try
        {
            if (!proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
        }
    }

    internal static bool IsAutoStartEnabled()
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

    internal static void SetAutoStart(bool enabled, string contentRoot)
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

    private static string GetBundleExtractDir(string contentRoot)
    {
        var trimmed = contentRoot.TrimEnd('/', '\\');
        if ((contentRoot.Contains('/') && !contentRoot.Contains('\\'))
            || (contentRoot.StartsWith('/') && !contentRoot.StartsWith("//", StringComparison.Ordinal)))
        {
            var sepIndex = trimmed.LastIndexOf('/');
            var parentDir = sepIndex > 0 ? trimmed[..sepIndex] : sepIndex == 0 ? string.Empty : trimmed;
            return $"{parentDir}/save/bundle-extract";
        }

        var osParent = Path.GetDirectoryName(trimmed);
        if (string.IsNullOrEmpty(osParent))
        {
            osParent = trimmed;
        }

        return Path.Combine(osParent, "save", "bundle-extract");
    }

    private static string EscapeSystemdEnvValue(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("%", "%%", StringComparison.Ordinal);

    private static string EscapeDesktopExecArg(string value)
    {
        // XDG Desktop Entry Exec requires double-quoted escaping plus string-layer backslash escaping.
        var execEscaped = value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("$", "\\$", StringComparison.Ordinal)
            .Replace("`", "\\`", StringComparison.Ordinal)
            .Replace("%", "%%", StringComparison.Ordinal);
        return execEscaped.Replace("\\", "\\\\", StringComparison.Ordinal);
    }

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
        var bundleExtractDir = GetBundleExtractDir(contentRoot);
        var envArgs = new List<string>();
        if (dotnetRoot is not null)
        {
            envArgs.Add($"\"DOTNET_ROOT={dotnetRoot}\"");
        }

        envArgs.Add($"\"{EscapeDesktopExecArg($"DOTNET_BUNDLE_EXTRACT_BASE_DIR={bundleExtractDir}")}\"");
        var target = string.IsNullOrEmpty(argsPrefix)
            ? $"\"{exe}\""
            : $"\"{exe}\" {argsPrefix.TrimEnd()}";
        var execLine = $"\"/usr/bin/env\" {string.Join(' ', envArgs)} {target}";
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
        var bundleExtractDir = GetBundleExtractDir(contentRoot);
        var envVars = new System.Text.StringBuilder();
        if (dotnetRoot is not null)
        {
            envVars.Append($"<key>DOTNET_ROOT</key><string>{System.Security.SecurityElement.Escape(dotnetRoot)}</string>");
        }

        envVars.Append($"<key>DOTNET_BUNDLE_EXTRACT_BASE_DIR</key><string>{System.Security.SecurityElement.Escape(bundleExtractDir)}</string>");
        var envXml = $"<key>EnvironmentVariables</key><dict>{envVars}</dict>";
        return $"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n<plist version=\"1.0\"><dict><key>Label</key><string>com.hnmo.launcher</string><key>ProgramArguments</key><array>{argsXml}</array>{envXml}<key>WorkingDirectory</key><string>{System.Security.SecurityElement.Escape(contentRoot)}</string><key>RunAtLoad</key><true/></dict></plist>\n";
    }

    /// <summary>Builds the user systemd service unit content for Linux background execution.</summary>
    internal static string BuildLinuxSystemdUnit(string contentRoot, string? processPath = null)
    {
        var (exe, argsPrefix) = BuildLaunchTarget(contentRoot, processPath);
        var dotnetRoot = GetBundledDotnetRoot(exe);
        var bundleExtractDir = GetBundleExtractDir(contentRoot);
        var envLines = new System.Text.StringBuilder();
        if (dotnetRoot is not null)
        {
            envLines.Append($"Environment=\"DOTNET_ROOT={dotnetRoot}\"\n");
        }

        envLines.Append($"Environment=\"DOTNET_BUNDLE_EXTRACT_BASE_DIR={EscapeSystemdEnvValue(bundleExtractDir)}\"\n");
        return $"[Unit]\nDescription=HNMO Game Server & Web Bridge\nAfter=network.target\n\n[Service]\nWorkingDirectory={contentRoot}\n{envLines}ExecStart=\"{exe}\" {argsPrefix}--contentRoot \"{contentRoot}\" --service\nRestart=on-failure\nTimeoutStopSec=200\nKillMode=mixed\n\n[Install]\nWantedBy=default.target\n";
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

                    // While HNMO runs as this service, systemd must keep what the file said: after a reload the next stop would
                    // end the database together with the game servers, before they saved their players.
                    if (!IsServiceActive())
                    {
                        RunSystemTool("systemctl", "--user daemon-reload");
                    }
                }
            }
        }
        else
        {
            throw new PlatformNotSupportedException("System service installation is supported on Windows and Linux.");
        }
    }

    private static bool IsServiceActive()
    {
        using var process = Process.Start(new ProcessStartInfo("systemctl", "--user is-active --quiet hnmo.service") { UseShellExecute = false });
        return process is null || !process.WaitForExit(15_000) || process.ExitCode == 0;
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

    internal static async Task<bool> ReadManualBackupFlagAsync(HttpContext ctx)
    {
        if (bool.TryParse(ctx.Request.Query["manual"].FirstOrDefault(), out var queryManual))
        {
            return queryManual;
        }

        if (ctx.Request.HasJsonContentType() && ctx.Request.ContentLength is null or > 0)
        {
            try
            {
                var body = await ctx.Request.ReadFromJsonAsync<ControlBackupRequest>(ctx.RequestAborted).ConfigureAwait(false);
                if (body?.Manual is { } bodyManual)
                {
                    return bodyManual;
                }
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
            }
        }

        return false;
    }

    internal static async Task<(bool TooLarge, byte[] Body)> ReadBoundedRequestBodyAsync(
        HttpRequest request,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        if (request.ContentLength is { } contentLength && contentLength > maxBytes)
        {
            return (true, []);
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[Math.Min(1024, maxBytes + 1)];
        while (true)
        {
            var remaining = maxBytes - (int)buffer.Length + 1;
            var toRead = Math.Min(chunk.Length, remaining);
            var read = await request.Body.ReadAsync(chunk.AsMemory(0, toRead), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return (false, buffer.ToArray());
            }

            if (buffer.Length + read > maxBytes)
            {
                return (true, []);
            }

            buffer.Write(chunk, 0, read);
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
