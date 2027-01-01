// <copyright file="HostRestartTracker.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

using System.Security.Cryptography;
using System.Text;
using System.Threading;
using HNMO.GameLogic.ActivityLog;

/// <summary>
/// Single source of truth classifying host settings as startup-only vs live-reloadable,
/// comparing saved settings against the process startup baseline to emit one deduplicated yellow banner,
/// handling planned update/restart countdown notices, and failing closed on live-apply errors.
/// </summary>
public sealed class HostRestartTracker
{
    private static readonly Dictionary<string, (HostSettingApplicability Applicability, string Domain)> Classification =
        new(StringComparer.OrdinalIgnoreCase)
        {
            // Startup-only (restart required)
            ["NetworkPorts"] = (HostSettingApplicability.StartupOnly, "network"),
            ["ListenUrls"] = (HostSettingApplicability.StartupOnly, "network"),
            ["GameAddress"] = (HostSettingApplicability.StartupOnly, "network"),
            ["GameAddressRefreshInterval"] = (HostSettingApplicability.StartupOnly, "network"),
            ["LanDiscovery"] = (HostSettingApplicability.StartupOnly, "network"),
            ["IdleTimeout"] = (HostSettingApplicability.StartupOnly, "network"),
            ["ManagementPort"] = (HostSettingApplicability.StartupOnly, "network"),
            ["PreAuthRateLimit"] = (HostSettingApplicability.StartupOnly, "pre-auth"),
            ["PreAuthStrikes"] = (HostSettingApplicability.StartupOnly, "pre-auth"),
            ["PreAuthBanSettings"] = (HostSettingApplicability.StartupOnly, "pre-auth"),
            ["PreAuthExemptions"] = (HostSettingApplicability.StartupOnly, "pre-auth"),
            ["DatabaseHost"] = (HostSettingApplicability.StartupOnly, "database"),
            ["DatabaseName"] = (HostSettingApplicability.StartupOnly, "database"),
            ["DatabaseUser"] = (HostSettingApplicability.StartupOnly, "database"),
            ["DatabasePassword"] = (HostSettingApplicability.StartupOnly, "database"),
            ["DatabasePort"] = (HostSettingApplicability.StartupOnly, "database"),
            ["DatabaseSharedHostMode"] = (HostSettingApplicability.StartupOnly, "database"),
            ["FilesystemPaths"] = (HostSettingApplicability.StartupOnly, "paths"),
            ["LauncherToggle"] = (HostSettingApplicability.StartupOnly, "launcher"),
            ["RelayAllowlist"] = (HostSettingApplicability.StartupOnly, "relay"),
            ["RelayLoopback"] = (HostSettingApplicability.StartupOnly, "relay"),
            ["RelayTimeout"] = (HostSettingApplicability.StartupOnly, "relay"),
            ["HostTimeZone"] = (HostSettingApplicability.StartupOnly, "timezone"),
            ["ActiveSeasons"] = (HostSettingApplicability.StartupOnly, "seasons"),
            ["HiddenSeasons"] = (HostSettingApplicability.StartupOnly, "seasons"),

            // Live (no restart required)
            ["PublicDisplayAddress"] = (HostSettingApplicability.Live, "display"),
            ["UpnpOptions"] = (HostSettingApplicability.Live, "upnp"),
            ["WindowTheme"] = (HostSettingApplicability.Live, "theme"),
            ["MultiSeasonSimultaneousLogin"] = (HostSettingApplicability.Live, "sessions"),
            ["DirectoryListing"] = (HostSettingApplicability.Live, "directory"),
            ["LicensePath"] = (HostSettingApplicability.Live, "license"),
            ["UpdateQuietTime"] = (HostSettingApplicability.Live, "updates"),
            ["WelcomeCoins"] = (HostSettingApplicability.Live, "gifts"),
            ["GiftOptions"] = (HostSettingApplicability.Live, "gifts"),
            ["GmItemCommandToggle"] = (HostSettingApplicability.Live, "gm"),
            ["AdminGoogleSignIn"] = (HostSettingApplicability.Live, "auth"),
            ["TunnelMetadata"] = (HostSettingApplicability.Live, "metadata"),
            ["StorageMetadata"] = (HostSettingApplicability.Live, "metadata"),
            ["BrandingMetadata"] = (HostSettingApplicability.Live, "metadata"),
        };

