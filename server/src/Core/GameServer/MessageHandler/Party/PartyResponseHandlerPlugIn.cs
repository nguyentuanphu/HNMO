// <copyright file="PartyResponseHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Answers an invitation to a party.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.PartyResponseHandlerPlugIn_Name), Description = nameof(PlugInResources.PartyResponseHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("BD1E7C33-A80E-439F-B8E2-B2C22A68126B")]
public class PartyResponseHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private const int NeededLength = 4;

    private readonly PartyResponseAction _action = new();

    /// <inheritdoc />
    public override byte Key => PartyInviteResponse.Code;

    /// <inheritdoc />
    protected override int MinimumLength => NeededLength;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.HandleResponseAsync(player, ((PartyInviteResponse)packet).Accepted);
}
