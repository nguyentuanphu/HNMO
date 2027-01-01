// <copyright file="CustomModuleClientRankSlice.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

/// <summary>Sanitized client-facing rank badge entry carrying PvM-only bonuses and strictly zero PvP bonuses.</summary>
public sealed record CustomModuleClientRankSlice
{
    /// <summary>Gets the 1-based rank tier index (up to 12 tiers in client slices).</summary>
    public int TierIndex { get; init; }

    /// <summary>Gets the rank identifier.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Gets the sanitized English rank name.</summary>
    public string NameEn { get; init; } = string.Empty;

    /// <summary>Gets the sanitized Vietnamese rank name.</summary>
    public string NameVi { get; init; } = string.Empty;

    /// <summary>Gets the minimum PvM points required.</summary>
    public long MinPvmPoints { get; init; }

    /// <summary>Gets the PvM damage bonus percentage (0–10%).</summary>
    public double PvmDamageBonusPercent { get; init; }

    /// <summary>Gets the PvM defense bonus percentage (0–10%).</summary>
    public double PvmDefenseBonusPercent { get; init; }

    /// <summary>Gets the PvM experience bonus percentage (0–15%).</summary>
    public double PvmExperienceBonusPercent { get; init; }

    /// <summary>Gets the PvP damage bonus percentage (always <c>0</c>).</summary>
    public double PvpDamageBonusPercent { get; init; }

    /// <summary>Gets the PvP defense bonus percentage (always <c>0</c>).</summary>
    public double PvpDefenseBonusPercent { get; init; }

    /// <summary>Gets the PvP experience bonus percentage (always <c>0</c>).</summary>
    public double PvpExperienceBonusPercent { get; init; }
}