    private readonly Lock _gate = new();
    private Dictionary<string, string> _baseline = new(StringComparer.OrdinalIgnoreCase);
    private bool _baselineCaptured;

    /// <summary>
    /// Builds a complete 25-key startup-only settings snapshot from a configuration reader,
    /// hashing <c>Database:Password</c> via SHA-256 so password changes trigger the banner without holding raw secrets.
    /// </summary>
    /// <param name="getSetting">Delegate returning the configured value for a key.</param>
    /// <param name="activeSeasonFallback">Fallback active season identifier.</param>
    /// <returns>The 25-key startup-only settings dictionary.</returns>
    public static Dictionary<string, string?> BuildStartupSettingsSnapshot(Func<string, string?> getSetting, string? activeSeasonFallback = null)
    {
        ArgumentNullException.ThrowIfNull(getSetting);
        var rawDbPassword = getSetting("Database:Password");
        var passwordFingerprint = string.IsNullOrEmpty(rawDbPassword)
            ? string.Empty
            : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawDbPassword)));

        return new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["NetworkPorts"] = getSetting("NetworkPorts"),
            ["ListenUrls"] = getSetting("ASPNETCORE_URLS"),
            ["GameAddress"] = getSetting("GameAddress"),
            ["GameAddressRefreshInterval"] = getSetting("GameAddressRefreshInterval"),
            ["LanDiscovery"] = getSetting("LanDiscovery:Enabled"),
            ["IdleTimeout"] = getSetting("Network:IdleTimeout"),
            ["ManagementPort"] = getSetting("AdminPanel:BasePort"),
            ["PreAuthRateLimit"] = getSetting("PreAuth:RateLimit"),
            ["PreAuthStrikes"] = getSetting("PreAuth:Strikes"),
            ["PreAuthBanSettings"] = getSetting("PreAuth:BanSettings"),
            ["PreAuthExemptions"] = getSetting("PreAuth:Exemptions"),
            ["DatabaseHost"] = getSetting("Database:Host"),
            ["DatabaseName"] = getSetting("Database:Name"),
            ["DatabaseUser"] = getSetting("Database:User"),
            ["DatabasePassword"] = passwordFingerprint,
            ["DatabasePort"] = getSetting("Database:Port"),
            ["DatabaseSharedHostMode"] = getSetting("SharedAccountStore:SameDatabase"),
            ["FilesystemPaths"] = getSetting("Paths:Root"),
            ["LauncherToggle"] = getSetting("Launcher:Enabled"),
            ["RelayAllowlist"] = getSetting("Relay:Allowlist"),
            ["RelayLoopback"] = getSetting("Relay:Loopback"),
            ["RelayTimeout"] = getSetting("Relay:Timeout"),
            ["HostTimeZone"] = getSetting("TimeZone") ?? TimeZoneInfo.Local.Id,
            ["ActiveSeasons"] = getSetting("ActiveSeasons") ?? activeSeasonFallback,
            ["HiddenSeasons"] = getSetting("HiddenSeasons"),
        };
    }

    /// <summary>Broadcasts a bilingual notice to every connected player across the given game contexts.</summary>
    /// <param name="contexts">Running game contexts.</param>
    /// <param name="messageEn">English notice text.</param>
    /// <param name="messageVi">Vietnamese notice text.</param>
    /// <returns>The task.</returns>
    public static async ValueTask BroadcastNoticeAsync(IEnumerable<GameContext> contexts, string messageEn, string messageVi)
    {
        ArgumentNullException.ThrowIfNull(contexts);
        foreach (var ctx in contexts)
        {
            foreach (var player in await ctx.GetPlayersAsync().ConfigureAwait(false))
            {
                player.ShowMessage(() => player.GetText(messageEn, messageVi));
            }
        }
    }

    /// <summary>Saves every connected player across the given game contexts and returns the names of any player whose save failed.</summary>
    /// <param name="contexts">Running game contexts.</param>
    /// <returns>Failed player/character names (empty when every save succeeded).</returns>
    public static async ValueTask<IReadOnlyList<string>> SaveAllPlayersReturningFailuresAsync(IEnumerable<GameContext> contexts)
    {
        ArgumentNullException.ThrowIfNull(contexts);
        var failed = new List<string>();
        foreach (var ctx in contexts)
        {
            foreach (var player in await ctx.GetPlayersAsync().ConfigureAwait(false))
            {
                try
                {
                    var saved = await player.TrySaveProgressAsync().ConfigureAwait(false);
                    if (saved != true)
                    {
                        failed.Add(player.SelectedCharacter?.Name ?? player.Name);
                    }
                }
#pragma warning disable CA1031 // Collect failed player name and hold restart.
                catch
#pragma warning restore CA1031
                {
                    failed.Add(player.SelectedCharacter?.Name ?? player.Name);
                }
            }
        }

        return failed;
    }

    /// <summary>Gets the classification for <paramref name="settingKey"/> (defaults unknown keys to <see cref="HostSettingApplicability.StartupOnly"/>).</summary>
    /// <param name="settingKey">The host setting key.</param>
    /// <returns>The applicability classification.</returns>
    public static HostSettingApplicability Classify(string settingKey)
        => Classification.TryGetValue(settingKey, out var entry)
            ? entry.Applicability
            : HostSettingApplicability.StartupOnly;

    /// <summary>
    /// Applies a saved live-reloadable setting fail-closed: if no hook is registered or the hook throws/returns false,
    /// retains the previous valid in-memory configuration and returns a clear bilingual failure notice.
    /// </summary>
    /// <typeparam name="T">Configuration type.</typeparam>
    /// <param name="settingKey">The live-reloadable setting key.</param>
    /// <param name="newValue">The newly saved candidate value.</param>
    /// <param name="applyHook">Optional live-apply callback returning <c>true</c> on success.</param>
    /// <returns>The <see cref="LiveApplyResult"/>.</returns>
    public static LiveApplyResult TryApplyLive<T>(string settingKey, T newValue, Func<T, bool>? applyHook)
    {
        if (Classify(settingKey) != HostSettingApplicability.Live)
        {
            return new(
                false,
                true,
                $"'{settingKey}' requires a server restart; current running value remains active.",
                $"'{settingKey}' cần khởi động lại server; giá trị đang chạy vẫn được giữ nguyên.");
        }

        if (applyHook is null)
        {
            return new(
                false,
                true,
                $"'{settingKey}' was saved, but no live-apply hook is registered; previous setting stays active.",
                $"'{settingKey}' đã lưu nhưng chưa có bộ áp dụng nóng; cấu hình cũ vẫn đang chạy.");
        }

        try
        {
            if (applyHook(newValue))
            {
                return new(true, false, $"'{settingKey}' applied live.", $"'{settingKey}' đã được áp dụng ngay.");
            }
        }
#pragma warning disable CA1031 // Live-apply failure must keep the previous valid in-memory config running.
        catch
#pragma warning restore CA1031
        {
        }

        return new(
            false,
            true,
            $"'{settingKey}' was saved, but live apply failed; previous valid configuration remains active.",
            $"'{settingKey}' đã lưu nhưng áp dụng nóng thất bại; cấu hình hợp lệ cũ vẫn đang chạy.");
    }

    /// <summary>Executes a planned update/restart notice, optionally saving all players and recording an activity-log entry.</summary>
    /// <param name="request">The restart request.</param>
    /// <param name="operatorName">The operator account name.</param>
    /// <param name="saveAllPlayersAsync">Callback saving all online players.</param>
    /// <param name="broadcastAsync">Callback broadcasting bilingual EN/VI notice.</param>
    /// <param name="disconnectAllAsync">Callback disconnecting players cleanly after save.</param>
    /// <param name="activityLog">Optional activity log service recording an <see cref="ActivityEventKind.AdminNotice"/> entry.</param>
    /// <returns>The <see cref="PlannedRestartResult"/>.</returns>
    public static ValueTask<PlannedRestartResult> ExecutePlannedRestartAsync(
        PlannedRestartRequest request,
        string operatorName,
        Func<ValueTask> saveAllPlayersAsync,
        Func<string, string, ValueTask> broadcastAsync,
        Func<ValueTask> disconnectAllAsync,
        ActivityLogService? activityLog = null)
        => ExecutePlannedRestartSafeAsync(
            request,
            operatorName,
            async () =>
            {
                await saveAllPlayersAsync().ConfigureAwait(false);
                return [];
            },
            broadcastAsync,
            disconnectAllAsync,
            null,
            null,
            activityLog);

    /// <summary>
    /// Executes a planned update/restart notice with per-player save failure reporting:
    /// if saving any player fails, the restart waits without disconnecting players and returns the failed player names.
    /// </summary>
    /// <param name="request">The restart request.</param>
    /// <param name="operatorName">The operator account name.</param>
    /// <param name="savePlayersReturningFailuresAsync">Saves every connected player and returns names of any player whose save failed.</param>
    /// <param name="broadcastAsync">Callback broadcasting bilingual EN/VI notice.</param>
    /// <param name="disconnectAllAsync">Callback disconnecting players cleanly after all saves succeed.</param>
    /// <param name="requestRestartAsync">Optional callback stopping/restarting the realm after disconnect.</param>
    /// <param name="onRestartCompleted">Optional callback clearing the restart notice baseline once restart is triggered.</param>
    /// <param name="activityLog">Optional activity log service recording an <see cref="ActivityEventKind.AdminNotice"/> entry.</param>
    /// <returns>The <see cref="PlannedRestartResult"/>.</returns>
    public static async ValueTask<PlannedRestartResult> ExecutePlannedRestartSafeAsync(
        PlannedRestartRequest request,
        string operatorName,
        Func<ValueTask<IReadOnlyList<string>>> savePlayersReturningFailuresAsync,
        Func<string, string, ValueTask> broadcastAsync,
        Func<ValueTask> disconnectAllAsync,
        Func<ValueTask>? requestRestartAsync = null,
        Action? onRestartCompleted = null,
        ActivityLogService? activityLog = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(savePlayersReturningFailuresAsync);
        ArgumentNullException.ThrowIfNull(broadcastAsync);
        ArgumentNullException.ThrowIfNull(disconnectAllAsync);

        var sentNotice = false;
        var immediate = false;
        var en = string.Empty;
        var vi = string.Empty;

        if (request.MinutesUntilRestart is { } rawMinutes)
        {
            var minutes = Math.Max(0, rawMinutes);
            immediate = minutes == 0;
            sentNotice = true;
            if (immediate)
            {
                en = "Server is restarting now. Your progress is being saved.";
                vi = "Server đang khởi động lại ngay bây giờ. Dữ liệu đang được lưu.";
            }
            else
            {
                en = $"Server will restart for maintenance in {minutes} minute(s).";
                vi = $"Server sẽ khởi động lại bảo trì sau {minutes} phút.";
            }

            await broadcastAsync(en, vi).ConfigureAwait(false);
        }

        IReadOnlyList<string> failedPlayers = [];
        if (request.SaveAllPlayers)
        {
            failedPlayers = await savePlayersReturningFailuresAsync().ConfigureAwait(false);
        }

        if (failedPlayers.Count > 0)
        {
            var who = string.Join(", ", failedPlayers);
            activityLog?.Enqueue(new ActivityLogEntry
            {
                Kind = ActivityEventKind.AdminNotice,
                Account = operatorName ?? string.Empty,
                ItemSummary = "PlannedRestartHeld",
                Details = $"FailedPlayers={who};Reason={request.Reason ?? string.Empty}",
            });

            return new PlannedRestartResult(
                sentNotice,
                immediate,
                false,
                en,
                vi,
                AbortedForSaveFailure: true,
                FailedPlayers: failedPlayers,
                RestartRequested: false,
                BannerCleared: false);
        }

        activityLog?.Enqueue(new ActivityLogEntry
        {
            Kind = ActivityEventKind.AdminNotice,
            Account = operatorName ?? string.Empty,
            ItemSummary = "PlannedRestart",
            Details = $"Minutes={request.MinutesUntilRestart?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none"};SaveAll={request.SaveAllPlayers};Reason={request.Reason ?? string.Empty}",
        });

        await disconnectAllAsync().ConfigureAwait(false);

        var restartRequested = false;
        if (requestRestartAsync is not null)
        {
            await requestRestartAsync().ConfigureAwait(false);
            restartRequested = true;
        }

        var bannerCleared = false;
        if (onRestartCompleted is not null)
        {
            onRestartCompleted();
            bannerCleared = true;
        }

        return new PlannedRestartResult(
            sentNotice,
            immediate,
            request.SaveAllPlayers,
            en,
            vi,
            AbortedForSaveFailure: false,
            FailedPlayers: [],
            RestartRequested: restartRequested,
            BannerCleared: bannerCleared);
    }

    /// <summary>Recaptures the startup baseline after a completed restart so the restart notice clears.</summary>
    /// <param name="newStartupSettings">Fresh startup-only settings after restart.</param>
    public void ResetBaseline(IReadOnlyDictionary<string, string?> newStartupSettings)
    {
        ArgumentNullException.ThrowIfNull(newStartupSettings);
        lock (this._gate)
        {
            this._baseline.Clear();
            this._baselineCaptured = false;
        }

        this.CaptureBaseline(newStartupSettings);
    }

    /// <summary>Captures the startup-only baseline snapshot once at server startup.</summary>
    /// <param name="startupSettings">Key/value snapshot of startup settings.</param>
    public void CaptureBaseline(IReadOnlyDictionary<string, string?> startupSettings)
    {
        ArgumentNullException.ThrowIfNull(startupSettings);
        lock (this._gate)
        {
            if (this._baselineCaptured)
            {
                return;
            }

            this._baselineCaptured = true;
            foreach (var (key, value) in startupSettings)
            {
                if (Classify(key) == HostSettingApplicability.StartupOnly)
                {
                    this._baseline[key] = value ?? string.Empty;
                }
            }
        }
    }

    /// <summary>
    /// Compares <paramref name="currentSavedSettings"/> against the startup baseline and returns
    /// one deduplicated yellow banner only while at least one startup-only field differs.
    /// </summary>
    /// <param name="currentSavedSettings">Current saved host settings.</param>
    /// <param name="databasePasswordChanged">True when a new database password was saved since startup.</param>
    /// <returns>The deduplicated <see cref="RestartBannerState"/>.</returns>
    public RestartBannerState EvaluateBanner(IReadOnlyDictionary<string, string?> currentSavedSettings, bool databasePasswordChanged = false)
    {
        ArgumentNullException.ThrowIfNull(currentSavedSettings);
        var domains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        lock (this._gate)
        {
            if (databasePasswordChanged)
            {
                domains.Add("database");
            }

            foreach (var (key, baselineValue) in this._baseline)
            {
                var currentValue = currentSavedSettings.TryGetValue(key, out var raw) ? raw ?? string.Empty : string.Empty;
                if (!string.Equals(baselineValue, currentValue, StringComparison.Ordinal))
                {
                    domains.Add(Classification.TryGetValue(key, out var meta) ? meta.Domain : key);
                }
            }

            foreach (var (key, raw) in currentSavedSettings)
            {
                if (this._baseline.ContainsKey(key) || Classify(key) != HostSettingApplicability.StartupOnly)
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(raw))
                {
                    domains.Add(Classification.TryGetValue(key, out var meta) ? meta.Domain : key);
                }
            }
        }

        if (domains.Count == 0)
        {
            return new RestartBannerState(false, "none", [], string.Empty, string.Empty);
        }

        var ordered = domains.Order(StringComparer.OrdinalIgnoreCase).ToList();
        var joined = string.Join(", ", ordered);
        return new RestartBannerState(
            true,
            "warning",
            ordered,
            $"Server restart required to apply changes ({joined}).",
            $"Cần khởi động lại server để áp dụng thay đổi ({joined}).");
    }
}
