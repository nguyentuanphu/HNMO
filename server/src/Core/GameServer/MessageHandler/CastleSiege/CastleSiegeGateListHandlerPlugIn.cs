// <copyright file="CastleSiegeGateListHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.CastleSiege;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Asks for the gates.</summary>
[PlugIn]
[Guid("904BE911-B46C-4C7A-BBC2-C5B845592C65")]
[BelongsToGroup(CastleSiegeNpcGroupHandlerPlugIn.GroupKey)]
public class CastleSiegeGateListHandlerPlugIn : CastleSiegeSeniorPacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => CastleSiegeGateListRequest.SubCode;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, CastleSiegeContext siege, Memory<byte> packet) => siege.ShowStructuresAsync(player, CastleSiegeRules.GateNumber);

    /// <inheritdoc />
    protected override ValueTask HandleWithoutSiegeAsync(Player player, Memory<byte> packet) => player.InvokeViewPlugInAsync<ICastleSiegeNpcListPlugIn>(x => x.ShowNpcListAsync([]));
}
