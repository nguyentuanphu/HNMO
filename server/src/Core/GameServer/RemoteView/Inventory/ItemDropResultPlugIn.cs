// <copyright file="ItemDropResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Inventory;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows whether an item was dropped.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ItemDropResultPlugIn_Name), Description = nameof(PlugInResources.ItemDropResultPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("377CD4CB-7334-4C74-A165-058E6BB46BAF")]
public class ItemDropResultPlugIn(RemotePlayer player) : IItemDropResultPlugIn
{
    /// <inheritdoc />
    public ValueTask ItemDropResultAsync(byte slot, bool success) => player.Connection.SendItemDropResponseAsync(success, slot);
}
