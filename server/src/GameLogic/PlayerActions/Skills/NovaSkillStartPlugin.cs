// <copyright file="NovaSkillStartPlugin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using System.Runtime.InteropServices;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views.World;
using HNMO.PlugIns;

/// <summary>
/// The start nova skill action.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.NovaSkillStartPlugin_Name), Description = nameof(PlugInResources.NovaSkillStartPlugin_Description), ResourceType = typeof(PlugInResources))]
[Guid("e966e7eb-58b8-4356-8725-5da9f43c1fa4")]
public class NovaSkillStartPlugin : TargetedSkillPluginBase
{
    private const ushort NovaEndSkillId = 40;

    private static readonly TimeSpan NovaStepDelay = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// The nova damage per stage, which is still hardcoded. May be configurable later.
    /// </summary>
    private static readonly int[] NovaDamageTable = { 0, 20, 50, 99, 160, 225, 325, 425, 550, 700, 880, 1090, 1320 };

    /// <inheritdoc/>
    public override short Key => 58;

    /// <inheritdoc />
    public override async ValueTask PerformSkillAsync(Player player, IAttackable target, ushort skillId)
    {
        if (player.SkillCancelTokenSource is not null)
        {
            // A nova is already ongoing.
            return;
        }

        var skillEntry = player.SkillList?.GetSkill(NovaEndSkillId);
        if (skillEntry?.Skill is null)
        {
            return;
        }

        if (PlugIns.GameplayRules.PlayerRulesPlugIn.For(player.GameContext).IsOff(skillEntry.Skill))
        {
            await player.RefuseSwitchedOffSkillAsync(skillEntry.Skill).ConfigureAwait(false);
            return;
        }

        if (player.Attributes is null
            || !player.IsAlive
            || AttackActionValidator.IsIncapacitated(player)
            || player.IsAtSafezone()
            || !player.CompliesRequirements(skillEntry.Skill)
            || !SkillEquipmentValidator.HasRequiredEquipment(player, skillEntry.Skill))
        {
            return;
        }

        // Consume full ability points first (from NovaStart or from Nova skill 40)...
        var novaStart = player.GameContext.Configuration.Skills.First(s => s.Number == skillId);
        var startRequirements = novaStart.ConsumeRequirements
            .Concat(skillEntry.Skill.ConsumeRequirements.Where(r => r.Attribute == Stats.CurrentAbility && novaStart.ConsumeRequirements.All(n => n.Attribute != Stats.CurrentAbility)))
            .ToList();
        if (startRequirements.Any(r => player.GetRequiredValue(r) > player.Attributes![r.Attribute]))
        {
            return;
        }

        foreach (var requirement in startRequirements)
        {
            player.Attributes!.Update(requirement.Attribute!, value => value - player.GetRequiredValue(requirement));
        }

        await player.ForEachWorldObserverAsync<IShowSkillAnimationPlugIn>(p => p.ShowNovaStartAsync(player), true).ConfigureAwait(false);
        var cancellationTokenSource = new SkillCancellationTokenSource();
        player.SkillCancelTokenSource = cancellationTokenSource;

        _ = DetachedTask.Run(() => this.RunNovaAsync(player, skillEntry, cancellationTokenSource).AsTask());
    }

    private static void ClearCancelToken(Player player, SkillCancellationTokenSource cancellationTokenSource)
    {
        if (ReferenceEquals(player.SkillCancelTokenSource, cancellationTokenSource))
        {
            player.SkillCancelTokenSource.Dispose();
            player.SkillCancelTokenSource = null;
        }
    }

