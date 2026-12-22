// <copyright file="IConsumeSpecialItemPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views;

using HNMO.DataModel.Entities;

/// <summary>
/// Shows the use of an item with a lasting effect.
/// </summary>
public interface IConsumeSpecialItemPlugIn : IViewPlugIn
{
    /// <summary>Shows that the item was used.</summary>
    /// <param name="item">The item.</param>
    /// <param name="effectTimeInSeconds">How long the effect lasts, in seconds.</param>
    /// <returns>The task.</returns>
    ValueTask ConsumeSpecialItemAsync(Item item, ushort effectTimeInSeconds);
}
