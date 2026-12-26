// <copyright file="GuildRoleAssignHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Guild;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.GameLogic.Views.Guild;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.Packets.ServerToClient;
using Microsoft.Extensions.Logging;

/// <summary>Gives a member another position in the guild.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.GuildRoleAssignHandlerPlugIn_Name), Description = nameof(PlugInResources.GuildRoleAssignHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("76191DD2-AFC3-4FFF-8CB0-BB8DD1641B15")]
public class GuildRoleAssignHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly GuildRoleAssignAction _action = new();

    /// <inheritdoc />
    public override byte Key => GuildRoleAssignRequest.Code;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length < GuildRoleAssignRequest.Length)
        {
            player.Logger.LogWarning("The position which {Player} assigns is too short with {Length} bytes, could be hack attempt.", player.Name, packet.Length);
            return;
        }

        GuildRoleAssignRequest message = packet;
        var position = message.Role switch
        {
            GuildMemberRole.NormalMember => GuildPosition.NormalMember,
            GuildMemberRole.BattleMaster => GuildPosition.BattleMaster,
            GuildMemberRole.AssistantMaster => GuildPosition.AssistantMaster,
            _ => GuildPosition.Undefined,
        };
        if (!Enum.IsDefined((GuildRoleAssignType)message.Type) || position == GuildPosition.Undefined)
        {
            player.Logger.LogWarning("{Player} assigns the position {Role} in the way {Type}, could be hack attempt.", player.Name, message.Role, message.Type);
            return;
        }

        await this._action.AssignRoleAsync(player, message.PlayerName, position).ConfigureAwait(false);
    }
}
