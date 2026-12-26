// <copyright file="ChangeTerrainAttributesViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.MiniGames;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Changes the ground of the map during a game.</summary>
/// <remarks>More than 62 areas are split into several packets, which are too long for the client in the old server (BUG-RV-08).</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ChangeTerrainAttributesViewPlugIn_Name), Description = nameof(PlugInResources.ChangeTerrainAttributesViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D408B6C5-E4DE-496F-B911-F2DA893E9A96")]
public class ChangeTerrainAttributesViewPlugIn(RemotePlayer player) : IChangeTerrainAttributesViewPlugin
{
    /// <summary>More areas don't fit into the length of the packet, which has only one byte.</summary>
    private const int MaximumAreas = 62;

    /// <inheritdoc />
    public async ValueTask ChangeAttributesAsync(TerrainAttributeType attribute, bool setAttribute, IReadOnlyCollection<(byte StartX, byte StartY, byte EndX, byte EndY)> areas)
    {
        foreach (var part in areas.Chunk(MaximumAreas))
        {
            await player.Connection.SendPacketAsync(ChangeTerrainAttributesRef.GetRequiredSize(part.Length), data =>
            {
                var packet = new ChangeTerrainAttributesRef(data) { Attribute = attribute.ToPacketValue<ChangeTerrainAttributes.TerrainAttributeType>(), RemoveAttribute = !setAttribute, AreaCount = (byte)part.Length };
                for (var i = 0; i < part.Length; i++)
                {
                    var entry = packet[i];
                    (entry.StartX, entry.StartY, entry.EndX, entry.EndY) = part[i];
                }
            }).ConfigureAwait(false);
        }
    }
}
