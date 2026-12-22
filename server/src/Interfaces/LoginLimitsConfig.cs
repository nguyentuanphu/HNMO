// <copyright file="LoginLimitsConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.IO;
using System.Net;
using System.Text.Json;

/// <summary>Per-IP exception entry for unified login limits (C5).</summary>
public sealed class LoginLimitException
{
    /// <summary>Gets or sets the exempted IP address.</summary>
    public string Ip { get; set; } = string.Empty;

    /// <summary>Gets or sets the maximum game windows allowed for this IP (0 = unlimited).</summary>
    public int Limit { get; set; } = 8;

    /// <summary>Gets or sets an optional host note (e.g. gaming cafe).</summary>
    public string Note { get; set; } = string.Empty;
}

/// <summary>Unified login limit settings replacing per-IP plugin &amp; ConnectServer duplicate caps (C5).</summary>
public sealed class LoginLimitsSettings
{
    /// <summary>
    /// What happens over the limit per IP while the host hasn't chosen: <c>"log"</c> (only mark) or <c>"block"</c>. This line
    /// is the only place of that default; a saved choice always stays.
    /// </summary>
    public const string DefaultOverLimitMode = "log";

    /// <summary>Gets or sets maximum simultaneous game windows per IP address (default 3, 0 = no limit).</summary>
    public int MaxWindowsPerIp { get; set; } = 3;

    /// <summary>Gets or sets maximum simultaneous game windows per PC, by the id the browser or desktop client sends (default 3, 0 = no limit).</summary>
    public int MaxWindowsPerPc { get; set; } = 3;

    /// <summary>Gets or sets behavior when over the limit per IP: <c>"block"</c> (block and tell player why) or <c>"log"</c> (allow and write to log).</summary>
    public string OverLimitMode { get; set; } = DefaultOverLimitMode;

    /// <summary>
    /// Gets or sets behavior when over the limit per PC: <c>"log"</c> (allow, write to log and mark the player for review) or
    /// <c>"block"</c>. The host has to choose to block: settings saved before this one existed only mark too.
    /// </summary>
    public string PcOverLimitMode { get; set; } = "log";

    /// <summary>Gets or sets a value indicating whether the host's own PC (loopback / host machine) is exempt.</summary>
    public bool ExemptHostPc { get; set; } = true;

    /// <summary>Gets or sets per-IP exceptions with custom limits and notes.</summary>
    public List<LoginLimitException> Exceptions { get; set; } = [];
}

/// <summary>Result of evaluating a new game window login against <see cref="LoginLimitsSettings"/>.</summary>
/// <param name="Allowed">Whether the login should be allowed.</param>
/// <param name="Exceeded">Whether a limit was exceeded.</param>
/// <param name="ShouldLog">Whether an audit entry should be written.</param>
/// <param name="EffectiveLimit">The effective limit applied (0 = unlimited).</param>
/// <param name="ReasonEn">English explanation for the player or audit log.</param>
/// <param name="ReasonVi">Vietnamese explanation for the player or audit log.</param>
public sealed record LoginLimitDecision(
    bool Allowed,
    bool Exceeded,
    bool ShouldLog,
    int EffectiveLimit,
    string ReasonEn,
    string ReasonVi);

/// <summary>Thread-safe persistence and live statistics for unified login limits (C5).</summary>
public static class LoginLimitsStore
{
    /// <summary>Default settings file name under <c>save/</c>.</summary>
    public const string FileName = "login-limits.json";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly object Gate = new();
    private static int _blockedToday;
    private static DateOnly _blockedDate = DateOnly.FromDateTime(DateTime.UtcNow);

    /// <summary>
    /// Optional runtime feature gate check for <c>enterprise-security:connection-limits</c>.
    /// When set and returning <see langword="false"/>, <see cref="Evaluate"/> permits logins without limit enforcement.
    /// </summary>
    public static Func<bool>? IsConnectionLimitsFeatureEnabled { get; set; }