    private async ValueTask RunNovaAsync(Player player, SkillEntry skillEntry, SkillCancellationTokenSource cancellationTokenSource)
    {
        var cancellationToken = cancellationTokenSource.Token;
        if (player.Attributes is not { } playerAttributes
            || skillEntry.Skill is null)
        {
            ClearCancelToken(player, cancellationTokenSource);
            return;
        }

        byte completedSteps = 0;

        var stepDamageElement = new SimpleElement(0, AggregateType.AddRaw);
        playerAttributes.AddElement(stepDamageElement, Stats.NovaStageDamage);
        try
        {
            try
            {
                while (completedSteps < NovaDamageTable.Length - 1)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (!this.TryConsumeNovaStepRequirements(player, skillEntry.Skill))
                    {
                        break;
                    }

                    completedSteps++;
                    stepDamageElement.Value = NovaDamageTable[completedSteps];
                    var steps = completedSteps;
                    await player.ForEachWorldObserverAsync<IShowSkillStageUpdatePlugIn>(p => p.UpdateSkillStageAsync(player, this.Key, steps), true).ConfigureAwait(false);
                    await Task.Delay(NovaStepDelay, cancellationToken).ConfigureAwait(false); // Hint: Player could cancel the nova 500 ms before end without damage loss - if he is good
                }
            }
            catch (OperationCanceledException)
            {
                // This is expected when the player stopped nova before.
            }

            await this.AttackTargetsAsync(player, skillEntry, cancellationTokenSource).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            player.Logger.LogError(ex, "Unexpected error during performing nova skill");
        }
        finally
        {
            player.Attributes?.RemoveElement(stepDamageElement, Stats.NovaStageDamage);
            ClearCancelToken(player, cancellationTokenSource);
        }
    }

    private async ValueTask AttackTargetsAsync(Player player, SkillEntry skillEntry, SkillCancellationTokenSource cancellationTokenSource)
    {
        if (!player.IsAlive || player.IsAtSafezone() || skillEntry.Skill is not { } skill)
        {
            return;
        }

        await player.ForEachWorldObserverAsync<IShowSkillAnimationPlugIn>(p => p.ShowSkillAnimationAsync(player, player, skill.Number, true), true).ConfigureAwait(false);
        var explicitTargetId = cancellationTokenSource.ExplicitTargetId;
        var targets = this.DetermineTargets(player, skill, explicitTargetId);

        // Set cancellation token source to null, so that the next nova can be started.
        player.SkillCancelTokenSource?.Dispose();
        player.SkillCancelTokenSource = null;

        await Task.Delay(500, CancellationToken.None).ConfigureAwait(false);

        foreach (var target in targets)
        {
            var hitInfo = await target.AttackByAsync(player, skillEntry, false).ConfigureAwait(false);
            if (hitInfo is not null)
            {
                player.RecordAttackOn(target);
            }
            if (hitInfo is { SkillEntry.Skill: not null } && skillEntry != hitInfo.Value.SkillEntry)
            {
                // The hit generated a different skill (e.g. ice) than the one originally casted.
                var success = await target.TryApplyElementalEffectsAsync(player, skillEntry, hitInfo).ConfigureAwait(false);
                await player.ForEachWorldObserverAsync<IShowSkillAnimationPlugIn>(p => p.ShowSkillAnimationAsync(player, target, hitInfo.Value.SkillEntry.Skill, success), true).ConfigureAwait(false);
            }
        }
    }

    private IEnumerable<IAttackable> DetermineTargets(Player player, Skill skill, ushort? explicitTargetId)
    {
        bool FilterPlayer(Player attackable)
        {
            if (attackable == player)
            {
                // Don't attack yourself
                return false;
            }

            if (attackable.Id == explicitTargetId)
            {
                return true;
            }

            if (player.GuildWarContext is { } attackerContext
                && attackable.GuildWarContext is { } defenderContext
                && attackerContext.Team != defenderContext.Team
                && attackerContext.Score == defenderContext.Score)
            {
                return true;
            }

            return attackable.CanBeHitByAreaSkill(player);
        }

        bool FilterMonster(Monster monster)
        {
            if (monster.Id == explicitTargetId)
            {
                return true;
            }

            if (monster.SummonedBy is not { } summonedBy)
            {
                // attack all monsters which are not summoned by a player.
                return true;
            }

            return FilterPlayer(summonedBy);
        }

        var targets = player.CurrentMap!
            .GetAttackablesInRange(player.Position, skill.Range)
            .Where(a => a.IsAlive)
            .Where(a => a is not Monster || FilterMonster((Monster)a))
            .Where(a => a is not Player || FilterPlayer((Player)a));

        return targets;
    }

    private bool TryConsumeNovaStepRequirements(Player player, Skill skill)
    {
        if (player.Attributes is not { } attributes)
        {
            return false;
        }

        var stepRequirements = skill.ConsumeRequirements.Where(r => r.Attribute != Stats.CurrentAbility).ToList();
        if (stepRequirements.Any(r => player.GetRequiredValue(r) > attributes[r.Attribute]))
        {
            return false;
        }

        foreach (var requirement in stepRequirements)
        {
            attributes.Update(requirement.Attribute!, value => value - player.GetRequiredValue(requirement));
        }

        return true;
    }
}