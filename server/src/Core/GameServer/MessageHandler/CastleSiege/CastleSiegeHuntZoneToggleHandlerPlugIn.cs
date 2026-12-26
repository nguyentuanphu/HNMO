// <copyright file="CastleSiegeHuntZoneToggleHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Opens the hunting zone for guests, or closes it.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeHuntZoneToggleHandlerPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeHuntZoneToggleHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("A97C3953-BE03-4C03-AB5A-C4FED16A629E")]
[BelongsToGroup(CastleSiegeGroupHandlerPlugIn.GroupKey)]
public class CastleSiegeHuntZoneToggleHandlerPlugIn : CastleSiegeSeniorPacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => CastleSiegeHuntingZoneEntranceSetting.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => CastleSiegeHuntingZoneEntranceSetting.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, CastleSiegeContext siege, Memory<byte> packet)
    {
        CastleSiegeHuntingZoneEntranceSetting request = packet;
        return siege.OpenHuntZoneAsync(player, request.IsPublic);
    }
}
