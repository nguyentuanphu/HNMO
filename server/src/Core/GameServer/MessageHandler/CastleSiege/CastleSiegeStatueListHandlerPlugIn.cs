// <copyright file="CastleSiegeStatueListHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Asks for the statues.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeStatueListHandlerPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeStatueListHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("BC11A3E4-A72F-4484-8388-5A252B448B62")]
[BelongsToGroup(CastleSiegeNpcGroupHandlerPlugIn.GroupKey)]
public class CastleSiegeStatueListHandlerPlugIn : CastleSiegeSeniorPacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => CastleSiegeStatueListRequest.SubCode;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, CastleSiegeContext siege, Memory<byte> packet) => siege.ShowStructuresAsync(player, CastleSiegeRules.StatueNumber);

    /// <inheritdoc />
    protected override ValueTask HandleWithoutSiegeAsync(Player player, Memory<byte> packet) => player.InvokeViewPlugInAsync<ICastleSiegeNpcListPlugIn>(x => x.ShowNpcListAsync([]));
}
