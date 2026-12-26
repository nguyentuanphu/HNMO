// <copyright file="ItemRepairHandlerPlugIn075.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Items;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Repairs one item, or all of them, with an old client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ItemRepairHandlerPlugIn075_Name), Description = nameof(PlugInResources.ItemRepairHandlerPlugIn075_Description), ResourceType = typeof(PlugInResources))]
[Guid("A7F3C8E2-4B19-4D6E-9C01-2F5E8A3B7D41")]
[MinimumClient(0, 75, ClientLanguage.Invariant)]
public class ItemRepairHandlerPlugIn075 : ItemRepairHandlerPlugInBase, IPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => RepairItemRequest.Code;

    /// <inheritdoc />
    protected override int MinimumLength => RepairItemRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this.RepairAsync(player, ((RepairItemRequest)packet).ItemSlot);
}
