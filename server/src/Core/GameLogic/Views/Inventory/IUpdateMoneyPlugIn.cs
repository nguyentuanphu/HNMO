// <copyright file="IUpdateMoneyPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Inventory;

/// <summary>
/// Shows the money of the character.
/// </summary>
public interface IUpdateMoneyPlugIn : IViewPlugIn
{
    /// <summary>Shows the current amount.</summary>
    /// <returns>The task.</returns>
    ValueTask UpdateMoneyAsync();
}
