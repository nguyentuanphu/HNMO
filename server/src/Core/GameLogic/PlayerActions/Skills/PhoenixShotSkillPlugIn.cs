// <copyright file="PhoenixShotSkillPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Lets a Phoenix Shot also hit up to seven others around its target.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.PhoenixShotSkillPlugIn_Name), Description = nameof(PlugInResources.PhoenixShotSkillPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("2C78E3DB-DDC7-4BC6-8539-707F81638ABF")]
public class PhoenixShotSkillPlugIn : DragonRoarSkillPlugIn
{
    /// <inheritdoc />
    public override short Key => 270;
}
