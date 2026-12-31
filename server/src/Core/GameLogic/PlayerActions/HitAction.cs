// <copyright file="HitAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.Skills;
using HNMO.GameLogic.Views.World;

/// <summary>Hits a target without a skill.</summary>
/// <remarks>
/// Missing in the spec: the range of the weapons. Here it's three tiles, and seven with a bow. Unconfirmed: the effect of a
/// transformation is the one of the attack skill of its monster, and it's only rolled when the hit does damage.
/// </remarks>
public class HitAction
{
    private const int NearRange = 3;
    private const int FarRange = 7;

    /// <summary>Hits a target.</summary>
    /// <param name="player">The player.</param>
    /// <param name="target">The target.</param>
    /// <param name="attackAnimation">The number of the animation.</param>
    /// <param name="lookingDirection">Where the player looks.</param>
    /// <returns>The task.</returns>
    public async ValueTask HitAsync(Player player, IAttackable target, byte attackAnimation, Direction lookingDirection)
    {
        var isBowOrCrossbow = player.Attributes?[Stats.IsBowEquipped] > 0 || player.Attributes?[Stats.IsCrossBowEquipped] > 0;
        var range = isBowOrCrossbow ? FarRange : NearRange;
        if (isBowOrCrossbow && player.Attributes is { } attributes && attributes[Stats.AmmunitionConsumptionRate] > 0 && attributes[Stats.AmmunitionAmount] < 1)
        {
            return;
        }

        if (!SkillUse.CanAttack(player, target, range) || !await SkillUse.IsInTimeAsync(player, null).ConfigureAwait(false))
        {
            return;
        }

        player.Rotation = lookingDirection;
        await player.ForEachWorldObserverAsync<IShowAnimationPlugIn>(x => x.ShowAnimationAsync(player, attackAnimation, target, lookingDirection), false).ConfigureAwait(false);
        var hit = await player.AttackAsync(target).ConfigureAwait(false);
        if (hit is { Hit.TotalDamage: > 0 }
            && player.Attributes?[Stats.TransformationSkin] is > 0 and var skin
            && player.GameContext.Configuration.Monsters.FirstOrDefault(x => x.Number == (short)skin)?.AttackSkill is { } skill)
        {
            await player.ApplyEffectAsync(target, skill.ToAttackSkill()).ConfigureAwait(false);
        }
    }
}
