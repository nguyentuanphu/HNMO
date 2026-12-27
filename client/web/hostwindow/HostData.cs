// <copyright file="HostData.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.HostWindow;

using System.Text.Json;
using HNMO.Tray;

/// <summary>One season as HNMO reports it.</summary>
internal sealed record RealmRow(string Season, string Name, string State, int Online, int? Elapsed, string? DownReason, string? ClosedPortsEn = null, string? ClosedPortsVi = null, bool NotOpen = false, bool OnlineKnown = true, bool Visible = true)
{
    /// <summary>Gets a value indicating whether the season runs or is on its way up.</summary>
    public bool IsUp => this.State is "ready" or "starting" or "restarting";
}

/// <summary>The "Starts with HNMO" switch of one season.</summary>
internal sealed record SwitchRow(string Season, bool Enabled, bool CanToggle, string? ReasonEn, string? ReasonVi, IReadOnlyList<string> Restarts)
{
    public string? Reason(string language) => language == "vi" ? this.ReasonVi ?? this.ReasonEn : this.ReasonEn ?? this.ReasonVi;
}

/// <summary>One backup file.</summary>
internal sealed record BackupRow(string FileName, long SizeBytes, string Created, bool HasDump);

/// <summary>One player who is online.</summary>
internal sealed record PlayerRow(string Name, string Season, string Map);

/// <summary>How far a start of HNMO is.</summary>
internal sealed record StartupState(string? Stage, int Percent, string? Phase, string? Text, bool FirstRun, int Elapsed, string? Error);

/// <summary>One recent event reported by HNMO.</summary>
internal sealed record EventRow(string? Time, string Message);

/// <summary>What the window shows, read from <c>/api/control/host-window/summary</c> with the same rules as the Windows window.</summary>
internal sealed class HostData
{
    public string GameName { get; private init; } = "HenryN Mu Online";

    public string? LogoUrl { get; private init; }

    public string WindowTheme { get; private init; } = "green";

    public bool HasCustomBrand { get; private init; }

    public string? AccentColor { get; private init; }

    public string? BackgroundColor { get; private init; }

    public string? PanelColor { get; private init; }

    public string? TextColor { get; private init; }

    public string Version { get; private init; } = "—";

    public int? Uptime { get; private set; }

    public string? ServerTime { get; private set; }

    public string? TimeZone { get; private set; }

    public bool? Maintenance { get; set; }

    public bool? WeekendBoost { get; set; }

    public string? InterruptedRestoreId { get; private init; }

    public string? InterruptedRestoreTime { get; private init; }

    public bool DatabaseUp { get; private init; }

    public bool WebGameReady { get; private init; }

    public string? WebGameReason { get; private init; }

    public bool? HostAccountReady { get; private init; }

    public StartupState? Startup { get; private init; }

    public bool DesktopReady { get; private set; }

    public double? RamUsedMb { get; private init; }

    public double? FreeDiskGb { get; private init; }

    public bool LowDisk { get; private init; }

    public string LanUrl { get; private init; } = "—";

    public string? InternetUrl { get; private init; }

    public string? TailscaleUrl { get; private init; }

    /// <summary>Gets or sets the addresses for phones with their QR codes.</summary>
    public PhoneAddresses Phone { get; set; } = PhoneAddresses.None;

    public int Online { get; private set; }

    public List<PlayerRow> Players { get; } = [];

    public List<RealmRow> Realms { get; } = [];

    public List<SwitchRow> Switches { get; } = [];

    public List<BackupRow> Backups { get; private init; } = [];

    public BackupRow? LastBackup { get; private init; }

    public List<EventRow> Events { get; } = [];

    /// <summary>Gets or sets when a planned restart begins; <c>null</c> without one.</summary>
    public DateTimeOffset? RestartAt { get; set; }

