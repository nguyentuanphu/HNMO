// <copyright file="SeasonSwitchEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Security.Core;

using System;
using System.Collections.Generic;

/// <summary>
/// A verified remote season kill-switch entry carried inside a signed Hub <c>featurePolicy</c> document.
/// </summary>
/// <param name="Season">Canonical realm key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
/// <param name="Mode">Switch mode (<c>turn-off</c> or <c>emergency-stop</c>).</param>
/// <param name="EmergencyStop">True only when <paramref name="Mode"/> is <c>emergency-stop</c>.</param>
/// <param name="Scope">Target scope (<c>global</c> or <c>hosts</c>).</param>
/// <param name="MachineIds">Bound machine IDs (empty for <c>global</c>; exactly <c>[claims.Machine]</c> for <c>hosts</c>).</param>
/// <param name="ReasonEn">Non-empty English reason (1..300 chars).</param>
/// <param name="ReasonVi">Non-empty Vietnamese reason (1..300 chars).</param>
/// <param name="Until">Optional UTC expiry timestamp; inactive once <c>nowUtc &gt;= Until</c>.</param>
/// <param name="UpdatedAt">UTC timestamp when the Hub owner last updated this switch.</param>
/// <param name="UpdatedBy">Operator tag from the signed payload (e.g. <c>owner</c>).</param>
public sealed record SeasonSwitchEntry(
    string Season,
    string Mode,
    bool EmergencyStop,
    string Scope,
    IReadOnlyList<string> MachineIds,
    string ReasonEn,
    string ReasonVi,
    DateTimeOffset? Until,
    DateTimeOffset UpdatedAt,
    string UpdatedBy)
{
    /// <summary>Mode that keeps running realms alive while blocking future starts and restarts.</summary>
    public const string ModeTurnOff = "turn-off";

    /// <summary>Mode that notifies players, saves progress, stops running realms gracefully, and blocks starts.</summary>
    public const string ModeEmergencyStop = "emergency-stop";

    /// <summary>Scope affecting every host globally.</summary>
    public const string ScopeGlobal = "global";

    /// <summary>Scope affecting only the bound machine IDs listed in <see cref="MachineIds"/>.</summary>
    public const string ScopeHosts = "hosts";

    /// <summary>Maximum allowed length for <see cref="ReasonEn"/> and <see cref="ReasonVi"/>.</summary>
    public const int MaxReasonLength = 300;

    /// <summary>Canonical ordering of supported season keys.</summary>
    public static IReadOnlyList<string> CanonicalSeasons { get; } = ["s6", "s9", "arena", "classic"];

    /// <summary>Returns the canonical order index (<c>0..3</c>) for <paramref name="season"/>, or <c>-1</c> if invalid.</summary>
    /// <param name="season">Exact season key.</param>
    /// <returns>Order index for exact lowercase keys <c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>; otherwise <c>-1</c>.</returns>
    public static int GetCanonicalOrder(string? season) => season switch
    {
        "s6" => 0,
        "s9" => 1,
        "arena" => 2,
        "classic" => 3,
        _ => -1,
    };

    /// <summary>Returns whether <paramref name="normalizedFeatureId"/> is a bare season ID that must never appear in feature lists.</summary>
    /// <param name="normalizedFeatureId">Normalized feature identifier.</param>
    /// <returns><see langword="true"/> when the identifier conflicts with a reserved season key.</returns>
    public static bool IsReservedSeasonFeatureId(string? normalizedFeatureId)
    {
        if (string.IsNullOrEmpty(normalizedFeatureId))
        {
            return false;
        }

        return normalizedFeatureId is "s6" or "s9" or "arena" or "classic"
            || normalizedFeatureId.StartsWith("season:", StringComparison.Ordinal);
    }

    /// <summary>Returns whether this switch is active at <paramref name="nowUtc"/> (inactive once <c>nowUtc &gt;= Until</c>).</summary>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <returns><see langword="true"/> when active; otherwise <see langword="false"/>.</returns>
    public bool IsActiveAt(DateTimeOffset nowUtc)
        => this.Until is null || nowUtc < this.Until.Value;

    /// <summary>Returns whether this switch applies to the given machine identity.</summary>
    /// <param name="machineId">Current machine ID.</param>
    /// <param name="legacyMachineId">Optional legacy machine ID.</param>
    /// <returns><see langword="true"/> when global or bound to a matching machine ID.</returns>
    public bool AppliesToMachine(string? machineId, string? legacyMachineId = null)
    {
        if (string.Equals(this.Scope, ScopeGlobal, StringComparison.Ordinal))
        {
            return true;
        }

        if (!string.Equals(this.Scope, ScopeHosts, StringComparison.Ordinal))
        {
            return false;
        }

        for (int i = 0; i < this.MachineIds.Count; i++)
        {
            var entry = this.MachineIds[i];
            if (!string.IsNullOrWhiteSpace(machineId) && string.Equals(entry, machineId.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (!string.IsNullOrWhiteSpace(legacyMachineId) && string.Equals(entry, legacyMachineId.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Returns whether this switch is both active at <paramref name="nowUtc"/> and applicable to the given machine.</summary>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="machineId">Current machine ID.</param>
    /// <param name="legacyMachineId">Optional legacy machine ID.</param>
    /// <returns><see langword="true"/> when in effect for this machine at <paramref name="nowUtc"/>.</returns>
    public bool IsEffectiveAt(DateTimeOffset nowUtc, string? machineId, string? legacyMachineId = null)
        => this.IsActiveAt(nowUtc) && this.AppliesToMachine(machineId, legacyMachineId);
}
