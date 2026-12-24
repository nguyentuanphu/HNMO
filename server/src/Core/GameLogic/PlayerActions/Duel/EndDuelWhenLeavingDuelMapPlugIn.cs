// <copyright file="EndDuelWhenLeavingDuelMapPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Duel;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Ends a duel when one of the two leaves the map. A return after a death to the same map doesn't count.</summary>
[Guid("3DF85180-4C51-437A-8072-8F42EEFED983")]
[PlugIn]
[Display(Name = nameof(PlugInResources.EndDuelWhenLeavingDuelMapPlugIn_Name), Description = nameof(PlugInResources.EndDuelWhenLeavingDuelMapPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class EndDuelWhenLeavingDuelMapPlugIn : IObjectRemovedFromMapPlugIn
{
    /// <inheritdoc />
    public ValueTask ObjectRemovedFromMapAsync(GameMap map, ILocateable removedObject)
    {
        if (removedObject is Player { DuelRoom: { } room } player
            && room.State != DuelState.DuelRequested
            && room.IsOn(map)
            && !player.IsOnTheWayTo(map.Definition))
        {
            room.Leave(player);
        }

        return default;
    }
}
