// <copyright file="ControlV2Endpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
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
    int AdminPort,
    long? UptimeSeconds = null,
    int CrashRestarts24h = 0,
    bool Visible = true);

/// <summary>Structured crash status exposed inside <c>GET /api/control/v2/status</c>.</summary>
internal sealed record ControlV2CrashState(
    bool Crashed,
    string? ReasonCode = null,
    string? MessageEn = null,
    string? MessageVi = null,
    DateTimeOffset? StoppedAtUtc = null);

/// <summary>Structured host/realm fault diagnostic inside <c>GET /api/control/v2/status</c>.</summary>
internal sealed record ControlV2FaultEntry(
    string Code,
    string? ReasonCode,
    string Severity,
    string? Target,
    string MessageEn,
    string MessageVi,
    string? FixEn = null,
    string? FixVi = null);

/// <summary>
/// The program with the admin panel and the server list of all seasons, inside <c>GET /api/control/v2/status</c>. Only a host
/// whose Season 6.3 has its own program has it (<c>mode</c> is <c>shared</c>).
/// </summary>
internal sealed record ControlV2SharedHostStatus(
    bool Running,
    string State,
    bool AdminPanelUp,
    bool ConnectServerUp,
    int AdminPort,
    long? UptimeSeconds,
    int CrashRestarts24h);

/// <summary>Crash-watch summary inside <c>GET /api/control/v2/status</c>.</summary>
internal sealed record ControlV2CrashWatchSummary(
    bool AutoRestartOnCrash,
    int UnacknowledgedCount,
    int TotalIncidents);

/// <summary>Disk usage summary inside <c>GET /api/control/v2/status</c>.</summary>
internal sealed record ControlV2DiskSummary(
    long FreeBytes,
    long TotalBytes,
    long? SaveBytes,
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
    string Mode,
    ControlV2SharedHostStatus? SharedHost,
    IReadOnlyList<ControlV2RealmStatus> Realms,
    bool Locked = false,
    bool? AutostartEnabled = null,
    ControlV2Brand? Brand = null,
    string? Theme = null,
    ControlV2CrashState? CrashState = null,
    IReadOnlyList<ControlV2FaultEntry>? Faults = null);

