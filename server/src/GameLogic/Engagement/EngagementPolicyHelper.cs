// <copyright file="EngagementPolicyHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Engagement;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using HNMO.Interfaces;
using HNMO.Security.Core;

/// <summary>
/// Snapshot of the Hub <c>B1</c> Ed25519 policy state evaluated by Engagement services.
/// </summary>
public sealed record EngagementHubPolicyState(
    FeaturePolicyStatus Status,
    bool IsVerified,
    DateTimeOffset? ExpiresAt,
    IReadOnlyList<string> EnabledFeatures,
    IReadOnlyList<string>? DisabledFeatures = null,
    IReadOnlyList<string>? GlobalDisable = null);

/// <summary>
/// Supported realm identifiers for the <c>1.1.1</c> Engagement Suite.
/// </summary>
public enum EngagementRealmId
{
    /// <summary>Season 6 realm (<c>s6</c>).</summary>
    S6,

    /// <summary>Season 9 realm (<c>s9</c>).</summary>
    S9,

    /// <summary>Arena realm (<c>arena</c>).</summary>
    Arena,

    /// <summary>Classic <c>0.97d</c> realm (<c>classic</c>), default OFF.</summary>
    Classic,
}

/// <summary>
/// Shared fail-closed Hub B1 policy evaluation, <c>Australia/Sydney</c> DST-safe clock helpers,
/// and deterministic idempotency GUID derivation for the Engagement Suite.
/// </summary>
public static class EngagementPolicyHelper
{
    /// <summary>Parent kill-switch prefix disabling all engagement features atomically.</summary>
    public const string ParentPrefix = "engagement";

    /// <summary>Feature ID for Daily Quests &amp; Free Battle Pass.</summary>
    public const string DailyQuestsPassFeatureId = "engagement:daily-quests-pass";

    /// <summary>Feature ID for Automated Weekly Rankings.</summary>
    public const string WeeklyRankingsFeatureId = "engagement:weekly-rankings";

    /// <summary>Canonical IANA timezone ID for Engagement resets and weekly cutovers.</summary>
    public const string SydneyTimeZoneId = "Australia/Sydney";

    private static readonly TimeZoneInfo SydneyZone = HnmoTime.ResolveZone(SydneyTimeZoneId);

    /// <summary>Converts <see cref="EngagementRealmId"/> to its canonical lowercase contract slug.</summary>
    /// <param name="realm">The realm enum.</param>
    /// <returns>The lowercase slug (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</returns>
    public static string ToSlug(this EngagementRealmId realm) => realm switch
    {
        EngagementRealmId.S6 => "s6",
        EngagementRealmId.S9 => "s9",
        EngagementRealmId.Arena => "arena",
        EngagementRealmId.Classic => "classic",
        _ => throw new ArgumentOutOfRangeException(nameof(realm), realm, "Unsupported engagement realm."),
    };

    /// <summary>
    /// Evaluates whether <paramref name="featureId"/> is explicitly enabled by a valid, unexpired,
    /// Ed25519-verified Hub <c>B1</c> policy with zero matching kill-switch (fail-closed opt-in).
    /// </summary>
    /// <param name="policy">The Hub policy state.</param>
    /// <param name="featureId">The <c>engagement:*</c> feature identifier.</param>
    /// <param name="nowUtc">The authoritative UTC timestamp.</param>
    /// <param name="failureReason">Outputs the denial reason when disabled.</param>
    /// <returns><c>true</c> only when valid, verified, unexpired, not killed, and explicitly opted in.</returns>
    public static bool IsHubFeatureEnabled(
        EngagementHubPolicyState? policy,
        string featureId,
        DateTimeOffset nowUtc,
        out string failureReason)
    {
        if (policy is null)
        {
            failureReason = "hub_policy_missing";
            return false;
        }

        if (policy.Status != FeaturePolicyStatus.Valid || !policy.IsVerified)
        {
            failureReason = $"hub_policy_{policy.Status.ToString().ToLowerInvariant()}";
            return false;
        }

        if (policy.ExpiresAt is { } expiresAt && nowUtc > expiresAt)
        {
            failureReason = "hub_policy_expired";
            return false;
        }

        if (MatchesKillSwitch(policy.GlobalDisable, featureId)
            || MatchesKillSwitch(policy.DisabledFeatures, featureId))
        {
            failureReason = "hub_policy_killed";
            return false;
        }

        var optedIn = policy.EnabledFeatures.Any(
            f => string.Equals(f?.Trim(), featureId, StringComparison.OrdinalIgnoreCase));
        if (!optedIn)
        {
            failureReason = "hub_feature_not_opted_in";
            return false;
        }

        failureReason = string.Empty;
        return true;
    }

