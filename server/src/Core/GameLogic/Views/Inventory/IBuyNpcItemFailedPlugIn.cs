// <copyright file="IBuyNpcItemFailedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Inventory;

/// <summary>
/// Shows that a merchant didn't sell an item.
/// </summary>
public interface IBuyNpcItemFailedPlugIn : IViewPlugIn
{
    /// <summary>Shows the failure.</summary>
    /// <returns>The task.</returns>
    ValueTask BuyNpcItemFailedAsync();
}
