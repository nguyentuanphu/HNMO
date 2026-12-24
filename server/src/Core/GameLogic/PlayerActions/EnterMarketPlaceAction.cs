// <copyright file="EnterMarketPlaceAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions;

using HNMO.GameLogic.Limits;

/// <summary>Brings a player to the market, and back to the town.</summary>
public class EnterMarketPlaceAction
{
    private const short Town = 0;
    private const short Market = 79;

    /// <summary>Goes from the town to the market, or from the market to the town.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: any opened NPC on one of the two maps does it, it's free, and the player arrives at the spawn gate, or else at any gate.</remarks>
    public async ValueTask WarpToMarketPlaceAsync(Player player)
    {
        short? number = player.CurrentMap?.Definition.Number switch
        {
            Town => Market,
            Market => Town,
            _ => null,
        };
        if (number is null
            || player.OpenedNpc is null
            || player.PlayerState.CurrentState != PlayerState.NpcDialogOpened
            || player.GameContext.Configuration.Maps.FirstOrDefault(x => x.Number == number && x.Discriminator == 0) is not { } map
            || (map.ExitGates.FirstOrDefault(x => x.IsSpawnGate) ?? map.ExitGates.FirstOrDefault()) is not { } gate
            || await player.GameContext.Restrictions.RefuseInRealmAsync(player, RestrictedAction.Warp).ConfigureAwait(false))
        {
            return;
        }

        if (player.GameContext.WarpRules.GetRefusal(player, map) is { } refusal)
        {
            player.ShowMessage(() => refusal);
        }
        else
        {
            await player.WarpToAsync(gate).ConfigureAwait(false);
        }
    }
}
