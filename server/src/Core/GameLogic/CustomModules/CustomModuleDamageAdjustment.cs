// <copyright file="CustomModuleDamageAdjustment.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Seasons;

/// <summary>
/// Applies capped PvM-only damage and defense bonuses from <see cref="CustomModuleBundleManager"/>.
/// Strictly returns zero modification across all five PvP modes (PK, Duel, Castle Siege, Guild War, Arena).
/// </summary>
public sealed class CustomModuleDamageAdjustment : IDamageAdjustment
{
    private readonly IGameContext _context;

    /// <summary>Initializes a new instance of the <see cref="CustomModuleDamageAdjustment"/> class.</summary>
    /// <param name="context">The game context.</param>
    public CustomModuleDamageAdjustment(IGameContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        this._context = context;
    }

    /// <summary>Classifies an attack strictly into <see cref="CustomModuleCombatContext.PvM"/> or one of the five PvP modes, treating pets and summoned monsters as player-controlled.</summary>
    /// <param name="context">The game context.</param>
    /// <param name="attack">The attack being evaluated.</param>
    /// <returns>The classified combat context.</returns>
    public static CustomModuleCombatContext ClassifyCombatContext(IGameContext context, Attack attack)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(attack);

        var attackerPlayer = ResolveOwningPlayer(attack.Attacker);
        var defenderPlayer = ResolveOwningPlayer(attack.Defender);
        var isPvp = attack.IsPvp || (IsPlayerControlled(attack.Attacker) && IsPlayerControlled(attack.Defender));
        if (!isPvp)
        {
            return CustomModuleCombatContext.PvM;
        }

        if (attack.IsDuel)
        {
            return CustomModuleCombatContext.Duel;
        }

        if (CastleSiegePlugIn.GetContext(context)?.Battle is { IsRunning: true })
        {
            return CustomModuleCombatContext.CastleSiege;
        }

        if (attackerPlayer?.IsInGuildWar == true || defenderPlayer?.IsInGuildWar == true)
        {
            return CustomModuleCombatContext.GuildWar;
        }

        if (SeasonRegistry.Get(context.Realm).IsArena)
        {
            return CustomModuleCombatContext.Arena;
        }

        return CustomModuleCombatContext.Pk;
    }

    /// <inheritdoc />
    public int Adjust(int damage, Attack attack)
    {
        if (damage <= 0 || this._context.CustomModules is not { Current.EffectiveSwitches.PvmRanksAndTransformRings: true } modules)
        {
            return damage;
        }

        var combatContext = ClassifyCombatContext(this._context, attack);
        if (combatContext != CustomModuleCombatContext.PvM)
        {
            // Explicitly route through EvaluateCombatBonuses so every fight between players
            // (direct, pet, Dark Raven, summon, reflect, or area skill hitting a player) yields strictly zero bonus.
            _ = modules.EvaluateCombatBonuses(combatContext, 0, 1, usingTransformRing: false);
            return damage;
        }

        var attackerPlayer = ResolveOwningPlayer(attack.Attacker);
        var defenderPlayer = ResolveOwningPlayer(attack.Defender);

        if (attackerPlayer is not null && !IsPlayerControlled(attack.Defender))
        {
            var level = GetEffectiveLevel(attackerPlayer);
            var bonuses = modules.EvaluateCombatBonuses(combatContext, modules.GetPvmPoints(attackerPlayer), level);
            if (bonuses.PvmDamageBonusPercent > 0)
            {
                return Math.Max(1, (int)Math.Round(damage * (1.0 + (bonuses.PvmDamageBonusPercent / 100.0))));
            }
        }
        else if (defenderPlayer is not null && !IsPlayerControlled(attack.Attacker))
        {
            var level = GetEffectiveLevel(defenderPlayer);
            var bonuses = modules.EvaluateCombatBonuses(combatContext, modules.GetPvmPoints(defenderPlayer), level);
            if (bonuses.PvmDefenseBonusPercent > 0)
            {
                return Math.Max(1, (int)Math.Round(damage * (1.0 - (bonuses.PvmDefenseBonusPercent / 100.0))));
            }
        }

        return damage;
    }

    private static int GetEffectiveLevel(Player player)
    {
        var total = (int)(player.Attributes?[Stats.TotalLevel] ?? 0);
        return total > 0 ? total : (int)(player.Attributes?[Stats.Level] ?? 0);
    }

    private static bool IsPlayerControlled(ICombatant combatant)
        => combatant.Kind is CombatantKind.Player or CombatantKind.Pet or CombatantKind.SummonedMonster
            || ResolveOwningPlayer(combatant) is not null;

    private static Player? ResolveOwningPlayer(ICombatant? combatant)
    {
        var current = combatant;
        for (var depth = 0; depth < 8 && current is not null; depth++)
        {
            if (current is Player player)
            {
                return player;
            }

            if (current is NPC.Monster { SummonedBy: { } summoner })
            {
                current = summoner;
                continue;
            }

            current = current.Owner;
        }

        return null;
    }
}
