// <copyright file="MapEventStateUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows that an invasion has started or ended.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.MapEventStateUpdatePlugIn_Name), Description = nameof(PlugInResources.MapEventStateUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("8A34C69D-59CC-4251-9E8E-D80154A7AC8C")]
public class MapEventStateUpdatePlugIn(RemotePlayer player) : IMapEventStateUpdatePlugIn
{
    /// <inheritdoc />
    public ValueTask UpdateStateAsync(bool enabled, MapEventType mapEventType)
    {
        var number = mapEventType switch
        {
            MapEventType.RedDragonInvasion => MapEventState.Events.RedDragon,
            MapEventType.GoldenDragonInvasion => MapEventState.Events.GoldenDragon,
            _ => throw new ArgumentOutOfRangeException(nameof(mapEventType), mapEventType, null),
        };
        return player.Connection.SendMapEventStateAsync(enabled, number);
    }
}
