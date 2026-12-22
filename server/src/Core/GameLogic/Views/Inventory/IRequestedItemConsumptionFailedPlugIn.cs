// <copyright file="IRequestedItemConsumptionFailedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Inventory;

/// <summary>
/// Shows that an item couldn't be used.
/// </summary>
public interface IRequestedItemConsumptionFailedPlugIn : IViewPlugIn
{
    /// <summary>Shows the failure.</summary>
    /// <returns>The task.</returns>
    ValueTask RequestedItemConsumptionFailedAsync();
}
