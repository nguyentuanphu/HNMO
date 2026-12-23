// <copyright file="ItemRepairHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Items;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Repairs one item, or all of them.</summary>
[PlugIn]
[Guid("85B4A195-C90C-47F8-BAE2-833B5D2EF398")]
[MinimumClient(1, 0, ClientLanguage.Invariant)]
public class ItemRepairHandlerPlugIn : ItemRepairHandlerPlugInBase, IPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => ItemRepair.Code;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override int MinimumLength => ItemRepair.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this.RepairAsync(player, ((ItemRepair)packet).InventoryItemSlot);
}
