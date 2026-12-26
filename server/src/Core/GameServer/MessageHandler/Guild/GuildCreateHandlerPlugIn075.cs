// <copyright file="GuildCreateHandlerPlugIn075.cs" company="HNMO">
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

/// <summary>Founds a guild with an old client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.GuildCreateHandlerPlugIn075_Name), Description = nameof(PlugInResources.GuildCreateHandlerPlugIn075_Description), ResourceType = typeof(PlugInResources))]
[Guid("6605E425-F1D5-44AA-864D-EA42B25BB17F")]
public class GuildCreateHandlerPlugIn075 : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly HnmoPacketRateLimiter _limiter = new(8, 3);
    private readonly GuildCreateAction _action = new();

    /// <inheritdoc />
    public override byte Key => GuildCreateRequest075.Code;

    /// <inheritdoc />
    protected override int MinimumLength => GuildCreateRequest075.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        GuildCreateRequest075 message = packet;
        return this._limiter.TryTake(player) ? this._action.CreateGuildAsync(player, message.GuildName, message.GuildEmblem.ToArray()) : default;
    }
}
