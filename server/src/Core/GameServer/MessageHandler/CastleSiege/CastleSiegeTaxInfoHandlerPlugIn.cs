// <copyright file="CastleSiegeTaxInfoHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Asks for the taxes and the treasury.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeTaxInfoHandlerPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeTaxInfoHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("190A4CCF-F15E-483D-886A-7E960E7750D6")]
[BelongsToGroup(CastleSiegeGroupHandlerPlugIn.GroupKey)]
public class CastleSiegeTaxInfoHandlerPlugIn : CastleSiegeSeniorPacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => CastleSiegeTaxInfoRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => CastleSiegeTaxInfoRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, CastleSiegeContext siege, Memory<byte> packet) => siege.ShowTaxesAsync(player);
}
