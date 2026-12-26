// <copyright file="PartyKickHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Party;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Party;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Removes a member from the party.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.PartyKickHandlerPlugIn_Name), Description = nameof(PlugInResources.PartyKickHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("26D0FEF9-8171-4098-87AE-030054163509")]
public class PartyKickHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly PartyKickAction _action = new();

    /// <inheritdoc />
    public override byte Key => PartyPlayerKickRequest.Code;

    /// <inheritdoc />
    protected override int MinimumLength => PartyPlayerKickRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.KickPlayerAsync(player, ((PartyPlayerKickRequest)packet).PlayerIndex);
}
