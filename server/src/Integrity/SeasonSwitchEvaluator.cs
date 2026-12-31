// <copyright file="SeasonSwitchEvaluator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Integrity;

using System;
using System.Collections.Generic;
using HNMO.Interfaces;
using HNMO.Security.Core;

/// <summary>Structured Hub-side remote season switch banner payload for Admin UI and Host Window.</summary>
/// <param name="Season">Canonical season key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
/// <param name="SeasonDisplayNameEn">English realm display name.</param>
/// <param name="SeasonDisplayNameVi">Vietnamese realm display name.</param>
/// <param name="Mode">Switch mode (<c>turn-off</c> or <c>emergency-stop</c>).</param>
/// <param name="EmergencyStop">True when the Hub requested graceful emergency stop.</param>
/// <param name="Scope">Switch scope (<c>global</c> or <c>hosts</c>).</param>
/// <param name="ReasonEn">English reason supplied by HNMO.</param>
/// <param name="ReasonVi">Vietnamese reason supplied by HNMO.</param>
/// <param name="Until">Optional UTC expiry timestamp (<see langword="null"/> means until turned back on).</param>
/// <param name="UpdatedAt">UTC timestamp when this switch was updated by the Hub.</param>
/// <param name="StillRunning">True when this host is currently running the affected realm.</param>
/// <param name="MessageEn">Complete localized English banner message.</param>
/// <param name="MessageVi">Complete localized Vietnamese banner message.</param>
/// <param name="Source">Always <c>hub</c> so callers distinguish Hub switches from host pauses.</param>
public sealed record SeasonSwitchBanner(
    string Season,
    string SeasonDisplayNameEn,
    string SeasonDisplayNameVi,
    string Mode,
    bool EmergencyStop,
    string Scope,
    string ReasonEn,
    string ReasonVi,
    DateTimeOffset? Until,
    DateTimeOffset UpdatedAt,
    bool StillRunning,
    string MessageEn,
    string MessageVi,
    string Source = "hub");

/// <summary>Decision returned when checking whether a realm may start or restart under active Hub season switches.</summary>
/// <param name="Blocked">True when starting or restarting the realm is blocked.</param>
/// <param name="ReasonKey">Stable machine-readable reason key when blocked.</param>
/// <param name="MessageEn">English message when blocked.</param>
/// <param name="MessageVi">Vietnamese message when blocked.</param>
/// <param name="SwitchEntry">Direct active <see cref="SeasonSwitchEntry"/> if directly switched off; otherwise <see langword="null"/>.</param>
/// <param name="BlockedByArenaDependency">True when Arena start is blocked because no other season is startable.</param>
public sealed record SeasonSwitchBlockDecision(
    bool Blocked,
    string? ReasonKey,
    string? MessageEn,
    string? MessageVi,
    SeasonSwitchEntry? SwitchEntry,
    bool BlockedByArenaDependency = false)
{
    /// <summary>Shared decision representing an allowed start/restart.</summary>
    public static SeasonSwitchBlockDecision Allow { get; } = new(false, null, null, null, null);
}

/// <summary>
/// Shared evaluator for signed Hub remote season switches across launcher lifecycle, control API, and Admin Panel.
/// </summary>
public static class SeasonSwitchEvaluator
{
    /// <summary>Reason key emitted when a realm is directly turned off or emergency-stopped by HNMO.</summary>
    public const string SwitchedOffReasonKey = "seasonSwitchedOffByHub";

    /// <summary>Reason key emitted when Arena cannot start because Hub switches leave no other season startable.</summary>
    public const string ArenaDependencyReasonKey = "arenaDependencyTurnedOff";

