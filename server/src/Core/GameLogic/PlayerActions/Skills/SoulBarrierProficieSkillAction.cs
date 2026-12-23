// <copyright file="SoulBarrierProficieSkillAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Gives a mastered soul barrier. The level of its strengthener still says how much mana it takes.</summary>
[PlugIn]
[Guid("9c56073f-1719-423c-8397-30d94793f929")]
public class SoulBarrierProficieSkillAction : SoulBarrierStrengSkillAction
{
    /// <inheritdoc />
    public override short Key => 404;
}
