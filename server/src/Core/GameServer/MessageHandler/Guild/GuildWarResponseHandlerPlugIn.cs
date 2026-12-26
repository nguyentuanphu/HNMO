// <copyright file="GuildWarResponseHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Answers whether the guild wants a war.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.GuildWarResponseHandlerPlugIn_Name), Description = nameof(PlugInResources.GuildWarResponseHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("50A96257-CD60-420F-A051-9022804241C0")]
public class GuildWarResponseHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly GuildWarAnswerAction _action = new();

    /// <inheritdoc />
    public override byte Key => GuildWarResponse.Code;

    /// <inheritdoc />
    protected override int MinimumLength => GuildWarResponse.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.ProcessAnswerAsync(player, ((GuildWarResponse)packet).Accepted);
}
