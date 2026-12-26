// <copyright file="ShowItemCraftingResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.NPC;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.NPC;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows how a craft has ended, and what was made.</summary>
/// <param name="player">The player.</param>
/// <remarks>
/// PARITY-QUIRK-01: The bytes which the item doesn't need are sent as zeros.
/// Unconfirmed: without an item there are only zeros.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowItemCraftingResultPlugIn_Name), Description = nameof(PlugInResources.ShowItemCraftingResultPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D4339CC0-3E44-4F51-9186-9C3CB02F99F6")]
public class ShowItemCraftingResultPlugIn(RemotePlayer player) : IShowItemCraftingResultPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowResultAsync(CraftingResult result, Item? createdItem)
    {
        var data = player.ItemSerializer.GetPaddedData(createdItem);
        return player.Connection.SendPacketAsync(ItemCraftingResultRef.GetRequiredSize(data.Length), bytes =>
        {
            var packet = new ItemCraftingResultRef(bytes) { Result = result.ToClient(ItemCraftingResult.CraftingResult.Failed) };
            data.Span.CopyTo(packet.ItemData);
        });
    }
}