    /// <summary>Evaluates whether <paramref name="season"/> is blocked from starting or restarting.</summary>
    /// <param name="policy">Evaluated effective feature policy state.</param>
    /// <param name="season">Target realm key.</param>
    /// <param name="s6Enabled">Whether Season 6.3 is enabled in host settings.</param>
    /// <param name="s9Enabled">Whether Season 9 is enabled in host settings.</param>
    /// <param name="classicEnabled">Whether Classic 0.97d is enabled in host settings.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="machineId">Current machine ID.</param>
    /// <param name="legacyMachineId">Optional legacy machine ID.</param>
    /// <returns>Block decision with localized EN/VI messages when blocked.</returns>
    public static SeasonSwitchBlockDecision EvaluateStartBlock(
        EffectiveFeaturePolicyState policy,
        string? season,
        bool s6Enabled,
        bool s9Enabled,
        bool classicEnabled,
        DateTimeOffset nowUtc,
        string? machineId = null,
        string? legacyMachineId = null)
    {
        if (!HnmoSeasonInstance.TryParse(season, out var normalized))
        {
            return SeasonSwitchBlockDecision.Allow;
        }

        var direct = policy.GetActiveSeasonSwitch(normalized, nowUtc, machineId, legacyMachineId);
        if (direct is not null)
        {
            var (en, vi) = FormatMessage(direct, stillRunning: false);
            return new SeasonSwitchBlockDecision(true, SwitchedOffReasonKey, en, vi, direct, BlockedByArenaDependency: false);
        }

        if (string.Equals(normalized, HnmoSeasonInstance.Arena, StringComparison.Ordinal)
            && HnmoSeasonInstance.HasArenaDependencies(s6Enabled, s9Enabled, classicEnabled))
        {
            var s6Startable = s6Enabled && policy.GetActiveSeasonSwitch(HnmoSeasonInstance.SeasonSix, nowUtc, machineId, legacyMachineId) is null;
            var s9Startable = s9Enabled && policy.GetActiveSeasonSwitch(HnmoSeasonInstance.SeasonNine, nowUtc, machineId, legacyMachineId) is null;
            var classicStartable = classicEnabled && policy.GetActiveSeasonSwitch(HnmoSeasonInstance.Classic, nowUtc, machineId, legacyMachineId) is null;
            if (!HnmoSeasonInstance.HasArenaDependencies(s6Startable, s9Startable, classicStartable))
            {
                return new SeasonSwitchBlockDecision(
                    true,
                    ArenaDependencyReasonKey,
                    "Arena cannot start because HNMO turned off the seasons that Arena needs.",
                    "Đấu trường (Arena) không thể khởi động vì HNMO đã tắt các season mà Arena cần.",
                    SwitchEntry: null,
                    BlockedByArenaDependency: true);
            }
        }

        return SeasonSwitchBlockDecision.Allow;
    }

    /// <summary>Builds localized EN/VI banners for all active, machine-applicable season switches in canonical order.</summary>
    /// <param name="policy">Evaluated effective feature policy state.</param>
    /// <param name="runningRealms">Set of realm keys currently running on this host.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="machineId">Current machine ID.</param>
    /// <param name="legacyMachineId">Optional legacy machine ID.</param>
    /// <returns>Canonical list of Hub season switch banners.</returns>
    public static IReadOnlyList<SeasonSwitchBanner> BuildBanners(
        EffectiveFeaturePolicyState policy,
        IReadOnlySet<string> runningRealms,
        DateTimeOffset nowUtc,
        string? machineId = null,
        string? legacyMachineId = null)
    {
        var active = policy.GetEffectiveSeasonSwitches(nowUtc, machineId, legacyMachineId);
        if (active.Count == 0)
        {
            return [];
        }

        var banners = new List<SeasonSwitchBanner>(active.Count);
        foreach (var entry in active)
        {
            var desc = HnmoSeasonInstance.Describe(entry.Season);
            var stillRunning = runningRealms.Contains(entry.Season);
            var (msgEn, msgVi) = FormatMessage(entry, stillRunning);
            banners.Add(new SeasonSwitchBanner(
                Season: entry.Season,
                SeasonDisplayNameEn: desc.DisplayName,
                SeasonDisplayNameVi: desc.DisplayNameVi,
                Mode: entry.Mode,
                EmergencyStop: entry.EmergencyStop,
                Scope: entry.Scope,
                ReasonEn: entry.ReasonEn,
                ReasonVi: entry.ReasonVi,
                Until: entry.Until,
                UpdatedAt: entry.UpdatedAt,
                StillRunning: stillRunning,
                MessageEn: msgEn,
                MessageVi: msgVi,
                Source: "hub"));
        }

        return banners;
    }

