// <copyright file="ItemRepairHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Items;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Handler for item repair packets (client versions &gt;= 1.0), accepting both <c>C1</c> (<see cref="RepairItemRequest"/>)
/// and <c>C3</c> (<see cref="ItemRepair"/>) framing.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ItemRepairHandlerPlugIn_Name), Description = nameof(PlugInResources.ItemRepairHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("85b4a195-c90c-47f8-bae2-833b5d2ef398")]
[MinimumClient(1, 0, ClientLanguage.Invariant)]
internal class ItemRepairHandlerPlugIn : IPacketHandlerPlugIn
{
    private readonly ItemRepairAction _repairAction = new();

    /// <inheritdoc/>
    public bool IsEncryptionExpected => false;

    /// <inheritdoc/>
    public byte Key => ItemRepair.Code;

    /// <inheritdoc/>
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length < 1)
        {
            return;
        }

        byte slot;
        var headerType = packet.Span[0];
        if (headerType == ItemRepair.HeaderType)
        {
            if (packet.Length < ItemRepair.Length)
            {
                return;
            }

            ItemRepair message = packet;
            slot = message.InventoryItemSlot;
        }
        else if (headerType == RepairItemRequest.HeaderType)
        {
            if (packet.Length < RepairItemRequest.Length)
            {
                return;
            }

            RepairItemRequest message = packet;
            slot = message.ItemSlot;
        }
        else
        {
            return;
        }

        if (slot == 0xFF)
        {
            await this._repairAction.RepairAllItemsAsync(player).ConfigureAwait(false);
        }
        else
        {
            await this._repairAction.RepairItemAsync(player, slot).ConfigureAwait(false);
        }
    }
}