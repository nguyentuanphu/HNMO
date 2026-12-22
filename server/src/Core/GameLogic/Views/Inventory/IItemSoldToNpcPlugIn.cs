// <copyright file="IItemSoldToNpcPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Inventory;

/// <summary>
/// Shows the result of selling an item to a merchant.
/// </summary>
public interface IItemSoldToNpcPlugIn : IViewPlugIn
{
    /// <summary>Shows the result.</summary>
    /// <param name="success">If set to <c>true</c>, it succeeded.</param>
    /// <returns>The task.</returns>
    ValueTask ItemSoldToNpcAsync(bool success);
}
