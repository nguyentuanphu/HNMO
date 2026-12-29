// <copyright file="PlayerFights.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Combat;

using HNMO.GameLogic.PlugIns;

/// <summary>Decides whether players may hit each other on a server.</summary>
internal static class PlayerFights
{
    /// <summary>Determines whether somebody may hit a target, as far as fights between players are concerned.</summary>
    /// <param name="attacker">Who attacks. Its owner counts, if it has one. Without a player everything is allowed.</param>
    /// <param name="target">The target.</param>
    /// <returns><c>true</c>, if the target isn't another player, or if no plug-in and no setting of the server is against it.</returns>
    /// <remarks>
    /// Unconfirmed: a monster which another player has summoned counts like this player. The battle zone is the one of the stored map,
    /// not the one of the gens.
    /// </remarks>
    public static bool AreAllowed(ICombatant attacker, IAttackable target)
    {
        if ((attacker as Player ?? attacker.Owner as Player) is not { } player || (target as Player ?? target.Owner as Player) is not { } other || other == player)
        {
            return true;
        }

        if (player.IsDuelSpectator || other.IsDuelSpectator)
        {
            return false;
        }

        if (player.GameContext.PlugInManager.GetPlugInPoint<IPlayerAttackRestrictionPlugIn>() is { } restrictions)
        {
            var args = new PlayerAttackingArgs(player, other);
            restrictions.PlayerAttacking(args);
            if (args.Cancel)
            {
                return false;
            }
        }

        return player.GameContext is not IGameServerContext { PvpEnabled: false }
            || player.CurrentMap?.Definition.BattleZone is not null
            || (player.CurrentMap is { } map && Gens.GensRegister.IsBattleZone(player.GameContext, map.Definition.Number) && Gens.GensRegister.AreRivals(player, other))
            || (player.CurrentMiniGame is { AllowPlayerKilling: true } game && game == other.CurrentMiniGame);
    }
}
