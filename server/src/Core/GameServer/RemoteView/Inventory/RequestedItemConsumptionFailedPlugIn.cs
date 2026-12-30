// <copyright file="RequestedItemConsumptionFailedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Inventory;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows that an item wasn't used, with the health and the shield.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.RequestedItemConsumptionFailedPlugIn_Name), Description = nameof(PlugInResources.RequestedItemConsumptionFailedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C3A03A1C-71C7-4581-A244-0B1B31497F05")]
public class RequestedItemConsumptionFailedPlugIn(RemotePlayer player) : IRequestedItemConsumptionFailedPlugIn
{
    /// <inheritdoc />
    public ValueTask RequestedItemConsumptionFailedAsync() => player.Attributes is { } attributes
        ? player.Connection.SendItemConsumptionFailedAsync(attributes.GetDisplayHealthShort(Stats.CurrentHealth), attributes.GetShort(Stats.CurrentShield))
        : default;
}
