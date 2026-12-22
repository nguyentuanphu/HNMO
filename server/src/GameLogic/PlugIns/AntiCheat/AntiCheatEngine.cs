// <copyright file="AntiCheatEngine.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AntiCheat;

using System;
using System.Collections.Generic;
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
        var rawMs = Math.Max(config.MinimumAttackIntervalFloorMs, config.BaseMinAttackIntervalMs - (speed * 0.45));
        return Math.Max(config.MinimumAttackIntervalFloorMs * 0.7, rawMs * config.LatencyToleranceFactor);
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
        var overThreshold = config.StrikesBeforeDisconnect > 0 && strikeTimestampsUtc.Count >= config.StrikesBeforeDisconnect;
        return (true, violationType, reason, overThreshold);
    }

    /// <summary>
    /// Evaluates whether recent attack intervals show robotic zero-variance cadence (flag-only, never disconnects).
    /// </summary>
    /// <param name="config">Active configuration.</param>
    /// <param name="recentIntervalsMs">Recent consecutive inter-attack intervals in milliseconds.</param>
    /// <returns>Whether bot-like play is flagged and a human-readable reason.</returns>
    public static (bool IsFlagged, string Reason) EvaluateBotLikeCadence(
        AntiCheatConfiguration config,
        IReadOnlyList<double> recentIntervalsMs)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(recentIntervalsMs);

        if (!config.Enabled || !config.DetectBotLikePlay)
        {
            return (false, string.Empty);
        }

        var window = Math.Max(4, config.BotLikeSampleWindow);
        if (recentIntervalsMs.Count < window)
        {
            return (false, string.Empty);
        }

        var start = recentIntervalsMs.Count - window;
        var min = double.MaxValue;
        var max = double.MinValue;
        var sum = 0.0;
        for (var i = start; i < recentIntervalsMs.Count; i++)
        {
            var interval = recentIntervalsMs[i];
            if (interval < 100.0 || interval > 5000.0)
            {
                return (false, string.Empty);
            }

            if (interval < min)
            {
                min = interval;
            }

            if (interval > max)
            {
                max = interval;
            }

            sum += interval;
        }

        var spread = max - min;
        if (spread > Math.Max(0.0, config.BotLikeMaxJitterMs))
        {
            return (false, string.Empty);
        }

        var mean = sum / window;
        return (true, $"Robotic attack cadence: {window} consecutive attacks with {spread:0.0}ms spread (mean {mean:0.0}ms).");
    }

    /// <summary>
    /// Evaluates whether sustained client packet/action bursts exceed normal UI/combat cadence (flag-only, never disconnects).
    /// </summary>
    /// <param name="config">Active configuration.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="windowStartUtc">Mutable start timestamp of the current packet counting window.</param>
    /// <param name="packetCountInWindow">Mutable packet counter in the current window.</param>
    /// <param name="consecutiveOverLimitWindows">Mutable counter of consecutive windows exceeding the limit.</param>
    /// <returns>Whether sustained packet flood is flagged and a human-readable reason.</returns>
    public static (bool IsFlagged, string Reason) EvaluatePacketFlood(
        AntiCheatConfiguration config,
        DateTime nowUtc,
        ref DateTime windowStartUtc,
        ref int packetCountInWindow,
        ref int consecutiveOverLimitWindows)
    {
        ArgumentNullException.ThrowIfNull(config);

        if (!config.Enabled || !config.DetectPacketFlood)
        {
            return (false, string.Empty);
        }

        var windowSeconds = Math.Clamp(config.PacketFloodWindowSeconds, 1, 60);
        var maxPackets = Math.Clamp(config.PacketFloodMaxPacketsPerWindow, 10, 2000);
        var sustainedWindows = Math.Clamp(config.PacketFloodSustainedWindows, 1, 20);

        if (windowStartUtc == default)
        {
            windowStartUtc = nowUtc;
            packetCountInWindow = 1;
            consecutiveOverLimitWindows = 0;
            return (false, string.Empty);
        }

        if ((nowUtc - windowStartUtc).TotalSeconds < windowSeconds)
        {
            packetCountInWindow++;
            return (false, string.Empty);
        }

        var previousCount = packetCountInWindow;
        if (previousCount > maxPackets)
        {
            consecutiveOverLimitWindows++;
        }
        else
        {
            consecutiveOverLimitWindows = 0;
        }

        windowStartUtc = nowUtc;
        packetCountInWindow = 1;

        if (consecutiveOverLimitWindows >= sustainedWindows)
        {
            var streak = consecutiveOverLimitWindows;
            consecutiveOverLimitWindows = 0;
            return (true, $"Sustained packet/action flood: {streak} consecutive {windowSeconds}s windows exceeded {maxPackets} packets (last window: {previousCount}).");
        }

        return (false, string.Empty);
    }

    /// <summary>
    /// Returns whether <paramref name="player"/> is exempt from unattended loop detection
    /// (MU Helper active, AutoPlay/Offline leveling, or server/template bot).
    /// </summary>
    /// <param name="player">The player to check.</param>
    /// <returns><see langword="true"/> if exempt from unattended loop flags.</returns>
    public static bool IsExemptFromUnattendedLoop(Player? player)
        => player is null
           || Bots.BotFairnessRules.IsBot(player)
           || player is Bots.BotPlayer
           || player is Offline.OfflinePlayer
           || player.IsTemplatePlayer
           || (player.Attributes?[Attributes.Stats.IsMuHelperActive] ?? 0) > 0;

    /// <summary>
    /// Evaluates whether a non-AutoPlay/non-MU-Helper player is running a repetitive unattended zero-variance loop
    /// over a sustained duration (flag-only, never disconnects).
    /// </summary>
    /// <param name="config">Active configuration.</param>
    /// <param name="isAutoPlayOrBot">Whether the player is using MU Helper, AutoPlay, or is a bot.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="loopStartUtc">Mutable start timestamp of the continuous zero-variance loop.</param>
    /// <param name="recentIntervalsMs">Mutable list of recent inter-action intervals in milliseconds.</param>
    /// <returns>Whether an unattended loop is flagged and a human-readable reason.</returns>
    public static (bool IsFlagged, string Reason) EvaluateUnattendedLoop(
        AntiCheatConfiguration config,
        bool isAutoPlayOrBot,
        DateTime nowUtc,
        ref DateTime? loopStartUtc,
        List<double> recentIntervalsMs)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(recentIntervalsMs);

        if (!config.Enabled || !config.DetectUnattendedLoop || isAutoPlayOrBot)
        {
            loopStartUtc = null;
            recentIntervalsMs.Clear();
            return (false, string.Empty);
        }

        var window = Math.Clamp(config.UnattendedLoopSampleWindow, 10, 500);
        if (recentIntervalsMs.Count < window)
        {
            loopStartUtc ??= nowUtc;
            return (false, string.Empty);
        }

        var start = recentIntervalsMs.Count - window;
        var min = double.MaxValue;
        var max = double.MinValue;
        for (var i = start; i < recentIntervalsMs.Count; i++)
        {
            var interval = recentIntervalsMs[i];
            if (interval < 100.0 || interval > 10000.0)
            {
                loopStartUtc = nowUtc;
                return (false, string.Empty);
            }

            if (interval < min)
            {
                min = interval;
            }

            if (interval > max)
            {
                max = interval;
            }
        }

        var spread = max - min;
        if (spread > Math.Max(0.0, config.UnattendedLoopMaxJitterMs))
        {
            loopStartUtc = nowUtc;
            return (false, string.Empty);
        }

        loopStartUtc ??= nowUtc;
        var minMinutes = Math.Clamp(config.UnattendedLoopMinMinutes, 5, 1440);
        var elapsedMinutes = (nowUtc - loopStartUtc.Value).TotalMinutes;
        if (elapsedMinutes < minMinutes)
        {
            return (false, string.Empty);
        }

        return (true, $"Unattended zero-variance loop for {elapsedMinutes:0.0} min ({window} samples, {spread:0.0}ms spread) without MU Helper/AutoPlay.");
    }

    /// <summary>
    /// Evaluates per-computer multi-window correlation using <c>ClientMachineId</c> and <c>MaxWindowsPerPc</c> context
    /// (flag-only, never disconnects).
    /// </summary>
    /// <param name="config">Active configuration.</param>
    /// <param name="clientMachineId">Client machine identifier.</param>
    /// <param name="samePcSessionCount">Total active sessions sharing <paramref name="clientMachineId"/> (including current player).</param>
    /// <param name="maxWindowsPerPc">Configured <c>MaxWindowsPerPc</c> limit (0 = unlimited).</param>
    /// <param name="flaggedPeersOnSamePc">Number of other active sessions on the same PC with recent bot-like flags.</param>
    /// <returns>Whether multi-window correlation is flagged and a human-readable reason.</returns>
    public static (bool IsFlagged, string Reason) EvaluateMultiWindowCorrelation(
        AntiCheatConfiguration config,
        string? clientMachineId,
        int samePcSessionCount,
        int maxWindowsPerPc,
        int flaggedPeersOnSamePc)
    {
        ArgumentNullException.ThrowIfNull(config);

        if (!config.Enabled || !config.DetectMultiWindowCorrelation || string.IsNullOrWhiteSpace(clientMachineId))
        {
            return (false, string.Empty);
        }

        if (samePcSessionCount <= 1)
        {
            return (false, string.Empty);
        }

        if (maxWindowsPerPc > 0 && samePcSessionCount > maxWindowsPerPc)
        {
            return (true, $"Multi-window correlation on PC {clientMachineId}: {samePcSessionCount} active windows exceeded MaxWindowsPerPc ({maxWindowsPerPc}).");
        }

        if (flaggedPeersOnSamePc > 0)
        {
            var limitLabel = maxWindowsPerPc > 0 ? maxWindowsPerPc.ToString() : "unlimited";
            return (true, $"Multi-window correlation on PC {clientMachineId}: {samePcSessionCount} active windows (MaxWindowsPerPc={limitLabel}) with {flaggedPeersOnSamePc} flagged peer(s).");
        }

        return (false, string.Empty);
    }
}
