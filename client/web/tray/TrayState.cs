// <copyright file="TrayState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tray;

using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

/// <summary>Live status of the local HNMO host stack.</summary>
public enum TrayStatus
{
    Starting,
    Ready,
    Stopping,
    Stopped,
    Error,
}

/// <summary>Actions offered by the Windows tray menu and control window (R2: no separate control-page item).</summary>
public enum TrayAction
{
    ControlWindow,
    OpenGame,
    OpenAdminPanel,
    ShowLog,
    CreateShortcuts,
    Restart,
    Stop,
    OpenSharedHostAdmin,
    OpenSeasonsSettings,
}

/// <summary>Pure helper logic for the Windows tray app (ports, URLs, single-instance naming, EN/VI text).</summary>
public static class TrayState
{
    public const int DefaultWebPort = 8080;
    public const int DefaultAdminPort = 8095;

    public static IReadOnlyList<TrayAction> ContextMenuActions { get; } =
    [
        TrayAction.ControlWindow,
        TrayAction.OpenGame,
        TrayAction.OpenAdminPanel,
        TrayAction.ShowLog,
        TrayAction.Restart,
        TrayAction.Stop,
    ];

    public static IReadOnlyList<TrayAction> ControlWindowActions { get; } =
    [
        TrayAction.OpenGame,
        TrayAction.OpenAdminPanel,
        TrayAction.ShowLog,
        TrayAction.CreateShortcuts,
        TrayAction.Restart,
        TrayAction.Stop,
    ];

    public static IReadOnlyList<TrayAction> ZeroSeasonSharedHostContextMenuActions { get; } =
    [
        TrayAction.ControlWindow,
        TrayAction.OpenSharedHostAdmin,
        TrayAction.OpenSeasonsSettings,
        TrayAction.ShowLog,
        TrayAction.Restart,
        TrayAction.Stop,
    ];

    public static IReadOnlyList<TrayAction> ZeroSeasonSharedHostControlWindowActions { get; } =
    [
        TrayAction.OpenSharedHostAdmin,
        TrayAction.OpenSeasonsSettings,
        TrayAction.ShowLog,
        TrayAction.CreateShortcuts,
        TrayAction.Restart,
        TrayAction.Stop,
    ];

    public static IReadOnlyList<TrayAction> ContextMenuActionsFor(bool isZeroSeasonSharedHost) =>
        isZeroSeasonSharedHost ? ZeroSeasonSharedHostContextMenuActions : ContextMenuActions;

    public static IReadOnlyList<TrayAction> ControlWindowActionsFor(bool isZeroSeasonSharedHost) =>
        isZeroSeasonSharedHost ? ZeroSeasonSharedHostControlWindowActions : ControlWindowActions;

    public static string ActionLabel(TrayAction action, CultureInfo? culture = null) =>
        ActionLabel(action, IsVietnamese(culture) ? "vi" : "en");

    /// <summary>Suffix added to Admin panel / Web game actions while HNMO is not ready.</summary>
    public static string NotReadySuffix(TrayStatus status, string? language) => status switch
    {
        TrayStatus.Ready => string.Empty,
        TrayStatus.Starting => L(" (starting…)", " (đang khởi động…)", language),
        TrayStatus.Stopping => L(" (stopping…)", " (đang tắt…)", language),
        TrayStatus.Error => L(" (error)", " (lỗi)", language),
        _ => L(" (stopped)", " (đã tắt)", language),
    };

    public static string ActionLabel(TrayAction action, string? language) => action switch
    {
        TrayAction.ControlWindow => L("Control window", "Cửa sổ điều khiển", language),
        TrayAction.OpenGame => L("Open the game", "Mở game", language),
        TrayAction.OpenAdminPanel => L("Open the admin panel", "Mở admin panel", language),
        TrayAction.ShowLog => L("Show the log", "Xem nhật ký", language),
        TrayAction.CreateShortcuts => L("Create Desktop & Start Menu shortcuts", "Tạo lối tắt Desktop & Start Menu", language),
        TrayAction.Restart => L("Restart HNMO", "Khởi động lại HNMO", language),
        TrayAction.Stop => L("Stop HNMO", "Tắt HNMO", language),
        TrayAction.OpenSharedHostAdmin => L("Open Shared Host Admin Panel", "Mở trang quản trị Shared Host", language),
        TrayAction.OpenSeasonsSettings => L("Configure seasons (Admin Panel)", "Cấu hình các Season (Admin Panel)", language),
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
    };

    public static string ActionLabel(TrayAction action, bool isZeroSeasonSharedHost, CultureInfo? culture = null) =>
        ActionLabel(action, isZeroSeasonSharedHost, IsVietnamese(culture) ? "vi" : "en");

    public static string ActionLabel(TrayAction action, bool isZeroSeasonSharedHost, string? language)
    {
        if (!isZeroSeasonSharedHost)
        {
            return ActionLabel(action, language);
        }

        return action switch
        {
            TrayAction.OpenGame => L("Open web portal", "Mở cổng web", language),
            TrayAction.OpenAdminPanel or TrayAction.OpenSharedHostAdmin => L("Open Shared Host Admin Panel", "Mở trang quản trị Shared Host", language),
            TrayAction.OpenSeasonsSettings => L("Configure seasons (Admin Panel)", "Cấu hình các Season (Admin Panel)", language),
            TrayAction.Restart => L("Restart Shared Host", "Khởi động lại Shared Host", language),
            TrayAction.Stop => L("Stop Shared Host", "Tắt Shared Host", language),
            _ => ActionLabel(action, language),
        };
    }

    public static bool IsVietnamese(CultureInfo? culture = null) =>
        (culture ?? CultureInfo.CurrentUICulture).TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    public static string L(string en, string vi, CultureInfo? culture = null) =>
        IsVietnamese(culture) ? vi : en;

    public static string L(string en, string vi, string? language) =>
        string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    public static string DeveloperCreditText(string? language) =>
        L("Powered by HNMO, developed by HenryN", "Vận hành bởi HNMO, phát triển bởi HenryN", language);

    public static string DeveloperCreditText(CultureInfo culture) =>
        L("Powered by HNMO, developed by HenryN", "Vận hành bởi HNMO, phát triển bởi HenryN", culture);
    public static string FormatOrDash(object? value) =>
        value is null || string.IsNullOrWhiteSpace(value.ToString()) ? "—" : value.ToString()!;

    /// <summary>The server's time zone after its time. Some systems name it "(UTC+10:00) Sydney", which needs no second pair of brackets.</summary>
    /// <param name="timeZone">The name HNMO answered.</param>
    /// <returns>The name in brackets.</returns>
    public static string TimeZoneText(string? timeZone) =>
        timeZone?.TrimStart().StartsWith('(') == true ? timeZone.Trim() : $"({FormatOrDash(timeZone)})";

    /// <summary>The result of a backup made by hand. One without the players' data is no success, whatever else it holds.</summary>
    /// <param name="fileName">The file.</param>
    /// <param name="hasPlayerData">Whether it holds the players' data.</param>
    /// <param name="language">The language of the window.</param>
    /// <returns>Whether it counts as a success, and the text.</returns>
    public static (bool Ok, string Text) BackupResult(string? fileName, bool hasPlayerData, string language) => hasPlayerData
        ? (true, L($"Backup created ({fileName}) with the players' data.", $"Đã tạo bản sao lưu ({fileName}) kèm dữ liệu người chơi.", language))
        : (false, L($"The players' data was not saved: {fileName} holds the settings only. launcher.log says why.", $"Dữ liệu người chơi chưa được lưu: {fileName} chỉ có cài đặt. Xem lý do trong launcher.log.", language));

    /// <summary>Says why a season doesn't run. Nothing for a season which was simply stopped or restarts: its state says so already.</summary>
    /// <param name="reason">The reason key of the launcher.</param>
    /// <param name="language">The language of the window.</param>
    /// <returns>The text, or <c>null</c>.</returns>
    public static string? DownReasonText(string? reason, string language) => reason?.Trim().ToLowerInvariant() switch
    {
        null or "" or "stopped" or "restarting" => null,
        "grandfather-probe-failed" => L("The database for this season could not be checked. Restart HNMO to check again.", "Không thể kiểm tra cơ sở dữ liệu của season này. Hãy khởi động lại HNMO để kiểm tra lại.", language),
        "hub-link-required" => L("Only 1 season can run without an HNMO Hub account link. Link your free HNMO Hub account to unlock all 4 seasons.", "Chưa liên kết tài khoản HNMO Hub chỉ chạy được tối đa 1 season. Hãy liên kết tài khoản HNMO Hub miễn phí để mở khóa cả 4 season.", language),
        "several-seasons-disabled" or "severalseasonsdisabled" => L(
            "Running several seasons at once is turned off for this host by the HNMO Hub.",
            "Tính năng chạy nhiều season cùng lúc đang bị HNMO Hub tắt cho server này.",
            language),
        "port-in-use" => L("Another program uses a port of this season. Close it, then start the season again.", "Một chương trình khác đang dùng cổng của season này. Hãy tắt chương trình đó rồi bật lại season.", language),
        "missing-data" => L("The game files of this season are missing in the Data folder.", "Thiếu tệp game của season này trong thư mục Data.", language),
        "missing-binary" => L("The game server program is missing. Install HNMO again; your save folder stays.", "Thiếu chương trình server game. Hãy cài lại HNMO; thư mục save vẫn được giữ.", language),
        "arena-requires-running-realms" => L("Arena runs only while one other season runs: Season 6.3, Season 9 or Classic.", "Đấu trường (Arena) chỉ chạy khi có thêm một season khác đang chạy: Season 6.3, Season 9 hoặc Classic.", language),
        "seasonswitchedoffbyhub" => L("HNMO turned this season off for now. The admin panel says why.", "HNMO đã tắt season này trong lúc này. Xem lý do trong trang quản trị.", language),
        "arenadependencyturnedoff" => L("Arena can't run because HNMO turned off the seasons that Arena needs.", "Đấu trường (Arena) không chạy được vì HNMO đã tắt các season mà Arena cần.", language),
        "pending-restore" => L("A restore stopped halfway. Finish or undo it first.", "Lần khôi phục trước bị dừng giữa chừng. Hãy hoàn tất hoặc hủy trước.", language),
        "stop-failed" => L("The season did not stop properly. See the log.", "Season chưa dừng đúng cách. Hãy xem nhật ký.", language),
        "failed" => L("The season ended by itself. See the log.", "Season tự dừng. Hãy xem nhật ký.", language),
        _ => L("The season doesn't run. The log says why.", "Season này không chạy. Xem lý do trong nhật ký.", language),
    };

    public static string FormatDuration(int? seconds)
    {
        if (seconds is null or < 0)
        {
            return "—";
        }

        var ts = TimeSpan.FromSeconds(seconds.Value);
        if (ts.TotalHours >= 1)
        {
            return $"{(int)ts.TotalHours}h {ts.Minutes:D2}m";
        }

        if (ts.TotalMinutes >= 1)
        {
            return $"{ts.Minutes}m {ts.Seconds:D2}s";
        }

        return $"{ts.Seconds}s";
    }

