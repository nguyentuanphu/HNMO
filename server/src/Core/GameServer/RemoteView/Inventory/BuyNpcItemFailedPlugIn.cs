// <copyright file="BuyNpcItemFailedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Inventory;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows that a merchant has sold nothing.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.BuyNpcItemFailedPlugIn_Name), Description = nameof(PlugInResources.BuyNpcItemFailedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("915324D5-CCDF-42C0-B7C9-9479969346D8")]
public class BuyNpcItemFailedPlugIn(RemotePlayer player) : IBuyNpcItemFailedPlugIn
{
    /// <inheritdoc />
    public ValueTask BuyNpcItemFailedAsync() => player.Connection.SendNpcItemBuyFailedAsync();
}
