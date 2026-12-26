// <copyright file="CastleSiegeTaxChangeResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;
using CastleSiegeTaxType = HNMO.GameLogic.Views.CastleSiege.CastleSiegeTaxType;

/// <summary>Shows changes of the taxes.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeTaxChangeResultPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeTaxChangeResultPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("CAC60298-A993-4F29-A936-B7D1BEFF2A4E")]
public class CastleSiegeTaxChangeResultPlugIn(RemotePlayer player) : ICastleSiegeTaxChangeResultPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowTaxChangeResultAsync(CastleSiegeRequestResult result, CastleSiegeTaxType taxType, uint taxRate)
        => player.Connection.SendCastleSiegeTaxChangeResponseAsync((byte)result, taxType.ToPacketValue<Network.Packets.ServerToClient.CastleSiegeTaxType>(), taxRate);

    /// <inheritdoc />
    public ValueTask ShowTaxRateUpdateAsync(CastleSiegeTaxType taxType, byte taxRate)
        => player.Connection.SendCastleSiegeTaxRateNotificationAsync(taxType.ToPacketValue<Network.Packets.ServerToClient.CastleSiegeTaxType>(), taxRate);
}
