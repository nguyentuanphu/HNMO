// <copyright file="ControlV2Endpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Http;

namespace HNMO.Web;

/// <summary>Canonical error envelope returned by all non-2xx <c>/api/control/v2/*</c> responses.</summary>
internal sealed record ControlV2ErrorResponse(
    string ApiVersion,
    bool Ok,
    string Error,
    string Message,
    string MessageVi,
    IReadOnlyDictionary<string, object?> Details);

/// <summary>Versioned operation payload returned by v2 lifecycle start/stop/restart and operation polling endpoints.</summary>
internal sealed record ControlV2OperationResponse(
    string ApiVersion,
    string OperationId,
    string Action,
    string? Season,
    string State,
    string Status,
    bool Accepted,
    bool Ok,
    string? Error,
    string? Message,
    DateTimeOffset StartedUtc,
    DateTimeOffset? CompletedUtc,
    string? MessageKey,
    string? MessageEn,
    string? MessageVi);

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

/// <summary>Scheduled restart countdown summary inside <c>GET /api/control/v2/status</c>.</summary>
internal sealed record ControlV2ScheduledRestartStatus(
    bool Active,
    int? Minutes,
    DateTimeOffset? TargetUtc,
    int? RemainingSeconds);

/// <summary>Host-window state summary inside <c>GET /api/control/v2/status</c>.</summary>
internal sealed record ControlV2HostWindowSummary(
    bool Maintenance,
    bool WeekendBoost,
    ControlV2ScheduledRestartStatus ScheduledRestart);