    /// <summary>Reads a summary. What it doesn't say about the two switches is kept from <paramref name="before"/>.</summary>
    /// <param name="root">The summary.</param>
    /// <param name="before">What was shown before.</param>
    /// <returns>The data.</returns>
    public static HostData Read(JsonElement root, HostData? before)
    {
        var addresses = Part(root, "addresses");
        var disk = Part(root, "disk");
        var startup = Part(root, "startup");
        var backups = ReadBackups(root);
        var data = new HostData
        {
            GameName = Text(root, "gameName") is { } name && !string.IsNullOrWhiteSpace(name) ? name.Trim() : "HenryN Mu Online",
            LogoUrl = Text(root, "logoUrl"),
            WindowTheme = HNMO.Tray.HostWindowTheme.NormalizePresetKey(Text(root, "windowTheme")),
            HasCustomBrand = Flag(root, "hasCustomBrand") == true,
            AccentColor = Text(root, "accentColor"),
            BackgroundColor = Text(root, "backgroundColor"),
            PanelColor = Text(root, "panelColor"),
            TextColor = Text(root, "textColor"),
            Version = Text(root, "version") ?? "—",
            InterruptedRestoreId = Text(root, "interruptedRestoreId"),
            InterruptedRestoreTime = Text(root, "interruptedRestoreTime"),
            DatabaseUp = Flag(root, "database") == true,
            WebGameReady = Flag(root, "webGame") == true,
            WebGameReason = Text(root, "webGameReason"),
            HostAccountReady = Flag(root, "hostAccountReady"),
            Startup = startup is { } s ? new StartupState(Text(s, "stage"), Number(s, "percent") ?? 0, Text(s, "phase"), Text(s, "text"), Flag(s, "firstRun") == true, Number(s, "elapsedSeconds") ?? 0, Text(s, "error")) : null,
            RamUsedMb = root.TryGetProperty("ramUsedMb", out var ram) && ram.ValueKind == JsonValueKind.Number ? ram.GetDouble() : null,
            FreeDiskGb = disk is { } d && d.TryGetProperty("freeDriveBytes", out var free) && free.ValueKind == JsonValueKind.Number && free.TryGetInt64(out var bytes) ? bytes / (1024.0 * 1024.0 * 1024.0) : null,
            LowDisk = disk is { } low && Flag(low, "isLowDisk") == true,
            LanUrl = (addresses is { } a ? Text(a, "lanUrl") : null) ?? "—",
            TailscaleUrl = addresses is { } t ? Text(t, "tailscaleUrl") : null,
            Phone = PhoneAddresses.Read(root),
            InternetUrl = addresses is { } i ? Text(i, "internetUrl") : null,
            Backups = backups,
            LastBackup = backups.FirstOrDefault() ?? (Part(root, "lastBackup") is { } last ? ReadBackup(last) : null),
        };
        data.ReadSnapshots(root, before);
        data.ReadRealms(root);
        foreach (var e in Items(root, "recentEvents"))
        {
            if (Text(e, "message") is { } message && !string.IsNullOrWhiteSpace(message))
            {
                data.Events.Add(new EventRow(Text(e, "time"), message));
            }
        }

        if (Part(root, "scheduledRestart") is { } restart && Flag(restart, "active") == true)
        {
            data.RestartAt = DateTimeOffset.TryParse(Text(restart, "targetUtc"), out var target)
                ? target
                : DateTimeOffset.UtcNow.AddSeconds(Math.Max(0, Number(restart, "remainingSeconds") ?? 0));
        }

        return data;
    }

    public static List<BackupRow> ReadBackups(JsonElement root) => [.. Items(root, "backups").Select(ReadBackup).OfType<BackupRow>()];

    internal static string? Text(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    internal static int? Number(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;

    internal static bool? Flag(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;

    internal static JsonElement? Part(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : null;

    internal static IEnumerable<JsonElement> Items(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];

    private static BackupRow? ReadBackup(JsonElement b) => Text(b, "fileName") is { } file && !string.IsNullOrWhiteSpace(file)
        ? new BackupRow(file, b.TryGetProperty("sizeBytes", out var size) && size.ValueKind == JsonValueKind.Number && size.TryGetInt64(out var n) ? n : 0, Text(b, "createdSydney") ?? string.Empty, Flag(b, "hasDatabaseDump") == true)
        : null;

    private void ReadSnapshots(JsonElement root, HostData? before)
    {
        var maintenance = Flag(root, "maintenanceMode");
        var boost = Flag(root, "weekendBoost");
        var any = false;
        foreach (var s in Items(root, "snapshots"))
        {
            any = true;
            var season = Text(s, "realm") ?? "s6";
            this.Online += Number(s, "onlineCount") ?? 0;
            this.Uptime ??= Number(s, "uptimeSeconds");
            this.ServerTime ??= Text(s, "serverTime");
            this.TimeZone ??= Text(s, "timeZone");
            maintenance = maintenance == true || Flag(s, "maintenanceMode") == true;
            boost = boost == true || Flag(s, "weekendBoost") == true;
            this.Players.AddRange(Items(s, "players").Select(p => new PlayerRow(Text(p, "name") ?? "—", Text(p, "season") ?? season, Text(p, "map") ?? "—")));
        }

        this.Maintenance = any || maintenance == true ? maintenance == true : before?.Maintenance ?? maintenance;
        this.WeekendBoost = any || boost == true ? boost == true : before?.WeekendBoost ?? boost;
    }

    private void ReadRealms(JsonElement root)
    {
        var online = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in Items(root, "snapshots"))
        {
            online[Text(s, "realm") ?? "s6"] = Number(s, "onlineCount") ?? 0;
        }

        foreach (var r in Items(root, "realmStatuses"))
        {
            var season = Text(r, "season") ?? string.Empty;
            this.Realms.Add(new RealmRow(season, Text(r, "name") ?? season, Text(r, "state") ?? "off", Number(r, "onlineCount") ?? online.GetValueOrDefault(season), Number(r, "elapsedSeconds"), Text(r, "downReason"), Text(r, "closedPortsEn"), Text(r, "closedPortsVi"), Flag(r, "notOpen") == true, Flag(r, "onlineKnown") != false, Flag(r, "visible") != false));
        }

        foreach (var s in Items(root, "realmSwitches"))
        {
            if (Text(s, "season") is { Length: > 0 } season)
            {
                this.Switches.Add(new SwitchRow(season, Flag(s, "enabled") == true, Flag(s, "canToggle") == true, Text(s, "reasonEn"), Text(s, "reasonVi"),
                    s.TryGetProperty("restarts", out var restarts) && restarts.ValueKind == JsonValueKind.Array
                        ? restarts.EnumerateArray().Where(r => r.ValueKind == JsonValueKind.String).Select(r => r.GetString()!).ToArray()
                        : []));
            }
        }

        this.Online = Math.Max(this.Online, this.Realms.Sum(r => r.Online));
        this.DesktopReady = Flag(root, "desktopReady") ?? this.Realms.Any(r => r.State == "ready");
    }
}