    /// <summary>Resolves the <c>save/login-limits.json</c> path from the application base directory.</summary>
    /// <param name="baseDirectory">Application base directory.</param>
    /// <returns>The resolved file path.</returns>
    public static string ResolveDefaultPath(string baseDirectory)
    {
        var saveDir = Path.GetFullPath(Path.Combine(baseDirectory, "..", "save"));
        return Path.Combine(saveDir, FileName);
    }

    /// <summary>Loads login limit settings from disk or returns defaults.</summary>
    /// <param name="path">Settings file path.</param>
    /// <returns>Loaded or default <see cref="LoginLimitsSettings"/>.</returns>
    public static LoginLimitsSettings Load(string path) => TryLoad(path) ?? new LoginLimitsSettings();

    /// <summary>Loads the saved login limit settings.</summary>
    /// <param name="path">Settings file path.</param>
    /// <returns>The saved settings; <see langword="null"/> when there are none or the file can't be read.</returns>
    public static LoginLimitsSettings? TryLoad(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var loaded = JsonSerializer.Deserialize<LoginLimitsSettings>(File.ReadAllText(path));
                if (loaded is not null)
                {
                    loaded.Exceptions ??= [];
                    loaded.MaxWindowsPerIp = Math.Clamp(loaded.MaxWindowsPerIp, 0, 500);
                    loaded.MaxWindowsPerPc = Math.Clamp(loaded.MaxWindowsPerPc, 0, 500);
                    loaded.OverLimitMode = loaded.OverLimitMode?.ToLowerInvariant() is "log" or "block" ? loaded.OverLimitMode.ToLowerInvariant() : LoginLimitsSettings.DefaultOverLimitMode;
                    loaded.PcOverLimitMode = string.Equals(loaded.PcOverLimitMode, "block", StringComparison.OrdinalIgnoreCase) ? "block" : "log";
                    return loaded;
                }
            }
        }
        catch
        {
        }

        return null;
    }

    /// <summary>Saves login limit settings atomically to disk.</summary>
    /// <param name="path">Target file path.</param>
    /// <param name="settings">Settings to persist.</param>
    public static void Save(string path, LoginLimitsSettings settings)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(settings, JsonOptions));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Normalizes an IP address string.</summary>
    /// <param name="rawIp">Raw IP string.</param>
    /// <returns>Normalized IP string.</returns>
    public static string NormalizeIp(string? rawIp)
    {
        if (string.IsNullOrWhiteSpace(rawIp))
        {
            return string.Empty;
        }

        var trimmed = rawIp.Trim();
        if (IPAddress.TryParse(trimmed, out var parsed))
        {
            return parsed.IsIPv4MappedToIPv6 ? parsed.MapToIPv4().ToString() : parsed.ToString();
        }

        return trimmed;
    }

    /// <summary>Returns whether an IP address is loopback.</summary>
    /// <param name="ip">Normalized or raw IP address.</param>
    /// <returns><c>true</c> for loopback addresses.</returns>
    public static bool IsLoopback(string? ip) =>
        IPAddress.TryParse(NormalizeIp(ip), out var parsed) && IPAddress.IsLoopback(parsed);

    /// <summary>Increments the blocked-today counter (resets at UTC midnight).</summary>
    public static void RecordBlocked()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        lock (Gate)
        {
            if (_blockedDate != today)
            {
                _blockedDate = today;
                _blockedToday = 0;
            }

            _blockedToday++;
        }
    }

    /// <summary>Gets the number of blocked logins today.</summary>
    /// <returns>Blocked count today.</returns>
    public static int GetBlockedToday()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        lock (Gate)
        {
            if (_blockedDate != today)
            {
                _blockedDate = today;
                _blockedToday = 0;
            }

            return _blockedToday;
        }
    }

    /// <summary>Resets the blocked-today counter (tests only).</summary>
    internal static void ResetBlockedTodayForTests()
    {
        lock (Gate)
        {
            _blockedDate = DateOnly.FromDateTime(DateTime.UtcNow);
            _blockedToday = 0;
        }
    }

    /// <summary>Evaluates whether a new game window login is allowed under the unified login limits.</summary>
    /// <param name="settings">Active login limit settings.</param>
    /// <param name="rawIp">Client IP address.</param>
    /// <param name="machineId">Optional desktop client machine identifier.</param>
    /// <param name="otherSameIpCount">Existing active windows from the same IP.</param>
    /// <param name="otherSamePcCount">Existing active windows from the same machine id.</param>
    /// <param name="isHostMachine">Whether the caller is the host's own machine.</param>
    /// <returns>The <see cref="LoginLimitDecision"/>.</returns>
    public static LoginLimitDecision Evaluate(
        LoginLimitsSettings settings,
        string? rawIp,
        string? machineId,
        int otherSameIpCount,
        int otherSamePcCount = 0,
        bool isHostMachine = false)
        => Evaluate(settings, rawIp, machineId, otherSameIpCount, otherSamePcCount, isHostMachine, IsConnectionLimitsFeatureEnabled);

    /// <summary>Evaluates whether a new game window login is allowed under the unified login limits with an explicit feature check.</summary>
    /// <param name="settings">Active login limit settings.</param>
    /// <param name="rawIp">Client IP address.</param>
    /// <param name="machineId">Optional desktop client machine identifier.</param>
    /// <param name="otherSameIpCount">Existing active windows from the same IP.</param>
    /// <param name="otherSamePcCount">Existing active windows from the same machine id.</param>
    /// <param name="isHostMachine">Whether the caller is the host's own machine.</param>
    /// <param name="featureEnabledCheck">Optional check indicating whether connection limits are feature-enabled.</param>
    /// <returns>The <see cref="LoginLimitDecision"/>.</returns>
    public static LoginLimitDecision Evaluate(
        LoginLimitsSettings settings,
        string? rawIp,
        string? machineId,
        int otherSameIpCount,
        int otherSamePcCount,
        bool isHostMachine,
        Func<bool>? featureEnabledCheck)
    {
        if (featureEnabledCheck is not null && !featureEnabledCheck())
        {
            return new LoginLimitDecision(true, false, false, 0, string.Empty, string.Empty);
        }

        var ip = NormalizeIp(rawIp);
        if (settings.ExemptHostPc && (isHostMachine || IsLoopback(ip)))
        {
            return new LoginLimitDecision(true, false, false, 0, string.Empty, string.Empty);
        }

        var exception = !string.IsNullOrEmpty(ip)
            ? settings.Exceptions.FirstOrDefault(e => string.Equals(NormalizeIp(e.Ip), ip, StringComparison.Ordinal))
            : null;
        var ipLimit = exception?.Limit ?? settings.MaxWindowsPerIp;

        var ipExceeded = ipLimit > 0 && !string.IsNullOrEmpty(ip) && otherSameIpCount >= ipLimit;
        var pcExceeded = exception is null && settings.MaxWindowsPerPc > 0 && !string.IsNullOrWhiteSpace(machineId) && otherSamePcCount >= settings.MaxWindowsPerPc;

        if (!ipExceeded && !pcExceeded)
        {
            return new LoginLimitDecision(true, false, false, ipLimit, string.Empty, string.Empty);
        }

        // Each limit has its own mode. The player hears about the one that blocks.
        var isBlockedByIp = ipExceeded && !string.Equals(settings.OverLimitMode, "log", StringComparison.OrdinalIgnoreCase);
        var isBlockedByPc = pcExceeded && string.Equals(settings.PcOverLimitMode, "block", StringComparison.OrdinalIgnoreCase);
        var isAboutIp = ipExceeded && (isBlockedByIp || !isBlockedByPc);
        var effectiveLimit = isAboutIp ? ipLimit : settings.MaxWindowsPerPc;
        var reasonEn = isAboutIp
            ? $"Login limit reached: maximum {effectiveLimit} game windows per IP address."
            : $"Login limit reached: maximum {effectiveLimit} game windows per PC.";
        var reasonVi = isAboutIp
            ? $"Đã đạt giới hạn đăng nhập: tối đa {effectiveLimit} cửa sổ game trên mỗi địa chỉ IP."
            : $"Đã đạt giới hạn đăng nhập: tối đa {effectiveLimit} cửa sổ game trên mỗi máy tính.";

        return new LoginLimitDecision(!isBlockedByIp && !isBlockedByPc, true, true, effectiveLimit, reasonEn, reasonVi);
    }
}
