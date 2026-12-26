// <copyright file="PartyListRequestHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Shows the members of the party.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.PartyListRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.PartyListRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("2650E346-69EF-4A9E-82BA-5F0B9591A548")]
public class PartyListRequestHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly PartyListRequestAction _action = new();

    /// <inheritdoc />
    public override byte Key => PartyListRequest.Code;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.RequestPartyListAsync(player);
}
