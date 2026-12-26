// <copyright file="PartyRequestHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Invites another player to the party.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.PartyRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.PartyRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("759D5B1A-A2F9-4DE8-A03E-023A4810111D")]
public class PartyRequestHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly PartyRequestAction _action = new();

    /// <inheritdoc />
    public override byte Key => PartyInviteRequest.Code;

    /// <inheritdoc />
    protected override int MinimumLength => PartyInviteRequest.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        if (await player.GetObservingPlayerWithIdAsync(((PartyInviteRequest)packet).TargetPlayerId).ConfigureAwait(false) is { } invited)
        {
            await this._action.HandlePartyRequestAsync(player, invited).ConfigureAwait(false);
        }
    }
}
