// <copyright file="CastleSiegeDefenseBuyHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Buys a structure of the castle again.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeDefenseBuyHandlerPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeDefenseBuyHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("1FCBF012-63CA-4B76-971F-F5848D2281CF")]
[BelongsToGroup(CastleSiegeGroupHandlerPlugIn.GroupKey)]
public class CastleSiegeDefenseBuyHandlerPlugIn : CastleSiegeSeniorPacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => CastleSiegeDefenseBuyRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => CastleSiegeDefenseBuyRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, CastleSiegeContext siege, Memory<byte> packet)
    {
        CastleSiegeDefenseBuyRequest request = packet;
        return siege.BuyStructureAsync(player, request.NpcNumber, request.NpcIndex);
    }
}
