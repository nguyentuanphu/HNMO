// <copyright file="CastleSiegeNpcOperationResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows results at the gates and statues of the castle.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeNpcOperationResultPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeNpcOperationResultPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5B2289ED-05A9-49C0-90C0-33554E043E5F")]
public class CastleSiegeNpcOperationResultPlugIn(RemotePlayer player) : ICastleSiegeNpcOperationResultPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowBuyResultAsync(CastleSiegeNpcOperationResult result, uint npcNumber, uint npcIndex)
        => player.Connection.SendCastleSiegeDefenseBuyResponseAsync((byte)result, npcNumber, npcIndex);

    /// <inheritdoc />
    public ValueTask ShowRepairResultAsync(CastleSiegeNpcOperationResult result, uint npcNumber, uint npcIndex, int currentHealth, int maximumHealth)
        => player.Connection.SendCastleSiegeDefenseRepairResponseAsync((byte)result, npcNumber, npcIndex, currentHealth.ToInteger(), maximumHealth.ToInteger());

    /// <inheritdoc />
    public ValueTask ShowUpgradeResultAsync(CastleSiegeNpcOperationResult result, uint npcNumber, uint npcIndex, CastleSiegeUpgradeType upgradeType, byte upgradeLevel)
        => player.Connection.SendCastleSiegeDefenseUpgradeResponseAsync((byte)result, npcNumber, npcIndex, (uint)upgradeType, upgradeLevel);

    /// <inheritdoc />
    public ValueTask ShowGateInterfaceAsync(CastleSiegeNpcOperationResult result, ushort gateIndex)
        => player.Connection.SendCastleSiegeGateInterfaceResponseAsync((byte)result, gateIndex);

    /// <inheritdoc />
    public ValueTask ShowGateOperationResultAsync(CastleSiegeNpcOperationResult result, bool isOpen, ushort gateIndex)
        => player.Connection.SendCastleSiegeGateOperateResponseAsync((byte)result, isOpen, gateIndex);

    /// <inheritdoc />
    public ValueTask ShowGateStateAsync(bool isOpen, ushort gateIndex) => player.Connection.SendCastleSiegeGateStateNotificationAsync(isOpen, gateIndex);
}