    public static string TruncateNotice(string? message, int maxLength = 160)
    {
        var trimmed = (message ?? string.Empty).Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    public const int DefaultConnectServerPort = 44406;
    public const int DefaultDatabasePort = 55432;
    public const int SplitSeasonSixAdminPortOffset = 4;
    public const string SharedHostRealmId = "shared";

    public sealed record TrayHostTopology(
        int WebPort,
        int AdminPort,
        int BaseAdminPort,
        int ConnectServerPort,
        int BaseConnectServerPort,
        int DatabasePort,
        bool StandaloneSharedHostMode,
        bool SplitSeasonSixDatabase,
        IReadOnlyList<string> EnabledPlayableSeasons,
        IReadOnlyDictionary<string, int> RealmAdminPorts,
        IReadOnlyDictionary<string, int> RealmGamePortOffsets)
    {
        public bool IsZeroSeasonSharedHost => this.StandaloneSharedHostMode && this.EnabledPlayableSeasons.Count == 0;

        public string SharedHostAdminUrl() => AdminUrl(this.AdminPort);

        public string SharedHostSeasonsUrl() => TrayState.SharedHostSeasonsUrl(this.AdminPort);

        public string? RealmAdminUrl(string season) =>
            this.RealmAdminPorts.TryGetValue(season, out var port) ? AdminUrl(port) : null;
    }

    public static TrayHostTopology ReadHostTopology(string rootDir, bool? standaloneSharedHostOverride = null)
    {
        var webPort = DefaultWebPort;
        var baseAdminPort = DefaultAdminPort;
        var baseConnectPort = DefaultConnectServerPort;
        var databasePort = DefaultDatabasePort;
        var portOffset = ResolveEnvPortOffset();
        var sharedMode = standaloneSharedHostOverride
            ?? string.Equals(Environment.GetEnvironmentVariable("HNMO_HOST_MODE")?.Trim(), "shared", StringComparison.OrdinalIgnoreCase);
        var s6On = true;
        var s9On = false;
        var arenaOn = false;
        var classicOn = false;

        var settingsFile = Path.Combine(rootDir, "save", "hnmo-settings.json");
        if (File.Exists(settingsFile))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(settingsFile));
                var root = doc.RootElement;
                if (root.TryGetProperty("WebPort", out var wp) && wp.TryGetInt32(out var w) && w is >= 1 and <= 65535)
                {
                    webPort = w;
                }

                if (root.TryGetProperty("WebUrls", out var wu) && wu.ValueKind == JsonValueKind.String)
                {
                    var firstUrl = wu.GetString()?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
                    if (firstUrl is not null
                        && Uri.TryCreate(firstUrl.Replace("://*:", "://localhost:").Replace("://0.0.0.0:", "://localhost:"), UriKind.Absolute, out var webUri)
                        && webUri.Port is >= 1 and <= 65535)
                    {
                        webPort = webUri.Port;
                    }
                }

                if (root.TryGetProperty("AdminPort", out var ap) && ap.TryGetInt32(out var a) && a is >= 1 and <= 65535)
                {
                    baseAdminPort = a;
                }

                if (root.TryGetProperty("ConnectServerPort", out var cp) && cp.TryGetInt32(out var c) && c is >= 1 and <= 65535)
                {
                    baseConnectPort = c;
                }

                if (root.TryGetProperty("DatabasePort", out var dp) && dp.TryGetInt32(out var d) && d is >= 1 and <= 65535)
                {
                    databasePort = d;
                }

                if (portOffset == 0 && root.TryGetProperty("PortOffset", out var po) && po.TryGetInt32(out var off) && off > 0)
                {
                    portOffset = off;
                }

                if (standaloneSharedHostOverride is null
                    && root.TryGetProperty("StandaloneSharedHostMode", out var shm)
                    && shm.ValueKind == JsonValueKind.True)
                {
                    sharedMode = true;
                }

                s6On = !root.TryGetProperty("SeasonSixEnabled", out var s6El) || s6El.ValueKind != JsonValueKind.False;
                s9On = root.TryGetProperty("SeasonNineEnabled", out var s9El) && s9El.ValueKind == JsonValueKind.True;
                classicOn = root.TryGetProperty("ClassicEnabled", out var clEl) && clEl.ValueKind == JsonValueKind.True;
                arenaOn = root.TryGetProperty("ArenaEnabled", out var arEl) && arEl.ValueKind == JsonValueKind.True && (s6On || s9On || classicOn); // as HnmoSeasonInstance.HasArenaDependencies
            }
            catch
            {
                // Keep defaults if settings file is partially written or unreadable.
                webPort = DefaultWebPort;
                baseAdminPort = DefaultAdminPort;
                baseConnectPort = DefaultConnectServerPort;
                databasePort = DefaultDatabasePort;
                s6On = true;
                s9On = false;
                arenaOn = false;
                classicOn = false;
            }
        }

        webPort = ApplyPortOffset(webPort, portOffset);
        baseAdminPort = ApplyPortOffset(baseAdminPort, portOffset);
        baseConnectPort = ApplyPortOffset(baseConnectPort, portOffset);
        databasePort = ApplyPortOffset(databasePort, portOffset);

        var enabled = new List<string>(4);
        var realmAdminPorts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var realmGamePortOffsets = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        if (s6On)
        {
            enabled.Add("s6");
            var s6Admin = sharedMode && baseAdminPort + SplitSeasonSixAdminPortOffset <= 65535
                ? baseAdminPort + SplitSeasonSixAdminPortOffset
                : baseAdminPort;
            realmAdminPorts["s6"] = s6Admin;
            realmGamePortOffsets["s6"] = 0;
        }

        if (s9On)
        {
            enabled.Add("s9");
            realmAdminPorts["s9"] = baseAdminPort + 1 <= 65535 ? baseAdminPort + 1 : baseAdminPort;
            realmGamePortOffsets["s9"] = 100;
        }

        if (arenaOn)
        {
            enabled.Add("arena");
            realmAdminPorts["arena"] = baseAdminPort + 2 <= 65535 ? baseAdminPort + 2 : baseAdminPort;
            realmGamePortOffsets["arena"] = 200;
        }

        if (classicOn)
        {
            enabled.Add("classic");
            realmAdminPorts["classic"] = baseAdminPort + 3 <= 65535 ? baseAdminPort + 3 : baseAdminPort;
            realmGamePortOffsets["classic"] = 300;
        }

        var effectiveAdmin = baseAdminPort;
        var effectiveConnect = baseConnectPort;
        if (!sharedMode)
        {
            if (!s6On && s9On && baseAdminPort + 1 <= 65535)
            {
                effectiveAdmin = baseAdminPort + 1;
                effectiveConnect = baseConnectPort + 100 <= 65535 ? baseConnectPort + 100 : baseConnectPort;
            }
            else if (!s6On && !s9On && classicOn && baseAdminPort + 3 <= 65535)
            {
                effectiveAdmin = baseAdminPort + 3;
                effectiveConnect = baseConnectPort + 300 <= 65535 ? baseConnectPort + 300 : baseConnectPort;
            }

            // The launcher knows which season runs ("s9 8096"); a season can be on and stay off.
            if (ReadPrimarySeason(rootDir) is var (season, livePort))
            {
                effectiveAdmin = livePort;
                var offset = season switch { "s9" => 100, "classic" => 300, _ => 0 };
                effectiveConnect = baseConnectPort + offset <= 65535 ? baseConnectPort + offset : baseConnectPort;
            }
        }

        var splitS6 = sharedMode || string.Equals(Environment.GetEnvironmentVariable("HNMO_SPLIT_S6_DB")?.Trim(), "1", StringComparison.OrdinalIgnoreCase);
        return new TrayHostTopology(
            webPort,
            effectiveAdmin,
            baseAdminPort,
            effectiveConnect,
            baseConnectPort,
            databasePort,
            sharedMode,
            splitS6,
            enabled,
            realmAdminPorts,
            realmGamePortOffsets);
    }

    private static int ResolveEnvPortOffset()
        => int.TryParse(Environment.GetEnvironmentVariable("HNMO_PORT_OFFSET"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var offset) && offset > 0
            ? offset
            : 0;

    private static int ApplyPortOffset(int port, int offset)
        => offset > 0 && port > 0 && port + offset <= 65535 ? port + offset : port;

    private static (string Season, int AdminPort)? ReadPrimarySeason(string rootDir)
    {
        try
        {
            var file = Path.Combine(rootDir, "save", "primary-season");
            return File.Exists(file)
                && File.ReadAllText(file).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is [var season, var port]
                && int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out var live) && live is >= 1 and <= 65535
                ? (season, live)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static (int WebPort, int AdminPort) ReadPorts(string rootDir)
    {
        var topology = ReadHostTopology(rootDir);
        return (topology.WebPort, topology.AdminPort);
    }

    public static string? ReadHostToken(string rootDir)
    {
        var tokenFile = Path.Combine(rootDir, "save", "host-setup.token");
        if (!File.Exists(tokenFile))
        {
            return null;
        }

        try
        {
            var token = File.ReadAllText(tokenFile).Trim();
            return token.Length > 0 ? token : null;
        }
        catch
        {
            return null;
        }
    }

    public static string GameUrl(int webPort) => $"http://localhost:{webPort}/";

    /// <summary>
    /// Direct AdminPanel URL for host sign-up (Google-first by default, or <c>?offline=1</c> for the local offline fallback),
    /// carrying the host setup key in the fragment (<c>#host=...</c>) when present so AdminPanel can claim the host cookie.
    /// Opened only when the host explicitly clicks Sign up / Đăng ký or the offline host link.
    /// </summary>
    public static string CreateHostAccountAdminUrl(int adminPort, bool offline = false, string? language = null, string? hostToken = null)
    {
        var baseUrl = $"http://127.0.0.1:{adminPort}/create-host-account";
        var query = new List<string>(2);
        if (offline)
        {
            query.Add("offline=1");
        }

        if (string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase))
        {
            query.Add("lang=vi");
        }
        else if (string.Equals(language, "en", StringComparison.OrdinalIgnoreCase))
        {
            query.Add("lang=en");
        }

        var url = query.Count == 0 ? baseUrl : $"{baseUrl}?{string.Join("&", query)}";
        return string.IsNullOrWhiteSpace(hostToken) ? url : $"{url}#host={hostToken.Trim()}";
    }

    public static string FirstStartNoticeText(string? language) =>
        L(
            "First start creates the save game database and takes a few minutes (later starts take about a minute).",
            "Lần khởi động đầu tạo cơ sở dữ liệu game và mất vài phút (các lần sau mất khoảng 1 phút).",
            language);

    public static string StartupPhaseText(string? phase, string? fallbackText, string? language) => phase switch
    {
        "preparing" => L("Preparing HNMO...", "Đang chuẩn bị HNMO...", language),
        "creatingDatabase" => L("Creating the save game database...", "Đang tạo cơ sở dữ liệu game...", language),
        "startingDatabase" => L("Starting the save game database...", "Đang khởi động cơ sở dữ liệu game...", language),
        "startingServer" => L("Starting the game server...", "Đang khởi động server game...", language),
        "movingData" => L("Moving the Season 6.3 data into its own database. The games open when it's done...", "Đang chuyển dữ liệu Season 6.3 sang cơ sở dữ liệu riêng. Xong thì các game sẽ mở...", language),
        "waitingPorts" => L("Checking that the web game can connect...", "Đang kiểm tra kết nối game web...", language),
        "ready" => L("HNMO is ready", "HNMO đã sẵn sàng", language),
        "failed" => L("HNMO could not start", "HNMO không khởi động được", language),
        _ => string.IsNullOrWhiteSpace(fallbackText) ? L("Starting HNMO...", "Đang khởi động HNMO...", language) : fallbackText!,
    };

    /// <summary>Formats the startup progress step text, hiding the percentage until a real positive value arrives.</summary>
    public static string StartupStepLabel(int percent, string? phase, string? fallbackText, int elapsedSeconds, string? language)
    {
        var phaseLabel = StartupPhaseText(phase, fallbackText, language);
        var elapsed = FormatDuration(elapsedSeconds);
        return percent > 0
            ? $"{Math.Clamp(percent, 1, 99)}%  ·  {phaseLabel} ({elapsed})"
            : $"{phaseLabel} ({elapsed})";
    }

    public static string AdminUrl(int adminPort) => $"http://127.0.0.1:{adminPort}/";

    public static string SharedHostAdminUrl(int adminPort) => AdminUrl(adminPort);

    public static string SharedHostSeasonsUrl(int adminPort) => $"http://127.0.0.1:{adminPort}/seasons";

    public static string LogUrl(int adminPort) => $"http://127.0.0.1:{adminPort}/server-log";

    /// <summary>The launcher's exit code when it stops because it couldn't go back from an update by itself (UpdateApplier.RollBackStoppedExitCode).</summary>
    public const int UpdateRollBackStoppedExitCode = 75;

    /// <summary>The launcher's exit code when it can't read the host's settings file (HostSettingsStore.UnreadableSettingsExitCode).</summary>
    public const int SettingsUnreadableExitCode = 77;

    /// <summary>The question the tray asks when HNMO stopped by itself, and the log it offers to open.</summary>
    /// <param name="exitCode">The launcher's exit code.</param>
    /// <param name="culture">The language (the current one by default).</param>
    /// <returns>The text and the log file's name in save/logs.</returns>
    public static (string Text, string LogFile) StoppedMessage(int exitCode, CultureInfo? culture = null) => exitCode == SettingsUnreadableExitCode
        ? (L("HNMO can't read its settings file hnmo-settings.json in the save folder, so it doesn't start. The file was not changed. Open the log to see what to do?", "HNMO không đọc được tệp cài đặt hnmo-settings.json trong thư mục save nên không khởi động. Tệp không bị thay đổi. Mở nhật ký để xem cách xử lý?", culture), "launcher.log")
        : exitCode == UpdateRollBackStoppedExitCode
        ? (L("HNMO couldn't go back from an update by itself, so it doesn't start. Open the update log to see what to do?", "HNMO không tự quay lại được phiên bản trước bản cập nhật nên không khởi động. Mở nhật ký cập nhật để xem cách xử lý?", culture), "update.log")
        : (L($"HNMO stopped by itself (code {exitCode}). Open the log to see why?", $"HNMO tự dừng (mã {exitCode}). Mở nhật ký để xem lý do?", culture), "launcher.log");

    /// <summary>The launcher's file with the reason of an error which ended it (StartFailure.FileName).</summary>
    public const string StartErrorFileName = "start-error.json";

    /// <summary>
    /// The reason HNMO left behind when it ended through an error, from the save folder or, when that couldn't be written,
    /// from the user's folder for temporary files.
    /// </summary>
    /// <param name="rootDir">The HNMO folder.</param>
    /// <param name="startedUtc">When HNMO was started: an older reason belongs to another start.</param>
    /// <param name="culture">The language (the current one by default).</param>
    /// <returns>The reason, or <c>null</c>.</returns>
    public static string? ReadStartError(string rootDir, DateTimeOffset startedUtc, CultureInfo? culture = null)
    {
        foreach (var path in new[] { Path.Combine(rootDir, "save", StartErrorFileName), StartErrorFallbackPath(rootDir) })
        {
            try
            {
                if (!File.Exists(path))
                {
                    continue;
                }

                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                var root = doc.RootElement;
                if (root.TryGetProperty("utc", out var utc) && utc.TryGetDateTimeOffset(out var at) && at >= startedUtc.AddSeconds(-2)
                    && root.TryGetProperty("en", out var en) && en.GetString() is { Length: > 0 } english
                    && root.TryGetProperty("vi", out var vi) && vi.GetString() is { Length: > 0 } vietnamese)
                {
                    return L(english, vietnamese, culture);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
            {
                // No readable reason here: the next place, or the code alone.
            }
        }

        return ReadPostgresFailureFromLogs(rootDir, startedUtc, culture);
    }

    internal static string? ReadPostgresFailureFromLogs(string rootDir, DateTimeOffset startedUtc, CultureInfo? culture = null)
    {
        var logsDir = Path.Combine(rootDir, "save", "logs");
        var candidates = new[]
        {
            Path.Combine(logsDir, "postgres.log"),
            Path.Combine(logsDir, "database.log"),
            Path.Combine(logsDir, "launcher.log"),
        };

        var lines = new List<string>();
        foreach (var path in candidates)
        {
            try
            {
                if (!File.Exists(path))
                {
                    continue;
                }

                var info = new FileInfo(path);
                if (info.LastWriteTimeUtc < startedUtc.UtcDateTime.AddSeconds(-2))
                {
                    continue;
                }

                lines.AddRange(File.ReadLines(path).TakeLast(80));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Ignore unreadable log files.
            }
        }

        if (lines.Count == 0)
        {
            return null;
        }

        var databasePort = ReadHostTopology(rootDir).DatabasePort;
        var joined = string.Join("\n", lines);
        if (joined.Contains("cannot be run as root", StringComparison.OrdinalIgnoreCase)
            || joined.Contains("administrative permissions", StringComparison.OrdinalIgnoreCase)
            || joined.Contains("Windows Administrator or SYSTEM", StringComparison.OrdinalIgnoreCase))
        {
            return L(
                "PostgreSQL refused to start because HNMO is running as Windows Administrator or SYSTEM. Close HNMO and open it normally as a standard Windows user (without 'Run as administrator').",
                "PostgreSQL từ chối khởi động vì HNMO đang chạy với quyền Administrator hoặc SYSTEM của Windows. Hãy đóng HNMO và mở lại bằng tài khoản Windows thông thường (không chọn 'Run as administrator').",
                culture);
        }

        if (joined.Contains("postmaster.pid", StringComparison.OrdinalIgnoreCase)
            && (joined.Contains("already exists", StringComparison.OrdinalIgnoreCase)
                || joined.Contains("another postmaster", StringComparison.OrdinalIgnoreCase)))
        {
            return L(
                "The database could not start because a leftover lock file (postmaster.pid) was found in save/database. Restart the computer, then start HNMO again.",
                "Cơ sở dữ liệu không thể khởi động vì vẫn còn tệp khóa (postmaster.pid) trong save/database. Hãy khởi động lại máy tính, rồi mở lại HNMO.",
                culture);
        }

        if (lines.Any(line =>
            line.Contains("could not bind IPv4 address", StringComparison.OrdinalIgnoreCase)
            || (line.Contains($"127.0.0.1:{databasePort}", StringComparison.OrdinalIgnoreCase)
                && (line.Contains("FATAL:", StringComparison.OrdinalIgnoreCase)
                    || line.Contains("could not bind", StringComparison.OrdinalIgnoreCase)
                    || line.Contains("SocketException", StringComparison.OrdinalIgnoreCase)
                    || line.Contains("refused", StringComparison.OrdinalIgnoreCase)
                    || line.Contains("failed", StringComparison.OrdinalIgnoreCase)))))
        {
            return L(
                $"The database could not start or be reached on 127.0.0.1:{databasePort}. Close any leftover postgres.exe, or change DatabasePort in save/hnmo-settings.json.",
                $"Không mở được hoặc không kết nối được cơ sở dữ liệu trên 127.0.0.1:{databasePort}. Hãy tắt postgres.exe còn sót hoặc đổi DatabasePort trong save/hnmo-settings.json.",
                culture);
        }

        var concrete = lines.LastOrDefault(line =>
            line.Contains("FATAL:", StringComparison.OrdinalIgnoreCase)
            || line.Contains("pg_ctl:", StringComparison.OrdinalIgnoreCase)
            || line.Contains("initdb:", StringComparison.OrdinalIgnoreCase));
        if (concrete is not null)
        {
            var summary = concrete.Trim();
            if (summary.Length > 160)
            {
                summary = summary[..157] + "...";
            }

            return L(
                $"The database failed to start ({summary}). Check save/logs/launcher.log for details.",
                $"Cơ sở dữ liệu không khởi động được ({summary}). Xem chi tiết trong save/logs/launcher.log.",
                culture);
        }

        return null;
    }

    /// <summary>The file for the reason when the save folder can't be written (StartFailure.FallbackPath).</summary>
    /// <param name="rootDir">The HNMO folder.</param>
    /// <returns>The path.</returns>
    public static string StartErrorFallbackPath(string rootDir)
    {
        var folder = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToLowerInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder)))[..16];
        return Path.Combine(Path.GetTempPath(), "HNMO", $"start-error-{hash}.json");
    }

    /// <summary>The question of <see cref="StoppedMessage"/> with the reason HNMO left behind, when there is one.</summary>
    /// <param name="exitCode">The launcher's exit code.</param>
    /// <param name="reason">The reason of <see cref="ReadStartError"/>.</param>
    /// <param name="culture">The language (the current one by default).</param>
    /// <returns>The text and the log file's name in save/logs.</returns>
    public static (string Text, string LogFile) StoppedMessage(int exitCode, string? reason, CultureInfo? culture = null) => reason is null
        ? StoppedMessage(exitCode, culture)
        : (reason + Environment.NewLine + Environment.NewLine + L("Open the log?", "Mở nhật ký?", culture), "launcher.log");

    /// <summary>What to show when HNMO stopped by itself before it wrote a log: there is nothing to open.</summary>
    /// <param name="exitCode">The launcher's exit code.</param>
    /// <param name="reason">The reason of <see cref="ReadStartError"/>.</param>
    /// <param name="culture">The language (the current one by default).</param>
    /// <returns>The text.</returns>
    public static string StoppedWithoutLogMessage(int exitCode, string? reason, CultureInfo? culture = null) => reason ?? (exitCode == SettingsUnreadableExitCode
        ? L("HNMO can't read its settings file hnmo-settings.json in the save folder, so it doesn't start. The file was not changed.", "HNMO không đọc được tệp cài đặt hnmo-settings.json trong thư mục save nên không khởi động. Tệp không bị thay đổi.", culture)
        : L(
        $"HNMO stopped by itself (code {exitCode}) before it could write a log. Another program may have ended it, for example an antivirus or Task Manager. Start HNMO again; if it stops again, allow the HNMO folder in your antivirus.",
        $"HNMO tự dừng (mã {exitCode}) trước khi kịp ghi nhật ký. Có thể một chương trình khác đã tắt nó, ví dụ phần mềm diệt virus hoặc Task Manager. Hãy mở lại HNMO; nếu vẫn bị dừng, hãy cho phép thư mục HNMO trong phần mềm diệt virus.",
        culture));

    public static string SingleInstanceKey(string rootDir)
    {
        var normalized = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToLowerInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..16];
        return $"Local\\HNMO.Tray.{hash}";
    }

    /// <summary>
    /// The tray balloon of the host update flow (owner, 12 Dec 2026), once per version: the launcher's state
    /// (save/updates/host-update.json) names a newer version not yet installed, and the tray hasn't shown it yet
    /// (<paramref name="notifiedVersion"/>, kept by the tray in save/updates/tray-notified.txt).
    /// </summary>
    /// <param name="stateJson">The launcher's state file, or <c>null</c>.</param>
    /// <param name="notifiedVersion">The version the tray last showed, or <c>null</c>.</param>
    /// <param name="culture">The UI culture.</param>
    /// <returns>The version and the text, or <c>null</c> when nothing is to be shown.</returns>
    public static (string Version, string Text)? HostUpdateBalloon(string? stateJson, string? notifiedVersion, CultureInfo? culture = null)
    {
        if (string.IsNullOrWhiteSpace(stateJson))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(stateJson);
            var root = doc.RootElement;
            string? Text(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var latest = Text("LatestVersion");
            var phase = Text("Phase");
            if (string.IsNullOrWhiteSpace(latest) || phase is not ("scheduled" or "countdown" or "refused" or "failed")
                || string.Equals(latest, notifiedVersion?.Trim(), StringComparison.Ordinal))
            {
                return null;
            }

            var text = phase is "refused" or "failed"
                ? L($"HNMO {latest} is available, but it can't be installed here by itself. See the admin panel.", $"Đã có HNMO {latest}, nhưng không thể tự cài trên máy này. Xem trang quản trị.", culture)
                : L($"HNMO {latest} is available. It installs by itself at the host's quiet time; the admin panel says when.", $"Đã có HNMO {latest}. Bản mới tự cài vào giờ yên tĩnh của server; trang quản trị cho biết giờ cài.", culture);
            return (latest, text);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The alert about a failed backup, once per failure: HNMO makes its daily backup by itself, so nobody sees it fail.
    /// </summary>
    /// <param name="rootDir">The HNMO folder; save/logs/backup-told.txt keeps what was told.</param>
    /// <param name="summary">The host window's status.</param>
    /// <param name="told">The failure told last by this window, also when the file can't be written (a full disk).</param>
    /// <param name="language">The window's language.</param>
    /// <returns>The text, or <c>null</c> when there is nothing new.</returns>
    public static string? NewBackupAlert(string rootDir, JsonElement summary, ref string? told, string? language)
    {
        if (summary.ValueKind != JsonValueKind.Object || !summary.TryGetProperty("backupFailure", out var failure) || failure.ValueKind != JsonValueKind.Object
            || !failure.TryGetProperty("at", out var atEl) || atEl.ValueKind != JsonValueKind.String || atEl.GetString() is not { Length: > 0 } at || at == told)
        {
            return null;
        }

        told = at;
        try
        {
            var file = Path.Combine(rootDir, "save", "logs", "backup-told.txt");
            if (File.Exists(file) && File.ReadAllText(file).Trim() == at)
            {
                return null;
            }

            File.WriteAllText(file, at);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Told again after the next start of the window at worst.
        }

        var msgEn = failure.TryGetProperty("messageEn", out var enEl) && enEl.ValueKind == JsonValueKind.String ? enEl.GetString() : null;
        var msgVi = failure.TryGetProperty("messageVi", out var viEl) && viEl.ValueKind == JsonValueKind.String ? viEl.GetString() : null;
        if (!string.IsNullOrWhiteSpace(msgEn) && !string.IsNullOrWhiteSpace(msgVi))
        {
            return L(msgEn, msgVi, language);
        }

        return failure.TryGetProperty("automatic", out var auto) && auto.ValueKind == JsonValueKind.True
            ? L("The automatic backup failed: the players' data was not saved. Try \"Back up now\"; launcher.log says why.", "Sao lưu tự động thất bại: dữ liệu người chơi chưa được lưu. Hãy thử \"Sao lưu ngay\"; xem lý do trong launcher.log.", language)
            : L("The backup failed: the players' data was not saved. launcher.log says why.", "Sao lưu thất bại: dữ liệu người chơi chưa được lưu. Xem lý do trong launcher.log.", language);
    }

    public static string StatusText(TrayStatus status, CultureInfo? culture = null) => status switch
    {
        TrayStatus.Starting => L("HNMO is starting...", "HNMO đang khởi động...", culture),
        TrayStatus.Ready => L("HNMO is ready", "HNMO đã sẵn sàng", culture),
        TrayStatus.Stopping => L("HNMO is stopping...", "HNMO đang tắt...", culture),
        TrayStatus.Stopped => L("HNMO is stopped", "HNMO đã dừng", culture),
        TrayStatus.Error => L("HNMO stopped unexpectedly", "HNMO dừng bất thường", culture),
        _ => "HNMO",
    };

    public static string StatusText(TrayStatus status, string? language) => status switch
    {
        TrayStatus.Starting => L("HNMO is starting...", "HNMO đang khởi động...", language),
        TrayStatus.Ready => L("HNMO is ready", "HNMO đã sẵn sàng", language),
        TrayStatus.Stopping => L("HNMO is stopping...", "HNMO đang tắt...", language),
        TrayStatus.Stopped => L("HNMO is stopped", "HNMO đã dừng", language),
        TrayStatus.Error => L("HNMO stopped unexpectedly", "HNMO dừng bất thường", language),
        _ => "HNMO",
    };

    public static string StatusBadgeText(TrayStatus status, string? language = null) => status switch
    {
        TrayStatus.Ready => L("Ready", "Sẵn sàng", language),
        TrayStatus.Starting => L("Starting", "Đang khởi động", language),
        TrayStatus.Stopping => L("Stopping", "Đang tắt", language),
        TrayStatus.Stopped => L("Stopped", "Đã dừng", language),
        TrayStatus.Error => L("Error", "Lỗi", language),
        _ => "HNMO",
    };

    public static string SharedHostStatusText(TrayStatus status, int enabledRealmCount, CultureInfo? culture = null) =>
        SharedHostStatusText(status, enabledRealmCount, IsVietnamese(culture) ? "vi" : "en");

    public static string SharedHostStatusText(TrayStatus status, int enabledRealmCount, string? language)
    {
        if (enabledRealmCount <= 0)
        {
            return status switch
            {
                TrayStatus.Starting => L("Shared Host is starting (0 playable seasons)...", "Shared Host đang khởi động (0 season khả dụng)...", language),
                TrayStatus.Ready => L("Shared Host is ready (0 playable seasons — enable seasons in Admin Panel)", "Shared Host đã sẵn sàng (0 season — hãy bật season trong Admin Panel)", language),
                TrayStatus.Stopping => L("Shared Host is stopping...", "Shared Host đang tắt...", language),
                TrayStatus.Stopped => L("Shared Host is stopped", "Shared Host đã dừng", language),
                TrayStatus.Error => L("Shared Host stopped unexpectedly", "Shared Host dừng bất thường", language),
                _ => "HNMO Shared Host",
            };
        }

        return status switch
        {
            TrayStatus.Starting => L($"Shared Host is starting ({enabledRealmCount} season(s))...", $"Shared Host đang khởi động ({enabledRealmCount} season)...", language),
            TrayStatus.Ready => L($"Shared Host is ready ({enabledRealmCount} season(s))", $"Shared Host đã sẵn sàng ({enabledRealmCount} season)", language),
            TrayStatus.Stopping => L("Shared Host and seasons are stopping...", "Shared Host và các season đang tắt...", language),
            TrayStatus.Stopped => L("Shared Host is stopped", "Shared Host đã dừng", language),
            TrayStatus.Error => L("Shared Host stopped unexpectedly", "Shared Host dừng bất thường", language),
            _ => "HNMO Shared Host",
        };
    }

    public static string SharedHostStatusBadgeText(TrayStatus status, int enabledRealmCount, string? language = null) =>
        status == TrayStatus.Ready && enabledRealmCount <= 0
            ? L("Ready (0 seasons)", "Sẵn sàng (0 season)", language)
            : StatusBadgeText(status, language);

    public static string ZeroSeasonRealmsNotice(CultureInfo? culture = null) =>
        ZeroSeasonRealmsNotice(IsVietnamese(culture) ? "vi" : "en");

    public static string ZeroSeasonRealmsNotice(string? language = null) => L(
        "Shared Host is running with 0 playable seasons. Open Admin Panel → Seasons to enable s6, s9, arena, or classic.",
        "Shared Host đang chạy với 0 season khả dụng. Mở Admin Panel → Các Season để bật s6, s9, arena hoặc classic.",
        language);

    public static string StopConfirmationText(bool isZeroSeasonSharedHost, CultureInfo? culture = null) =>
        StopConfirmationText(isZeroSeasonSharedHost, IsVietnamese(culture) ? "vi" : "en");

    public static string StopConfirmationText(bool isZeroSeasonSharedHost, string? language = null) =>
        isZeroSeasonSharedHost
            ? L("Stop the HNMO Shared Host?", "Tắt HNMO Shared Host?", language)
            : L("Stop the game for everyone?", "Tắt game cho mọi người?", language);

    public static string RealmDisplayName(string? season, bool standaloneSharedHost = false, string? language = null) =>
        (season ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            SharedHostRealmId => L("Shared Host (ConnectServer & Admin)", "Shared Host (ConnectServer & Quản trị)", language),
            "s6" => standaloneSharedHost ? L("Season 6.3 (Split DB)", "Season 6.3 (CSDL tách riêng)", language) : "Season 6.3",
            "s9" => "Season 9",
            "arena" => L("Arena", "Đấu trường (Arena)", language),
            "classic" => "Classic 0.97d",
            _ => FormatOrDash(season),
        };

    /// <summary>The notice at the end of a start: "ready" only when every season is open.</summary>
    /// <param name="closedSeasons">The names of the seasons which didn't start or have a closed port.</param>
    /// <param name="language">The host's language.</param>
    /// <returns>The text.</returns>
    public static string ReadyNotice(IReadOnlyList<string> closedSeasons, string? language)
    {
        var names = string.Join(", ", closedSeasons);
        return closedSeasons.Count == 0
            ? L("HNMO is ready.", "HNMO đã sẵn sàng.", language)
            : L($"HNMO is running, but not everything is open: {names}. The host window shows why.", $"HNMO đang chạy, nhưng chưa mở hết: {names}. Cửa sổ quản lý cho biết lý do.", language);
    }

    /// <summary>The short status text of the tray icon and the list of recent events.</summary>
    /// <param name="status">The status.</param>
    /// <param name="closedSeasons">How many seasons didn't start or have a closed port.</param>
    /// <param name="language">The host's language.</param>
    /// <returns>The text.</returns>
    public static string StatusText(TrayStatus status, int closedSeasons, string? language) =>
        status == TrayStatus.Ready && closedSeasons > 0
            ? L("HNMO is running, but not everything is open", "HNMO đang chạy, nhưng chưa mở hết", language)
            : StatusText(status, language);

    public static string RealmStateLabel(string? state, int? elapsedSeconds, string? language = null) => state switch
    {
        "ready" => L("Running", "Đang chạy", language),
        "starting" => elapsedSeconds is { } sec ? $"{L("Starting", "Đang khởi động", language)} ({sec}s)" : L("Starting", "Đang khởi động", language),
        "restarting" => elapsedSeconds is { } rsec ? $"{L("Restarting", "Đang khởi động lại", language)} ({rsec}s)" : L("Restarting", "Đang khởi động lại", language),
        "stopped" => L("Stopped", "Đã dừng", language),
        _ => L("Off", "Đã dừng", language),
    };

    public static string FormatRecentEntry(DateTime timestamp, string message) =>
        $"[{timestamp:HH:mm:ss}] {TruncateNotice(message, 120)}";

    public static string FormatCountdownClock(int? remainingSeconds)
    {
        if (remainingSeconds is null or < 0)
        {
            return "0:00";
        }

        var mins = remainingSeconds.Value / 60;
        var secs = remainingSeconds.Value % 60;
        return $"{mins}:{secs:D2}";
    }

    public static string FormatBackupSize(long sizeBytes)
    {
        if (sizeBytes < 0)
        {
            return "0 KB";
        }

        if (sizeBytes >= 1024L * 1024L)
        {
            return $"{sizeBytes / (1024.0 * 1024.0):0.0} MB";
        }

        return $"{Math.Max(1L, (sizeBytes + 512L) / 1024L)} KB";
    }

    public static string FormatBackupClockTime(string? createdSydney)
    {
        if (string.IsNullOrWhiteSpace(createdSydney))
        {
            return "—";
        }

        var trimmed = createdSydney.Trim();
        return trimmed.Length >= 16 && trimmed[10] == ' ' ? trimmed.Substring(11, 5) : trimmed;
    }

    /// <summary>Host window status line shown while the summary can't be read (H2): never an endless "Waiting...".</summary>
    /// <param name="reason">Why the read failed.</param>
    /// <param name="language">UI language.</param>
    /// <returns>The status line.</returns>
    public static string SummaryErrorText(string? reason, string? language = null)
    {
        var why = string.IsNullOrWhiteSpace(reason) ? L("no answer", "không có phản hồi", language) : TruncateNotice(reason, 160);
        return L($"Could not read status: {why} — retrying", $"Không đọc được trạng thái: {why} — đang thử lại", language);
    }

    /// <summary>Short, host-readable reason for a failed control request.</summary>
    /// <param name="statusCode">HTTP status (0 when no answer).</param>
    /// <param name="error">The exception, when the request threw.</param>
    /// <param name="timeoutSeconds">The request's time limit.</param>
    /// <param name="language">UI language.</param>
    /// <returns>The reason text.</returns>
    public static string DescribeRequestFailure(int statusCode, Exception? error, int timeoutSeconds, string? language = null, string? rootDir = null)
    {
        if (error is not null)
        {
            TrayLog.Write(rootDir, $"Request failure: {error}");
        }

        return error switch
        {
            TaskCanceledException or OperationCanceledException or TimeoutException =>
                L(
                    $"no answer within {timeoutSeconds} s — wait a moment or check that HNMO is running",
                    $"không phản hồi sau {timeoutSeconds} giây — đợi một lát hoặc kiểm tra HNMO đang chạy",
                    language),
            System.Net.Http.HttpRequestException =>
                L(
                    "HNMO is not answering on this computer — start HNMO if it is closed",
                    "HNMO không phản hồi trên máy này — hãy mở HNMO nếu đang tắt",
                    language),
            System.Text.Json.JsonException =>
                L(
                    "the answer could not be read — update or restart HNMO",
                    "không đọc được dữ liệu trả về — cập nhật hoặc khởi động lại HNMO",
                    language),
            UnauthorizedAccessException =>
                L(
                    "no permission to write — check folder permissions or run as administrator",
                    "không có quyền ghi — kiểm tra quyền thư mục hoặc chạy với quyền quản trị",
                    language),
            IOException io when IsDiskFull(io) =>
                L(
                    "disk is full — free disk space and try again",
                    "ổ đĩa đã đầy — giải phóng dung lượng rồi thử lại",
                    language),
            IOException io when IsAccessDenied(io) =>
                L(
                    "no permission to write — check folder permissions or run as administrator",
                    "không có quyền ghi — kiểm tra quyền thư mục hoặc chạy với quyền quản trị",
                    language),
            IOException io when IsFileInUse(io) =>
                L(
                    "a file is in use by another program — close it and try again",
                    "tệp đang được chương trình khác sử dụng — đóng chương trình đó rồi thử lại",
                    language),
            not null =>
                L(
                    "unexpected error — see save/logs/tray.log and try again",
                    "lỗi không xác định — xem save/logs/tray.log rồi thử lại",
                    language),
            _ => statusCode switch
            {
                401 or 403 => L(
                    $"the host key was refused (HTTP {statusCode}) — close this window and open HNMO again",
                    $"khóa server bị từ chối (HTTP {statusCode}) — đóng cửa sổ này và mở lại HNMO",
                    language),
                404 => L(
                    "this HNMO version has no host window status (HTTP 404) — update HNMO",
                    "phiên bản HNMO này chưa có trạng thái cửa sổ server (HTTP 404) — hãy cập nhật HNMO",
                    language),
                >= 500 => L(
                    $"HNMO hit a server error (HTTP {statusCode}) — check save/logs/tray.log and try again",
                    $"HNMO gặp lỗi server (HTTP {statusCode}) — kiểm tra save/logs/tray.log rồi thử lại",
                    language),
                _ => L(
                    $"request failed (HTTP {statusCode}) — check HNMO and try again",
                    $"yêu cầu thất bại (HTTP {statusCode}) — kiểm tra HNMO rồi thử lại",
                    language),
            },
        };
    }

    private static bool IsDiskFull(IOException ex) =>
        ex.HResult == unchecked((int)0x80070070)
        || ex.HResult == unchecked((int)0x80070027)
        || ex.HResult == 28  // ENOSPC on Linux/POSIX
        || ex.HResult == 122; // EDQUOT on Linux/POSIX

    private static bool IsAccessDenied(IOException ex) =>
        ex.HResult == unchecked((int)0x80070005)
        || ex.HResult == 13  // EACCES on Linux/POSIX
        || ex.HResult == 1;  // EPERM on Linux/POSIX

    private static bool IsFileInUse(IOException ex) =>
        ex.HResult == unchecked((int)0x80070020)
        || ex.HResult == unchecked((int)0x80070021)
        || ex.HResult == 16  // EBUSY on Linux/POSIX
        || ex.HResult == 26; // ETXTBSY on Linux/POSIX

    /// <summary>Confirmation text for restarting or stopping one realm, naming how many players it disconnects (H6).</summary>
    /// <param name="action"><c>restart</c> or <c>stop</c>.</param>
    /// <param name="realmName">Realm display name.</param>
    /// <param name="playersOnline">Players online in that realm.</param>
    /// <param name="language">UI language.</param>
    /// <returns>The question.</returns>
    public static string RealmActionConfirmText(string action, string realmName, int playersOnline, string? language = null)
    {
        var players = RealmPlayersImpactText(playersOnline, language);
        return string.Equals(action, "stop", StringComparison.OrdinalIgnoreCase)
            ? L($"Stop {realmName}? {players}", $"Dừng {realmName}? {players}", language)
            : L($"Restart {realmName}? {players}", $"Khởi động lại {realmName}? {players}", language);
    }

    /// <summary>
    /// What stopping one realm does to its players, worded for 0 players too (shared by the realm buttons and the
    /// "Starts with HNMO" switch, #753 review).
    /// </summary>
    /// <param name="playersOnline">Players online in that realm.</param>
    /// <param name="language">UI language.</param>
    /// <returns>One sentence.</returns>
    public static string RealmPlayersImpactText(int playersOnline, string? language = null) => playersOnline <= 0
        ? L("No players are online there.", "Không có người chơi online ở đó.", language)
        : L($"{playersOnline} player(s) online there will be saved and disconnected.", $"{playersOnline} người chơi đang online ở đó sẽ được lưu và ngắt kết nối.", language);

    /// <summary>What switching one season on or off does to the other running ones, to put behind the question.</summary>
    /// <param name="seasonNames">The names of the seasons which restart for it.</param>
    /// <param name="playersOnline">Players online in these seasons together, or <c>null</c> when unknown.</param>
    /// <param name="language">UI language.</param>
    /// <returns>Two sentences with a space before them, or nothing.</returns>
    public static string SwitchRestartsText(IReadOnlyCollection<string> seasonNames, int? playersOnline, string? language = null)
    {
        if (seasonNames.Count == 0)
        {
            return string.Empty;
        }

        var names = string.Join(", ", seasonNames);
        var players = playersOnline switch
        {
            null => L(
                "Players there are saved and disconnected until their season runs again.",
                "Người chơi ở đó được lưu và ngắt kết nối cho đến khi season của họ chạy lại.",
                language),
            <= 0 => RealmPlayersImpactText(0, language),
            var n => L(
                $"{n} player(s) online there are saved and disconnected until their season runs again.",
                $"{n} người chơi đang online ở đó được lưu và ngắt kết nối cho đến khi season của họ chạy lại.",
                language),
        };
        return " " + L($"This also restarts: {names}.", $"Việc này cũng khởi động lại: {names}.", language) + " " + players;
    }

    /// <summary>A control operation as <c>/api/control/operations/{id}</c> and HTTP 202 answers report it.</summary>
    /// <param name="OperationId">Operation id (to poll).</param>
    /// <param name="State"><c>accepted</c>, <c>done</c> or <c>failed</c>.</param>
    /// <param name="Ok">Whether it finished well.</param>
    /// <param name="MessageEn">English message, if any.</param>
    /// <param name="MessageVi">Vietnamese message, if any.</param>
    /// <param name="Error">Raw error, if any.</param>
    public sealed record TrayControlOperation(string? OperationId, string State, bool Ok, string? MessageEn, string? MessageVi, string? Error)
    {
        /// <summary>Gets a value indicating whether the operation has finished (done or failed).</summary>
        public bool IsFinished => this.State is "done" or "failed";
    }

    /// <summary>Reads a control operation answer; <c>null</c> when it is not one.</summary>
    /// <param name="body">The JSON answer.</param>
    /// <returns>The operation, or <c>null</c>.</returns>
    public static TrayControlOperation? ParseControlOperation(JsonElement? body)
    {
        if (body is not { ValueKind: JsonValueKind.Object } root)
        {
            return null;
        }

        static string? Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        var state = Str(root, "state") ?? Str(root, "status");
        if (string.IsNullOrWhiteSpace(state))
        {
            return null;
        }

        var ok = root.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
        return new TrayControlOperation(Str(root, "operationId"), state, ok, Str(root, "messageEn"), Str(root, "messageVi"), Str(root, "error") ?? Str(root, "message"));
    }

    /// <summary>The message of a failed control operation in the UI language.</summary>
    /// <param name="operation">The operation.</param>
    /// <param name="language">UI language.</param>
    /// <returns>The message, or <c>null</c>.</returns>
    public static string? ControlOperationMessage(TrayControlOperation operation, string? language = null)
    {
        ArgumentNullException.ThrowIfNull(operation);
        var vi = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase);
        return vi
            ? operation.MessageVi ?? operation.MessageEn ?? operation.Error
            : operation.MessageEn ?? operation.MessageVi ?? operation.Error;
    }

    /// <summary>
    /// Whether a graceful shutdown really stopped HNMO (#753 review): the tray's own HNMO process has exited, or (when
    /// the tray follows an HNMO it did not start) the shutdown call did not refuse. A refused shutdown with HNMO still
    /// running is not "stopped".
    /// </summary>
    /// <param name="outcome">What <c>/api/control/shutdown</c> answered (or the last-shutdown file), if anything.</param>
    /// <param name="ownProcessExited"><c>true</c>/<c>false</c> for the tray's own process; <c>null</c> when it has none.</param>
    /// <returns><c>true</c> when HNMO is stopped.</returns>
    public static bool ShutdownStoppedHnmo(TrayLastShutdown? outcome, bool? ownProcessExited) => ownProcessExited switch
    {
        true => true,
        false => false,
        null => outcome is not { Ok: false },
    };

    /// <summary>The error shown when Stop/Restart HNMO did not stop HNMO and no shutdown notice explains why.</summary>
    /// <param name="language">UI language.</param>
    /// <returns>The message.</returns>
    public static string ShutdownNotStoppedText(string? language = null) => L(
        "HNMO did not stop, so it keeps running. Try again, or check the admin panel.",
        "HNMO chưa tắt nên vẫn đang chạy. Hãy thử lại hoặc xem trang quản trị.",
        language);

    /// <summary>Confirmation text for restarting or stopping all of HNMO, naming how many players it disconnects (H5).</summary>
    /// <param name="action"><c>restart</c> or <c>stop</c>.</param>
    /// <param name="playersOnline">Players online in every realm, or <c>null</c> when unknown.</param>
    /// <param name="language">UI language.</param>
    /// <returns>The question.</returns>
    public static string HnmoActionConfirmText(string action, int? playersOnline, string? language = null)
    {
        var players = PlayersText(playersOnline, language);
        return string.Equals(action, "stop", StringComparison.OrdinalIgnoreCase)
            ? L($"Stop HNMO for everyone? {players}", $"Tắt HNMO cho mọi người? {players}", language)
            : L($"Restart HNMO? {players}", $"Khởi động lại HNMO? {players}", language);
    }

    private static string PlayersText(int? playersOnline, string? language) => playersOnline switch
    {
        null => L("Players online will be saved and disconnected.", "Người chơi đang online sẽ được lưu và ngắt kết nối.", language),
        <= 0 => L("No players are online.", "Không có người chơi online.", language),
        var n => L($"{n} player(s) online will be saved and disconnected.", $"{n} người chơi đang online sẽ được lưu và ngắt kết nối.", language),
    };

    /// <summary>The launcher's update status (GET /api/control/update), as far as the window shows it.</summary>
    /// <param name="Current">The installed version.</param>
    /// <param name="Latest">The offered version.</param>
    /// <param name="Available">Whether the offered version is newer.</param>
    /// <param name="State">idle, downloading, installing, done, failed or rolled-back.</param>
    /// <param name="Message">The last result.</param>
    /// <param name="OfferProblem">Why an offered version was refused.</param>
    /// <param name="Planned">Whether the files to download are known.</param>
    /// <param name="DownloadedBytes">What is downloaded.</param>
    /// <param name="DownloadBytes">What the update downloads.</param>
    /// <param name="CheckFailed">Whether the check got no useful answer, so nobody knows whether there is a newer version.</param>
    public sealed record TrayUpdateStatus(string Current, string? Latest, bool Available, string State, string? Message, string? OfferProblem, bool Planned, long DownloadedBytes, long DownloadBytes, bool CheckFailed = false, string? MessageKey = null, bool TestVersion = false)
    {
        /// <summary>Gets a value indicating whether the update downloads or installs now.</summary>
        public bool IsRunning => this.State is "downloading" or "installing";
    }

    /// <summary>Reads the launcher's update status; <c>null</c> when it is not one.</summary>
    /// <param name="body">The JSON answer.</param>
    /// <returns>The status, or <c>null</c>.</returns>
    public static TrayUpdateStatus? ParseUpdateStatus(JsonElement? body)
    {
        if (body is not { ValueKind: JsonValueKind.Object } root)
        {
            return null;
        }

        string? Str(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        bool Flag(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
        long Number(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0;

        if (Str("current") is not { } current || Str("state") is not { } state)
        {
            return null;
        }

        var latest = Str("latest");
        return new TrayUpdateStatus(current, latest, Flag("available") && !string.IsNullOrWhiteSpace(latest), state, Str("message"), Str("offerProblem"), Flag("planned"), Number("downloadedBytes"), Number("downloadBytes"), Flag("checkFailed"), Str("messageKey"), Flag("testVersion"));
    }

    /// <summary>Returns the localized update status message from <paramref name="status"/>.</summary>
    public static string? UpdateStatusMessage(TrayUpdateStatus status, string? language = null)
    {
        var label = string.IsNullOrWhiteSpace(status.Current) ? "HNMO" : $"HNMO {status.Current}";
        return status.MessageKey switch
        {
            "updated" => L(
                $"Updated to {label}.",
                $"Đã cập nhật lên {label}.",
                language),
            "updatedMovingWorldData" => L(
                $"Updated to {label}. The Season 6.3 data is still being moved into its own database.",
                $"Đã cập nhật lên {label}. Dữ liệu Season 6.3 vẫn đang được chuyển sang cơ sở dữ liệu riêng.",
                language),
            "updatedMoveFailed" => L(
                $"Updated to {label}. The Season 6.3 data wasn't moved into its own database; see the Seasons page.",
                $"Đã cập nhật lên {label}. Dữ liệu Season 6.3 chưa chuyển được sang cơ sở dữ liệu riêng; hãy xem trang Seasons.",
                language),
            _ => UpdateStatusMessage(status.MessageKey, status.Message, language),
        };
    }

    /// <summary>Returns the localized update status message for <paramref name="messageKey"/>, falling back to <paramref name="fallback"/>.</summary>
    public static string? UpdateStatusMessage(string? messageKey, string? fallback, string? language = null) => messageKey switch
    {
        "updated" => L(
            "Updated HNMO.",
            "Đã cập nhật HNMO.",
            language),
        "updatedMovingWorldData" => L(
            "Updated HNMO. The Season 6.3 data is still being moved into its own database.",
            "Đã cập nhật HNMO. Dữ liệu Season 6.3 vẫn đang được chuyển sang cơ sở dữ liệu riêng.",
            language),
        "updatedMoveFailed" => L(
            "Updated HNMO. The Season 6.3 data wasn't moved into its own database; see the Seasons page.",
            "Đã cập nhật HNMO. Dữ liệu Season 6.3 chưa chuyển được sang cơ sở dữ liệu riêng; hãy xem trang Seasons.",
            language),
        "wrongFile" => L(
            "A downloaded file doesn't match its hash; nothing was changed. Try again later.",
            "Tệp tải về không khớp mã băm (hash); chưa có gì thay đổi. Hãy thử lại sau.",
            language),
        "prefetching" => L(
            "Downloading the update (it installs at the host's quiet time)",
            "Đang tải bản cập nhật (sẽ cài vào giờ ít người chơi)",
            language),
        "prefetched" => L(
            "The update is downloaded; it installs at the host's quiet time.",
            "Đã tải xong bản cập nhật; sẽ cài vào giờ ít người chơi.",
            language),
        "downloadFailed" => L(
            "The update download failed; nothing was changed.",
            "Tải bản cập nhật thất bại; chưa có gì thay đổi.",
            language),
        "checkingFiles" => L(
            "Checking the installed files",
            "Đang kiểm tra các tệp đã cài",
            language),
        "backingUp" => L(
            "Backing up the save game",
            "Đang sao lưu dữ liệu game",
            language),
        "installing" => L(
            "Installing: HNMO restarts in a moment",
            "Đang cài đặt: HNMO sẽ khởi động lại trong giây lát",
            language),
        "installerStillFinishing" => L(
            "The installer of the last update is still finishing: try again in a minute.",
            "Trình cài đặt của bản cập nhật trước vẫn đang chạy: hãy thử lại sau một phút.",
            language),
        "restoreInProgress" => L(
            "Cannot install an update while a backup restore is in progress. Nothing was changed.",
            "Không thể cài đặt bản cập nhật khi đang khôi phục bản sao lưu. Chưa có gì thay đổi.",
            language),
        "backupFailed" => L(
            "The save game couldn't be backed up. Nothing was changed. See save/logs/launcher.log, then try again.",
            "Không sao lưu được dữ liệu game. Chưa có gì thay đổi. Xem save/logs/launcher.log rồi thử lại.",
            language),
        "backupNotCreated" => L(
            "The update didn't start: the save game backup before it wasn't made (no backup file). Nothing was changed. See save/logs/launcher.log, then try again.",
            "Chưa bắt đầu cập nhật: chưa tạo được bản sao lưu trước đó. Chưa có gì thay đổi. Xem save/logs/launcher.log rồi thử lại.",
            language),
        "backupMissingDb" => L(
            "The update didn't start: the backup before it holds no copy of the database. Nothing was changed. Start HNMO fully, then try again.",
            "Chưa bắt đầu cập nhật: bản sao lưu trước đó không có bản sao cơ sở dữ liệu. Chưa có gì thay đổi. Hãy bật HNMO đầy đủ rồi thử lại.",
            language),
        "updateFailed" => L(
            "The update failed before installing; nothing was changed. See save/logs/update.log for details.",
            "Cập nhật thất bại trước khi cài đặt; chưa có gì thay đổi. Xem chi tiết trong save/logs/update.log.",
            language),
        "rolledBack" => L(
            "The update did not finish; HNMO returned to the previous version and save game. See save/logs/update.log.",
            "Bản cập nhật chưa hoàn tất; HNMO đã quay lại phiên bản và dữ liệu game trước đó. Xem save/logs/update.log.",
            language),
        "hubRefused" => L(
            "The update server refused this check. HNMO stays on the installed version.",
            "Server cập nhật đã từ chối yêu cầu kiểm tra này. HNMO giữ nguyên phiên bản đã cài.",
            language),
        _ => fallback,
    };

    /// <summary>The question before an update.</summary>
    /// <param name="version">The new version.</param>
    /// <param name="playersOnline">Players online in every realm.</param>
    /// <param name="language">UI language.</param>
    /// <returns>The question.</returns>
    public static string UpdateConfirmText(string version, int? playersOnline, string? language = null) => L(
        $"Update HNMO to {version} now? HNMO makes a backup first, then every season stops for a few minutes. ",
        $"Cập nhật HNMO lên {version} ngay? HNMO sao lưu trước, sau đó mọi season dừng vài phút. ",
        language) + PlayersText(playersOnline, language);

    /// <summary>The progress line of a running update.</summary>
    /// <param name="status">The status.</param>
    /// <param name="language">UI language.</param>
    /// <returns>The line.</returns>
    public static string UpdateProgressText(TrayUpdateStatus status, string? language = null)
    {
        ArgumentNullException.ThrowIfNull(status);
        if (status.State == "installing")
        {
            return L("Installing: HNMO and this window close and open again by themselves.", "Đang cài: HNMO và cửa sổ này sẽ tự đóng rồi tự mở lại.", language);
        }

        if (!status.Planned)
        {
            return L("Preparing the update: checking which files changed…", "Đang chuẩn bị: kiểm tra những file đã đổi…", language);
        }

        static string Mb(long bytes) => (bytes / 1048576.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        return L($"Downloading {Mb(status.DownloadedBytes)} of {Mb(status.DownloadBytes)} MB…", $"Đang tải {Mb(status.DownloadedBytes)} / {Mb(status.DownloadBytes)} MB…", language);
    }

    /// <summary>Progress line while HNMO stops gracefully (the shutdown call reports no steps, so time is shown).</summary>
    /// <param name="elapsedSeconds">Seconds since the stop began.</param>
    /// <param name="language">UI language.</param>
    /// <returns>The progress line.</returns>
    public static string StoppingProgressText(int elapsedSeconds, string? language = null) =>
        L($"Stopping… saving players ({Math.Max(0, elapsedSeconds)} s)", $"Đang tắt… đang lưu người chơi ({Math.Max(0, elapsedSeconds)} giây)", language);

    public static string FormatBackupDumpBadge(bool hasDatabaseDump, string? language = null) => hasDatabaseDump
        ? L("DB dump included", "Có sao lưu CSDL", language)
        : L("Config only (no DB)", "Chỉ cấu hình (không CSDL)", language);

    public static string BuildRestoreConfirmationMessage(
        string fileName,
        string createdSydney,
        long sizeBytes,
        bool hasDatabaseDump,
        string? language = null)
    {
        var sizeText = FormatBackupSize(sizeBytes);
        var scope = hasDatabaseDump
            ? L("Target: Save configuration + PostgreSQL database (database.sql). Connected players will be disconnected, current data will be replaced, and seasons will restart automatically.", "Mục tiêu: Khôi phục cấu hình lưu + cơ sở dữ liệu PostgreSQL (database.sql). Người chơi đang trực tuyến sẽ bị ngắt kết nối, dữ liệu hiện tại sẽ bị thay thế và các season sẽ tự khởi động lại.", language)
            : L("Target: Save configuration files ONLY (this backup has no database.sql dump; player database will remain unchanged). Connected players will be disconnected, current configuration files will be replaced, and seasons will restart automatically.", "Mục tiêu: CHỈ khôi phục tệp cấu hình (bản sao lưu này không có database.sql; dữ liệu người chơi trong CSDL giữ nguyên). Người chơi đang trực tuyến sẽ bị ngắt kết nối, tệp cấu hình hiện tại sẽ bị thay thế và các season sẽ tự khởi động lại.", language);
        return $"{fileName}\n{L("Created", "Thời gian", language)}: {FormatOrDash(createdSydney)}  ·  {L("Size", "Dung lượng", language)}: {sizeText}\n\n{scope}";
    }

    public static (string Text, string Tone) ResolveHostBadge(
        TrayStatus status,
        bool? desktopReady,
        bool webGame,
        bool maintenanceMode,
        string? language = null,
        bool anySeasonRunning = true)
    {
        if (status == TrayStatus.Starting)
        {
            return (L("Starting", "Đang khởi động", language), "warn");
        }

        if (status == TrayStatus.Stopping)
        {
            return (L("Stopping", "Đang tắt", language), "warn");
        }

        if (status == TrayStatus.Stopped)
        {
            return (L("Stopped", "Đã dừng", language), "neutral");
        }

        if (status == TrayStatus.Error)
        {
            return (L("Error", "Lỗi", language), "bad");
        }

        if (maintenanceMode)
        {
            return (L("Maintenance", "Đang bảo trì", language), "warn");
        }

        if (!anySeasonRunning)
        {
            return (L("No season running", "Không có season nào đang chạy", language), "warn");
        }

        if (desktopReady == true && !webGame)
        {
            return (L("Check connection", "Cần kiểm tra kết nối", language), "warn");
        }

        return (L("Host running", "Host đang hoạt động", language), "healthy");
    }

    public static bool TryParseServerPidFile(string? content, out int pid, out long? startedUtcTicks)
    {
        pid = 0;
        startedUtcTicks = null;
        if (string.IsNullOrWhiteSpace(content))
        {
            return false;
        }

        var parts = content.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out pid) || pid <= 0)
        {
            pid = 0;
            return false;
        }

        if (parts.Length >= 2 && long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedTicks) && parsedTicks > 0)
        {
            startedUtcTicks = parsedTicks;
        }

        return true;
    }

    public static bool IsOwnedServerProcess(
        string? processName,
        string? mainModuleFileName,
        string rootDir,
        long? expectedStartUtcTicks = null,
        long? actualStartUtcTicks = null)
    {
        if (expectedStartUtcTicks.HasValue
            && (!actualStartUtcTicks.HasValue
                || Math.Abs(actualStartUtcTicks.Value - expectedStartUtcTicks.Value) > TimeSpan.TicksPerSecond * 5))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(mainModuleFileName) && !string.IsNullOrWhiteSpace(rootDir))
        {
            try
            {
                var normalizedRoot = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                var normalizedModule = Path.GetFullPath(mainModuleFileName);
                if (normalizedModule.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            catch
            {
                // Ignore malformed paths and fall back to process name checks below.
            }
        }

        if (string.IsNullOrWhiteSpace(processName))
        {
            return false;
        }

        if (processName.StartsWith("HNMO", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return expectedStartUtcTicks.HasValue
            && string.Equals(processName, "dotnet", StringComparison.OrdinalIgnoreCase);
    }

    public static string? ExtractControlErrorMessage(JsonElement? body, string? language = null)
    {
        if (body is not { ValueKind: JsonValueKind.Object } obj)
        {
            return null;
        }

        if (string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase)
            && obj.TryGetProperty("vi", out var viEl)
            && viEl.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(viEl.GetString()))
        {
            return viEl.GetString();
        }

        if (obj.TryGetProperty("en", out var enEl)
            && enEl.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(enEl.GetString()))
        {
            return enEl.GetString();
        }

        if (obj.TryGetProperty("message", out var msgEl)
            && msgEl.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(msgEl.GetString()))
        {
            return msgEl.GetString();
        }

        if (obj.TryGetProperty("error", out var errEl)
            && errEl.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(errEl.GetString()))
        {
            return errEl.GetString();
        }

        return null;
    }

    public static (string Text, string Tone) ResolveHostBadge(
        TrayStatus status,
        bool? desktopReady,
        bool webGame,
        bool maintenanceMode,
        int enabledRealmCount,
        bool standaloneSharedHost,
        string? language = null)
    {
        if (standaloneSharedHost && enabledRealmCount <= 0 && status == TrayStatus.Ready && !maintenanceMode)
        {
            return (L("Shared Host (0 seasons)", "Chương trình chung (0 season)", language), "healthy");
        }

        return ResolveHostBadge(status, desktopReady, webGame, maintenanceMode, language, anySeasonRunning: enabledRealmCount > 0);
    }

    public static string FormatControlError(int statusCode, string? responseBody, string? language = null)
    {
        if (!string.IsNullOrWhiteSpace(responseBody))
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(responseBody);
                var root = doc.RootElement;
                if (root.ValueKind == System.Text.Json.JsonValueKind.Object)
                {
                    var wantVi = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase);
                    if (TryReadString(root, wantVi ? "messageVi" : "messageEn", out var localized))
                    {
                        return TruncateNotice(localized, 240);
                    }

                    if (TryReadString(root, "message", out var msg))
                    {
                        return TruncateNotice(msg, 240);
                    }

                    if (TryReadString(root, "messageKey", out var key) || TryReadString(root, "error", out key))
                    {
                        var mapped = key switch
                        {
                            "offlineSingleSeasonLimit" => L(
                                "Offline mode allows only one season running at a time. Stop the running season first.",
                                "Chế độ ngoại tuyến chỉ cho phép chạy một season cùng lúc. Hãy dừng season đang chạy trước.",
                                language),
                            "restoreInProgress" => L(
                                "A backup or restore operation is already in progress. Please wait.",
                                "Đang thực hiện sao lưu hoặc khôi phục. Vui lòng chờ.",
                                language),
                            "installIdChoiceRequired" => L(
                                "This backup belongs to another installation folder. Confirm the restore target.",
                                "Bản sao lưu thuộc thư mục cài đặt khác. Vui lòng xác nhận mục tiêu khôi phục.",
                                language),
                            _ => null,
                        };
                        if (!string.IsNullOrWhiteSpace(mapped))
                        {
                            return mapped;
                        }
                    }

                    if (TryReadString(root, "detail", out var detail))
                    {
                        return TruncateNotice(detail, 240);
                    }

                    if (TryReadString(root, "error", out var err))
                    {
                        return TruncateNotice(err, 240);
                    }

                    if (TryReadString(root, "reason", out var reason))
                    {
                        return TruncateNotice(reason, 240);
                    }
                }
            }
            catch (System.Text.Json.JsonException)
            {
                // Non-JSON response body falls back to plain text below.
            }

            return TruncateNotice(responseBody, 240);
        }

        return statusCode > 0
            ? L($"Action failed (HTTP {statusCode}).", $"Thao tác thất bại (HTTP {statusCode}).", language)
            : L("Could not reach the HNMO server.", "Không thể kết nối tới server HNMO.", language);
    }

    private static bool TryReadString(System.Text.Json.JsonElement root, string propName, out string value)
    {
        if (root.TryGetProperty(propName, out var el) && el.ValueKind == System.Text.Json.JsonValueKind.String)
        {
            var raw = el.GetString();
            if (!string.IsNullOrWhiteSpace(raw))
            {
                value = raw.Trim();
                return true;
            }
        }

        value = string.Empty;
        return false;
    }

    public const string LastShutdownFileName = "last-shutdown.json";

    public sealed record TrayLastShutdown(
        bool Ok,
        string State,
        bool RealmsSaved,
        bool AllRealmsExited,
        bool DatabaseStopped,
        IReadOnlyList<string> ForceKilledRealms,
        string? Error,
        string SummaryEn,
        string SummaryVi,
        DateTimeOffset CompletedUtc);

    public static TrayLastShutdown? ReadLastShutdown(string rootDir, DateTimeOffset? minCompletedUtc = null)
    {
        try
        {
            var path = Path.Combine(rootDir, "save", LastShutdownFileName);
            if (!File.Exists(path))
            {
                return null;
            }

            var parsed = TryParseLastShutdownJson(File.ReadAllText(path));
            if (parsed is not null && minCompletedUtc is { } min && parsed.CompletedUtc < min)
            {
                return null;
            }

            return parsed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static TrayLastShutdown? TryParseLastShutdownJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            static bool GetBoolProp(JsonElement el, string camel, string pascal, bool fallback = false)
            {
                if (el.TryGetProperty(camel, out var c) && c.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    return c.GetBoolean();
                }

                if (el.TryGetProperty(pascal, out var p) && p.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    return p.GetBoolean();
                }

                return fallback;
            }

            static string? GetStrProp(JsonElement el, string camel, string pascal)
            {
                if (el.TryGetProperty(camel, out var c) && c.ValueKind == JsonValueKind.String)
                {
                    return c.GetString();
                }

                if (el.TryGetProperty(pascal, out var p) && p.ValueKind == JsonValueKind.String)
                {
                    return p.GetString();
                }

                return null;
            }

            var killed = new List<string>();
            if ((root.TryGetProperty("forceKilledRealms", out var fk) || root.TryGetProperty("ForceKilledRealms", out fk))
                && fk.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in fk.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } name)
                    {
                        killed.Add(name);
                    }
                }
            }

            var ok = GetBoolProp(root, "ok", "Ok");
            var state = GetStrProp(root, "state", "State") ?? (ok ? "done" : "failed");
            var realmsSaved = GetBoolProp(root, "realmsSaved", "RealmsSaved", fallback: ok);
            var allExited = GetBoolProp(root, "allRealmsExited", "AllRealmsExited", fallback: true);
            var dbStopped = GetBoolProp(root, "databaseStopped", "DatabaseStopped", fallback: ok);
            var error = GetStrProp(root, "error", "Error") ?? GetStrProp(root, "message", "Message");
            var summaryEn = GetStrProp(root, "summaryEn", "SummaryEn") ?? (error ?? string.Empty);
            var summaryVi = GetStrProp(root, "summaryVi", "SummaryVi") ?? (error ?? string.Empty);
            var completedUtc = DateTimeOffset.UtcNow;
            if ((root.TryGetProperty("completedUtc", out var cu) || root.TryGetProperty("CompletedUtc", out cu))
                && cu.ValueKind == JsonValueKind.String
                && DateTimeOffset.TryParse(cu.GetString(), out var parsedTs))
            {
                completedUtc = parsedTs;
            }

            return new TrayLastShutdown(ok, state, realmsSaved, allExited, dbStopped, killed, error, summaryEn, summaryVi, completedUtc);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static string? FormatLastShutdownNotice(TrayLastShutdown? outcome, string? language = null)
    {
        if (outcome is null || outcome.Ok)
        {
            return null;
        }

        var isVi = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase);
        var parts = new List<string>();
        var summary = isVi
            ? (string.IsNullOrWhiteSpace(outcome.SummaryVi) ? outcome.SummaryEn : outcome.SummaryVi)
            : (string.IsNullOrWhiteSpace(outcome.SummaryEn) ? outcome.SummaryVi : outcome.SummaryEn);
        if (!string.IsNullOrWhiteSpace(summary))
        {
            parts.Add(summary);
        }

        if (outcome.ForceKilledRealms.Count > 0)
        {
            var killed = string.Join(", ", outcome.ForceKilledRealms);
            var killedMsg = isVi
                ? $"Season bị buộc dừng: {killed} (có thể mất dữ liệu người chơi chưa lưu)."
                : $"Force-killed season(s): {killed} (unsaved progress may be lost).";
            if (!summary.Contains(killed, StringComparison.OrdinalIgnoreCase))
            {
                parts.Add(killedMsg);
            }
        }

        if (!outcome.DatabaseStopped)
        {
            var dbMsg = isVi
                ? "PostgreSQL chưa dừng an toàn."
                : "PostgreSQL did not stop cleanly.";
            if (!summary.Contains("PostgreSQL", StringComparison.OrdinalIgnoreCase))
            {
                parts.Add(dbMsg);
            }
        }

        if (!string.IsNullOrWhiteSpace(outcome.Error)
            && !parts.Any(p => p.Contains(outcome.Error, StringComparison.OrdinalIgnoreCase)))
        {
            parts.Add(outcome.Error);
        }

        var header = isVi
            ? "HNMO tắt nhưng gặp lỗi:"
            : "HNMO stopped with errors:";
        return parts.Count > 0 ? $"{header}\n{string.Join("\n", parts)}" : header;
    }

    public static string? FormatLastShutdownNotice(TrayLastShutdown? outcome, CultureInfo? culture) =>
        FormatLastShutdownNotice(outcome, culture?.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) == true ? "vi" : "en");

    /// <summary>Result of a tray restore request, distinguishing user cancellation from server errors.</summary>
    public readonly record struct TrayRestoreResponse(
        bool IsSuccess,
        int StatusCode,
        JsonElement? Body,
        string? ErrorMessage,
        bool Cancelled = false);

    public static string? ExtractControlMessageKey(JsonElement? body) =>
        body is { ValueKind: JsonValueKind.Object } obj
        && obj.TryGetProperty("messageKey", out var keyEl)
        && keyEl.ValueKind == JsonValueKind.String
            ? keyEl.GetString()
            : null;

    public static Dictionary<string, object> BuildRestoreRequestBody(
        string fileName,
        string? installId,
        bool allowLegacyUnverified = false,
        bool allowMissingRealms = false,
        bool allowDatabaseNameRemap = false)
    {
        var body = new Dictionary<string, object>(5) { ["fileName"] = fileName };
        if (!string.IsNullOrWhiteSpace(installId))
        {
            body["installId"] = installId;
        }

        if (allowLegacyUnverified)
        {
            body["allowLegacyUnverified"] = true;
        }

        if (allowMissingRealms)
        {
            body["allowMissingRealms"] = true;
        }

        if (allowDatabaseNameRemap)
        {
            body["allowDatabaseNameRemap"] = true;
        }

        return body;
    }

    public static string BuildLegacyUnverifiedRestorePrompt(string fileName, string? serverMessage, string? language = null)
    {
        var headline = L(
            $"'{fileName}' is an older backup, not checksum-verified.\n\nRestore it anyway?",
            $"'{fileName}' là bản sao lưu cũ, chưa được xác minh mã kiểm tra.\n\nVẫn khôi phục?",
            language);
        return string.IsNullOrWhiteSpace(serverMessage) ? headline : $"{headline}\n\n{serverMessage.Trim()}";
    }

    public static string BuildMissingRealmsRestorePrompt(string fileName, string? serverMessage, string? language = null)
    {
        var headline = L(
            $"'{fileName}' lacks a season database that this server has. The seasons it lacks keep today's data.\n\nRestore it anyway?",
            $"'{fileName}' thiếu một cơ sở dữ liệu season mà server này đang có. Các season thiếu sẽ giữ dữ liệu hiện tại.\n\nVẫn khôi phục?",
            language);
        return string.IsNullOrWhiteSpace(serverMessage) ? headline : $"{headline}\n\n{serverMessage.Trim()}";
    }

    public static string BuildDatabaseNameMismatchRestorePrompt(string fileName, string? serverMessage, string? language = null)
    {
        var headline = L(
            $"'{fileName}' was taken from a different database name. Remap it into this server's configured database?\n\nRestore it anyway?",
            $"'{fileName}' được tạo từ một tên cơ sở dữ liệu khác. Ánh xạ nó vào cơ sở dữ liệu hiện tại của server này?\n\nVẫn khôi phục?",
            language);
        return string.IsNullOrWhiteSpace(serverMessage) ? headline : $"{headline}\n\n{serverMessage.Trim()}";
    }

    /// <summary>
    /// Posts <c>/api/control/restore</c>, prompting at most once for <c>legacyBackupUnverified</c>, at most once
    /// for <c>restoreMissingRealms</c>, and at most once for <c>restoreDatabaseNameMismatch</c> (in any order).
    /// </summary>
    public static async Task<TrayRestoreResponse> PostRestoreWithConfirmationsAsync(
        string fileName,
        string? installId,
        Func<Dictionary<string, object>, Task<TrayRestoreResponse>> postAsync,
        Func<string?, bool> confirmLegacyUnverified,
        Func<string?, bool> confirmMissingRealms,
        string? language = null,
        Func<string?, bool>? confirmDatabaseNameRemap = null)
    {
        var allowLegacyUnverified = false;
        var allowMissingRealms = false;
        var allowDatabaseNameRemap = false;
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var body = BuildRestoreRequestBody(fileName, installId, allowLegacyUnverified, allowMissingRealms, allowDatabaseNameRemap);
            var res = await postAsync(body).ConfigureAwait(true);
            if (res.IsSuccess || res.StatusCode != 409)
            {
                return res;
            }

            var messageKey = ExtractControlMessageKey(res.Body);
            if (string.Equals(messageKey, "legacyBackupUnverified", StringComparison.Ordinal) && !allowLegacyUnverified)
            {
                if (!confirmLegacyUnverified(res.ErrorMessage))
                {
                    return new TrayRestoreResponse(false, res.StatusCode, res.Body, null, Cancelled: true);
                }

                allowLegacyUnverified = true;
                continue;
            }

            if (string.Equals(messageKey, "restoreMissingRealms", StringComparison.Ordinal) && !allowMissingRealms)
            {
                if (!confirmMissingRealms(res.ErrorMessage))
                {
                    return new TrayRestoreResponse(false, res.StatusCode, res.Body, null, Cancelled: true);
                }

                allowMissingRealms = true;
                continue;
            }

            if (string.Equals(messageKey, "restoreDatabaseNameMismatch", StringComparison.Ordinal) && !allowDatabaseNameRemap && confirmDatabaseNameRemap is not null)
            {
                if (!confirmDatabaseNameRemap(res.ErrorMessage))
                {
                    return new TrayRestoreResponse(false, res.StatusCode, res.Body, null, Cancelled: true);
                }

                allowDatabaseNameRemap = true;
                continue;
            }

            return res;
        }

        return new TrayRestoreResponse(
            false,
            409,
            null,
            L("Restore confirmation limit reached.", "Đã đạt giới hạn xác nhận khôi phục.", language));
    }

    /// <summary>
    /// Converts a known raw activity/log line into a localized sentence for the host window's Recent Activity list,
    /// returning <c>null</c> for unknown technical lines (which stay in the log file only).
    /// </summary>
    public static string? FormatRecentActivityLine(string? rawMessage, string? language = null)
    {
        if (string.IsNullOrWhiteSpace(rawMessage))
        {
            return null;
        }

        var trimmed = rawMessage.Trim();
        if (string.Equals(trimmed, "HNMO is ready", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "HNMO đã sẵn sàng", StringComparison.OrdinalIgnoreCase))
        {
            return L("HNMO is ready for players.", "HNMO đã sẵn sàng đón người chơi.", language);
        }

        if (trimmed.StartsWith("HNMO is starting", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("HNMO đang khởi động", StringComparison.OrdinalIgnoreCase))
        {
            return L("HNMO is starting up.", "HNMO đang khởi động.", language);
        }

        if (string.Equals(trimmed, "HNMO stopped", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "HNMO đã tắt", StringComparison.OrdinalIgnoreCase))
        {
            return L("HNMO stopped.", "HNMO đã tắt.", language);
        }

        if (trimmed.StartsWith("HNMO is stopping", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("HNMO đang tắt", StringComparison.OrdinalIgnoreCase))
        {
            return L("HNMO is stopping.", "HNMO đang tắt.", language);
        }

        if (trimmed.Contains("restored ", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("Restored backup and database from ", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("Restored configuration files from ", StringComparison.OrdinalIgnoreCase))
        {
            var zipIdx = trimmed.IndexOf("hnmo-backup-", StringComparison.OrdinalIgnoreCase);
            if (zipIdx >= 0)
            {
                var endIdx = trimmed.IndexOf(".zip", zipIdx, StringComparison.OrdinalIgnoreCase);
                if (endIdx > zipIdx)
                {
                    var fileName = trimmed.Substring(zipIdx, (endIdx + 4) - zipIdx);
                    return L(
                        $"Restored save files from backup ({fileName}).",
                        $"Đã khôi phục dữ liệu từ bản sao lưu ({fileName}).",
                        language);
                }
            }

            return L("Restored save files from backup.", "Đã khôi phục dữ liệu từ bản sao lưu.", language);
        }

        if (trimmed.Contains("ConnectServer port ", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("Web readiness", StringComparison.OrdinalIgnoreCase))
        {
            return L("Game server connection is not ready yet.", "Kết nối server game chưa sẵn sàng.", language);
        }

        if (trimmed.StartsWith("Starting ", StringComparison.OrdinalIgnoreCase) && trimmed.EndsWith(" realm.", StringComparison.OrdinalIgnoreCase))
        {
            var realm = trimmed["Starting ".Length..^" realm.".Length];
            return L($"Starting {realm}.", $"Đang bật {realm}.", language);
        }

        if (trimmed.StartsWith("Restarting ", StringComparison.OrdinalIgnoreCase) && trimmed.EndsWith(" realm.", StringComparison.OrdinalIgnoreCase))
        {
            var realm = trimmed["Restarting ".Length..^" realm.".Length];
            return L($"Restarting {realm}.", $"Đang khởi động lại {realm}.", language);
        }

        if (trimmed.StartsWith("Stopped ", StringComparison.OrdinalIgnoreCase) && trimmed.EndsWith(" realm.", StringComparison.OrdinalIgnoreCase))
        {
            var realm = trimmed["Stopped ".Length..^" realm.".Length];
            return L($"Stopped {realm}.", $"Đã tắt {realm}.", language);
        }

        if (string.Equals(trimmed, "Maintenance mode enabled.", StringComparison.OrdinalIgnoreCase))
        {
            return L("Maintenance mode turned on.", "Đã bật chế độ bảo trì.", language);
        }

        if (string.Equals(trimmed, "Players see the Tailscale address.", StringComparison.OrdinalIgnoreCase))
        {
            return L("Players now see the Tailscale address.", "Người chơi nay thấy địa chỉ Tailscale.", language);
        }

        if (string.Equals(trimmed, "Players no longer see the Tailscale address.", StringComparison.OrdinalIgnoreCase))
        {
            return L("Players no longer see the Tailscale address.", "Người chơi không còn thấy địa chỉ Tailscale.", language);
        }

        if (string.Equals(trimmed, "A message was sent to the players from another device.", StringComparison.OrdinalIgnoreCase))
        {
            return L("A message was sent to the players from another device.", "Một thiết bị khác đã gửi thông báo cho người chơi.", language);
        }

        if (trimmed.EndsWith(" was disconnected from another device.", StringComparison.OrdinalIgnoreCase))
        {
            var player = trimmed[..^" was disconnected from another device.".Length];
            return L($"{player} was disconnected by another device.", $"Một thiết bị khác đã ngắt kết nối {player}.", language);
        }

        if (string.Equals(trimmed, "Maintenance mode disabled.", StringComparison.OrdinalIgnoreCase))
        {
            return L("Maintenance mode turned off.", "Đã tắt chế độ bảo trì.", language);
        }

        if (string.Equals(trimmed, "Weekend boost (2x EXP) enabled.", StringComparison.OrdinalIgnoreCase))
        {
            return L("Weekend 2x EXP boost turned on.", "Đã bật nhân đôi EXP cuối tuần.", language);
        }

        if (string.Equals(trimmed, "Weekend boost (2x EXP) disabled.", StringComparison.OrdinalIgnoreCase))
        {
            return L("Weekend 2x EXP boost turned off.", "Đã tắt nhân đôi EXP cuối tuần.", language);
        }

        if (trimmed.StartsWith("Scheduled restart in ", StringComparison.OrdinalIgnoreCase) && trimmed.EndsWith(" min.", StringComparison.OrdinalIgnoreCase))
        {
            var mins = trimmed["Scheduled restart in ".Length..^" min.".Length];
            return L($"Scheduled restart in {mins} min.", $"Đã hẹn khởi động lại sau {mins} phút.", language);
        }

        if (string.Equals(trimmed, "Scheduled restart cancelled.", StringComparison.OrdinalIgnoreCase))
        {
            return L("Scheduled restart cancelled.", "Đã hủy hẹn khởi động lại.", language);
        }

        if (trimmed.StartsWith("Backup completed", StringComparison.OrdinalIgnoreCase))
        {
            return L("Save backup completed.", "Đã sao lưu dữ liệu thành công.", language);
        }

        if (trimmed.StartsWith("Backup without the players' data", StringComparison.OrdinalIgnoreCase))
        {
            return L("Saved settings backup only (database was not saved).", "Chỉ sao lưu được cấu hình (chưa lưu cơ sở dữ liệu).", language);
        }

        return null;
    }
}
