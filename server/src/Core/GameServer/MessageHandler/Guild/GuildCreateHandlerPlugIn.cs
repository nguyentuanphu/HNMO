// <copyright file="GuildCreateHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Founds a guild.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.GuildCreateHandlerPlugIn_Name), Description = nameof(PlugInResources.GuildCreateHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("0AAE71C1-72DF-47D6-AF88-CDDC5D5C7311")]
[MinimumClient(1, 0, ClientLanguage.Invariant)]
public class GuildCreateHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly HnmoPacketRateLimiter _limiter = new(8, 3);
    private readonly GuildCreateAction _action = new();

    /// <inheritdoc />
    public override byte Key => GuildCreateRequest.Code;

    /// <inheritdoc />
    protected override int MinimumLength => GuildCreateRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        GuildCreateRequest message = packet;
        return this._limiter.TryTake(player) ? this._action.CreateGuildAsync(player, message.GuildName, message.GuildEmblem.ToArray()) : default;
    }
}
