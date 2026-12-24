// <copyright file="SoulBarrierStrengSkillAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Skills;

/// <summary>Gives a strengthened soul barrier. It also takes a part of the mana with each hit.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.SoulBarrierStrengSkillAction_Name), Description = nameof(PlugInResources.SoulBarrierStrengSkillAction_Description), ResourceType = typeof(PlugInResources))]
[Guid("05fdea2a-ac92-4b2c-8305-001e97ec26a8")]
public class SoulBarrierStrengSkillAction : TargetedSkillDefaultPlugin
{
    private const ushort Strengthener = 403;

    /// <inheritdoc />
    public override short Key => (short)Strengthener;

    /// <inheritdoc />
    protected override IReadOnlyList<EffectPowerUp> GetAdditionalPowerUps(Player player, SkillEntry skill)
    {
        var level = player.SkillList?.GetSkill(Strengthener)?.Level ?? 0;
        var toll = SkillCosts.GetSoulBarrierToll(player.Attributes?[Stats.MaximumMana] ?? 0, level);
        return toll > 0 ? [new(Stats.SoulBarrierManaTollPerHit, new ConstantElement(toll))] : [];
    }
}
