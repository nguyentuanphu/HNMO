// <copyright file="RequestedItemConsumptionFailedExtendedPlugIn.cs" company="HNMO">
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

/// <summary>Shows an extended client that an item wasn't used, with the health and the shield.</summary>
/// <param name="player">The player.</param>
/// <remarks>BUG-RV-07: Only English clients get it. The others get the packet with the small numbers.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.RequestedItemConsumptionFailedExtendedPlugIn_Name), Description = nameof(PlugInResources.RequestedItemConsumptionFailedExtendedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("8F98AAF4-E329-4DE2-B8D5-9169B64E20B2")]
[MinimumClient(106, 3, ClientLanguage.English)]
public class RequestedItemConsumptionFailedExtendedPlugIn(RemotePlayer player) : IRequestedItemConsumptionFailedPlugIn
{
    /// <inheritdoc />
    public ValueTask RequestedItemConsumptionFailedAsync() => player.Attributes is { } attributes
        ? player.Connection.SendItemConsumptionFailedExtendedAsync(attributes.GetDisplayHealthInteger(Stats.CurrentHealth), attributes.GetInteger(Stats.CurrentShield))
        : default;
}
