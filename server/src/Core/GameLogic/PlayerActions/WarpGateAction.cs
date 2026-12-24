// <copyright file="WarpGateAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.World;

/// <summary>Brings a player who has walked into a gate to the other side.</summary>
public class WarpGateAction
{
    private const short LandOfTrials = 31;

    /// <summary>Goes through a gate, if the player may.</summary>
    /// <param name="player">The player.</param>
    /// <param name="gate">The gate.</param>
    /// <returns>The task.</returns>
    public async ValueTask EnterGateAsync(Player player, EnterGate gate)
    {
        if (!await TryEnterAsync(player, gate).ConfigureAwait(false))
        {
            await player.InvokeViewPlugInAsync<IMapChangePlugIn>(x => x.MapChangeFailedAsync()).ConfigureAwait(false);
        }
    }

    private static async ValueTask<bool> TryEnterAsync(Player player, EnterGate gate)
    {
        if (gate.TargetGate is not { Map: { } map } target
            || player.SelectedCharacter is null
            || await player.GameContext.Restrictions.RefuseInRealmAsync(player, RestrictedAction.Warp).ConfigureAwait(false))
        {
            return false;
        }

        if ((player.GameContext.WarpRules.GetRefusal(player, map) ?? player.GetLevelRefusal(gate.LevelRequirement)) is { } refusal)
        {
            player.ShowMessage(() => refusal);
            return false;
        }

        // Unconfirmed: the gate also has to be on the map where the player is.
        if (player.CurrentMap?.Definition.EnterGates.Contains(gate) is not true || !new GateArea(gate.X1, gate.Y1, gate.X2, gate.Y2).IsInReach(player.Position))
        {
            return false;
        }

        var args = new WarpGateEnteringArgs(player, target);
        if (player.GameContext.PlugInManager.GetPlugInPoint<IWarpGateEnteringPlugIn>() is { } plugIn)
        {
            await plugIn.WarpGateEnteringAsync(args).ConfigureAwait(false);
        }

        if (args.Cancel)
        {
            return await StayAsync(player).ConfigureAwait(false);
        }

        if (map.Number == LandOfTrials && !await player.GameContext.CastleSiegeTaxes.TryPayHuntEntryFeeAsync(player).ConfigureAwait(false))
        {
            return await StayAsync(player).ConfigureAwait(false);
        }

        return await player.WarpToAsync(target).ConfigureAwait(false);
    }

    /// <summary>Lets the client, which is already on its way, load the map again where the player stands. Otherwise its loading screen wouldn't end.</summary>
    private static async ValueTask<bool> StayAsync(Player player)
    {
        var here = player.Position;
        return player.CurrentMap is { } current
            && await player.WarpToAsync(new ExitGate { Map = current.Definition, X1 = here.X, Y1 = here.Y, X2 = here.X, Y2 = here.Y, Direction = player.Rotation }).ConfigureAwait(false);
    }
}
