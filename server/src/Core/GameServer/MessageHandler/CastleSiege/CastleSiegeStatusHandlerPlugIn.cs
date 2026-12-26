// <copyright file="CastleSiegeStatusHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Asks for the state of the castle siege.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeStatusHandlerPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeStatusHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("3E5E1A6A-A064-4F3E-8E96-B52860931601")]
[BelongsToGroup(CastleSiegeGroupHandlerPlugIn.GroupKey)]
public class CastleSiegeStatusHandlerPlugIn : CastleSiegePacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => CastleSiegeStatusRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => CastleSiegeStatusRequest.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, CastleSiegeContext siege, Memory<byte> packet)
    {
        var status = await siege.GetStatusAsync().ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<ICastleSiegeStatusPlugIn>(x => x.ShowStatusAsync(status)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override ValueTask HandleWithoutSiegeAsync(Player player, Memory<byte> packet) => player.InvokeViewPlugInAsync<ICastleSiegeStatusPlugIn>(x => x.ShowStatusAsync(null));
}
