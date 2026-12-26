// <copyright file="CastleSiegeTaxChangeHandlerPlugIn.cs" company="HNMO">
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
using TaxType = HNMO.GameLogic.Views.CastleSiege.CastleSiegeTaxType;

/// <summary>Changes a tax.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeTaxChangeHandlerPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeTaxChangeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("52F0F2F3-643A-433A-9A1A-7F70B827E18D")]
[BelongsToGroup(CastleSiegeGroupHandlerPlugIn.GroupKey)]
public class CastleSiegeTaxChangeHandlerPlugIn : CastleSiegeSeniorPacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => CastleSiegeTaxChangeRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => CastleSiegeTaxChangeRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, CastleSiegeContext siege, Memory<byte> packet)
    {
        CastleSiegeTaxChangeRequest request = packet;
        return siege.ChangeTaxAsync(player, (TaxType)request.TaxType, request.TaxValue);
    }
}
