// <copyright file="CastleSiegeOwnerLogoHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Asks for the logo of the guild which owns the castle.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeOwnerLogoHandlerPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeOwnerLogoHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("1B6F3EBB-D858-4785-8AE0-921659B9E748")]
[BelongsToGroup(CastleSiegeHuntZoneGroupHandlerPlugIn.GroupKey)]
public class CastleSiegeOwnerLogoHandlerPlugIn : CastleSiegePacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => GuildLogoOfCastleOwnerRequest.SubCode;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, CastleSiegeContext siege, Memory<byte> packet) => siege.ShowOwnerLogoAsync(player);

    /// <inheritdoc />
    protected override ValueTask HandleWithoutSiegeAsync(Player player, Memory<byte> packet)
        => player.InvokeViewPlugInAsync<ICastleSiegeOwnerLogoPlugIn>(x => x.ShowOwnerLogoAsync(ReadOnlyMemory<byte>.Empty));
}
