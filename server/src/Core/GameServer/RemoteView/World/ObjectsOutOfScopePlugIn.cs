// <copyright file="ObjectsOutOfScopePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Removes objects from the view of the client.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ObjectsOutOfScopePlugIn_Name), Description = nameof(PlugInResources.ObjectsOutOfScopePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("88CEA9CE-C186-4FD0-B6CC-6466D8A7531C")]
public class ObjectsOutOfScopePlugIn(RemotePlayer player) : IObjectsOutOfScopePlugIn
{
    private const int MaximumObjectsPerPacket = 125;

    /// <inheritdoc />
    public async ValueTask ObjectsOutOfScopeAsync(IEnumerable<IIdentifiable> objects)
    {
        foreach (var ids in objects.Select(x => x.GetId(player)).ToArray().Chunk(MaximumObjectsPerPacket))
        {
            await player.Connection.SendPacketAsync(MapObjectOutOfScopeRef.GetRequiredSize(ids.Length), data =>
            {
                var packet = new MapObjectOutOfScopeRef(data) { ObjectCount = (byte)ids.Length };
                for (var i = 0; i < ids.Length; i++)
                {
                    var entry = packet[i];
                    entry.Id = ids[i];
                }
            }).ConfigureAwait(false);
        }
    }
}
