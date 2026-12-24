// <copyright file="ChainLightningSkillPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Skills;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;

/// <summary>Lets a Chain Lightning jump to up to two others near its target.</summary>
/// <remarks>Unconfirmed: who is dead or out of reach when the lightning comes isn't hit.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.ChainLightningSkillPlugIn_Name), Description = nameof(PlugInResources.ChainLightningSkillPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("298C5FF8-03A2-476B-B064-A59E73DFCEB9")]
public class ChainLightningSkillPlugIn : IAreaSkillPlugIn
{
    /// <inheritdoc />
    public virtual short Key => 215;

    /// <inheritdoc />
    public async ValueTask AfterTargetGotAttackedAsync(IAttacker attacker, IAttackable target, SkillEntry skillEntry, Point targetAreaCenter, HitInfo? hitInfo)
    {
        if (attacker is not Player player || player.SkillList?.GetAttackSkill(skillEntry) is not { } attack)
        {
            return;
        }

        var position = target.Position;
        var others = SkillUse.GetEnemies(player, position, byte.MaxValue).Select(x => (x, x.Position));
        var targets = ChainLightning.SelectTargets(target, position, others);
        await player.ForEachWorldObserverAsync<IShowChainLightningPlugIn>(x => x.ShowLightningChainAnimationAsync(player, skillEntry.Skill!, [.. targets.Select(y => y.Target)]), true).ConfigureAwait(false);
        player.RunInBackground(async () =>
        {
            foreach (var (other, factor) in targets.Skip(1))
            {
                await player.GameContext.Clock.Delay(ChainLightning.Interval).ConfigureAwait(false);
                if (SkillUse.CanAttack(player, other, byte.MaxValue))
                {
                    await player.AttackAsync(other, attack, false, factor).ConfigureAwait(false);
                }
            }
        });
    }
}
