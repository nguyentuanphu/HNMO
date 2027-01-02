// <copyright file="AntiCheatEngine.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AntiCheat;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;

/// <summary>
/// Pure anti-cheat evaluation rules for per-IP connection caps, agility-aware attack interval limits, and rolling strike disconnects.
/// </summary>
public static class AntiCheatEngine
{
    /// <summary>The audit log's action of a violation which was only written down (no kick, ban or block).</summary>
    public const string LoggedOnlyAction = "Logged";

    /// <summary>The audit action of a violation at or over the strike limit: logged only, the player stays connected.</summary>
    public const string OverThresholdAction = "Logged (over strike limit)";

    /// <summary>A pause of this length between two attacks ends an unattended loop.</summary>
    private const double LoopPauseMs = 60_000;

    /// <summary>
    /// Normalizes a raw IP address or endpoint string cleanly.
    /// </summary>
    /// <param name="rawAddress">The input address string.</param>
    /// <returns>Canonical IP string or empty when absent.</returns>
    public static string NormalizeIp(string? rawAddress)
    {
        if (string.IsNullOrWhiteSpace(rawAddress))
        {
            return string.Empty;
        }

        var trimmed = rawAddress.Trim();
        var colon = trimmed.LastIndexOf(':');
        if (colon > 0 && trimmed.Count(c => c == ':') == 1)
        {
            trimmed = trimmed[..colon];
        }

        if (IPAddress.TryParse(trimmed, out var ip))
        {
            return ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4().ToString() : ip.ToString();
        }

        return trimmed;
    }

    /// <summary>Checks whether a normalized IP address represents local loopback.</summary>
    /// <param name="normalizedIp">The normalized IP string.</param>
    /// <returns><see langword="true"/> if loopback.</returns>
    public static bool IsLoopback(string? normalizedIp)
    {
        if (string.IsNullOrWhiteSpace(normalizedIp))
        {
            return false;
        }

        return IPAddress.TryParse(normalizedIp, out var ip) && IPAddress.IsLoopback(ip);
    }

    /// <summary>
    /// Evaluates whether a new connection from <paramref name="candidateIp"/> exceeds <see cref="AntiCheatConfiguration.MaxConnectionsPerIp"/>.
    /// </summary>
    /// <param name="config">Active configuration.</param>
    /// <param name="candidateIp">Normalized candidate IP.</param>
    /// <param name="currentlyConnectedCount">How many players with the same IP are already authenticated/online (excluding candidate).</param>
    /// <returns><see langword="true"/> if connection should be rejected.</returns>
    public static bool ExceedsIpLimit(AntiCheatConfiguration config, string candidateIp, int currentlyConnectedCount)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (!config.Enabled || config.MaxConnectionsPerIp <= 0 || string.IsNullOrWhiteSpace(candidateIp))
        {
            return false;
        }

        if (config.ExemptLoopbackFromIpLimit && IsLoopback(candidateIp))
        {
            return false;
        }

