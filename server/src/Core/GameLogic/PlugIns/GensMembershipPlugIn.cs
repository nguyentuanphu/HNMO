// <copyright file="GensMembershipPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Gens;

/// <summary>Finds the gens of a player who comes into the world, and shows it to the others.</summary>
[Guid("8F4E1A62-0B7C-4D39-A5E8-2C6D9B3F7E14")]
[PlugIn]
public class GensMembershipPlugIn : IPlayerStateChangedPlugIn, IObjectAddedToMapPlugIn
{
    /// <inheritdoc />
    public ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (currentState == PlayerState.CharacterSelection)
        {
            player.GensMember = null;
            player.GensKills.Clear();
        }

        return previousState == PlayerState.CharacterSelection && currentState == PlayerState.EnteredWorld && GensRegister.GetSettings(player.GameContext) is not null
            ? GensRegister.LoadAsync(player)
            : default;
    }

    /// <inheritdoc />
    /// <remarks>The client forgets the values with each map.</remarks>
    public ValueTask ObjectAddedToMapAsync(GameMap map, ILocateable addedObject)
    {
        if (addedObject is Player player && GensRegister.GetGens(player) != GensType.None && GensRegister.GetSettings(player.GameContext) is not null)
        {
            GensRegister.ShowInfo(player);
        }

        return default;
    }
}
