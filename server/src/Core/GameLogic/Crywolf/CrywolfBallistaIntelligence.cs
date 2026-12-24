// <copyright file="CrywolfBallistaIntelligence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;

/// <summary>A monster which only shoots at a place of the fortress. It doesn't defend itself.</summary>
/// <param name="monster">The monster.</param>
/// <param name="settings">The settings.</param>
/// <param name="ballista">Where it aims.</param>
/// <param name="getStage">Gets what the army does.</param>
public sealed class CrywolfBallistaIntelligence(Monster monster, CrywolfEventDefinition settings, CrywolfBallista ballista, Func<CrywolfArmyStage> getStage) : INpcIntelligence
{
    /// <inheritdoc />
    public async ValueTask<TimeSpan> ActAsync()
    {
        if (getStage() == CrywolfArmyStage.Wait || !monster.CanAttack)
        {
            return monster.Definition.MoveDelay;
        }

        var target = new Point(this.Spread(ballista.TargetX), this.Spread(ballista.TargetY));
        var players = monster.CurrentMap.GetObjects().OfType<Player>().Where(x => NpcAttack.IsInRange(target, x.Position, settings.BallistaEffectRadius)).ToList();
        foreach (var player in players)
        {
            player.Show<ICrywolfEventViewPlugIn>(x => x.ShowBallistaAttackAsync(monster, target));
        }

        foreach (var player in players.Where(x => x is { IsAlive: true, IsInSafezone: false } && NpcAttack.IsInRange(target, x.Position, settings.BallistaHitRadius)))
        {
            await monster.HitWithoutSkillAsync(player).ConfigureAwait(false);
        }

        return monster.Definition.AttackDelay;
    }

    /// <inheritdoc />
    public void RegisterHit(ICombatant attacker)
    {
        // It doesn't matter who it was.
    }

    /// <inheritdoc />
    public void Forget()
    {
        // It remembers nothing.
    }

    private byte Spread(byte value)
        => (byte)Math.Clamp(value + monster.Random.NextInt(-settings.BallistaTargetSpread, settings.BallistaTargetSpread + 1), byte.MinValue, byte.MaxValue);
}
