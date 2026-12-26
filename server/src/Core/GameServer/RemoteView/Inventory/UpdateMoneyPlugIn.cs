// <copyright file="UpdateMoneyPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Inventory;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows the money of the inventory.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdateMoneyPlugIn_Name), Description = nameof(PlugInResources.UpdateMoneyPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("7A13A613-7098-4407-8EF5-39BAE08CE12D")]
public class UpdateMoneyPlugIn(RemotePlayer player) : IUpdateMoneyPlugIn
{
    /// <inheritdoc />
    public ValueTask UpdateMoneyAsync() => player.Connection.SendInventoryMoneyUpdateAsync((uint)player.Money);
}
