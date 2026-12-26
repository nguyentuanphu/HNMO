// <copyright file="GuildListRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Guild;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Sends the list of the members of the guild.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.GuildListRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.GuildListRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("CF021A55-8AC7-45E4-A1C2-B61EADEA9099")]
public class GuildListRequestHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly GuildListRequestAction _action = new();

    /// <inheritdoc />
    public override byte Key => GuildListRequest.Code;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.RequestGuildListAsync(player);
}