    /// <summary>Formats concise EN and VI in-game emergency stop notices (capped to the host message endpoint limit of 160 chars).</summary>
    /// <param name="entry">The active emergency-stop switch.</param>
    /// <returns>Pair of EN and VI notice messages safe for <c>/api/internal/host-window/message</c>.</returns>
    public static (string NoticeEn, string NoticeVi) FormatEmergencyInGameNotices(SeasonSwitchEntry entry)
    {
        var desc = HnmoSeasonInstance.Describe(entry.Season);
        var en = Truncate(
            $"Emergency stop for {desc.DisplayName}: {entry.ReasonEn}. Saving players and stopping gracefully.",
            160);
        var vi = Truncate(
            $"Dừng khẩn cấp {desc.DisplayNameVi}: {entry.ReasonVi}. Đang lưu người chơi và dừng an toàn.",
            160);
        return (en, vi);
    }

    /// <summary>Formats localized EN/VI banner messages for a season switch entry.</summary>
    /// <param name="entry">Verified season switch entry.</param>
    /// <param name="stillRunning">Whether the realm is currently running on this host.</param>
    /// <returns>Localized English and Vietnamese banner messages.</returns>
    public static (string MessageEn, string MessageVi) FormatMessage(SeasonSwitchEntry entry, bool stillRunning)
    {
        var desc = HnmoSeasonInstance.Describe(entry.Season);
        var en = $"{desc.DisplayName} turned off by HNMO: {entry.ReasonEn}";
        var vi = $"{desc.DisplayNameVi} đã bị HNMO tắt: {entry.ReasonVi}";

        if (stillRunning)
        {
            if (entry.EmergencyStop)
            {
                en += " — emergency stop in progress (saving players and stopping gracefully).";
                vi += " — đang dừng khẩn cấp (lưu người chơi và dừng an toàn).";
            }
            else
            {
                en += " — keeps running until the next stop/restart.";
                vi += " — vẫn tiếp tục chạy cho đến lần dừng hoặc khởi động lại tiếp theo.";
            }
        }

        return (en, vi);
    }

    private static string Truncate(string text, int maxLength)
        => text.Length <= maxLength ? text : text[..(maxLength - 3)] + "...";

    /// <summary>
    /// Returns <see langword="true"/> when a validly signed policy places all canonical seasons under an active
    /// Hub emergency stop (representing a full host block).
    /// </summary>
    public static bool IsAllSeasonsEmergencyStop(
        EffectiveFeaturePolicyState? policy,
        DateTimeOffset nowUtc,
        string? machineId,
        string? legacyMachineId,
        out SeasonSwitchEntry? representative)
    {
        representative = null;
        if (policy is not { Status: FeaturePolicyStatus.Valid, IsVerified: true })
        {
            return false;
        }

        var active = policy.GetEffectiveSeasonSwitches(nowUtc, machineId, legacyMachineId);
        if (active.Count < SeasonSwitchEntry.CanonicalSeasons.Count)
        {
            return false;
        }

        foreach (var canonical in SeasonSwitchEntry.CanonicalSeasons)
        {
            var match = active.FirstOrDefault(e =>
                e.EmergencyStop
                && string.Equals(e.Season, canonical, StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                representative = null;
                return false;
            }

            representative ??= match;
        }

        return representative is not null;
    }
}
