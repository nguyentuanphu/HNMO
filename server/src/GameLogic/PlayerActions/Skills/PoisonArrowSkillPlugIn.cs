// <copyright file="PoisonArrowSkillPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <summary>
/// Poison Arrow (427, High Elf master skill) and its strengthener (434): the hit and the poison of the skill with its cool
/// time of 10 seconds (the suites' <c>Delay</c> 10000).
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.PoisonArrowSkillPlugIn_Name), Description = nameof(PlugInResources.PoisonArrowSkillPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("2B3A4BAD-B8BD-42CA-859E-6AADC0BBA019")]
public class PoisonArrowSkillPlugIn : CooldownSkillPlugInBase
{
    /// <inheritdoc />
    public override short Key => 427;

    /// <inheritdoc />
    protected override TimeSpan Cooldown => TimeSpan.FromSeconds(10);
}
