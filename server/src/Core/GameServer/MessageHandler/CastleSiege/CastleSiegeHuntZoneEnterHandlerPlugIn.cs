// <copyright file="CastleSiegeHuntZoneEnterHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Enters the hunting zone. The price which the client names doesn't count.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeHuntZoneEnterHandlerPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeHuntZoneEnterHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("9D8A4C2C-44E2-4FA3-9991-DA9FA8DED2AD")]
[BelongsToGroup(CastleSiegeHuntZoneGroupHandlerPlugIn.GroupKey)]
public class CastleSiegeHuntZoneEnterHandlerPlugIn : CastleSiegePacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => CastleSiegeHuntingZoneEnterRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => CastleSiegeHuntingZoneEnterRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, CastleSiegeContext siege, Memory<byte> packet) => siege.EnterHuntZoneAsync(player);

    /// <inheritdoc />
    protected override ValueTask HandleWithoutSiegeAsync(Player player, Memory<byte> packet)
        => player.InvokeViewPlugInAsync<ICastleSiegeHuntZoneResultPlugIn>(x => x.ShowEnterResultAsync(false));
}
