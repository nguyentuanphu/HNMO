// <copyright file="CustomModuleCombatBonuses.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

/// <summary>Effective custom module bonuses evaluated for a single combat context.</summary>
/// <param name="PvmDamageBonusPercent">PvM damage bonus percentage (0 in all PvP modes).</param>
/// <param name="PvmDefenseBonusPercent">PvM defense bonus percentage (0 in all PvP modes).</param>
/// <param name="PvmExperienceBonusPercent">PvM experience bonus percentage (0 in all PvP modes).</param>
/// <param name="TransformRingAllowed">Whether fun transform rings are allowed (false in all PvP modes).</param>
public sealed record CustomModuleCombatBonuses(
    double PvmDamageBonusPercent,
    double PvmDefenseBonusPercent,
    double PvmExperienceBonusPercent,
    bool TransformRingAllowed)
{
    /// <summary>Gets strictly zero bonuses with transform rings suppressed.</summary>
    public static CustomModuleCombatBonuses Zero { get; } = new(0, 0, 0, false);
}
