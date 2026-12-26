// <copyright file="CrywolfContractRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.MiniGames;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Asks for the contract with an altar.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CrywolfContractRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.CrywolfContractRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("6F1B9A28-4D7C-4E53-B8A2-3C9E5F1D7B48")]
[BelongsToGroup(CrywolfGroupHandlerPlugIn.GroupKey)]
public class CrywolfContractRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => CrywolfContractRequest.SubCode;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length >= CrywolfContractRequest.Length && CrywolfPlugIn.GetContext(player.GameContext) is { } context)
        {
            CrywolfContractRequest request = packet;
            await context.ContractAltarAsync(player, request.StatueId).ConfigureAwait(false);
        }
    }
}