    /// <summary>
    /// Resolves the host's configured timezone (from <paramref name="timeZoneId"/> or <see cref="HostSettingsStore"/>),
    /// defaulting to <see cref="TimeZoneInfo.Local"/> (the host computer's timezone) when unset.
    /// </summary>
    /// <param name="timeZoneId">Optional explicit timezone ID.</param>
    /// <returns>The resolved <see cref="TimeZoneInfo"/> (with DST rules).</returns>
    public static TimeZoneInfo ResolveHostTimeZone(string? timeZoneId = null)
    {
        var configured = string.IsNullOrWhiteSpace(timeZoneId)
            ? HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory))?.TimeZoneId
            : timeZoneId;
        if (string.IsNullOrWhiteSpace(configured))
        {
            return TimeZoneInfo.Local;
        }

        return HnmoTime.ResolveZone(configured);
    }

    /// <summary>Returns the host's local calendar date key (<c>yyyy-MM-dd</c>).</summary>
    /// <param name="utcNow">The UTC timestamp.</param>
    /// <param name="timeZone">Optional resolved timezone; defaults to <see cref="ResolveHostTimeZone"/>.</param>
    /// <returns>The local calendar date key.</returns>
    public static string GetDateKey(DateTimeOffset utcNow, TimeZoneInfo? timeZone = null)
    {
        var zone = timeZone ?? ResolveHostTimeZone();
        var local = TimeZoneInfo.ConvertTime(utcNow.ToUniversalTime(), zone);
        return local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Returns the ISO week key (<c>YYYY-Www</c>) in the host's timezone and the local timestamp.
    /// </summary>
    /// <param name="utcNow">The UTC timestamp.</param>
    /// <param name="timeZone">Optional resolved timezone; defaults to <see cref="ResolveHostTimeZone"/>.</param>
    /// <returns>The <c>YYYY-Www</c> week key and local time.</returns>
    public static (string WeekKey, DateTimeOffset LocalTime) GetWeekInfo(DateTimeOffset utcNow, TimeZoneInfo? timeZone = null)
    {
        var zone = timeZone ?? ResolveHostTimeZone();
        var local = TimeZoneInfo.ConvertTime(utcNow.ToUniversalTime(), zone);
        var week = ISOWeek.GetWeekOfYear(local.DateTime);
        var year = ISOWeek.GetYear(local.DateTime);
        return ($"{year:D4}-W{week:D2}", local);
    }

    /// <summary>Returns the <c>Australia/Sydney</c> local calendar date key (<c>yyyy-MM-dd</c>).</summary>
    /// <param name="utcNow">The UTC timestamp.</param>
    /// <returns>The Sydney local calendar date key.</returns>
    public static string GetSydneyDateKey(DateTimeOffset utcNow) => GetDateKey(utcNow, SydneyZone);

    /// <summary>
    /// Returns the ISO week key (<c>YYYY-Www</c>) in <c>Australia/Sydney</c> and the local Sydney timestamp.
    /// </summary>
    /// <param name="utcNow">The UTC timestamp.</param>
    /// <returns>The <c>YYYY-Www</c> week key and local Sydney time.</returns>
    public static (string WeekKey, DateTimeOffset SydneyLocal) GetSydneyWeekInfo(DateTimeOffset utcNow) => GetWeekInfo(utcNow, SydneyZone);

    /// <summary>Derives a deterministic non-empty <see cref="Guid"/> from an idempotency key.</summary>
    /// <param name="idempotencyKey">The canonical idempotency key.</param>
    /// <returns>A deterministic <see cref="Guid"/>.</returns>
    public static Guid DeriveDeterministicGuid(string idempotencyKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(idempotencyKey));
        Span<byte> guidBytes = stackalloc byte[16];
        hash.AsSpan(0, 16).CopyTo(guidBytes);
        if (guidBytes.SequenceEqual(stackalloc byte[16]))
        {
            guidBytes[0] = 1;
        }

        return new Guid(guidBytes);
    }

    private static bool MatchesKillSwitch(System.Collections.Generic.IReadOnlyList<string>? list, string featureId)
    {
        if (list is null || list.Count == 0)
        {
            return false;
        }

        foreach (var raw in list)
        {
            var entry = raw?.Trim();
            if (string.IsNullOrEmpty(entry))
            {
                continue;
            }

            if (string.Equals(entry, featureId, StringComparison.OrdinalIgnoreCase)
                || string.Equals(entry, ParentPrefix, StringComparison.OrdinalIgnoreCase)
                || (featureId.StartsWith(entry + ":", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }
}
