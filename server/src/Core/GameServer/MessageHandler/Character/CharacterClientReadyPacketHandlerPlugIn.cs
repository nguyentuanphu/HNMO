// <copyright file="CharacterClientReadyPacketHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Character;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Notes that the client has loaded the new map.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CharacterClientReadyPacketHandlerPlugIn_Name), Description = nameof(PlugInResources.CharacterClientReadyPacketHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("8FB0AD6B-B3A6-4BF7-865B-EB4DF3C2A52F")]
[BelongsToGroup(CharacterGroupHandlerPlugIn.GroupKey)]
public class CharacterClientReadyPacketHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => ClientReadyAfterMapChange.SubCode;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => player.ClientReadyAfterMapChangeAsync();
}
