// <copyright file="MasterSkillProcDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>Conservative definition of a master skill proc.</summary>
/// <param name="SkillNumber">The master skill number.</param>
/// <param name="Kind">The proc effect category.</param>
/// <param name="Duration">Effect duration for timed statuses.</param>
/// <param name="DefaultChancePercent">Default trigger chance (0..100) when no master value overrides it.</param>
public sealed record MasterSkillProcDefinition(
    short SkillNumber,
    MasterSkillProcKind Kind,
    TimeSpan Duration,
    float DefaultChancePercent);
