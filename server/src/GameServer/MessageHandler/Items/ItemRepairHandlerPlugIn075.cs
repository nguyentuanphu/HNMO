// <copyright file="ItemRepairHandlerPlugIn075.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Items;

using System.Runtime.InteropServices;
using HNMO.GameServer.Properties;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Handler for unencrypted item repair packets (client versions &lt; 1.0, <c>C1</c> framed).
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ItemRepairHandlerPlugIn075_Name), Description = nameof(PlugInResources.ItemRepairHandlerPlugIn075_Description), ResourceType = typeof(PlugInResources))]
[Guid("a7f3c8e2-4b19-4d6e-9c01-2f5e8a3b7d41")]
[MinimumClient(0, 75, ClientLanguage.Invariant)]
internal class ItemRepairHandlerPlugIn075 : IPacketHandlerPlugIn
{
    private readonly ItemRepairAction _repairAction = new();

    /// <inheritdoc/>
    public bool IsEncryptionExpected => false;

    /// <inheritdoc/>
    public byte Key => RepairItemRequest.Code;

    /// <inheritdoc/>
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length < RepairItemRequest.Length)
        {
            return;
        }

        RepairItemRequest message = packet;
        if (message.ItemSlot == 0xFF)
        {
            await this._repairAction.RepairAllItemsAsync(player).ConfigureAwait(false);
        }
        else
        {
            await this._repairAction.RepairItemAsync(player, message.ItemSlot).ConfigureAwait(false);
        }
    }
}
