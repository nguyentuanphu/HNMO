// <copyright file="BloodHowlingSkillPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <summary>
/// Blood Howling (565, Fist Master master skill) and its strengthener (567): the buff of the skill (attack skills can make the
/// target bleed for 60 seconds, see <see cref="MasterSkillProcs"/>) with its cool time of 2 minutes (the suites' <c>Delay</c>
/// 120000).
/// </summary>
[PlugIn]
[Display(Name = "Blood Howling skill", Description = "Blood Howling (master skill of the Fist Master): for 60 seconds, attack skills can make the target bleed; cool time 2 minutes.")]
[Guid("232169E8-62F3-45CA-A908-FE4FFE69A76F")]
public class BloodHowlingSkillPlugIn : CooldownSkillPlugInBase
{
    /// <inheritdoc />
    public override short Key => 565;

    /// <inheritdoc />
    protected override TimeSpan Cooldown => TimeSpan.FromMinutes(2);
}
