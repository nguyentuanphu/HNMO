// <copyright file="NovaSkillStartPlugin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Skills;
using HNMO.GameLogic.Views.World;

/// <summary>Begins to charge Nova. It goes off by itself at the last stage.</summary>
/// <remarks>Unconfirmed: the number 58 of the start; each of the twelve stages takes a twelfth of the costs, and Nova goes off when the next one can't be paid; the bonus of the stage is added to the damage of the skill; whoever dies or leaves the map meanwhile doesn't release it.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.NovaSkillStartPlugin_Name), Description = nameof(PlugInResources.NovaSkillStartPlugin_Description), ResourceType = typeof(PlugInResources))]
[Guid("e966e7eb-58b8-4356-8725-5da9f43c1fa4")]
public class NovaSkillStartPlugin : TargetedSkillPluginBase
{
    /// <summary>The number of Nova itself, which the player has to learn.</summary>
    public const short Nova = 40;

    private const int Radius = 6;

    /// <inheritdoc />
    public override short Key => 58;

    /// <inheritdoc />
    public override async ValueTask PerformSkillAsync(Player player, IAttackable target, ushort skillId)
    {
        if (player.SkillList?.GetSkill((ushort)Nova) is not { Skill: { } skill } entry
            || player.CurrentMap is not { } map
            || player.IsInSafezone
            || !SkillUse.CanUse(player, skill)
            || !SkillUse.CheckSkillCooldown(player, skill.Number)
            || !player.GameContext.SkillRules.TryStartDelay(player, skill.Number))
        {
            return;
        }

        var costs = SkillUse.GetCosts(player, skill).Select(x => (x.Attribute, x.Amount / NovaCharge.MaximumStage)).ToList();
        var charge = player.BeginCharge();
        await player.ForEachWorldObserverAsync<IShowSkillAnimationPlugIn>(x => x.ShowNovaStartAsync(player), true).ConfigureAwait(false);
        player.RunInBackground(async () =>
        {
            var stage = await ChargeAsync(player, map, costs, charge).ConfigureAwait(false);
            if (player.EndCharge(charge) && player.CurrentMap == map && SkillUse.CanAct(player))
            {
                await ReleaseAsync(player, entry, stage, charge.ExplicitTargetId).ConfigureAwait(false);
            }
        });
    }

    private static async Task<int> ChargeAsync(Player player, GameMap map, IReadOnlyList<(AttributeDefinition Attribute, float Amount)> costs, SkillCancellationTokenSource charge)
    {
        var stage = 0;
        try
        {
            while (stage < NovaCharge.MaximumStage)
            {
                await player.GameContext.Clock.Delay(NovaCharge.StageDuration, charge.Token).ConfigureAwait(false);
                if (player.CurrentMap != map || !player.TryPay(costs))
                {
                    break;
                }

                var reached = (byte)++stage;
                await player.ForEachWorldObserverAsync<IShowSkillStageUpdatePlugIn>(x => x.UpdateSkillStageAsync(player, Nova, reached), true).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // The player releases it, or begins again.
        }

        return stage;
    }

    private static async ValueTask ReleaseAsync(Player player, SkillEntry entry, int stage, ushort? targetId)
    {
        if (player.SkillList?.GetAttackSkill(entry) is not { } attack)
        {
            return;
        }

        attack = attack with { AttackDamage = attack.AttackDamage + NovaCharge.GetDamage(stage) };
        var named = targetId is { } id ? player.CurrentMap?.GetObject(id) as IAttackable : null;
        await SkillUse.ShowAsync(player, named, entry.Skill!, false).ConfigureAwait(false);
        foreach (var target in SkillUse.GetEnemies(player, player.Position, Radius))
        {
            await player.AttackAsync(target, attack).ConfigureAwait(false);
        }
    }
}
