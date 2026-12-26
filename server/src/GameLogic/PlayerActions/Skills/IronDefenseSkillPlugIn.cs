// <copyright file="IronDefenseSkillPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <summary>
/// Iron Defense (521, Lord Emperor master skill) and its strengthener (524): the buff of the skill with its cool time of
/// 1 minute (the suites' <c>Delay</c> 60000).
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.IronDefenseSkillPlugIn_Name), Description = nameof(PlugInResources.IronDefenseSkillPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("8EA1DF50-9331-4F0B-A946-F03BC575070C")]
public class IronDefenseSkillPlugIn : CooldownSkillPlugInBase
{
    /// <inheritdoc />
    public override short Key => 521;

    /// <inheritdoc />
    protected override TimeSpan Cooldown => TimeSpan.FromMinutes(1);
}
