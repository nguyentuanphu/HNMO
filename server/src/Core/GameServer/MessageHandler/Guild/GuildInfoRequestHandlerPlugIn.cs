// <copyright file="GuildInfoRequestHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Sends the name and the logo of a guild.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.GuildInfoRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.GuildInfoRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("CFEA6FCB-0CF4-4C11-8730-3D25EC08B6B0")]
public class GuildInfoRequestHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly GuildInfoRequestAction _action = new();

    /// <inheritdoc />
    public override byte Key => GuildInfoRequest.Code;

    /// <inheritdoc />
    protected override int MinimumLength => GuildInfoRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.RequestGuildInfoAsync(player, ((GuildInfoRequest)packet).GuildId);
}