        return currentlyConnectedCount >= config.MaxConnectionsPerIp;
    }

    /// <summary>
    /// Computes the minimum allowed milliseconds between consecutive player attacks given base attack speed / agility.
    /// </summary>
    /// <param name="config">Active configuration.</param>
    /// <param name="attackSpeedStat">Current attack speed attribute value.</param>
    /// <returns>The allowed minimum millisecond interval.</returns>
    public static double ComputeMinAttackIntervalMs(AntiCheatConfiguration config, double attackSpeedStat)
    {
        ArgumentNullException.ThrowIfNull(config);
        var speed = Math.Max(0, attackSpeedStat);
        var effectiveFloor = speed > 200.0
            ? config.MinimumAttackIntervalFloorMs * (200.0 / speed)
            : config.MinimumAttackIntervalFloorMs;
        var rawMs = Math.Max(effectiveFloor, config.BaseMinAttackIntervalMs - (speed * 0.45));
        return Math.Max(effectiveFloor * 0.7, rawMs * config.LatencyToleranceFactor);
    }

    /// <summary>
    /// Checks whether an attack delta violates the computed minimum interval, and prunes/counts strikes in the rolling window.
    /// </summary>
    /// <param name="config">Active configuration.</param>
    /// <param name="elapsedMs">Elapsed milliseconds since prior attack (<c>null</c> for first attack).</param>
    /// <param name="attackSpeedStat">Player attack speed attribute.</param>
    /// <param name="agilityStat">Player total agility attribute.</param>
    /// <param name="strikeTimestampsUtc">Mutable list of recent violation timestamps for this player.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <returns>Evaluation outcome indicating violation type and whether the strike limit is reached (log only).</returns>
    public static (bool IsViolation, string ViolationType, string Reason, bool OverThreshold) EvaluateAttack(
        AntiCheatConfiguration config,
        double? elapsedMs,
        double attackSpeedStat,
        double agilityStat,
        List<DateTime> strikeTimestampsUtc,
        DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(strikeTimestampsUtc);

        if (!config.Enabled)
        {
            return (false, string.Empty, string.Empty, false);
        }

        var cutoff = nowUtc.AddMinutes(-Math.Max(1, config.StrikeWindowMinutes));
        strikeTimestampsUtc.RemoveAll(t => t < cutoff);

        string violationType = string.Empty;
        string reason = string.Empty;

        if (config.EnableHitHackAgilityCheck && agilityStat > config.HitHackMaxAgility)
        {
            violationType = "AgilityCap";
            reason = $"Agility {agilityStat:0} exceeded HitHackMaxAgility ({config.HitHackMaxAgility}).";
        }
        else if (config.EnableAttackFrequencyCheck && elapsedMs.HasValue)
        {
            var minAllowed = ComputeMinAttackIntervalMs(config, attackSpeedStat);
            if (elapsedMs.Value < minAllowed)
            {
                violationType = "AttackRate";
                reason = $"Attack interval {elapsedMs.Value:0.0}ms below minimum {minAllowed:0.0}ms (Speed={attackSpeedStat:0}).";
            }
        }

        if (string.IsNullOrEmpty(violationType))
        {
            return (false, string.Empty, string.Empty, false);
        }

        strikeTimestampsUtc.Add(nowUtc);

        // Only the last strikes up to the limit matter: a client which attacks too fast for hours doesn't grow the list.
        var keep = Math.Max(config.StrikesBeforeDisconnect, 0) + 1;
        if (strikeTimestampsUtc.Count > keep)
        {
            strikeTimestampsUtc.RemoveRange(0, strikeTimestampsUtc.Count - keep);
        }

        var overThreshold = config.StrikesBeforeDisconnect > 0 && strikeTimestampsUtc.Count >= config.StrikesBeforeDisconnect;
        return (true, violationType, reason, overThreshold);
    }

    /// <summary>
    /// Evaluates whether recent attack intervals show robotic zero-variance cadence (flag-only, never disconnects).
    /// </summary>
    /// <param name="config">Active configuration.</param>
    /// <param name="recentIntervalsMs">Recent consecutive inter-attack intervals in milliseconds.</param>
    /// <returns>Whether bot-like play is flagged, with the reason in English and Vietnamese.</returns>
    public static AntiCheatFlagResult EvaluateBotLikeCadence(
        AntiCheatConfiguration config,
        IReadOnlyList<double> recentIntervalsMs)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(recentIntervalsMs);

        if (!config.Enabled || !config.DetectBotLikePlay)
        {
            return AntiCheatFlagResult.None;
        }

        var window = Math.Clamp(config.BotLikeSampleWindow, 4, 100);
        if (recentIntervalsMs.Count < window)
        {
            return AntiCheatFlagResult.None;
        }

        var min = double.MaxValue;
        var max = double.MinValue;
        var sum = 0.0;

        // From the newest back: ordinary play ends the loop after a few intervals.
        var maxSpread = Math.Max(0.0, config.BotLikeMaxJitterMs);
        for (var i = recentIntervalsMs.Count - 1; i >= recentIntervalsMs.Count - window; i--)
        {
            var interval = recentIntervalsMs[i];
            min = Math.Min(min, interval);
            max = Math.Max(max, interval);
            if (interval is < 100.0 or > 5000.0 || max - min > maxSpread)
            {
                return AntiCheatFlagResult.None;
            }

            sum += interval;
        }

        var spread = max - min;
        var mean = sum / window;
        return new AntiCheatFlagResult(
            true,
            string.Create(CultureInfo.InvariantCulture, $"Robotic attack cadence: {window} consecutive attacks with {spread:0.0}ms spread (mean {mean:0.0}ms)."),
            string.Create(CultureInfo.InvariantCulture, $"Nhịp đánh như máy: {window} đòn liên tiếp chỉ lệch nhau {spread:0.0}ms (trung bình {mean:0.0}ms)."));
    }

    /// <summary>
    /// Counts one client packet and evaluates whether several windows in a row went over the limit (flag-only, never disconnects).
    /// It runs for every packet of a player, so it only counts until a window ends.
    /// </summary>
    /// <param name="config">Active configuration.</param>
    /// <param name="nowMs">The time in milliseconds of a clock which never jumps.</param>
    /// <param name="state">The player's packet counter.</param>
    /// <returns>Whether a sustained packet flood is flagged, with the reason in English and Vietnamese.</returns>
    public static AntiCheatFlagResult EvaluatePacketFlood(AntiCheatConfiguration config, long nowMs, PacketFloodState state)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(state);

        if (!config.Enabled || !config.DetectPacketFlood)
        {
            return AntiCheatFlagResult.None;
        }

        if (state.WindowStartMs is not { } windowStart)
        {
            state.WindowStartMs = nowMs;
            state.PacketsInWindow = 1;
            return AntiCheatFlagResult.None;
        }

        var windowSeconds = Math.Clamp(config.PacketFloodWindowSeconds, 1, 60);
        var windowMs = windowSeconds * 1000L;
        var elapsedMs = nowMs - windowStart;
        if (elapsedMs < windowMs)
        {
            state.PacketsInWindow++;
            return AntiCheatFlagResult.None;
        }

        var maxPackets = Math.Clamp(config.PacketFloodMaxPacketsPerWindow, 10, 2000);
        var sustainedWindows = Math.Clamp(config.PacketFloodSustainedWindows, 1, 20);
        var previousCount = state.PacketsInWindow;
        state.OverLimitWindows = previousCount > maxPackets ? state.OverLimitWindows + 1 : 0;
        var streak = state.OverLimitWindows;

        // A whole quiet window before this packet: the next windows don't follow the ones before.
        if (elapsedMs >= windowMs * 2 || streak >= sustainedWindows)
        {
            state.OverLimitWindows = 0;
        }

        state.WindowStartMs = nowMs;
        state.PacketsInWindow = 1;

        return streak < sustainedWindows
            ? AntiCheatFlagResult.None
            : new AntiCheatFlagResult(
                true,
                $"Sustained packet flood: {streak} windows of {windowSeconds}s in a row over {maxPackets} packets (last window: {previousCount}).",
                $"Gửi gói tin dồn dập kéo dài: {streak} khoảng {windowSeconds} giây liên tiếp vượt {maxPackets} gói (khoảng cuối: {previousCount}).");
    }

    /// <summary>
    /// Returns whether <paramref name="player"/> is exempt from the attack rhythm checks: the game's own auto play is on,
    /// or the server plays the character itself (offline levelling, bots, templates).
    /// </summary>
    /// <param name="player">The player to check.</param>
    /// <returns><see langword="true"/> if its attacks may be regular.</returns>
    public static bool IsPlayedByTheGame(Player? player)
        => player is null
           || player is Bots.BotPlayer
           || player is Offline.OfflinePlayer
           || Bots.BotFairnessRules.IsBot(player)
           || player.IsTemplatePlayer
           || (player.Attributes?[Attributes.Stats.IsMuHelperActive] ?? 0) > 0;

    /// <summary>
    /// Evaluates whether a player without auto play repeats its attacks at the same rhythm for a very long time
    /// (flag-only, never disconnects).
    /// </summary>
    /// <remarks>
    /// The attacks are looked at in groups of <see cref="AntiCheatConfiguration.UnattendedLoopSampleWindow"/>. In a robotic
    /// group nearly every interval equals the one before; a few may differ (the next target, a slow network moment), else a
    /// loop of hours would never be complete. One group with an ordinary rhythm, or a pause of a minute, starts the time again.
    /// </remarks>
    /// <param name="config">Active configuration.</param>
    /// <param name="isPlayedByTheGame">Whether the game plays the character (see <see cref="IsPlayedByTheGame"/>).</param>
    /// <param name="nowMs">The time in milliseconds of a clock which never jumps.</param>
    /// <param name="intervalMs">The time since the attack before; <c>null</c> for the first one.</param>
    /// <param name="state">The player's loop state.</param>
    /// <returns>Whether an unattended loop is flagged, with the reason in English and Vietnamese.</returns>
    public static AntiCheatFlagResult EvaluateUnattendedLoop(
        AntiCheatConfiguration config,
        bool isPlayedByTheGame,
        long nowMs,
        double? intervalMs,
        UnattendedLoopState state)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(state);

        if (!config.Enabled || !config.DetectUnattendedLoop || isPlayedByTheGame)
        {
            state.Restart(null);
            return AntiCheatFlagResult.None;
        }

        if (intervalMs is not { } interval || interval > LoopPauseMs || state.LoopStartMs is null)
        {
            state.Restart(nowMs);
            return AntiCheatFlagResult.None;
        }

        var isRegular = state.PreviousIntervalMs is not { } previous
                        || Math.Abs(interval - previous) <= Math.Max(0.0, config.UnattendedLoopMaxJitterMs);
        state.PreviousIntervalMs = interval;
        state.Samples++;
        state.IrregularSamples += isRegular ? 0 : 1;

        var window = Math.Clamp(config.UnattendedLoopSampleWindow, 10, 500);
        if (state.Samples < window)
        {
            return AntiCheatFlagResult.None;
        }

        var irregular = state.IrregularSamples;
        state.Samples = 0;
        state.IrregularSamples = 0;
        if (irregular > window / 10)
        {
            state.Restart(nowMs);
            return AntiCheatFlagResult.None;
        }

        var minutes = (nowMs - state.LoopStartMs.Value) / 60000.0;
        if (minutes < Math.Clamp(config.UnattendedLoopMinMinutes, 5, 1440))
        {
            return AntiCheatFlagResult.None;
        }

        return new AntiCheatFlagResult(
            true,
            string.Create(CultureInfo.InvariantCulture, $"The same attack rhythm for {minutes:0} minutes without a break and without Auto play."),
            string.Create(CultureInfo.InvariantCulture, $"Cùng một nhịp đánh suốt {minutes:0} phút không nghỉ và không bật Tự động chơi."));
    }

    /// <summary>
    /// Evaluates whether more game windows of one computer are online than the host allows (flag-only, never disconnects).
    /// Within the allowed number nobody is flagged, also not when another window of that computer was.
    /// </summary>
    /// <param name="config">Active configuration.</param>
    /// <param name="usage">The game windows of the player's computer.</param>
    /// <returns>Whether the computer is over its limit, with the reason in English and Vietnamese.</returns>
    public static AntiCheatFlagResult EvaluateMultiWindowCorrelation(AntiCheatConfiguration config, PcUsage usage)
    {
        ArgumentNullException.ThrowIfNull(config);

        if (!config.Enabled || !config.DetectMultiWindowCorrelation || !usage.IsOverLimit)
        {
            return AntiCheatFlagResult.None;
        }

        var peers = usage.FlaggedPeers;
        return new AntiCheatFlagResult(
            true,
            $"{usage.Windows} game windows on one computer (allowed: {usage.MaxWindows})." + (peers > 0 ? $" {peers} of the others also flagged for bot-like play." : string.Empty),
            $"{usage.Windows} cửa sổ game trên cùng một máy (cho phép: {usage.MaxWindows})." + (peers > 0 ? $" {peers} cửa sổ khác cũng bị đánh dấu chơi như bot." : string.Empty));
    }
}
