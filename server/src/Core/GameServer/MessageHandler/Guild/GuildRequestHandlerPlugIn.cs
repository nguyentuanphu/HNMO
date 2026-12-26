// <copyright file="GuildRequestHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Asks a guild master whether the player may join the guild.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.GuildRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.GuildRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("733B8B1D-7E39-4C5A-B134-D1AAC2E33216")]
public class GuildRequestHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly HnmoPacketRateLimiter _limiter = new(8, 3);
    private readonly GuildRequestAction _action = new();

    /// <inheritdoc />
    public override byte Key => GuildJoinRequest.Code;

    /// <inheritdoc />
    protected override int MinimumLength => GuildJoinRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._limiter.TryTake(player)
        ? this._action.RequestGuildAsync(player, ((GuildJoinRequest)packet).GuildMasterPlayerId)
        : default;
}
