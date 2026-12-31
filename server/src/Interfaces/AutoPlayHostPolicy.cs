// <copyright file="AutoPlayHostPolicy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Host-level AutoPlay tier mode (<c>HVR-110-AUTOPLAY-HOST-POLICY</c>).</summary>
public enum AutoPlayTierMode
{
    /// <summary>AutoPlay completely disabled (<c>Classic</c>).</summary>
    Classic = 0,

    /// <summary>Basic attack, potion use, and item pickup (<c>Standard</c>).</summary>
    Standard = 1,

    /// <summary>Full combo, party buff, auto-repair, and auto-reset (<c>Ultimate</c>).</summary>
    Ultimate = 2,
}

/// <summary>Offline AutoPlay (Off-Attack) host guardrails.</summary>
public sealed record OffAttackGuardrails(
    bool Enabled,
    int MaxHoursPerDay,
    IReadOnlyList<int> AllowedMapIds)
{
    /// <summary>Clamps off-attack hours (0..24) and normalizes distinct non-negative map IDs.</summary>
    /// <returns>Normalized <see cref="OffAttackGuardrails"/>.</returns>
    public OffAttackGuardrails Normalize() => new(
        this.Enabled,
        Math.Clamp(this.MaxHoursPerDay, 0, 24),
        (this.AllowedMapIds ?? Array.Empty<int>())
            .Where(id => id >= 0 && id <= 1024)
            .Distinct()
            .OrderBy(id => id)
            .ToArray());
}

/// <summary>Host-level AutoPlay policy model, validator, and JSON serializer (<c>HVR-110-AUTOPLAY-HOST-POLICY</c>).</summary>
public sealed record AutoPlayHostPolicy(
    AutoPlayTierMode Mode,
    int FreeTierLevelCap,
    int ZenPerMinuteSink,
    bool RequireVipForUltimate,
    OffAttackGuardrails OffAttack,
    string RealmKey = "s6",
    bool Enabled = true,
    bool ClassicAutoPlayLockedOff = true,
    bool UnifiedSingleWindow = true,
    bool PaidLockActive = false,
    bool EnforceFeatureGates = false)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Returns the default-safe host AutoPlay policy (<see cref="AutoPlayTierMode.Standard"/>, Off-Attack disabled).</summary>
    /// <returns>Default-safe <see cref="AutoPlayHostPolicy"/>.</returns>
    public static AutoPlayHostPolicy CreateDefaultSafe() => new(
        AutoPlayTierMode.Standard,
        FreeTierLevelCap: 400,
        ZenPerMinuteSink: 0,
        RequireVipForUltimate: false,
        new OffAttackGuardrails(Enabled: false, MaxHoursPerDay: 0, Array.Empty<int>()),
        RealmKey: "s6",
        Enabled: true,
        ClassicAutoPlayLockedOff: true,
        UnifiedSingleWindow: true,
        PaidLockActive: false,
        EnforceFeatureGates: false);

    /// <summary>Deserializes and normalizes an <see cref="AutoPlayHostPolicy"/> from JSON, falling back to <see cref="CreateDefaultSafe"/> on invalid input.</summary>
    /// <param name="json">JSON payload.</param>
    /// <returns>Normalized <see cref="AutoPlayHostPolicy"/>.</returns>
    public static AutoPlayHostPolicy FromJsonOrDefault(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return CreateDefaultSafe();
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<AutoPlayHostPolicy>(json, JsonOptions);
            return parsed is null ? CreateDefaultSafe() : parsed.Normalize();
        }
        catch (JsonException)
        {
            return CreateDefaultSafe();
        }
    }

    /// <summary>Clamps all policy fields to safe bounds and enforces the Classic 0.97d LOCKED OFF invariant.</summary>
    /// <returns>Normalized <see cref="AutoPlayHostPolicy"/>.</returns>
    public AutoPlayHostPolicy Normalize()
    {
        string realm = string.IsNullOrWhiteSpace(this.RealmKey) ? "s6" : this.RealmKey.Trim().ToLowerInvariant();
        bool isClassicRealm = string.Equals(realm, "classic", StringComparison.OrdinalIgnoreCase);
        var safeMode = isClassicRealm
            ? AutoPlayTierMode.Classic
            : Enum.IsDefined(this.Mode) ? this.Mode : AutoPlayTierMode.Classic;
        bool effectiveEnabled = !isClassicRealm && safeMode != AutoPlayTierMode.Classic && this.Enabled;
        var offAttack = (this.OffAttack ?? new OffAttackGuardrails(false, 0, Array.Empty<int>())).Normalize();
        if (!effectiveEnabled)
        {
            offAttack = offAttack with { Enabled = false };
        }

        return new AutoPlayHostPolicy(
            safeMode,
            Math.Clamp(this.FreeTierLevelCap, 0, 1000),
            Math.Clamp(this.ZenPerMinuteSink, 0, 10_000_000),
            this.RequireVipForUltimate,
            offAttack,
            realm,
            effectiveEnabled,
            ClassicAutoPlayLockedOff: true,
            UnifiedSingleWindow: true,
            PaidLockActive: false,
            EnforceFeatureGates: false);
    }

    /// <summary>Serializes this normalized policy to JSON.</summary>
    /// <returns>JSON string.</returns>
    public string ToJson() => JsonSerializer.Serialize(this.Normalize(), JsonOptions);

    /// <summary>Evaluates whether a character can use AutoPlay under this policy.</summary>
    /// <param name="characterLevel">Character level.</param>
    /// <param name="isVip">Whether the account has VIP tier.</param>
    /// <returns><see langword="true"/> if AutoPlay is permitted.</returns>
    public bool CanUseAutoPlay(int characterLevel, bool isVip)
    {
        var n = this.Normalize();
        if (!n.Enabled || n.Mode == AutoPlayTierMode.Classic)
        {
            return false;
        }

        if (n.Mode == AutoPlayTierMode.Ultimate && n.RequireVipForUltimate && !isVip)
        {
            return false;
        }

        if (!isVip && n.FreeTierLevelCap > 0 && characterLevel > n.FreeTierLevelCap)
        {
            return false;
        }

        return true;
    }

    /// <summary>Evaluates whether Off-Attack is permitted on <paramref name="mapId"/> within daily hour limits.</summary>
    /// <param name="mapId">Target map ID.</param>
    /// <param name="usedHoursToday">Hours already used today.</param>
    /// <param name="characterLevel">Character level.</param>
    /// <param name="isVip">Whether the account has VIP tier.</param>
    /// <returns><see langword="true"/> if Off-Attack is permitted.</returns>
    public bool CanUseOffAttack(int mapId, double usedHoursToday, int characterLevel, bool isVip)
    {
        var n = this.Normalize();
        if (!n.OffAttack.Enabled || !n.CanUseAutoPlay(characterLevel, isVip))
        {
            return false;
        }

        if (usedHoursToday < 0 || usedHoursToday >= n.OffAttack.MaxHoursPerDay)
        {
            return false;
        }

        return n.OffAttack.AllowedMapIds.Contains(mapId);
    }
}
