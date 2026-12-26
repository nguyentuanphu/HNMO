// <copyright file="CastleSiegeDefenseUpgradeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Upgrades a structure of the castle. Values which are too high become the highest possible one, which doesn't exist.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeDefenseUpgradeHandlerPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeDefenseUpgradeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("6522CF58-6103-47D7-9ECF-B326EF2C9D88")]
[BelongsToGroup(CastleSiegeGroupHandlerPlugIn.GroupKey)]
public class CastleSiegeDefenseUpgradeHandlerPlugIn : CastleSiegeSeniorPacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => CastleSiegeDefenseUpgradeRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => CastleSiegeDefenseUpgradeRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, CastleSiegeContext siege, Memory<byte> packet)
    {
        CastleSiegeDefenseUpgradeRequest request = packet;
        var type = (CastleSiegeUpgradeType)Math.Min(request.NpcUpgradeType, byte.MaxValue);
        var level = (byte)Math.Min(request.NpcUpgradeValue, byte.MaxValue);
        return siege.UpgradeStructureAsync(player, request.NpcNumber, request.NpcIndex, type, level);
    }
}