/// <summary>Top-level payload for <c>GET /api/control/v2/status</c>.</summary>
internal sealed record ControlV2StatusResponse(
    string ApiVersion,
    string Version,
    string AdminUrl,
    string WebsiteAdminPath,
    bool Healthy,
    long UptimeSeconds,
    ControlV2DiskSummary Disk,
    DateTimeOffset? LastBackupUtc,
    ControlV2CrashWatchSummary CrashWatch,
    bool UpdateAvailable,
    ControlV2HostWindowSummary HostWindow,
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

/// <summary>Request body for <c>POST /api/control/v2/restart</c>.</summary>
internal sealed record ControlV2RestartRequest(bool Confirm = false, string? ConfirmText = null);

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
    private const int MaxJsonBodyBytes = 16 * 1024;
    private static readonly DateTimeOffset ProcessStartUtc = DateTimeOffset.UtcNow;
    private static readonly IReadOnlyDictionary<string, object?> EmptyDetails = new Dictionary<string, object?>();
    private static readonly JsonSerializerOptions CaseInsensitiveJson = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public static ControlV2ErrorResponse BuildErrorResponse(
        string error,
        string message,
        string messageVi,
        IReadOnlyDictionary<string, object?>? details = null)
        => new(ApiVersion, false, error, message, messageVi, details ?? EmptyDetails);

    public static IResult BuildErrorResult(
        int statusCode,
        string error,
        string message,
        string messageVi,
        IReadOnlyDictionary<string, object?>? details = null)
        => Results.Json(BuildErrorResponse(error, message, messageVi, details), statusCode: statusCode);

    public static ControlV2OperationResponse BuildOperationResponse(ControlOperationResult op)
        => new(
            ApiVersion,
            op.OperationId,
            op.Action,
            op.Season,
            op.State,
            op.Status,
            op.Accepted,
            op.Ok,
            op.Error,
            op.Message,
            op.StartedUtc,
            op.CompletedUtc,
            op.MessageKey,
            op.MessageEn,
            op.MessageVi);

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

    public static string? ResolveHostLabel(HostSettings? settings)
    {
        var label = settings?.PublicAddress?.Trim();
        if (string.IsNullOrWhiteSpace(label))
        {
            return null;
        }

        if (string.Equals(label, "localhost", StringComparison.OrdinalIgnoreCase)
            || string.Equals(label, "127.0.0.1", StringComparison.Ordinal)
            || string.Equals(label, "::1", StringComparison.Ordinal)
            || string.Equals(label, "0.0.0.0", StringComparison.Ordinal)
            || string.Equals(label, "HNMO", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return label;
    }

    public static bool MatchesMachineOrHostLabel(string? confirmText, string? hostLabel, string? machineName = null)
    {
        var text = confirmText?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var effectiveMachine = (machineName ?? Environment.MachineName)?.Trim();
        if (!string.IsNullOrEmpty(effectiveMachine) && string.Equals(text, effectiveMachine, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(hostLabel)
            && string.Equals(text, hostLabel.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsEmergencyLockConfirmed(ControlV2EmergencyLockRequest? request, string? hostLabel, string? machineName = null)
        => request is not null && MatchesMachineOrHostLabel(request.ConfirmText, hostLabel, machineName);

    public static bool IsRestoreConfirmed(ControlV2RestoreRequest? request, string fileName, string? hostLabel, string? machineName = null)
    {
        _ = fileName;
        return request is not null && MatchesMachineOrHostLabel(request.ConfirmText, hostLabel, machineName);
    }

    public static bool IsRestartConfirmed(ControlV2RestartRequest? request, string? hostLabel, string? machineName = null)
        => request is not null && (request.Confirm || MatchesMachineOrHostLabel(request.ConfirmText, hostLabel, machineName));

    public static (string? NotesEn, string? NotesVi) ResolveUpdateNotes(
        string? updaterNotes,
        string? targetVersion,
        string? stateLatestVersion,
        string? stateNotesEn,
        string? stateNotesVi)
    {
        var versionMatches = string.IsNullOrWhiteSpace(targetVersion)
            || string.IsNullOrWhiteSpace(stateLatestVersion)
            || string.Equals(targetVersion.Trim(), stateLatestVersion.Trim(), StringComparison.OrdinalIgnoreCase);

        var notesEn = !string.IsNullOrWhiteSpace(updaterNotes)
            ? updaterNotes.Trim()
            : (versionMatches && !string.IsNullOrWhiteSpace(stateNotesEn) ? stateNotesEn.Trim() : null);

        var notesVi = versionMatches && !string.IsNullOrWhiteSpace(stateNotesVi)
            ? stateNotesVi.Trim()
            : null;

        if (notesVi is null && notesEn is not null)
        {
            notesVi = !string.IsNullOrWhiteSpace(targetVersion)
                ? $"Đã có bản cập nhật HNMO {targetVersion.Trim()}. Chưa có ghi chú tiếng Việt riêng; vui lòng xem ghi chú tiếng Anh trước khi cài đặt."
                : "Đã có bản cập nhật HNMO mới. Chưa có ghi chú tiếng Việt riêng; vui lòng xem ghi chú tiếng Anh trước khi cài đặt.";
        }

        return (notesEn, notesVi);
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

    public static string NormalizeWebsiteAdminPath(string? raw)
        => string.IsNullOrWhiteSpace(raw) ? string.Empty : raw.Trim().Trim('/');

    public static string ResolvePrivateAdminUrl(
        HttpContext context,
        HostSettings? hostSettings,
        LauncherOptions options,
        GameLauncher? launcher,
        string? websiteAdminPath,
        Func<string?>? detectTailscaleIp = null)
    {
        var normalizedPath = NormalizeWebsiteAdminPath(websiteAdminPath);

        string AppendPath(string baseUrl)
        {
            var trimmed = baseUrl.TrimEnd('/');
            return normalizedPath.Length == 0 ? $"{trimmed}/" : $"{trimmed}/{normalizedPath}/";
        }

        static bool IsLoopbackOrPlaceholder(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return true;
            }

            var v = value.Trim().Trim('[', ']');
            if (v.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                || v.Equals("HNMO", StringComparison.OrdinalIgnoreCase)
                || v.Equals("0.0.0.0", StringComparison.Ordinal)
                || v.Equals("::", StringComparison.Ordinal)
                || v.Equals("::1", StringComparison.Ordinal)
                || v.Equals("127.127.127.127", StringComparison.Ordinal)
                || v.StartsWith("127.", StringComparison.Ordinal))
            {
                return true;
            }

            return System.Net.IPAddress.TryParse(v, out var ip)
                && (System.Net.IPAddress.IsLoopback(ip)
                    || ip.Equals(System.Net.IPAddress.Any)
                    || ip.Equals(System.Net.IPAddress.IPv6Any));
        }

        var reqScheme = string.Equals(context.Request.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            ? Uri.UriSchemeHttps
            : Uri.UriSchemeHttp;
        var reqHost = context.Request.Host.Host?.Trim().Trim('[', ']') ?? string.Empty;

        // 1. Caller reached us over a Tailscale host (*.ts.net or 100.64.0.0/10): mirror that mesh address.
        if (TailscaleHelper.IsTailscaleHost(reqHost))
        {
            var port = context.Request.Host.Port
                ?? (string.Equals(reqScheme, Uri.UriSchemeHttps, StringComparison.Ordinal)
                    ? -1
                    : (options.WebPort is > 0 and not 80 ? options.WebPort : -1));
            var baseUri = new UriBuilder(reqScheme, reqHost, port).Uri.GetLeftPart(UriPartial.Authority);
            return AppendPath(baseUri);
        }

        // 2. Host has a local Tailscale IPv4 address: prefer it over loopback/localhost.
        var tailscaleIp = (detectTailscaleIp ?? TailscaleHelper.DetectLocalTailscaleIpv4)?.Invoke()?.Trim();
        if (!IsLoopbackOrPlaceholder(tailscaleIp))
        {
            var baseUri = new UriBuilder(Uri.UriSchemeHttp, tailscaleIp!, options.WebPort > 0 ? options.WebPort : 8080)
                .Uri.GetLeftPart(UriPartial.Authority);
            return AppendPath(baseUri);
        }

        // 3. Configured non-loopback PublicAddress.
        var pubRaw = hostSettings?.PublicAddress?.Trim();
        if (!string.IsNullOrWhiteSpace(pubRaw) && !IsLoopbackOrPlaceholder(pubRaw))
        {
            if (Uri.TryCreate(pubRaw, UriKind.Absolute, out var pubUri)
                && (pubUri.Scheme == Uri.UriSchemeHttp || pubUri.Scheme == Uri.UriSchemeHttps)
                && !IsLoopbackOrPlaceholder(pubUri.Host))
            {
                return AppendPath(pubUri.GetLeftPart(UriPartial.Authority));
            }

            if (Uri.TryCreate($"http://{pubRaw}", UriKind.Absolute, out var hostPortUri)
                && !IsLoopbackOrPlaceholder(hostPortUri.Host))
            {
                var hasExplicitPort = pubRaw.Contains(':', StringComparison.Ordinal)
                    && !System.Net.IPAddress.TryParse(pubRaw.Trim('[', ']'), out _);
                var effectivePort = hasExplicitPort
                    ? hostPortUri.Port
                    : (options.WebPort > 0 ? options.WebPort : 8080);
                var baseUri = new UriBuilder(Uri.UriSchemeHttp, hostPortUri.Host.Trim('[', ']'), effectivePort)
                    .Uri.GetLeftPart(UriPartial.Authority);
                return AppendPath(baseUri);
            }
        }

        // 4. Non-loopback request host (e.g. private LAN / WireGuard / custom internal DNS).
        if (!IsLoopbackOrPlaceholder(reqHost))
        {
            var port = context.Request.Host.Port ?? -1;
            var baseUri = new UriBuilder(reqScheme, reqHost, port).Uri.GetLeftPart(UriPartial.Authority);
            return AppendPath(baseUri);
        }

        // 5. Fallback only when no non-loopback host or Tailscale address is available.
        return launcher?.PrimaryAdminUrl ?? options.PrimaryAdminUrl;
    }

    public static ControlV2StatusResponse BuildStatusResponse(
        string version,
        string adminUrl,
        string websiteAdminPath,
        bool healthy,
        long uptimeSeconds,
        ControlV2DiskSummary disk,
        DateTimeOffset? lastBackupUtc,
        ControlV2CrashWatchSummary crashWatch,
        bool updateAvailable,
        ControlV2HostWindowSummary hostWindow,
        IReadOnlyList<ControlV2RealmStatus> realms)
        => new(ApiVersion, version, adminUrl, NormalizeWebsiteAdminPath(websiteAdminPath), healthy, uptimeSeconds, disk, lastBackupUtc, crashWatch, updateAvailable, hostWindow, realms);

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
        PortalOptions? portalOptions = null,
        CancellationToken hostStopping = default,
        HostUpdateService? hostUpdate = null,
        Func<IReadOnlyCollection<string>?>? getManagementAllowedPeers = null,
        Func<int>? getManagementPort = null,
        Func<CancellationToken, Task<string?>>? getWebsiteAdminPath = null,
        Func<string?>? detectTailscaleIp = null)
    {
        IResult? RequireRole(HttpContext ctx, ControlDeviceRole minimumRole)
        {
            var access = ControlAccessPolicy.Authorize(
                ctx,
                options.HostSetupToken,
                pairedDevices,
                getTrustedProxies(),
                minimumRole,
                getManagementAllowedPeers?.Invoke(),
                getManagementPort?.Invoke());
            if (access.Allowed)
            {
                return null;
            }

            return access.DenyReason switch
            {
                ControlAccessDenyReason.Unauthorized => BuildErrorResult(
                    StatusCodes.Status401Unauthorized,
                    "unauthorized",
                    "Authentication is required.",
                    "Cần xác thực thiết bị để truy cập."),
                ControlAccessDenyReason.InsufficientRole => BuildErrorResult(
                    StatusCodes.Status403Forbidden,
                    "insufficient_role",
                    $"This action requires the {minimumRole} role.",
                    $"Thao tác này yêu cầu quyền {minimumRole}.",
                    new Dictionary<string, object?>
                    {
                        ["requiredRole"] = minimumRole.ToString(),
                        ["actualRole"] = access.Role?.ToString() ?? string.Empty,
                    }),
                _ => BuildErrorResult(
                    StatusCodes.Status403Forbidden,
                    "forbidden_peer",
                    "Requests must originate from loopback, an allowlisted management peer, a verified Tailscale peer, or a trusted private proxy.",
                    "Yêu cầu phải đến từ máy chủ cục bộ, thiết bị quản lý được phép, thiết bị Tailscale hợp lệ hoặc proxy riêng đáng tin cậy."),
            };
        }

        HostSettings? LoadHostSettings()
            => !string.IsNullOrWhiteSpace(options.SettingsFilePath)
                ? HostSettingsStore.TryLoad(options.SettingsFilePath)
                : null;

        async Task<IResult> FanOutHostWindowToggleAsync(
            HttpContext ctx,
            string endpointSuffix,
            string enabledEvent,
            string disabledEvent)
        {
            var (doc, readError) = await TryReadJsonObjectAsync(ctx, allowEmpty: false).ConfigureAwait(false);
            if (readError is not null)
            {
                return readError;
            }

            using (doc)
            {
                if (doc is null
                    || !doc.RootElement.TryGetProperty("enabled", out var enabledEl)
                    || enabledEl.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                {
                    return InvalidJsonResult();
                }

                var enabled = enabledEl.GetBoolean();
                var hostSettings = LoadHostSettings();
                var targets = ResolveAdminTargetsByRealm(options, hostSettings, launcher);
                var succeeded = new List<string>();
                var errors = new List<string>();
                foreach (var (realm, baseUrl) in targets)
                {
                    try
                    {
                        using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl.TrimEnd('/')}/api/internal/host-window/{endpointSuffix}")
                        {
                            Content = JsonContent.Create(new { enabled }),
                        };
                        if (options.HostSetupToken.Length > 0)
                        {
                            req.Headers.TryAddWithoutValidation(HostSetupSecret.HeaderName, options.HostSetupToken);
                        }

                        using var callCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                        using var resp = await http.SendAsync(req, callCts.Token).ConfigureAwait(false);
                        if (resp.IsSuccessStatusCode)
                        {
                            succeeded.Add(realm);
                        }
                        else
                        {
                            errors.Add($"{realm}: HTTP {(int)resp.StatusCode}");
                        }
                    }
                    catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidOperationException)
                    {
                        logger.LogWarning(ex, "v2 host-window {Endpoint} failed for realm {Realm}.", endpointSuffix, realm);
                        errors.Add($"{realm}: request failed");
                    }
                }

                HostRecentEvents.Record(enabled ? enabledEvent : disabledEvent, options.SettingsFilePath);
                return Results.Ok(new
                {
                    apiVersion = ApiVersion,
                    ok = errors.Count == 0,
                    enabled,
                    realms = succeeded,
                    errors,
                });
            }
        }

        app.MapGet("/api/control/v2/status", async (HttpContext ctx) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Viewer) is { } denied)
            {
                return denied;
            }

            var hostSettings = LoadHostSettings();
            var maint = MaintenanceSettings.Load(saveDir);
            var disk = ControlOperations.GetDiskUsage(saveDir, maint.LowDiskWarningMb);
            var incidents = CrashWatchStore.ListIncidents(saveDir);
            var backups = BuildBackupsResponse(saveDir);
            var (onlineByRealm, maintenanceActive, weekendBoostActive) = await FetchRealmSnapshotSummaryAsync(http, options, hostSettings, launcher, ctx.RequestAborted).ConfigureAwait(false);
            var realmRows = BuildFourRealmStatuses(options, hostSettings, launcher, readiness, onlineByRealm);
            var updateStatus = await updater.StatusAsync(check: false, ctx.RequestAborted).ConfigureAwait(false);
            var rawAdminPath = getWebsiteAdminPath is not null
                ? await getWebsiteAdminPath(ctx.RequestAborted).ConfigureAwait(false)
                : AdminGateway.Current is { } gateway
                    ? await gateway.PathAsync(ctx.RequestAborted).ConfigureAwait(false)
                    : string.Empty;
            var websiteAdminPath = NormalizeWebsiteAdminPath(rawAdminPath);
            var adminUrl = ResolvePrivateAdminUrl(ctx, hostSettings, options, launcher, websiteAdminPath, detectTailscaleIp);
            var hostWindow = new ControlV2HostWindowSummary(
                maintenanceActive,
                weekendBoostActive,
                HostRestartCountdown.StatusSnapshot());
            var uptime = Math.Max(0, (long)(DateTimeOffset.UtcNow - ProcessStartUtc).TotalSeconds);
            var healthy = realmRows.Any(r => r.Enabled && r.Running) || !realmRows.Any(r => r.Enabled);

            var payload = BuildStatusResponse(
                version: updateStatus.Current,
                adminUrl: adminUrl,
                websiteAdminPath: websiteAdminPath,
                healthy: healthy,
                uptimeSeconds: uptime,
                disk: new ControlV2DiskSummary(disk.FreeDriveBytes, disk.TotalDriveBytes, disk.SaveBytes, disk.IsLowDisk),
                lastBackupUtc: backups.Backups.Count > 0 ? backups.Backups[0].CreatedUtc : null,
                crashWatch: new ControlV2CrashWatchSummary(
                    maint.AutoRestartOnCrash,
                    incidents.Count(i => !i.Acknowledged),
                    incidents.Count),
                updateAvailable: updateStatus.Available,
                hostWindow: hostWindow,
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
                return InvalidRealmResult();
            }

            var hostSettings = LoadHostSettings();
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
                return InvalidRealmResult();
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
                    return BuildErrorResult(
                        StatusCodes.Status400BadRequest,
                        "invalid_log_file",
                        "Invalid log file name.",
                        "Tên tệp nhật ký không hợp lệ.");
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

        app.MapPost("/api/control/v2/realms/{realm}/start", async (HttpContext ctx, string realm) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Operator) is { } denied)
            {
                return denied;
            }

            if (launcher is null)
            {
                return LauncherDisabledResult();
            }

            if (!HnmoSeasonInstance.TryParse(realm, out var normalized))
            {
                return InvalidRealmResult();
            }

            var op = await launcher.BeginControlOperationRichAsync("start", normalized, ct => launcher.StartRealmCoreAsync(normalized, ct), waitToken: hostStopping, operationToken: hostStopping).ConfigureAwait(false);
            if (op.State is "done" or "accepted")
            {
                HostRecentEvents.Record($"Starting {normalized.ToUpperInvariant()} realm via v2 API.", options.SettingsFilePath);
            }

            return ToOperationV2Result(op);
        });

        app.MapPost("/api/control/v2/realms/{realm}/stop", async (HttpContext ctx, string realm) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Operator) is { } denied)
            {
                return denied;
            }

            if (launcher is null)
            {
                return LauncherDisabledResult();
            }

            if (!HnmoSeasonInstance.TryParse(realm, out var normalized))
            {
                return InvalidRealmResult();
            }

            var op = await launcher.BeginControlOperationRichAsync("stop", normalized, ct => launcher.StopRealmCoreAsync(normalized, enforceStopRules: true, ct), waitToken: CancellationToken.None, operationToken: CancellationToken.None).ConfigureAwait(false);
            if (op.State is "done" or "accepted")
            {
                HostRecentEvents.Record($"Stopped {normalized.ToUpperInvariant()} realm via v2 API.", options.SettingsFilePath);
            }

            return ToOperationV2Result(op);
        });

        app.MapPost("/api/control/v2/realms/{realm}/restart", async (HttpContext ctx, string realm) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Operator) is { } denied)
            {
                return denied;
            }

            if (launcher is null)
            {
                return LauncherDisabledResult();
            }

            if (!HnmoSeasonInstance.TryParse(realm, out var normalized))
            {
                return InvalidRealmResult();
            }

            var op = await launcher.BeginControlOperationRichAsync("restart", normalized, ct => launcher.RestartRealmCoreAsync(normalized, ct), waitToken: hostStopping, operationToken: hostStopping).ConfigureAwait(false);
            if (op.State is "done" or "accepted")
            {
                HostRecentEvents.Record($"Restarting {normalized.ToUpperInvariant()} realm via v2 API.", options.SettingsFilePath);
            }

            return ToOperationV2Result(op);
        });

        app.MapPost("/api/control/v2/restart", async (HttpContext ctx) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Administrator) is { } denied)
            {
                return denied;
            }

            var (body, readError) = await TryDeserializeBodyAsync<ControlV2RestartRequest>(ctx, allowEmpty: true).ConfigureAwait(false);
            if (readError is not null)
            {
                return readError;
            }

            var hostSettings = LoadHostSettings();
            if (!IsRestartConfirmed(body, ResolveHostLabel(hostSettings)))
            {
                return ConfirmationRequiredResult("Confirm restart by setting confirm=true or typing the machine name.", "Xác nhận khởi động lại bằng confirm=true hoặc nhập tên máy chủ.");
            }

            if (launcher is null)
            {
                return LauncherDisabledResult();
            }

            var op = await launcher.BeginControlOperationRichAsync("restart", null, ct => launcher.RestartGameCoreAsync(ct), waitToken: hostStopping, operationToken: hostStopping, startOnThreadPool: true).ConfigureAwait(false);
            if (op.State is "done" or "accepted")
            {
                HostRecentEvents.Record("Restarting HNMO via v2 API.", options.SettingsFilePath);
            }

            return ToOperationV2Result(op);
        });

        app.MapGet("/api/control/v2/operations/{operationId}", (HttpContext ctx, string operationId) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Viewer) is { } denied)
            {
                return denied;
            }

            if (launcher is null)
            {
                return LauncherDisabledResult();
            }

            return launcher.TryGetOperation(operationId) is { } op
                ? Results.Ok(BuildOperationResponse(op))
                : BuildErrorResult(
                    StatusCodes.Status404NotFound,
                    "operation_not_found",
                    "Operation not found.",
                    "Không tìm thấy thao tác.");
        });

        app.MapPost("/api/control/v2/host-window/maintenance", async (HttpContext ctx) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Operator) is { } denied)
            {
                return denied;
            }

            return await FanOutHostWindowToggleAsync(ctx, "maintenance", "Maintenance mode enabled.", "Maintenance mode disabled.").ConfigureAwait(false);
        });

        app.MapPost("/api/control/v2/host-window/weekend-boost", async (HttpContext ctx) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Operator) is { } denied)
            {
                return denied;
            }

            return await FanOutHostWindowToggleAsync(ctx, "weekend-boost", "Weekend 2x EXP boost enabled.", "Weekend 2x EXP boost disabled.").ConfigureAwait(false);
        });

        app.MapPost("/api/control/v2/host-window/restart-countdown", async (HttpContext ctx) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Operator) is { } denied)
            {
                return denied;
            }

            var (doc, readError) = await TryReadJsonObjectAsync(ctx, allowEmpty: false).ConfigureAwait(false);
            if (readError is not null)
            {
                return readError;
            }

            int minutes;
            using (doc)
            {
                if (doc is null
                    || !doc.RootElement.TryGetProperty("minutes", out var minutesEl)
                    || minutesEl.ValueKind != JsonValueKind.Number
                    || !minutesEl.TryGetInt32(out minutes)
                    || minutes is not (5 or 10 or 30))
                {
                    return BuildErrorResult(
                        StatusCodes.Status400BadRequest,
                        "invalid_minutes",
                        "minutes must be 5, 10, or 30.",
                        "Số phút phải là 5, 10 hoặc 30.",
                        new Dictionary<string, object?> { ["allowedMinutes"] = new[] { 5, 10, 30 } });
                }
            }

            if (launcher is null)
            {
                return LauncherDisabledResult();
            }

            HostRestartCountdown.Start(
                minutes,
                async (minLeft, token) =>
                {
                    var text = minLeft == 0
                        ? "Server restarting now! / Máy chủ đang khởi động lại ngay!"
                        : $"Server restarting in {minLeft} min. / Máy chủ sẽ khởi động lại sau {minLeft} phút.";
                    var liveSettings = LoadHostSettings();
                    foreach (var (realm, baseUrl) in ResolveAdminTargetsByRealm(options, liveSettings, launcher))
                    {
                        try
                        {
                            using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl.TrimEnd('/')}/api/internal/host-window/message")
                            {
                                Content = JsonContent.Create(new { message = text }),
                            };
                            if (options.HostSetupToken.Length > 0)
                            {
                                req.Headers.TryAddWithoutValidation(HostSetupSecret.HeaderName, options.HostSetupToken);
                            }

                            using var callCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                            callCts.CancelAfter(TimeSpan.FromSeconds(10));
                            using var resp = await http.SendAsync(req, callCts.Token).ConfigureAwait(false);
                            if (!resp.IsSuccessStatusCode)
                            {
                                logger.LogWarning("v2 restart-countdown notice returned HTTP {StatusCode} for realm {Realm}.", (int)resp.StatusCode, realm);
                            }
                        }
                        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidOperationException)
                        {
                            if (!token.IsCancellationRequested)
                            {
                                logger.LogWarning(ex, "v2 restart-countdown notice failed for realm {Realm}.", realm);
                            }
                        }
                    }
                },
                token => launcher.RestartGameAsync(token));

            HostRecentEvents.Record($"Scheduled restart in {minutes} min via v2 API.", options.SettingsFilePath);
            return Results.Ok(new
            {
                apiVersion = ApiVersion,
                ok = true,
                minutes,
                scheduledRestart = HostRestartCountdown.Status(),
            });
        });

        app.MapPost("/api/control/v2/host-window/restart-countdown/cancel", (HttpContext ctx) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Operator) is { } denied)
            {
                return denied;
            }

            HostRestartCountdown.Cancel();
            HostRecentEvents.Record("Scheduled restart cancelled via v2 API.", options.SettingsFilePath);
            return Results.Ok(new
            {
                apiVersion = ApiVersion,
                ok = true,
                scheduledRestart = HostRestartCountdown.Status(),
            });
        });

        app.MapPost("/api/control/v2/emergency-lock", async (HttpContext ctx) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Operator) is { } denied)
            {
                return denied;
            }

            var (body, readError) = await TryDeserializeBodyAsync<ControlV2EmergencyLockRequest>(ctx, allowEmpty: true).ConfigureAwait(false);
            if (readError is not null)
            {
                return readError;
            }

            var hostSettings = LoadHostSettings();
            if (!IsEmergencyLockConfirmed(body, ResolveHostLabel(hostSettings)))
            {
                return ConfirmationRequiredResult(
                    "Type the machine name to confirm emergency lock.",
                    "Nhập tên máy chủ để xác nhận khóa khẩn cấp.",
                    new Dictionary<string, object?> { ["requiredConfirmation"] = "machine_name" });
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
                    logger.LogWarning(ex, "v2 emergency-lock maintenance call failed for realm {Realm}.", realm);
                    stopErrors.Add($"{realm}: maintenance request failed");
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
                        logger.LogWarning("v2 emergency-lock stop failed for realm {Realm}: {Reason}", season.Key, err);
                        stopErrors.Add($"{season.Key}: stop failed");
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

            string? stateLatest = null;
            string? stateNotesEn = null;
            string? stateNotesVi = null;
            if (hostUpdate is not null)
            {
                var view = hostUpdate.View();
                stateLatest = view.Latest;
                stateNotesEn = view.NotesEn;
                stateNotesVi = view.NotesVi;
            }
            else
            {
                var statePath = Path.Combine(saveDir, "updates", HostUpdateService.StateFileName);
                var state = HostUpdateService.Load(statePath);
                stateLatest = state.LatestVersion;
                stateNotesEn = state.NotesEn;
                stateNotesVi = state.NotesVi;
            }

            var (notesEn, notesVi) = ResolveUpdateNotes(status.Notes, status.Latest, stateLatest, stateNotesEn, stateNotesVi);
            return Results.Ok(new
            {
                apiVersion = ApiVersion,
                available = status.Available,
                currentVersion = status.Current,
                targetVersion = status.Latest,
                notesEn,
                notesVi,
                state = status.State,
                percent = status.Percent,
                message = status.Message,
                offerSigned = status.OfferSigned,
            });
        });

        app.MapPost("/api/control/v2/update", async (HttpContext ctx) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Administrator) is { } denied)
            {
                return denied;
            }

            var (body, readError) = await TryDeserializeBodyAsync<ControlV2UpdateRequest>(ctx, allowEmpty: true).ConfigureAwait(false);
            if (readError is not null)
            {
                return readError;
            }

            if (body?.Confirm != true)
            {
                return ConfirmationRequiredResult("Set confirm=true to start the update.", "Đặt confirm=true để bắt đầu cập nhật.");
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
                if (restoreBlocked)
                {
                    return BuildErrorResult(
                        StatusCodes.Status409Conflict,
                        "restore_in_progress",
                        "Cannot start an update while a backup restore is in progress.",
                        "Không thể bắt đầu cập nhật trong khi đang khôi phục bản sao lưu.");
                }

                if (updater.IsBusy)
                {
                    return BuildErrorResult(
                        StatusCodes.Status409Conflict,
                        "update_in_progress",
                        "An update is already running.",
                        "Một bản cập nhật đang được chạy.");
                }

                logger.LogWarning("v2 update could not start: {Reason}", message);
                return BuildErrorResult(
                    StatusCodes.Status400BadRequest,
                    "update_failed",
                    "Could not start the update.",
                    "Không thể bắt đầu cập nhật.");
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

        app.MapPost("/api/control/v2/backups", async (HttpContext ctx) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Operator) is { } denied)
            {
                return denied;
            }

            if (updater.IsBusy)
            {
                return BuildErrorResult(
                    StatusCodes.Status409Conflict,
                    "update_in_progress",
                    "Cannot create a backup while an update is in progress.",
                    "Không thể tạo bản sao lưu trong khi đang cập nhật.");
            }

            if ((launcher?.IsRestoreInProgress ?? false) || GameLauncher.IsAnyRestoreInProgress)
            {
                return BuildErrorResult(
                    StatusCodes.Status409Conflict,
                    "restore_in_progress",
                    "Cannot create a backup while a restore is in progress.",
                    "Không thể tạo bản sao lưu trong khi đang khôi phục.");
            }

            Directory.CreateDirectory(saveDir);
            var dumpPath = Path.Combine(saveDir, $"backup-db.v2-{Guid.NewGuid():N}.sql.tmp");
            try
            {
                var dumped = false;
                if (launcher is not null && await ControlEndpoints.ProbeTcpAsync("127.0.0.1", options.DatabasePort, ctx.RequestAborted).ConfigureAwait(false))
                {
                    dumped = await ControlEndpoints.DumpDatabaseAsync(
                        dumpPath,
                        () => ControlEndpoints.RunPgDumpAsync(launcher.PostgresToolPath("pg_dump"), options.DatabasePort, options.DatabasePassword, dumpPath, ctx.RequestAborted),
                        logger).ConfigureAwait(false);
                }
                else
                {
                    ControlEndpoints.TryDeleteFile(dumpPath);
                }

                var cfg = MaintenanceSettings.Load(saveDir);
                var databaseDump = dumped && File.Exists(dumpPath);
                var backup = ControlOperations.CreateBackupZip(saveDir, databaseDump ? dumpPath : null);
                var summary = ControlOperations.ApplyBackupRetention(saveDir, cfg.BackupKeepDaily, cfg.BackupKeepWeekly, cfg.BackupKeepMonthly);
                HostRecentEvents.Record(
                    databaseDump
                        ? $"Manual backup completed via v2 API ({backup.FileName}, DB dump included)."
                        : $"Manual backup completed via v2 API ({backup.FileName}, config only).",
                    options.SettingsFilePath);
                return Results.Ok(new { apiVersion = ApiVersion, ok = true, backup, summary, databaseDump });
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "v2 backup failed.");
                return BuildErrorResult(
                    StatusCodes.Status500InternalServerError,
                    "backup_failed",
                    "Backup failed.",
                    "Sao lưu thất bại.");
            }
            finally
            {
                ControlEndpoints.TryDeleteFile(dumpPath);
            }
        });

        app.MapGet("/api/control/v2/backups/{fileName}", (HttpContext ctx, string fileName) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Administrator) is { } denied)
            {
                return denied;
            }

            if (!IsSafeBackupFileName(fileName))
            {
                return InvalidBackupFileNameResult();
            }

            var listed = ControlOperations.ListBackups(saveDir)
                .FirstOrDefault(b => string.Equals(b.FileName, fileName, StringComparison.OrdinalIgnoreCase));
            if (listed is null)
            {
                return BackupNotFoundResult();
            }

            var backupsDir = Path.GetFullPath(Path.Combine(saveDir, "backups"));
            var zipPath = Path.GetFullPath(Path.Combine(backupsDir, listed.FileName));
            if (!zipPath.StartsWith(backupsDir + Path.DirectorySeparatorChar, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
                || !File.Exists(zipPath))
            {
                return BackupNotFoundResult();
            }

            return Results.File(zipPath, "application/zip", listed.FileName, enableRangeProcessing: true);
        });

        app.MapPost("/api/control/v2/restore", async (HttpContext ctx) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Administrator) is { } denied)
            {
                return denied;
            }

            var (body, readError) = await TryDeserializeBodyAsync<ControlV2RestoreRequest>(ctx, allowEmpty: false).ConfigureAwait(false);
            if (readError is not null)
            {
                return readError;
            }

            if (body is null || !IsSafeBackupFileName(body.FileName))
            {
                return InvalidBackupFileNameResult();
            }

            var hostSettings = LoadHostSettings();
            if (!IsRestoreConfirmed(body, body.FileName!, ResolveHostLabel(hostSettings)))
            {
                return ConfirmationRequiredResult(
                    "Type the machine name to confirm restore.",
                    "Nhập tên máy chủ để xác nhận khôi phục.",
                    new Dictionary<string, object?> { ["requiredConfirmation"] = "machine_name" });
            }

            if (updater.IsBusy)
            {
                return BuildErrorResult(
                    StatusCodes.Status409Conflict,
                    "update_in_progress",
                    "Cannot restore a backup while an update is in progress.",
                    "Không thể khôi phục bản sao lưu trong khi đang cập nhật.");
            }

            if ((launcher?.IsRestoreInProgress ?? false) || GameLauncher.IsAnyRestoreInProgress)
            {
                return BuildErrorResult(
                    StatusCodes.Status409Conflict,
                    "restore_in_progress",
                    "Another backup restore is already in progress.",
                    "Đang có một tiến trình khôi phục bản sao lưu khác.");
            }

            InstallIdChoice choice;
            switch (body.InstallId)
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
                    return InvalidJsonResult();
            }

            var listed = ControlOperations.ListBackups(saveDir)
                .FirstOrDefault(b => string.Equals(b.FileName, body.FileName, StringComparison.OrdinalIgnoreCase));
            if (listed is null)
            {
                return BackupNotFoundResult();
            }

            try
            {
                var fromOtherFolder = ControlOperations.InspectBackupOrigin(saveDir, listed.FileName).FromOtherFolder;
                if (choice == InstallIdChoice.NotGiven && fromOtherFolder)
                {
                    return BuildErrorResult(
                        StatusCodes.Status409Conflict,
                        "install_id_choice_required",
                        "Choose whether to take the backup's install ID or keep this folder's install ID.",
                        "Hãy chọn dùng mã cài đặt của bản sao lưu hoặc giữ mã cài đặt hiện tại.",
                        new Dictionary<string, object?> { ["fromOtherFolder"] = true });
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
                        var code = outcome.ErrorKey switch
                        {
                            "restoreBlockedByUpdate" or "updateInProgress" => "update_in_progress",
                            "restoreInProgress" => "restore_in_progress",
                            "installIdChoiceRequired" => "install_id_choice_required",
                            "restoreMissingRealms" => "restore_missing_realms",
                            _ => "restore_failed",
                        };
                        var statusCode = outcome.StatusCode is >= 400 and <= 599
                            ? outcome.StatusCode
                            : StatusCodes.Status409Conflict;
                        var (msgEn, msgVi) = code switch
                        {
                            "update_in_progress" => ("Cannot restore a backup while an update is in progress.", "Không thể khôi phục bản sao lưu trong khi đang cập nhật."),
                            "restore_in_progress" => ("Another backup restore is already in progress.", "Đang có một tiến trình khôi phục bản sao lưu khác."),
                            "install_id_choice_required" => ("Choose whether to take the backup's install ID or keep this folder's install ID.", "Hãy chọn dùng mã cài đặt của bản sao lưu hoặc giữ mã cài đặt hiện tại."),
                            "restore_missing_realms" => ("The backup is missing one or more enabled realm databases.", "Bản sao lưu thiếu cơ sở dữ liệu của một hoặc nhiều máy chủ đang bật."),
                            _ => ("Backup restore failed.", "Khôi phục bản sao lưu thất bại."),
                        };
                        var details = code == "install_id_choice_required"
                            ? new Dictionary<string, object?> { ["fromOtherFolder"] = true }
                            : null;
                        logger.LogWarning("v2 restore rejected for {FileName} with key {ErrorKey}.", listed.FileName, outcome.ErrorKey);
                        return BuildErrorResult(statusCode, code, msgEn, msgVi, details);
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
            catch (InstallIdChoiceRequiredException)
            {
                return BuildErrorResult(
                    StatusCodes.Status409Conflict,
                    "install_id_choice_required",
                    "Choose whether to take the backup's install ID or keep this folder's install ID.",
                    "Hãy chọn dùng mã cài đặt của bản sao lưu hoặc giữ mã cài đặt hiện tại.",
                    new Dictionary<string, object?> { ["fromOtherFolder"] = true });
            }
            catch (RestoreMissingRealmsException missing)
            {
                return BuildErrorResult(
                    StatusCodes.Status409Conflict,
                    "restore_missing_realms",
                    "The backup is missing one or more enabled realm databases.",
                    "Bản sao lưu thiếu cơ sở dữ liệu của một hoặc nhiều máy chủ đang bật.",
                    new Dictionary<string, object?> { ["missingDatabases"] = missing.Databases });
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "v2 restore failed for {FileName}.", listed.FileName);
                return BuildErrorResult(
                    StatusCodes.Status500InternalServerError,
                    "restore_failed",
                    "Backup restore failed.",
                    "Khôi phục bản sao lưu thất bại.");
            }
        });
    }

    private static IResult InvalidRealmResult()
        => BuildErrorResult(
            StatusCodes.Status400BadRequest,
            "invalid_realm",
            "Unknown realm key. Expected s6, s9, arena, classic, or all.",
            "Mã máy chủ không hợp lệ. Chỉ chấp nhận s6, s9, arena, classic hoặc all.");

    private static IResult InvalidBackupFileNameResult()
        => BuildErrorResult(
            StatusCodes.Status400BadRequest,
            "invalid_backup_filename",
            "Invalid backup file name.",
            "Tên tệp sao lưu không hợp lệ.");

    private static IResult BackupNotFoundResult()
        => BuildErrorResult(
            StatusCodes.Status404NotFound,
            "backup_not_found",
            "Backup file not found.",
            "Không tìm thấy tệp sao lưu.");

    private static IResult InvalidJsonResult()
        => BuildErrorResult(
            StatusCodes.Status400BadRequest,
            "invalid_json",
            "Request body must be a valid JSON object.",
            "Nội dung yêu cầu phải là JSON hợp lệ.");

    private static IResult LauncherDisabledResult()
        => BuildErrorResult(
            StatusCodes.Status400BadRequest,
            "launcher_disabled",
            "Launcher is disabled.",
            "Trình khởi chạy đang bị tắt.");

    private static IResult ConfirmationRequiredResult(
        string message,
        string messageVi,
        IReadOnlyDictionary<string, object?>? details = null)
        => BuildErrorResult(StatusCodes.Status400BadRequest, "confirmation_required", message, messageVi, details);

    private static IResult ToOperationV2Result(ControlOperationResult op)
    {
        if (string.Equals(op.State, "done", StringComparison.Ordinal))
        {
            return Results.Ok(BuildOperationResponse(op));
        }

        if (string.Equals(op.State, "accepted", StringComparison.Ordinal))
        {
            return Results.Accepted($"/api/control/v2/operations/{op.OperationId}", BuildOperationResponse(op));
        }

        var errorCode = op.MessageKey switch
        {
            "launcherDisabled" => "launcher_disabled",
            "unknownRealm" => "invalid_realm",
            "operationNotFound" => "operation_not_found",
            "updateInProgress" or "restoreBlockedByUpdate" => "update_in_progress",
            "restoreInProgress" => "restore_in_progress",
            "installIdChoiceRequired" => "install_id_choice_required",
            "restoreMissingRealms" => "restore_missing_realms",
            _ => "operation_failed",
        };
        var statusCode = op.HttpStatusCode is >= 400 and <= 599
            ? op.HttpStatusCode
            : StatusCodes.Status409Conflict;
        return BuildErrorResult(
            statusCode,
            errorCode,
            op.MessageEn ?? "The operation could not be completed.",
            op.MessageVi ?? "Không thể hoàn tất thao tác.",
            new Dictionary<string, object?>
            {
                ["operationId"] = op.OperationId,
                ["action"] = op.Action,
                ["season"] = op.Season,
                ["state"] = op.State,
            });
    }

    private static async Task<(JsonDocument? Doc, IResult? Error)> TryReadJsonObjectAsync(HttpContext ctx, bool allowEmpty)
    {
        var (tooLarge, bodyBytes) = await ControlEndpoints.ReadBoundedRequestBodyAsync(ctx.Request, MaxJsonBodyBytes, ctx.RequestAborted).ConfigureAwait(false);
        if (tooLarge)
        {
            return (null, BuildErrorResult(
                StatusCodes.Status413PayloadTooLarge,
                "payload_too_large",
                "Request body exceeds the maximum allowed size.",
                "Nội dung yêu cầu vượt quá kích thước cho phép.",
                new Dictionary<string, object?> { ["maxBytes"] = MaxJsonBodyBytes }));
        }

        if (bodyBytes.Length == 0 || bodyBytes.All(b => b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n'))
        {
            return allowEmpty ? (null, null) : (null, InvalidJsonResult());
        }

        try
        {
            var doc = JsonDocument.Parse(bodyBytes);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                doc.Dispose();
                return (null, InvalidJsonResult());
            }

            return (doc, null);
        }
        catch (JsonException)
        {
            return (null, InvalidJsonResult());
        }
    }

    private static async Task<(T? Value, IResult? Error)> TryDeserializeBodyAsync<T>(HttpContext ctx, bool allowEmpty)
        where T : class
    {
        var (doc, readError) = await TryReadJsonObjectAsync(ctx, allowEmpty).ConfigureAwait(false);
        if (readError is not null || doc is null)
        {
            return (null, readError);
        }

        using (doc)
        {
            try
            {
                var value = doc.RootElement.Deserialize<T>(CaseInsensitiveJson);
                return value is null ? (null, InvalidJsonResult()) : (value, null);
            }
            catch (JsonException)
            {
                return (null, InvalidJsonResult());
            }
        }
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

    private static async Task<(Dictionary<string, int> OnlineByRealm, bool Maintenance, bool WeekendBoost)> FetchRealmSnapshotSummaryAsync(
        HttpClient http,
        LauncherOptions options,
        HostSettings? hostSettings,
        GameLauncher? launcher,
        CancellationToken cancellationToken)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var maintenance = false;
        var weekendBoost = false;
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

                if (doc.RootElement.TryGetProperty("maintenanceMode", out var mmEl) && mmEl.ValueKind == JsonValueKind.True)
                {
                    maintenance = true;
                }

                if (doc.RootElement.TryGetProperty("weekendBoost", out var wbEl) && wbEl.ValueKind == JsonValueKind.True)
                {
                    weekendBoost = true;
                }
            }
            catch
            {
            }
        }

        return (counts, maintenance, weekendBoost);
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
