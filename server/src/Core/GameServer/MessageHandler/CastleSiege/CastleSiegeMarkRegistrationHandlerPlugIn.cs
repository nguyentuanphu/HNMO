// <copyright file="CastleSiegeMarkRegistrationHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.CastleSiege;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.GameLogic;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Hands in a mark. The client counts the slots of the bag without the worn items.</summary>
[PlugIn]
[Guid("676913C3-502D-409D-84FA-6BA283ACF349")]
[BelongsToGroup(CastleSiegeGroupHandlerPlugIn.GroupKey)]
public class CastleSiegeMarkRegistrationHandlerPlugIn : CastleSiegePacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => CastleSiegeMarkRegistration.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => CastleSiegeMarkRegistration.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, CastleSiegeContext siege, Memory<byte> packet)
    {
        CastleSiegeMarkRegistration request = packet;
        var slot = request.ItemIndex + InventoryConstants.LastEquippableItemSlotIndex + 1;
        return slot > byte.MaxValue ? default : siege.RegisterMarkAsync(player, (byte)slot);
    }

    /// <inheritdoc />
    protected override ValueTask HandleWithoutSiegeAsync(Player player, Memory<byte> packet)
        => player.InvokeViewPlugInAsync<ICastleSiegeMarkRegistrationResultPlugIn>(x => x.ShowMarkRegistrationResultAsync(CastleSiegeMarkRegistrationResult.Failed, string.Empty, 0));
}
