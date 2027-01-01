// <copyright file="PvmRankTier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

/// <summary>PvM-only military rank tier definition.</summary>
public sealed record PvmRankTier
{
    /// <summary>Gets the rank identifier.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Gets the English rank name.</summary>
    public string NameEn { get; init; } = string.Empty;

    /// <summary>Gets the Vietnamese rank name.</summary>
    public string NameVi { get; init; } = string.Empty;

    /// <summary>Gets the minimum PvM points required to qualify for this rank.</summary>
    public long MinPvmPoints { get; init; }

    /// <summary>Gets the PvM damage bonus percentage (capped at <c>10%</c>).</summary>
    public double PvmDamageBonusPercent { get; init; }

    /// <summary>Gets the PvM defense bonus percentage (capped at <c>10%</c>).</summary>
    public double PvmDefenseBonusPercent { get; init; }

    /// <summary>Gets the PvM experience bonus percentage (capped at <c>15%</c>).</summary>
    public double PvmExperienceBonusPercent { get; init; }

    /// <summary>Gets a value indicating whether any PvP bonus is enabled (must always remain <c>false</c>).</summary>
    public bool AllowPvpBonus { get; init; }
}