/// <summary>The colours which the host chose for this server, inside <c>GET /api/control/v2/status</c>; <see langword="null"/> stands for HNMO's own.</summary>
internal sealed record ControlV2Brand(string? Accent, string? Background, string? Surface, string? Text);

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
    bool AllowMissingRealms = false,
    bool AllowLegacyUnverified = false,
    bool AllowDatabaseNameRemap = false);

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
    {
        var (_, msgEn, msgVi, sanitizedErr) = SanitizeOperationOutcome(op);
        return new(
            ApiVersion,
            op.OperationId,
            op.Action,
            op.Season,
            op.State,
            op.Status,
            op.Accepted,
            op.Ok,
            sanitizedErr,
            op.Ok ? op.Message : msgEn,
            op.StartedUtc,
            op.CompletedUtc,
            op.MessageKey,
            msgEn,
            msgVi);
    }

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

    /// <summary>Gets the realms a backup has the data of.</summary>
    /// <param name="databases">The databases of the backup.</param>
    /// <param name="separateSeasonSix">Whether Season 6.3 has its own database next to the shared one; null in an older backup.</param>
    /// <returns>The keys of the realms.</returns>
    public static IReadOnlyList<string> MapDatabasesToRealms(IReadOnlyList<string>? databases, bool? separateSeasonSix = null)
    {
        if (databases is null || databases.Count == 0)
        {
            return [];
        }

        var sharedDb = databases.FirstOrDefault(db => string.Equals(HnmoSeasonInstance.SharedDatabaseName(db), db, StringComparison.OrdinalIgnoreCase))
            ?? HnmoSeasonInstance.DefaultDatabaseName;
        var s6Db = HnmoSeasonInstance.DatabaseNameFor(HnmoSeasonInstance.SeasonSix, sharedDb, splitSeasonSix: true);
        var result = new List<string>();
        foreach (var season in HnmoSeasonInstance.AllSeasons)
        {
            // With an own database of Season 6.3, the main one only holds what all seasons share.
            var own = HnmoSeasonInstance.ResolveRealmDatabaseName(season.Key, sharedDb, separateSeasonSix ?? databases.Contains(s6Db, StringComparer.OrdinalIgnoreCase));
            if (databases.Contains(own, StringComparer.OrdinalIgnoreCase))
            {
                result.Add(season.Key);
            }
        }

        return result;
    }

    public static bool IsSafeLogFileName(string? fileName)
        => RollingLogWriter.IsSafeLogFileName(fileName?.Trim());

    /// <summary>Gets the log file of a realm.</summary>
    /// <param name="realm">The key of the realm.</param>
    /// <param name="standaloneSharedHost">Whether Season 6.3 has its own program next to the Shared Host.</param>
    /// <returns>The file name.</returns>
    public static string RealmLogFileName(string realm, bool standaloneSharedHost)
        => standaloneSharedHost && realm == HnmoSeasonInstance.SeasonSix
            ? GameLauncher.StandaloneSeasonSixLogFileName
            : HnmoSeasonInstance.AllSeasons.First(s => s.Key == realm).LogFileName;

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
        if (string.IsNullOrWhiteSpace(label) || IsLoopbackAnyOrPlaceholderHost(label))
        {
            return null;
        }

        if (Uri.TryCreate(label, UriKind.Absolute, out var uri)
            && !string.IsNullOrWhiteSpace(uri.Host)
            && IsLoopbackAnyOrPlaceholderHost(uri.Host))
        {
            return null;
        }

        if (Uri.TryCreate($"http://{label}", UriKind.Absolute, out var hostPortUri)
            && !string.IsNullOrWhiteSpace(hostPortUri.Host)
            && IsLoopbackAnyOrPlaceholderHost(hostPortUri.Host))
        {
            return null;
        }

        return label;
    }

    private static bool IsLoopbackAnyOrPlaceholderHost(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        var v = value.Trim().Trim('[', ']');
        if (v.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || v.Equals("HNMO", StringComparison.OrdinalIgnoreCase)
            || v.StartsWith("127.", StringComparison.Ordinal))
        {
            return true;
        }

        if (IPAddress.TryParse(v, out var ip))
        {
            var normalized = ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;
            return IPAddress.IsLoopback(normalized)
                || normalized.Equals(IPAddress.Any)
                || normalized.Equals(IPAddress.IPv6Any);
        }

        return false;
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
                MapDatabasesToRealms(dbs, b.SeparateSeasonSix)));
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
        Func<string?>? detectTailscaleIp = null,
        Func<IEnumerable<IPAddress>>? getLocalInterfaceIps = null)
    {
        var normalizedPath = NormalizeWebsiteAdminPath(websiteAdminPath);

        string AppendPath(string baseUrl)
        {
            var trimmed = baseUrl.TrimEnd('/');
            return normalizedPath.Length == 0 ? $"{trimmed}/" : $"{trimmed}/{normalizedPath}/";
        }

        static bool IsSafeHost(string? host)
        {
            if (string.IsNullOrWhiteSpace(host) || host.Length > 253)
            {
                return false;
            }

            var clean = host.Trim().Trim('[', ']');
            if (clean.Length == 0
                || clean.Contains('/', StringComparison.Ordinal)
                || clean.Contains('\\', StringComparison.Ordinal)
                || clean.Contains('@', StringComparison.Ordinal)
                || clean.Contains('?', StringComparison.Ordinal)
                || clean.Contains('#', StringComparison.Ordinal)
                || clean.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
            {
                return false;
            }

            return Uri.CheckHostName(clean) != UriHostNameType.Unknown;
        }

        static bool TryBuildAuthority(string scheme, string? host, int port, out string authority)
        {
            authority = string.Empty;
            if (!IsSafeHost(host) || IsLoopbackAnyOrPlaceholderHost(host))
            {
                return false;
            }

            if (scheme != Uri.UriSchemeHttp && scheme != Uri.UriSchemeHttps)
            {
                return false;
            }

            if (port != -1 && port is < 1 or > 65535)
            {
                return false;
            }

            try
            {
                authority = new UriBuilder(scheme, host!.Trim().Trim('[', ']'), port).Uri.GetLeftPart(UriPartial.Authority);
                return true;
            }
            catch (UriFormatException)
            {
                return false;
            }
        }

        var defaultPort = options.WebPort > 0 ? options.WebPort : 8080;

        // Parse configured non-loopback PublicAddress first.
        (string Scheme, string Host, int Port)? configuredPublic = null;
        var pubRaw = hostSettings?.PublicAddress?.Trim();
        if (!string.IsNullOrWhiteSpace(pubRaw) && !IsLoopbackAnyOrPlaceholderHost(pubRaw))
        {
            if (Uri.TryCreate(pubRaw, UriKind.Absolute, out var pubUri)
                && (pubUri.Scheme == Uri.UriSchemeHttp || pubUri.Scheme == Uri.UriSchemeHttps)
                && IsSafeHost(pubUri.Host)
                && !IsLoopbackAnyOrPlaceholderHost(pubUri.Host))
            {
                configuredPublic = (pubUri.Scheme, pubUri.Host.Trim('[', ']'), pubUri.IsDefaultPort ? -1 : pubUri.Port);
            }
            else if (Uri.TryCreate($"http://{pubRaw}", UriKind.Absolute, out var hostPortUri)
                && IsSafeHost(hostPortUri.Host)
                && !IsLoopbackAnyOrPlaceholderHost(hostPortUri.Host))
            {
                var hasExplicitPort = pubRaw.Contains(':', StringComparison.Ordinal)
                    && !IPAddress.TryParse(pubRaw.Trim('[', ']'), out _);
                var effectivePort = hasExplicitPort ? hostPortUri.Port : defaultPort;
                if (effectivePort is >= 1 and <= 65535)
                {
                    configuredPublic = (Uri.UriSchemeHttp, hostPortUri.Host.Trim('[', ']'), effectivePort);
                }
            }
        }

        // Detect local Tailscale IPv4 address (never trust arbitrary *.ts.net request headers).
        var rawTailscaleIp = (detectTailscaleIp ?? TailscaleHelper.DetectLocalTailscaleIpv4)?.Invoke()?.Trim().Trim('[', ']');
        var tailscaleIp = IsSafeHost(rawTailscaleIp) && !IsLoopbackAnyOrPlaceholderHost(rawTailscaleIp) && IPAddress.TryParse(rawTailscaleIp, out _)
            ? rawTailscaleIp
            : null;

        // 1. Mirror the request Host ONLY when it is well-formed, non-loopback, and matches a verified host
        //    (configured PublicAddress host, detected local Tailscale IP, or a verified private local interface IP).
        var reqScheme = string.Equals(context.Request.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            ? Uri.UriSchemeHttps
            : Uri.UriSchemeHttp;
        var reqHost = context.Request.Host.Host?.Trim().Trim('[', ']') ?? string.Empty;
        if (IsSafeHost(reqHost) && !IsLoopbackAnyOrPlaceholderHost(reqHost))
        {
            var matchesConfigured = configuredPublic is { } pub
                && string.Equals(reqHost, pub.Host, StringComparison.OrdinalIgnoreCase);
            var matchesTailscale = tailscaleIp is not null
                && string.Equals(reqHost, tailscaleIp, StringComparison.OrdinalIgnoreCase);
            var matchesLocalNic = false;
            if (!matchesConfigured && !matchesTailscale && IPAddress.TryParse(reqHost, out var reqIp))
            {
                var normalizedReqIp = reqIp.IsIPv4MappedToIPv6 ? reqIp.MapToIPv4() : reqIp;
                var localIps = (getLocalInterfaceIps ?? TailscaleHelper.GetLocalPrivateInterfaceAddresses)();
                matchesLocalNic = localIps.Any(lip =>
                {
                    var normLip = lip.IsIPv4MappedToIPv6 ? lip.MapToIPv4() : lip;
                    return normLip.Equals(normalizedReqIp);
                });
            }

            if (matchesConfigured || matchesTailscale || matchesLocalNic)
            {
                var reqPort = context.Request.Host.Port
                    ?? (string.Equals(reqScheme, Uri.UriSchemeHttps, StringComparison.Ordinal)
                        ? -1
                        : (options.WebPort is > 0 and not 80 ? options.WebPort : -1));
                if (TryBuildAuthority(reqScheme, reqHost, reqPort, out var mirroredAuthority))
                {
                    return AppendPath(mirroredAuthority);
                }
            }
        }

        // 2. Prefer configured non-loopback PublicAddress.
        if (configuredPublic is { } cfg && TryBuildAuthority(cfg.Scheme, cfg.Host, cfg.Port, out var cfgAuthority))
        {
            return AppendPath(cfgAuthority);
        }

        // 3. Prefer detected local Tailscale IPv4 address.
        if (tailscaleIp is not null && TryBuildAuthority(Uri.UriSchemeHttp, tailscaleIp, defaultPort, out var tsAuthority))
        {
            return AppendPath(tsAuthority);
        }

        // 4. Fallback only when no verified non-loopback host or Tailscale address is available (keep loopback intact).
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
        IReadOnlyList<ControlV2RealmStatus> realms,
        ControlV2SharedHostStatus? sharedHost = null,
        bool locked = false,
        bool? autostartEnabled = null,
        ControlV2Brand? brand = null,
        string? theme = null,
        ControlV2CrashState? crashState = null,
        IReadOnlyList<ControlV2FaultEntry>? faults = null)
        => new(
            ApiVersion,
            version,
            adminUrl,
            NormalizeWebsiteAdminPath(websiteAdminPath),
            healthy,
            uptimeSeconds,
            disk,
            lastBackupUtc,
            crashWatch,
            updateAvailable,
            hostWindow,
            sharedHost is null ? "perSeason" : "shared",
            sharedHost,
            realms,
            locked,
            autostartEnabled,
            brand,
            theme,
            crashState ?? new ControlV2CrashState(false),
            faults ?? []);

    internal static string ScrubDiskPaths(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var scrubbed = System.Text.RegularExpressions.Regex.Replace(
            text.Trim(),
            @"(?:[A-Za-z]:[\\/]|\\\\)[^\r\n""'`<>|*?]+",
            "[path]");
        scrubbed = System.Text.RegularExpressions.Regex.Replace(
            scrubbed,
            @"(?<![:/])/(?:home|Users|var|etc|opt|tmp|mnt|srv|root|Applications|Library)(?:/[^\s""'`,;:)]+)+",
            "[path]");
        return scrubbed;
    }

    internal static (ControlV2CrashState CrashState, List<ControlV2FaultEntry> Faults) BuildCrashStateAndFaults(
        bool healthy,
        LauncherOptions options,
        HostSettings? hostSettings,
        GameLauncher? launcher,
        string saveDir,
        ControlV2DiskSummary disk,
        IReadOnlyList<ControlV2RealmStatus> realms,
        ControlV2SharedHostStatus? sharedHost,
        IReadOnlyList<CrashIncident> incidents,
        bool probePortOwners = true)
    {
        var faults = new List<ControlV2FaultEntry>();
        var snap = launcher?.GetStartupSnapshot();
        var rawLastShutdown = launcher?.LastShutdown ?? GameLauncher.TryReadLastShutdown(saveDir);
        var lastShutdown = rawLastShutdown is { Ok: false } && !(healthy || snap is { Stage: StartupStage.Ready })
            ? rawLastShutdown
            : null;
        var failedRealms = realms
            .Where(r => r.Enabled && string.Equals(r.State, "failed", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var interruptedRestore = launcher is { IsRestoreInProgress: false }
            ? launcher.PruneAndListPendingSnapshots().FirstOrDefault(static s => s.CanRollback)
            : null;
        var backupFailure = BackupAlarm.Read(saveDir);
        var missingS9 = (hostSettings?.SeasonNineEnabled ?? options.SeasonNineEnabled) && !options.SeasonNineDataAvailable;

        if (disk.LowDiskWarning)
        {
            var freeGb = Math.Round(disk.FreeBytes / (1024.0 * 1024.0 * 1024.0), 1);
            faults.Add(new ControlV2FaultEntry(
                "LOW_DISK_SPACE",
                "LOW_DISK_SPACE",
                "warn",
                "disk",
                $"Free disk space is low ({freeGb:0.0} GB remaining).",
                $"Dung lượng trống trên ổ đĩa sắp hết (còn {freeGb:0.0} GB).",
                "Free up disk space or clear old backups.",
                "Giải phóng dung lượng ổ đĩa hoặc dọn bớt bản sao lưu cũ."));
        }

        if (backupFailure is not null)
        {
            var described = BackupAlarm.Describe(backupFailure);
            faults.Add(new ControlV2FaultEntry(
                "BACKUP_FAILED",
                "BACKUP_FAILED",
                "warn",
                "backup",
                described.MessageEn,
                described.MessageVi,
                described.ActionEn,
                described.ActionVi));
        }

        if (interruptedRestore is not null)
        {
            faults.Add(new ControlV2FaultEntry(
                "INTERRUPTED_RESTORE",
                "INTERRUPTED_RESTORE",
                "error",
                "restore",
                "A previous backup restore was interrupted.",
                "Lần khôi phục bản sao lưu trước đã bị gián đoạn.",
                "Undo or discard the pending restore before starting.",
                "Hãy hoàn tác hoặc bỏ qua bản khôi phục đang dở trước khi bật."));
        }

        if (missingS9)
        {
            faults.Add(new ControlV2FaultEntry(
                "MISSING_DATA_S9",
                "MISSING_DATA_S9",
                "error",
                "s9",
                "Season 9 is enabled, but its data pack is missing.",
                "Season 9 đang bật nhưng thiếu gói dữ liệu.",
                "Install the Season 9 data pack or turn Season 9 off.",
                "Cài gói dữ liệu Season 9 hoặc tắt Season 9."));
        }

        if (sharedHost is { Running: false, State: "failed" })
        {
            faults.Add(new ControlV2FaultEntry(
                "SHARED_HOST_FAILED",
                "SHARED_HOST_FAILED",
                "error",
                "shared",
                "The shared host program stopped unexpectedly or failed to start.",
                "Server dùng chung đã dừng đột ngột hoặc không khởi động được.",
                "Check the logs and restart HNMO.",
                "Hãy xem nhật ký và khởi động lại HNMO."));
        }

        foreach (var realm in failedRealms)
        {
            faults.Add(new ControlV2FaultEntry(
                "REALM_FAILED",
                "REALM_FAILED",
                "error",
                realm.Realm,
                $"{realm.DisplayName} stopped unexpectedly or failed to start.",
                $"{realm.DisplayName} đã dừng đột ngột hoặc không khởi động được.",
                $"Check the {realm.DisplayName} logs and restart the season.",
                $"Hãy xem nhật ký của {realm.DisplayName} và khởi động lại."));
        }

        var errorText = ScrubDiskPaths(snap?.Error ?? launcher?.LastError ?? lastShutdown?.Error);
        var mentionsDb = (lastShutdown is { Ok: false } && (!string.IsNullOrWhiteSpace(lastShutdown.Error) && (lastShutdown.Error.Contains("postgres", StringComparison.OrdinalIgnoreCase) || lastShutdown.Error.Contains("pg_ctl", StringComparison.OrdinalIgnoreCase) || lastShutdown.Error.Contains("database", StringComparison.OrdinalIgnoreCase))))
            || (snap is { Stage: StartupStage.Failed } && (errorText.Contains("postgres", StringComparison.OrdinalIgnoreCase) || errorText.Contains("pg_ctl", StringComparison.OrdinalIgnoreCase) || errorText.Contains("database", StringComparison.OrdinalIgnoreCase)));
        if (mentionsDb)
        {
            faults.Add(new ControlV2FaultEntry(
                "DB_START_FAILED",
                "DB_START_FAILED",
                "error",
                "database",
                errorText.Length > 0 ? errorText : "The PostgreSQL database failed to start or stop cleanly.",
                "Cơ sở dữ liệu PostgreSQL không khởi động hoặc dừng được an toàn.",
                "Check PostgreSQL logs and verify database port availability.",
                "Kiểm tra nhật ký PostgreSQL và cổng cơ sở dữ liệu."));
        }

        var reportedBlockedPorts = new HashSet<string>(StringComparer.Ordinal);
        var combinedDiagText = $"{snap?.Error}\n{launcher?.LastError}\n{lastShutdown?.Error}";
        if (combinedDiagText.Contains("another program uses port", StringComparison.OrdinalIgnoreCase)
            || combinedDiagText.Contains("portInUse", StringComparison.OrdinalIgnoreCase)
            || combinedDiagText.Contains("already in use", StringComparison.OrdinalIgnoreCase))
        {
            var match = System.Text.RegularExpressions.Regex.Match(combinedDiagText, @"\b(?:port|cổng)\s+(\d{1,5})\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var targetPort = match.Success ? match.Groups[1].Value : null;
            reportedBlockedPorts.Add(targetPort ?? string.Empty);
            faults.Add(new ControlV2FaultEntry(
                "PORT_BLOCKED",
                "PORT_BLOCKED",
                "error",
                targetPort,
                targetPort is not null
                    ? $"Port {targetPort} is already in use by another program."
                    : "A required HNMO port is already in use by another program.",
                targetPort is not null
                    ? $"Cổng {targetPort} đang bị một chương trình khác chiếm dụng."
                    : "Một cổng cần thiết của HNMO đang bị chương trình khác chiếm dụng.",
                "Close the conflicting program and restart HNMO.",
                "Đóng chương trình đang chiếm cổng rồi khởi động lại HNMO."));
        }
        else if (probePortOwners && (!healthy || failedRealms.Count > 0 || snap is { Stage: StartupStage.Failed }))
        {
            foreach (var realm in realms.Where(r => r.Enabled && !r.Running))
            {
                var target = realm.ConnectServerPort.ToString(CultureInfo.InvariantCulture);
                if (reportedBlockedPorts.Contains(target))
                {
                    continue;
                }

                if (PortOwner.Describe(realm.ConnectServerPort) is { Length: > 0 } owner)
                {
                    reportedBlockedPorts.Add(target);
                    faults.Add(new ControlV2FaultEntry(
                        "PORT_BLOCKED",
                        "PORT_BLOCKED",
                        "error",
                        target,
                        $"Port {realm.ConnectServerPort} for {realm.DisplayName} is used by {ScrubDiskPaths(owner)}.",
                        $"Cổng {realm.ConnectServerPort} của {realm.DisplayName} đang bị chiếm bởi {ScrubDiskPaths(owner)}.",
                        "Close the conflicting program and restart HNMO.",
                        "Đóng chương trình đang chiếm cổng rồi khởi động lại HNMO."));
                }
            }
        }

        // Crash state: reflects active failure or unacknowledged crash while unhealthy/stopped.
        var latestCrash = incidents
            .Where(i => !i.Acknowledged)
            .OrderByDescending(i => i.OccurredAtUtc)
            .FirstOrDefault();

        ControlV2CrashState crashState;
        if (mentionsDb)
        {
            crashState = new ControlV2CrashState(
                true,
                "DB_START_FAILED",
                errorText.Length > 0 ? errorText : "The PostgreSQL database failed.",
                !string.IsNullOrWhiteSpace(lastShutdown?.SummaryVi) ? ScrubDiskPaths(lastShutdown.SummaryVi) : "Cơ sở dữ liệu PostgreSQL gặp sự cố.",
                lastShutdown?.CompletedUtc);
        }
        else if (sharedHost is { Running: false, State: "failed" })
        {
            crashState = new ControlV2CrashState(
                true,
                "SHARED_HOST_FAILED",
                "The shared host program stopped unexpectedly or failed to start.",
                "Server dùng chung đã dừng đột ngột hoặc không khởi động được.",
                lastShutdown?.CompletedUtc);
        }
        else if (failedRealms.Count > 0)
        {
            var first = failedRealms[0];
            crashState = new ControlV2CrashState(
                true,
                "REALM_FAILED",
                $"{first.DisplayName} stopped unexpectedly or failed to start.",
                $"{first.DisplayName} đã dừng đột ngột hoặc không khởi động được.",
                latestCrash?.OccurredAtUtc ?? lastShutdown?.CompletedUtc);
        }
        else if (lastShutdown is { Ok: false })
        {
            var en = ScrubDiskPaths(!string.IsNullOrWhiteSpace(lastShutdown.SummaryEn) ? lastShutdown.SummaryEn : lastShutdown.Error);
            var vi = ScrubDiskPaths(!string.IsNullOrWhiteSpace(lastShutdown.SummaryVi) ? lastShutdown.SummaryVi : en);
            crashState = new ControlV2CrashState(
                true,
                reportedBlockedPorts.Count > 0 ? "PORT_BLOCKED" : "SHUTDOWN_FAILED",
                en.Length > 0 ? en : "HNMO did not stop cleanly.",
                vi.Length > 0 ? vi : "HNMO chưa dừng được an toàn.",
                lastShutdown.CompletedUtc);
        }
        else if (snap is { Stage: StartupStage.Failed } && !realms.Any(r => r.Enabled && r.Running))
        {
            var en = errorText.Length > 0 ? errorText : "HNMO failed during startup.";
            crashState = new ControlV2CrashState(
                true,
                reportedBlockedPorts.Count > 0 ? "PORT_BLOCKED" : "STARTUP_FAILED",
                en,
                "HNMO gặp lỗi trong lúc khởi động.");
        }
        else if (latestCrash is not null && (!healthy || realms.Any(r => r.Enabled && !r.Running)))
        {
            var en = ScrubDiskPaths(latestCrash.SummaryEn);
            var vi = ScrubDiskPaths(latestCrash.SummaryVi);
            crashState = new ControlV2CrashState(
                true,
                latestCrash.ExitCode != 0 ? $"EXIT_{latestCrash.ExitCode}" : "EXIT",
                en.Length > 0 ? en : "A game server process exited unexpectedly.",
                vi.Length > 0 ? vi : "Một server game đã thoát đột ngột.",
                latestCrash.OccurredAtUtc);
        }
        else
        {
            crashState = new ControlV2CrashState(false);
        }

        return (crashState, faults);
    }

    public static ControlV2PlayersResponse BuildPlayersResponse(
        IReadOnlyList<string> realms,
        IReadOnlyList<ControlV2PlayerEntry> players)
        => new(ApiVersion, realms, players);

    public static ControlV2LogsResponse BuildLogsResponse(
        string realm,
        IReadOnlyList<LogFileEntry> files,
        IReadOnlyList<string> lines)
        => new(ApiVersion, realm, files, lines);

    /// <summary>Builds the answer to a device while this host has no function to be managed from other devices.</summary>
    /// <returns>The result.</returns>
    public static IResult BuildNeedsGoogleResult() => BuildErrorResult(
        StatusCodes.Status409Conflict,
        "needs_google",
        "The host has to link a Google account on the host profile page before other devices can manage this server.",
        "Chủ server cần liên kết tài khoản Google ở trang Hồ sơ server thì thiết bị khác mới quản lý được server này.");

    internal static IResult SetRealmVisibility(
        string settingsPath,
        string? recentEventsSettingsPath,
        string normalizedRealm,
        bool visible,
        ILogger logger,
        string sourceLabel)
    {
        try
        {
            var settings = HostSettingsStore.LoadToSave(settingsPath);
            settings.SetSeasonVisible(normalizedRealm, visible);
            if (!visible && !settings.HasAnyVisibleEnabledSeason())
            {
                return BuildErrorResult(
                    StatusCodes.Status409Conflict,
                    HostSettings.LastVisibleSeasonErrorKey,
                    HostSettings.LastVisibleSeasonMessageEn,
                    HostSettings.LastVisibleSeasonMessageVi);
            }

            HostSettingsStore.Save(settingsPath, settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HostSettingsUnreadableException)
        {
            logger.LogError(ex, "Could not save visibility for realm {Realm}.", normalizedRealm);
            return BuildErrorResult(
                StatusCodes.Status503ServiceUnavailable,
                "settings_not_saved",
                "This wasn't saved: the settings file can't be written now. Try again.",
                "Chưa lưu được: tệp cài đặt đang không ghi được. Hãy thử lại.");
        }

        HostRecentEvents.Record(
            visible
                ? $"Made {normalizedRealm.ToUpperInvariant()} visible to players ({sourceLabel})."
                : $"Hid {normalizedRealm.ToUpperInvariant()} from players ({sourceLabel}).",
            recentEventsSettingsPath);
        return Results.Ok(new { apiVersion = ApiVersion, ok = true, realm = normalizedRealm, visible });
    }

    public static void Map(
        WebApplication app,
        GameLauncher? launcher,
        LauncherOptions options,
        string saveDir,
        string contentRoot,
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
        IResult? RequireRole(HttpContext ctx, ControlDeviceRole minimumRole) => AuthorizeRole(ctx, minimumRole).Denied;

        var refusalLogger = new ControlRefusalLogger();

        (IResult? Denied, ControlDeviceRole? Role) AuthorizeRole(HttpContext ctx, ControlDeviceRole minimumRole)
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
                return (null, access.Role);
            }

            refusalLogger.LogRefusal(logger, ctx, access.DenyReason);

            var denied = access.DenyReason switch
            {
                ControlAccessDenyReason.Unauthorized => BuildErrorResult(
                    StatusCodes.Status401Unauthorized,
                    "unauthorized",
                    "Authentication is required.",
                    "Cần xác thực thiết bị để truy cập."),
                ControlAccessDenyReason.InsufficientRole => BuildErrorResult(
                    StatusCodes.Status403Forbidden,
                    "insufficient_role",
                    $"This action requires the {PairedDeviceStore.RoleName(minimumRole)} role.",
                    $"Thao tác này yêu cầu quyền {PairedDeviceStore.RoleName(minimumRole)}.",
                    new Dictionary<string, object?>
                    {
                        ["requiredRole"] = PairedDeviceStore.RoleName(minimumRole),
                        ["actualRole"] = PairedDeviceStore.RoleName(access.Role),
                    }),
                ControlAccessDenyReason.FunctionLocked => BuildNeedsGoogleResult(),
                _ => BuildErrorResult(
                    StatusCodes.Status403Forbidden,
                    "forbidden_peer",
                    "Requests must originate from loopback, an allowlisted management peer, a verified Tailscale peer, or a trusted private proxy.",
                    "Yêu cầu phải đến từ máy chạy HNMO cục bộ, thiết bị quản lý được phép, thiết bị Tailscale hợp lệ hoặc proxy riêng đáng tin cậy."),
            };
            return (denied, access.Role);
        }

        HostSettings? LoadHostSettings() => LiveHostSettings.Read(options.SettingsFilePath).Settings;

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
                var targets = ResolveAdminTargetsByRealm(options, hostSettings, launcher, saveDir);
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

                if (targets.Count == 0)
                {
                    errors.Add("no season is turned on");
                }

                if (succeeded.Count > 0)
                {
                    HostRecentEvents.Record(enabled ? enabledEvent : disabledEvent, options.SettingsFilePath);
                }

                return Results.Ok(new
                {
                    apiVersion = ApiVersion,
                    ok = succeeded.Count > 0 && errors.Count == 0,
                    enabled,
                    realms = succeeded,
                    errors,
                });
            }
        }

        app.MapGet("/api/control/v2/status", async (HttpContext ctx) =>
        {
            var (denied, role) = AuthorizeRole(ctx, ControlDeviceRole.Viewer);
            if (denied is not null)
            {
                return denied;
            }

            var hostSettings = LoadHostSettings();
            var maint = MaintenanceSettings.Load(saveDir);
            var disk = ControlOperations.GetDiskUsage(saveDir, maint.LowDiskWarningMb);
            var incidents = CrashWatchStore.ListIncidents(saveDir);
            var backups = BuildBackupsResponse(saveDir);
            var (onlineByRealm, maintenanceActive, weekendBoostActive) = await FetchRealmSnapshotSummaryAsync(http, options, hostSettings, launcher, saveDir, logger, ctx.RequestAborted).ConfigureAwait(false);
            var realmRows = BuildFourRealmStatuses(options, hostSettings, launcher, readiness, onlineByRealm, saveDir, incidents);
            var sharedHost = await BuildSharedHostStatusAsync(options, hostSettings, launcher, saveDir, realmRows, incidents, ctx.RequestAborted).ConfigureAwait(false);
            var updateStatus = await updater.StatusAsync(check: false, ctx.RequestAborted).ConfigureAwait(false);

            // The path to the admin panel is a secret a Viewer has no use for; the admin URL is then the address alone.
            var rawAdminPath = role is not (ControlDeviceRole.Operator or ControlDeviceRole.Administrator)
                ? string.Empty
                : getWebsiteAdminPath is not null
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
            var healthy = !realmRows.Any(r => r.Enabled)
                || (realmRows.Any(r => r.Enabled && r.Running) && sharedHost is null or { Running: true });

            var diskSummary = new ControlV2DiskSummary(disk.FreeDriveBytes, disk.TotalDriveBytes, disk.SaveBytes, disk.IsLowDisk);
            var (crashState, faults) = BuildCrashStateAndFaults(
                healthy,
                options,
                hostSettings,
                launcher,
                saveDir,
                diskSummary,
                realmRows,
                sharedHost,
                incidents);
            var payload = BuildStatusResponse(
                version: updateStatus.Current,
                adminUrl: adminUrl,
                websiteAdminPath: websiteAdminPath,
                healthy: healthy,
                uptimeSeconds: uptime,
                disk: diskSummary,
                lastBackupUtc: backups.Backups.Count > 0 ? backups.Backups[0].CreatedUtc : null,
                crashWatch: new ControlV2CrashWatchSummary(
                    maint.AutoRestartOnCrash,
                    incidents.Count(i => !i.Acknowledged),
                    incidents.Count),
                updateAvailable: updateStatus.Available,
                hostWindow: hostWindow,
                realms: realmRows,
                sharedHost: sharedHost,
                locked: launcher?.IsHostLocked ?? false,
                autostartEnabled: ControlEndpoints.IsAutoStartEnabled(),
                brand: HostWindowColours.BrandOf(hostSettings, saveDir),
                theme: HostWindowColours.ThemeOf(hostSettings),
                crashState: crashState,
                faults: faults);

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
            var targets = ResolveAdminTargetsByRealm(options, hostSettings, launcher, saveDir)
                .Where(t => filter == "all" || string.Equals(t.Realm, filter, StringComparison.OrdinalIgnoreCase))
                .ToList();

            var players = new List<ControlV2PlayerEntry>();
            foreach (var (realm, snapshot) in await FetchRealmSnapshotsAsync(http, options, targets, logger, ctx.RequestAborted).ConfigureAwait(false))
            {
                if (!snapshot.TryGetProperty("players", out var playersEl) || playersEl.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                static string Text(JsonElement player, string name)
                    => player.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

                foreach (var p in playersEl.EnumerateArray().Where(p => p.ValueKind == JsonValueKind.Object))
                {
                    var serverId = p.TryGetProperty("serverId", out var sEl) && sEl.ValueKind == JsonValueKind.Number && sEl.TryGetInt32(out var sid) ? sid : 0;
                    players.Add(new ControlV2PlayerEntry(realm, Text(p, "name"), Text(p, "account"), Text(p, "map"), serverId));
                }
            }

            var realms = filter == "all"
                ? HnmoSeasonInstance.AllSeasons.Select(s => s.Key).ToArray()
                : [filter];
            return Results.Ok(BuildPlayersResponse(realms, players));
        });

        app.MapGet("/api/control/v2/logs", (HttpContext ctx) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Operator) is { } denied)
            {
                return denied;
            }

            if (!TryNormalizeRealmFilter(ctx.Request.Query["realm"].ToString(), out var realm))
            {
                return InvalidRealmResult();
            }

            var realmLogFile = realm == "all"
                ? "all"
                : RealmLogFileName(realm, LoadHostSettings()?.StandaloneSharedHostMode ?? options.StandaloneSharedHostMode);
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

                if (realm != "all" && !IsLogFileForRealm(trimmedFile, realmLogFile))
                {
                    return BuildErrorResult(
                        StatusCodes.Status400BadRequest,
                        "invalid_log_file",
                        "The requested log file does not belong to the selected server.",
                        "Tệp nhật ký không thuộc server đã chọn.");
                }

                targetFile = trimmedFile;
            }
            else
            {
                targetFile = realmLogFile;
            }

            var filteredFiles = realm == "all"
                ? allFiles
                : allFiles.Where(f => IsLogFileForRealm(f.FileName, realmLogFile)).ToList();

            var lines = RollingLogWriter.SearchLines(logDir, targetFile, q, maxLines);
            return Results.Ok(BuildLogsResponse(realm, filteredFiles, lines));
        });

        app.MapPost("/api/control/v2/realms/{realm}/start", async (HttpContext ctx, string realm) =>
        {
            var (denied, role) = AuthorizeRole(ctx, ControlDeviceRole.Operator);
            if (denied is not null)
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

            // The start of an Administrator removes the emergency lock; an Operator's is refused while it holds.
            var unlocks = role == ControlDeviceRole.Administrator;
            var op = await launcher.BeginControlOperationRichAsync("start", normalized, ct => unlocks ? launcher.UnlockAndStartRealmAsync(normalized, ct) : launcher.StartRealmCoreAsync(normalized, ct), waitToken: hostStopping, operationToken: hostStopping).ConfigureAwait(false);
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

        app.MapPost("/api/control/v2/realms/{realm}/visibility", async (HttpContext ctx, string realm) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Operator) is { } denied)
            {
                return denied;
            }

            if (!HnmoSeasonInstance.TryParse(realm, out var normalized))
            {
                return InvalidRealmResult();
            }

            var (doc, readError) = await TryReadJsonObjectAsync(ctx, allowEmpty: false).ConfigureAwait(false);
            if (readError is not null || doc is null)
            {
                return readError ?? InvalidJsonResult();
            }

            bool visible;
            using (doc)
            {
                if (!doc.RootElement.TryGetProperty("visible", out var visEl)
                    || visEl.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                {
                    return BuildErrorResult(
                        StatusCodes.Status400BadRequest,
                        "invalid_visibility",
                        "Set visible to true or false.",
                        "Hãy đặt visible là true hoặc false.");
                }

                visible = visEl.GetBoolean();
            }

            var settingsPath = !string.IsNullOrWhiteSpace(options.SettingsFilePath)
                ? options.SettingsFilePath
                : Path.Combine(saveDir, HostSettingsStore.FileName);
            return SetRealmVisibility(settingsPath, options.SettingsFilePath, normalized, visible, logger, "via v2 API");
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
                return ConfirmationRequiredResult(
                    "Confirm restart by setting confirm=true or typing the machine name or configured PublicAddress.",
                    "Xác nhận khởi động lại bằng confirm=true hoặc nhập tên server hoặc PublicAddress đã cấu hình.",
                    new Dictionary<string, object?> { ["acceptsPublicAddress"] = true });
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

            return await FanOutHostWindowToggleAsync(ctx, "weekend-boost", "Weekend boost (2x EXP) enabled.", "Weekend boost (2x EXP) disabled.").ConfigureAwait(false);
        });

        app.MapPost("/api/control/v2/kick-player", async (HttpContext ctx) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Operator) is { } denied)
            {
                return denied;
            }

            var (doc, readError) = await TryReadJsonObjectAsync(ctx, allowEmpty: false).ConfigureAwait(false);
            if (readError is not null || doc is null)
            {
                return readError ?? InvalidJsonResult();
            }

            using (doc)
            {
                var playerName = ControlV2RemoteActions.ReadText(doc.RootElement, "playerName");
                if (playerName.Length is 0 or > ControlV2RemoteActions.MaximumPlayerNameLength)
                {
                    return BuildErrorResult(StatusCodes.Status400BadRequest, "invalid_player", "Choose the character to disconnect.", "Hãy chọn nhân vật cần ngắt kết nối.");
                }

                var season = ControlV2RemoteActions.ReadText(doc.RootElement, "realm");
                var target = ResolveAdminTargetsByRealm(options, LoadHostSettings(), launcher, saveDir)
                    .Where(t => string.Equals(t.Realm, season, StringComparison.OrdinalIgnoreCase))
                    .Select(t => t.BaseUrl)
                    .FirstOrDefault();
                if (target is null)
                {
                    return SeasonNotOnResult();
                }

                var answer = await ControlV2RemoteActions.CallSeasonAsync(http, target, "kick", new { playerName }, options.HostSetupToken, logger).ConfigureAwait(false);
                if (answer is not { } result)
                {
                    return SeasonDidNotAnswerResult();
                }

                if (!result.TryGetProperty("kicked", out var kicked) || kicked.ValueKind != JsonValueKind.True)
                {
                    return BuildErrorResult(StatusCodes.Status404NotFound, "player_not_online", "This character is not online.", "Nhân vật này không online.");
                }

                HostRecentEvents.Record($"{playerName} was disconnected from another device.", options.SettingsFilePath);
                return Results.Ok(new { apiVersion = ApiVersion, ok = true, kicked = true, playerName, realm = season });
            }
        });

        app.MapPost("/api/control/v2/broadcast", async (HttpContext ctx) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Operator) is { } denied)
            {
                return denied;
            }

            var (doc, readError) = await TryReadJsonObjectAsync(ctx, allowEmpty: false).ConfigureAwait(false);
            if (readError is not null || doc is null)
            {
                return readError ?? InvalidJsonResult();
            }

            using (doc)
            {
                var message = ControlV2RemoteActions.ReadText(doc.RootElement, "message");
                if (message.Length is 0 or > ControlV2RemoteActions.MaximumMessageLength)
                {
                    return BuildErrorResult(
                        StatusCodes.Status400BadRequest,
                        "invalid_message",
                        $"Write a message of 1 to {ControlV2RemoteActions.MaximumMessageLength} characters.",
                        $"Hãy viết thông báo từ 1 đến {ControlV2RemoteActions.MaximumMessageLength} ký tự.");
                }

                var season = ControlV2RemoteActions.ReadText(doc.RootElement, "realm");
                var targets = ResolveAdminTargetsByRealm(options, LoadHostSettings(), launcher, saveDir)
                    .Where(t => season.Length == 0 || string.Equals(t.Realm, season, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (targets.Count == 0)
                {
                    return SeasonNotOnResult();
                }

                var answers = await Task.WhenAll(targets.Select(async t =>
                    (t.Realm, Sent: await ControlV2RemoteActions.CallSeasonAsync(http, t.BaseUrl, "message", new { message }, options.HostSetupToken, logger).ConfigureAwait(false) is not null))).ConfigureAwait(false);
                var sent = answers.Where(a => a.Sent).Select(a => a.Realm).ToList();
                if (sent.Count == 0)
                {
                    return SeasonDidNotAnswerResult();
                }

                HostRecentEvents.Record("A message was sent to the players from another device.", options.SettingsFilePath);
                return Results.Ok(new { apiVersion = ApiVersion, ok = sent.Count == targets.Count, sent = true, message, realms = sent });
            }
        });

        app.MapPost("/api/control/v2/autostart", async (HttpContext ctx) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Administrator) is { } denied)
            {
                return denied;
            }

            var (doc, readError) = await TryReadJsonObjectAsync(ctx, allowEmpty: false).ConfigureAwait(false);
            if (readError is not null || doc is null)
            {
                return readError ?? InvalidJsonResult();
            }

            using (doc)
            {
                if (!doc.RootElement.TryGetProperty("enabled", out var enabled) || enabled.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                {
                    return InvalidJsonResult();
                }

                try
                {
                    ControlEndpoints.SetAutoStart(enabled.GetBoolean(), contentRoot);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "A paired device couldn't change the start with the computer.");
                    return BuildErrorResult(StatusCodes.Status503ServiceUnavailable, "autostart_failed", "The start with the computer could not be changed.", "Chưa đổi được chế độ tự bật cùng máy tính.");
                }

                return Results.Ok(new { apiVersion = ApiVersion, ok = true, autostartEnabled = ControlEndpoints.IsAutoStartEnabled() });
            }
        });

        app.MapPost("/api/control/v2/theme", async (HttpContext ctx) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Operator) is { } denied)
            {
                return denied;
            }

            var (doc, readError) = await TryReadJsonObjectAsync(ctx, allowEmpty: false).ConfigureAwait(false);
            if (readError is not null || doc is null)
            {
                return readError ?? InvalidJsonResult();
            }

            using (doc)
            {
                var theme = ControlV2RemoteActions.ReadText(doc.RootElement, "theme");
                if (!HostWindowColours.IsTheme(theme))
                {
                    return BuildErrorResult(StatusCodes.Status400BadRequest, "invalid_theme", "There is no such colour theme.", "Không có bộ màu này.");
                }

                var settingsPath = !string.IsNullOrWhiteSpace(options.SettingsFilePath) ? options.SettingsFilePath : Path.Combine(saveDir, HostSettingsStore.FileName);
                try
                {
                    var settings = HostSettingsStore.LoadToSave(settingsPath);
                    settings.WindowTheme = theme;
                    HostSettingsStore.Save(settingsPath, settings);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HostSettingsUnreadableException)
                {
                    logger.LogError(ex, "Could not save the theme of the server launcher.");
                    return BuildErrorResult(StatusCodes.Status503ServiceUnavailable, "settings_not_saved", "This wasn't saved: the settings file can't be written now. Try again.", "Chưa lưu được: tệp cài đặt đang không ghi được. Hãy thử lại.");
                }

                return Results.Ok(new { apiVersion = ApiVersion, ok = true, theme });
            }
        });

        app.MapPost("/api/control/v2/connection-check", async (HttpContext ctx) =>
        {
            if (RequireRole(ctx, ControlDeviceRole.Viewer) is { } denied)
            {
                return denied;
            }

            var (doc, readError) = await TryReadJsonObjectAsync(ctx, allowEmpty: true).ConfigureAwait(false);
            if (readError is not null)
            {
                return readError;
            }

            using (doc)
            {
                var external = doc is not null && ControlV2RemoteActions.ReadText(doc.RootElement, "scope") == "external";
                var seasons = BuildFourRealmStatuses(options, LoadHostSettings(), launcher, readiness, new Dictionary<string, int>(), saveDir, [])
                    .Where(r => r.Enabled)
                    .Select(r => (r.DisplayName, r.ConnectServerPort));
                return Results.Ok(await ControlV2RemoteActions.CheckConnectionAsync(external, options.WebPort, seasons, ctx.RequestAborted).ConfigureAwait(false));
            }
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
                        ? "Server restarting now! / Server đang khởi động lại ngay!"
                        : $"Server restarting in {minLeft} min. / Server sẽ khởi động lại sau {minLeft} phút.";
                    var liveSettings = LoadHostSettings();
                    foreach (var (realm, baseUrl) in ResolveAdminTargetsByRealm(options, liveSettings, launcher, saveDir))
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
                    "Type the machine name or configured PublicAddress to confirm emergency lock.",
                    "Nhập tên server hoặc PublicAddress đã cấu hình để xác nhận khóa khẩn cấp.",
                    new Dictionary<string, object?> { ["requiredConfirmation"] = "machine_name", ["acceptsPublicAddress"] = true });
            }

            // First of all, so nothing starts again while the realms are told and stopped.
            launcher?.SetHostLock();

            // Cancel any pending scheduled restart so it cannot bring locked realms back online.
            HostRestartCountdown.Cancel();

            var targets = ResolveAdminTargetsByRealm(options, hostSettings, launcher, saveDir);
            var maintenanceSet = new List<string>();
            var maintenanceErrors = new List<(string Realm, string Error)>();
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
                        maintenanceErrors.Add((realm, $"{realm}: maintenance HTTP {(int)resp.StatusCode}"));
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidOperationException)
                {
                    logger.LogWarning(ex, "v2 emergency-lock maintenance call failed for realm {Realm}.", realm);
                    maintenanceErrors.Add((realm, $"{realm}: maintenance request failed"));
                }
            }

            IReadOnlyList<string> stoppedRealms = [];
            var lockSaved = false;
            var stopErrors = new List<string>();
            if (launcher is not null)
            {
                // Stop game server realms cleanly while keeping PostgreSQL and the Bridge alive.
                (lockSaved, stoppedRealms, var realmErrors) = await launcher.StopAllForLockAsync(CancellationToken.None).ConfigureAwait(false);
                foreach (var (realm, error) in realmErrors)
                {
                    logger.LogWarning("v2 emergency-lock stop failed for realm {Realm}: {Reason}", realm, error);
                    stopErrors.Add(stoppedRealms.Contains(realm) ? $"{realm}: stopped, but saving the players was not confirmed" : $"{realm}: stop failed");
                }

                if (!lockSaved)
                {
                    stopErrors.Add("lock: could not be saved, it only holds until HNMO is closed");
                }
            }
            else
            {
                stopErrors.Add("launcher: disabled");
            }

            // A realm that is down can't be told about the maintenance and needs none.
            stopErrors.InsertRange(0, maintenanceErrors.Where(e => !stoppedRealms.Contains(e.Realm)).Select(e => e.Error));

            using var dbProbeCts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            var dbPort = hostSettings?.DatabasePort is > 0
                ? DeveloperFolderPortPlanner.ApplyOffset(hostSettings.DatabasePort, options.FolderPortOffset)
                : options.DatabasePort;
            var databaseKeptUp = await ControlEndpoints.ProbeTcpAsync("127.0.0.1", dbPort, TimeSpan.FromSeconds(1), dbProbeCts.Token).ConfigureAwait(false);
            var locked = lockSaved && stoppedRealms.Count == HnmoSeasonInstance.AllSeasons.Count;

            HostRecentEvents.Record(
                locked
                    ? "Emergency lock activated via /api/control/v2/emergency-lock."
                    : "Emergency lock attempted via /api/control/v2/emergency-lock with errors.",
                options.SettingsFilePath);
            return Results.Json(
                new
                {
                    apiVersion = ApiVersion,
                    locked,
                    databaseKeptUp,
                    maintenanceRealms = maintenanceSet,
                    stoppedRealms,
                    errors = stopErrors,
                },
                statusCode: locked ? StatusCodes.Status200OK : StatusCodes.Status500InternalServerError);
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
            var safeMessage = string.Equals(status.State, "failed", StringComparison.OrdinalIgnoreCase)
                ? "The update failed; nothing was changed. Check host logs for details."
                : status.Message;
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
                message = safeMessage,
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

            if (launcher?.IsHostLocked ?? false)
            {
                return BuildErrorResult(
                    StatusCodes.Status409Conflict,
                    "host_locked",
                    "HNMO is locked (emergency lock). Let an Administrator start a season to unlock it, then update.",
                    "HNMO đang bị khóa khẩn cấp. Hãy để Administrator bật một season để mở khóa rồi cập nhật.");
            }

            var (ok, message) = updater.Start(() =>
            {
                logger.LogInformation("Stopping HNMO for v2 update.");
                app.Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();
                return Task.CompletedTask;
            });
            if (!ok)
            {
                var restoreBlocked = (launcher?.IsRestoreInProgress ?? false) || GameLauncher.IsAnyRestoreInProgress || ControlOperations.IsRestoreInProgress;
                if (restoreBlocked)
                {
                    return BuildErrorResult(
                        StatusCodes.Status409Conflict,
                        "restore_in_progress",
                        "Cannot start an update while a backup restore is in progress.",
                        "Không thể bắt đầu cập nhật trong khi đang khôi phục bản sao lưu.");
                }

                if (ControlOperations.IsBackupInProgress)
                {
                    return BuildErrorResult(
                        StatusCodes.Status409Conflict,
                        "backup_in_progress",
                        "Cannot start an update while a backup is in progress.",
                        "Không thể bắt đầu cập nhật trong khi đang sao lưu.");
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

        async Task<(BackupInfo Backup, BackupRetentionSummary Summary, bool HasDatabase)> MakeBackupAsync(bool isManual, CancellationToken cancellationToken)
        {
            var dumpPath = Path.Combine(saveDir, $"backup-db.v2-{Guid.NewGuid():N}.sql.tmp");
            using var files = new HNMO.Web.BackupFilesCopy(saveDir, logger);
            try
            {
                var dumped = false;
                var coinsAgree = false;
                Exception? dumpError = null;
                if (launcher is not null && await ControlEndpoints.ProbeTcpAsync("127.0.0.1", options.DatabasePort, cancellationToken).ConfigureAwait(false))
                {
                    (dumped, dumpError) = await ControlEndpoints.DumpDatabaseWithErrorAsync(
                        dumpPath,
                        async () => { coinsAgree = await ControlEndpoints.RunPgDumpAsync(launcher.PostgresToolPath("pg_dump"), options.DatabasePort, launcher.CurrentDatabasePassword(), dumpPath, cancellationToken, stateFixed: files.Take, baseDatabaseName: launcher.SharedDatabaseName()).ConfigureAwait(false); },
                        logger).ConfigureAwait(false);
                }
                else
                {
                    ControlEndpoints.TryDeleteFile(dumpPath);
                }

                var cfg = MaintenanceSettings.Load(saveDir);
                var databaseDump = dumped && File.Exists(dumpPath);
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
                HostRecentEvents.Record(
                    databaseDump
                        ? $"{backupKind} completed via v2 API ({backup.FileName}, DB dump included)."
                        : $"{backupKind} completed via v2 API ({backup.FileName}, config only).",
                    options.SettingsFilePath);

                if (databaseDump && !coinsAgree)
                {
                    ControlEndpoints.ReportCoinsMayDiffer(backup.FileName, options.SettingsFilePath, logger);
                }

                return (backup, summary, databaseDump);
            }
            catch (Exception ex)
            {
                BackupAlarm.Failed(saveDir, automatic: false, reason: BackupAlarm.Classify(ex));
                throw;
            }
            finally
            {
                ControlEndpoints.TryDeleteFile(dumpPath);
            }
        }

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

            if ((launcher?.IsRestoreInProgress ?? false) || GameLauncher.IsAnyRestoreInProgress || ControlOperations.IsRestoreInProgress)
            {
                return BuildErrorResult(
                    StatusCodes.Status409Conflict,
                    "restore_in_progress",
                    "Cannot create a backup while a restore is in progress.",
                    "Không thể tạo bản sao lưu trong khi đang khôi phục.");
            }

            if (!ControlOperations.TryBeginBackup(out var backupLease))
            {
                return ControlOperations.IsRestoreInProgress
                    ? BuildErrorResult(
                        StatusCodes.Status409Conflict,
                        "restore_in_progress",
                        "Cannot create a backup while a restore is in progress.",
                        "Không thể tạo bản sao lưu trong khi đang khôi phục.")
                    : BuildErrorResult(
                        StatusCodes.Status409Conflict,
                        "backup_in_progress",
                        "Another backup is already in progress.",
                        "Đang có một tiến trình sao lưu khác.");
            }

            using var heldBackupLease = backupLease;
            try
            {
                // A backup asked for as a manual one stays when old backups are cleaned up, as in the admin panel.
                var isManual = await ControlEndpoints.ReadManualBackupFlagAsync(ctx).ConfigureAwait(false);
                Directory.CreateDirectory(saveDir);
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

                var (backup, summary, databaseDump) = await MakeBackupAsync(isManual, ctx.RequestAborted).ConfigureAwait(false);

                // Without the games' data in it, this is not the backup that was asked for; a host without the launcher has none.
                return Results.Ok(new { apiVersion = ApiVersion, ok = databaseDump || launcher is null, backup, summary, databaseDump });
            }
            catch (OperationCanceledException)
            {
                logger.LogInformation("v2 backup cancelled by caller.");
                return BuildErrorResult(
                    StatusCodes.Status499ClientClosedRequest,
                    "operation_failed",
                    "Backup was cancelled.",
                    "Đã hủy sao lưu.");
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
        });

        app.MapPost("/api/control/v2/backups/encrypted-export", async (HttpContext ctx) =>
        {
            // The device gets a file which it can't open: it never sees the recovery key.
            if (RequireRole(ctx, ControlDeviceRole.Operator) is { } denied)
            {
                return denied;
            }

            return await RemoteBackupExport.SendAsync(
                ctx,
                saveDir,
                () => updater.IsBusy
                    ? BuildErrorResult(StatusCodes.Status409Conflict, "update_in_progress", "Cannot create a backup while an update is in progress.", "Không thể tạo bản sao lưu trong khi đang cập nhật.")
                    : (launcher?.IsRestoreInProgress ?? false) || GameLauncher.IsAnyRestoreInProgress || ControlOperations.IsRestoreInProgress
                        ? BuildErrorResult(StatusCodes.Status409Conflict, "restore_in_progress", "Cannot create a backup while a restore is in progress.", "Không thể tạo bản sao lưu trong khi đang khôi phục.")
                        : null,
                async cancellationToken => (await MakeBackupAsync(false, cancellationToken).ConfigureAwait(false)).Backup,
                logger).ConfigureAwait(false);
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
                    "Type the machine name or configured PublicAddress to confirm restore.",
                    "Nhập tên server hoặc PublicAddress đã cấu hình để xác nhận khôi phục.",
                    new Dictionary<string, object?> { ["requiredConfirmation"] = "machine_name", ["acceptsPublicAddress"] = true });
            }

            if (updater.IsBusy
                || (launcher?.IsRestoreBlockedByUpdate(body.FileName, saveDir)
                    ?? UpdateApplier.IsForwardUpdateActive(Path.GetFullPath(Path.Combine(contentRoot, "..")), body.FileName)))
            {
                return BuildErrorResult(
                    StatusCodes.Status409Conflict,
                    "update_in_progress",
                    "Cannot restore a backup while an update is in progress.",
                    "Không thể khôi phục bản sao lưu trong khi đang cập nhật.");
            }

            if ((launcher?.IsRestoreInProgress ?? false) || GameLauncher.IsAnyRestoreInProgress || ControlOperations.IsRestoreInProgress)
            {
                return BuildErrorResult(
                    StatusCodes.Status409Conflict,
                    "restore_in_progress",
                    "Another backup restore is already in progress.",
                    "Đang có một tiến trình khôi phục bản sao lưu khác.");
            }

            if (!ControlOperations.TryBeginRestore(out var restoreLease))
            {
                return ControlOperations.IsBackupInProgress
                    ? BuildErrorResult(
                        StatusCodes.Status409Conflict,
                        "backup_in_progress",
                        "Cannot restore a backup while a backup is in progress.",
                        "Không thể khôi phục bản sao lưu trong khi đang sao lưu.")
                    : BuildErrorResult(
                        StatusCodes.Status409Conflict,
                        "restore_in_progress",
                        "Another backup restore is already in progress.",
                        "Đang có một tiến trình khôi phục bản sao lưu khác.");
            }

            using var restoreScope = restoreLease;
            if (updater.IsBusy)
            {
                return BuildErrorResult(
                    StatusCodes.Status409Conflict,
                    "update_in_progress",
                    "Cannot restore a backup while an update is in progress.",
                    "Không thể khôi phục bản sao lưu trong khi đang cập nhật.");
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
                        allowMissingRealms: body.AllowMissingRealms,
                        allowLegacyUnverified: body.AllowLegacyUnverified,
                        allowDatabaseNameRemap: body.AllowDatabaseNameRemap).ConfigureAwait(false);
                    if (!outcome.Ok)
                    {
                        var code = outcome.ErrorKey switch
                        {
                            "restoreBlockedByUpdate" or "updateInProgress" => "update_in_progress",
                            "restoreInProgress" => "restore_in_progress",
                            "installIdChoiceRequired" => "install_id_choice_required",
                            "restoreMissingRealms" => "restore_missing_realms",
                            "legacyBackupUnverified" => "legacy_backup_unverified",
                            "restoreDatabaseNameMismatch" => "database_name_mismatch",
                            _ => "restore_failed",
                        };
                        var statusCode = outcome.StatusCode is >= 400 and <= 599
                            ? outcome.StatusCode
                            : StatusCodes.Status409Conflict;
                        var backupDb = outcome.BackupDatabaseName ?? "hnmo";
                        var configuredDb = outcome.ConfiguredDatabaseName ?? "hnmo";
                        var (msgEn, msgVi) = code switch
                        {
                            "update_in_progress" => ("Cannot restore a backup while an update is in progress.", "Không thể khôi phục bản sao lưu trong khi đang cập nhật."),
                            "restore_in_progress" => ("Another backup restore is already in progress.", "Đang có một tiến trình khôi phục bản sao lưu khác."),
                            "install_id_choice_required" => ("Choose whether to take the backup's install ID or keep this folder's install ID.", "Hãy chọn dùng mã cài đặt của bản sao lưu hoặc giữ mã cài đặt hiện tại."),
                            "restore_missing_realms" => ("The backup is missing one or more enabled server databases.", "Bản sao lưu thiếu cơ sở dữ liệu của một hoặc nhiều server đang bật."),
                            "legacy_backup_unverified" => LegacyBackupTexts,
                            "database_name_mismatch" => (
                                $"This backup uses database name '{backupDb}', while this server is configured with DatabaseName '{configuredDb}'. Set DatabaseName to '{backupDb}' or restore a backup created for '{configuredDb}'.",
                                $"Bản sao lưu này dùng tên cơ sở dữ liệu '{backupDb}', trong khi server đang cấu hình DatabaseName '{configuredDb}'. Hãy đặt DatabaseName thành '{backupDb}' hoặc khôi phục bản sao lưu của '{configuredDb}'."),
                            _ => ("Backup restore failed.", "Khôi phục bản sao lưu thất bại."),
                        };
                        var details = code switch
                        {
                            "install_id_choice_required" => new Dictionary<string, object?> { ["fromOtherFolder"] = true },
                            "database_name_mismatch" => new Dictionary<string, object?>
                            {
                                ["backupDatabaseName"] = backupDb,
                                ["configuredDatabaseName"] = configuredDb,
                            },
                            _ => null,
                        };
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
                        onOpenDatabaseSql: null,
                        externalSnapshotRunDirectory: null,
                        encryptionKey: null,
                        allowLegacyUnverified: body.AllowLegacyUnverified).ConfigureAwait(false);
                }

                var (restarted, message, messageVi) = await ControlEndpoints.FinishRestoreAsync(launcher, options, portalOptions, saveDir, contentRoot, listed.FileName, fromOtherFolder, dbRestored).ConfigureAwait(false);
                HostRecentEvents.Record($"Restored {listed.FileName} via /api/control/v2/restore.", options.SettingsFilePath);
                return Results.Ok(new { apiVersion = ApiVersion, ok = true, fileName = listed.FileName, dbRestored, restarted, message, messageVi });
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
            catch (LegacyBackupUnverifiedException)
            {
                return BuildErrorResult(
                    StatusCodes.Status409Conflict,
                    "legacy_backup_unverified",
                    LegacyBackupTexts.En,
                    LegacyBackupTexts.Vi);
            }
            catch (RestoreMissingRealmsException missing)
            {
                return BuildErrorResult(
                    StatusCodes.Status409Conflict,
                    "restore_missing_realms",
                    "The backup is missing one or more enabled server databases.",
                    "Bản sao lưu thiếu cơ sở dữ liệu của một hoặc nhiều server đang bật.",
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

    private static (string En, string Vi) LegacyBackupTexts =>
        ("This older backup has no checksums, so HNMO can't check it. Send allowLegacyUnverified=true to restore it anyway.",
         "Bản sao lưu cũ này không có mã kiểm tra nên HNMO không thể kiểm tra. Gửi allowLegacyUnverified=true nếu vẫn muốn khôi phục.");

    private static IResult InvalidRealmResult()
        => BuildErrorResult(
            StatusCodes.Status400BadRequest,
            "invalid_realm",
            "Unknown season key. Expected s6, s9, arena, classic, or all.",
            "Mã season không hợp lệ. Chỉ chấp nhận s6, s9, arena, classic hoặc all.");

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

    private static IResult SeasonNotOnResult()
        => BuildErrorResult(
            StatusCodes.Status409Conflict,
            "season_not_on",
            "This season is not switched on.",
            "Season này chưa bật.");

    private static IResult SeasonDidNotAnswerResult()
        => BuildErrorResult(
            StatusCodes.Status503ServiceUnavailable,
            "season_no_answer",
            "The season did not answer. Try again in a minute.",
            "Season chưa trả lời. Hãy thử lại sau một phút.");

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

    private static (string ErrorCode, string? MessageEn, string? MessageVi, string? SanitizedError) SanitizeOperationOutcome(ControlOperationResult op)
    {
        if (op.Ok || string.Equals(op.State, "done", StringComparison.Ordinal) || string.Equals(op.State, "accepted", StringComparison.Ordinal))
        {
            return (string.Empty, op.MessageEn, op.MessageVi, op.Error);
        }

        return op.MessageKey switch
        {
            "launcherDisabled" => ("launcher_disabled", op.MessageEn ?? "Launcher is disabled.", op.MessageVi ?? "Trình khởi chạy đang bị tắt.", "launcher_disabled"),
            "unknownRealm" => ("invalid_realm", op.MessageEn ?? "Unknown season key.", op.MessageVi ?? "Mã season không hợp lệ.", "invalid_realm"),
            "operationNotFound" => ("operation_not_found", op.MessageEn ?? "Operation not found.", op.MessageVi ?? "Không tìm thấy thao tác.", "operation_not_found"),
            "updateInProgress" or "restoreBlockedByUpdate" => ("update_in_progress", "Cannot complete operation while an update is in progress.", "Không thể hoàn tất thao tác trong khi đang cập nhật.", "update_in_progress"),
            "restoreInProgress" => ("restore_in_progress", "Another backup restore is already in progress.", "Đang có một tiến trình khôi phục bản sao lưu khác.", "restore_in_progress"),
            "backupInProgress" => ("backup_in_progress", "Another backup is already in progress.", "Đang có một tiến trình sao lưu khác.", "backup_in_progress"),
            "installIdChoiceRequired" => ("install_id_choice_required", "Choose whether to take the backup's install ID or keep this folder's install ID.", "Hãy chọn dùng mã cài đặt của bản sao lưu hoặc giữ mã cài đặt hiện tại.", "install_id_choice_required"),
            "restoreMissingRealms" => ("restore_missing_realms", "The backup is missing one or more enabled server databases.", "Bản sao lưu thiếu cơ sở dữ liệu của một hoặc nhiều server đang bật.", "restore_missing_realms"),
            GameLauncher.HostLockedMessageKey => ("host_locked", op.MessageEn, op.MessageVi, "host_locked"),
            "cancelled" => ("operation_failed", "Operation was cancelled.", "Thao tác đã bị hủy.", "cancelled"),
            "gracefulStopFailed" => ("operation_failed", "The server did not exit cleanly; keeping process handle and database running.", "Server chưa xác nhận lưu người chơi và thoát an toàn trước khi dừng.", "gracefulStopFailed"),
            "processStillRunning" => ("operation_failed", "The server process did not exit.", "Tiến trình server chưa thoát.", "processStillRunning"),
            "seasonDisabled" or "arenaRequiresBoth" or "operationInProgress" or "saveRestorePending"
                => ("operation_failed", op.MessageEn ?? "The operation could not be completed.", op.MessageVi ?? "Không thể hoàn tất thao tác.", op.MessageKey),
            _ => ("operation_failed", "The operation could not be completed.", "Không thể hoàn tất thao tác.", "operationFailed"),
        };
    }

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

        var (errorCode, msgEn, msgVi, _) = SanitizeOperationOutcome(op);
        var statusCode = op.HttpStatusCode is >= 400 and <= 599
            ? op.HttpStatusCode
            : StatusCodes.Status409Conflict;
        return BuildErrorResult(
            statusCode,
            errorCode,
            msgEn ?? "The operation could not be completed.",
            msgVi ?? "Không thể hoàn tất thao tác.",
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
                // The generated context: release builds rename the members of a type read by reflection.
                var value = doc.RootElement.Deserialize((JsonTypeInfo<T>)BridgeJsonContext.Default.GetTypeInfo(typeof(T))!);
                return value is null ? (null, InvalidJsonResult()) : (value, null);
            }
            catch (JsonException)
            {
                return (null, InvalidJsonResult());
            }
        }
    }

    /// <summary>Gets the running address of each realm that is on, the same ones as the host window uses.</summary>
    internal static List<(string Realm, string BaseUrl)> ResolveAdminTargetsByRealm(
        LauncherOptions options,
        HostSettings? hostSettings,
        GameLauncher? launcher,
        string saveDir)
        => ControlEndpoints.ResolveEnabledRealmTargets(launcher, options, saveDir, hostSettings).Targets;

    /// <summary>Asks the realms for their state, all at once, so one that hangs can't hold up the others.</summary>
    private static async Task<List<(string Realm, JsonElement Snapshot)>> FetchRealmSnapshotsAsync(
        HttpClient http,
        LauncherOptions options,
        IEnumerable<(string Realm, string BaseUrl)> targets,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var answers = await Task.WhenAll(targets.Select(async target =>
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, $"{target.BaseUrl.TrimEnd('/')}/api/internal/host-window/snapshot");
                if (options.HostSetupToken.Length > 0)
                {
                    req.Headers.TryAddWithoutValidation(HostSetupSecret.HeaderName, options.HostSetupToken);
                }

                using var callCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                callCts.CancelAfter(TimeSpan.FromSeconds(8));
                using var resp = await http.SendAsync(req, callCts.Token).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    logger.LogDebug("v2 snapshot returned HTTP {StatusCode} for realm {Realm}.", (int)resp.StatusCode, target.Realm);
                    return ((string, JsonElement)?)null;
                }

                await using var stream = await resp.Content.ReadAsStreamAsync(callCts.Token).ConfigureAwait(false);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: callCts.Token).ConfigureAwait(false);
                return doc.RootElement.ValueKind == JsonValueKind.Object ? (target.Realm, doc.RootElement.Clone()) : null;
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException)
            {
                if (!cancellationToken.IsCancellationRequested)
                {
                    logger.LogWarning(ex, "v2 snapshot failed for realm {Realm}.", target.Realm);
                }

                return null;
            }
        })).ConfigureAwait(false);
        return answers.OfType<(string, JsonElement)>().ToList();
    }

    private static async Task<(Dictionary<string, int> OnlineByRealm, bool Maintenance, bool WeekendBoost)> FetchRealmSnapshotSummaryAsync(
        HttpClient http,
        LauncherOptions options,
        HostSettings? hostSettings,
        GameLauncher? launcher,
        string saveDir,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var maintenance = false;
        var weekendBoost = false;
        var targets = ResolveAdminTargetsByRealm(options, hostSettings, launcher, saveDir);
        foreach (var (realm, snapshot) in await FetchRealmSnapshotsAsync(http, options, targets, logger, cancellationToken).ConfigureAwait(false))
        {
            if (snapshot.TryGetProperty("onlineCount", out var ocEl) && ocEl.ValueKind == JsonValueKind.Number && ocEl.TryGetInt32(out var oc))
            {
                counts[realm] = oc;
            }

            maintenance |= snapshot.TryGetProperty("maintenanceMode", out var mmEl) && mmEl.ValueKind == JsonValueKind.True;
            weekendBoost |= snapshot.TryGetProperty("weekendBoost", out var wbEl) && wbEl.ValueKind == JsonValueKind.True;
        }

        return (counts, maintenance, weekendBoost);
    }

    /// <summary>Counts how often HNMO started a program again after a crash in the last 24 hours.</summary>
    /// <param name="incidents">The saved crashes.</param>
    /// <param name="realmName">The name of the realm; null for the program without a name in its notices (see <see cref="GameLauncher"/>).</param>
    /// <returns>The number of restarts.</returns>
    internal static int CountCrashRestarts(IEnumerable<CrashIncident> incidents, string? realmName)
    {
        var since = DateTimeOffset.UtcNow.AddHours(-24);
        var names = HnmoSeasonInstance.AllSeasons.Select(s => $"[{s.Name}]").ToArray();
        return incidents.Count(i => i.AutoRestarted
            && i.OccurredAtUtc >= since
            && (realmName is null
                ? !names.Any(name => i.SummaryEn.StartsWith(name, StringComparison.Ordinal))
                : i.SummaryEn.StartsWith($"[{realmName}]", StringComparison.Ordinal)));
    }

    /// <summary>Gets the state of the program that all seasons share, or null on a host without it.</summary>
    internal static async Task<ControlV2SharedHostStatus?> BuildSharedHostStatusAsync(
        LauncherOptions options,
        HostSettings? hostSettings,
        GameLauncher? launcher,
        string saveDir,
        IReadOnlyList<ControlV2RealmStatus> realms,
        IReadOnlyList<CrashIncident> incidents,
        CancellationToken cancellationToken)
    {
        if (!(hostSettings?.StandaloneSharedHostMode ?? options.StandaloneSharedHostMode))
        {
            return null;
        }

        var adminPort = hostSettings?.AdminPort is > 0 and <= 65535
            ? hostSettings.AdminPort
            : new Uri(options.AdminUrl).Port;
        var (running, state, uptime) = launcher?.SharedHostState() ?? (false, "stopped", null);
        var probes = realms.Where(r => r.Enabled).Select(r => r.ConnectServerPort).Prepend(adminPort)
            .Select(port => ControlEndpoints.ProbeTcpAsync("127.0.0.1", port, TimeSpan.FromSeconds(1), cancellationToken));
        var up = await Task.WhenAll(probes).ConfigureAwait(false);
        return new ControlV2SharedHostStatus(
            running,
            state,
            AdminPanelUp: up[0],
            ConnectServerUp: up.Length > 1 && up.Skip(1).All(open => open),
            adminPort,
            uptime,
            CountCrashRestarts(incidents, realmName: null));
    }

    internal static List<ControlV2RealmStatus> BuildFourRealmStatuses(
        LauncherOptions options,
        HostSettings? hostSettings,
        GameLauncher? launcher,
        RealmReadiness? readiness,
        IReadOnlyDictionary<string, int> onlineByRealm,
        string saveDir,
        IReadOnlyList<CrashIncident> incidents)
    {
        var rawConnectPort = hostSettings?.ConnectServerPort is >= 1 and <= 65535
            ? DeveloperFolderPortPlanner.ApplyOffset(hostSettings.ConnectServerPort, options.FolderPortOffset)
            : options.ConnectServerPort;
        var baseConnectPort = rawConnectPort > 0 ? rawConnectPort : DeveloperFolderPortPlanner.ApplyOffset(44406, options.FolderPortOffset);
        var rawAdminPort = hostSettings?.AdminPort is >= 1 and <= 65535
            ? DeveloperFolderPortPlanner.ApplyOffset(hostSettings.AdminPort, options.FolderPortOffset)
            : (Uri.TryCreate(options.AdminUrl, UriKind.Absolute, out var u) ? u.Port : DeveloperFolderPortPlanner.ApplyOffset(8095, options.FolderPortOffset));
        var baseAdminPort = rawAdminPort > 0 ? rawAdminPort : DeveloperFolderPortPlanner.ApplyOffset(8095, options.FolderPortOffset);
        var standalone = hostSettings?.StandaloneSharedHostMode ?? options.StandaloneSharedHostMode;
        var on = ResolveAdminTargetsByRealm(options, hostSettings, launcher, saveDir)
            .Select(target => target.Realm)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var rawSnapshots = launcher?.RealmStatusSnapshots(onlineByRealm) ?? [];
        var rows = new List<ControlV2RealmStatus>(HnmoSeasonInstance.AllSeasons.Count);
        foreach (var descriptor in HnmoSeasonInstance.AllSeasons)
        {
            var enabled = on.Contains(descriptor.Key);
            var snap = readiness?.Get(descriptor.Key);
            var running = false;
            var webReady = snap?.WebReady ?? false;
            var desktopReady = snap?.DesktopReady ?? false;
            var state = enabled ? "stopped" : "off";
            long? uptime = null;

            foreach (var obj in rawSnapshots)
            {
                var json = JsonSerializer.SerializeToElement(obj);
                if (json.TryGetProperty("season", out var sEl)
                    && string.Equals(sEl.GetString(), descriptor.Key, StringComparison.OrdinalIgnoreCase))
                {
                    running = json.TryGetProperty("running", out var rEl) && rEl.ValueKind == JsonValueKind.True;
                    webReady = json.TryGetProperty("webReady", out var wEl) && wEl.ValueKind == JsonValueKind.True;
                    state = json.TryGetProperty("state", out var stEl) ? stEl.GetString() ?? state : state;
                    uptime = json.TryGetProperty("uptimeSeconds", out var upEl) && upEl.ValueKind == JsonValueKind.Number ? upEl.GetInt64() : null;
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
                Math.Clamp(baseConnectPort + descriptor.ConnectPortOffset, 1, 65535),
                Math.Clamp(baseAdminPort + HnmoSeasonInstance.AdminPortOffsetFor(descriptor.Key, standalone), 1, 65535),
                uptime,
                CountCrashRestarts(incidents, descriptor.Key == HnmoSeasonInstance.SeasonSix && !standalone ? null : descriptor.Name),
                hostSettings?.IsSeasonVisible(descriptor.Key) ?? true));
        }

        return rows;
    }
}
