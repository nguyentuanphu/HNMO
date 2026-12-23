// <copyright file="IAppearanceChangedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.World;

using HNMO.DataModel.Entities;

/// <summary>
/// Shows that a player wears something else.
/// </summary>
public interface IAppearanceChangedPlugIn : IViewPlugIn
{
    /// <summary>Shows the change.</summary>
    /// <param name="changedPlayer">The player.</param>
    /// <param name="changedItem">The item. When it's shown, it can already be in another slot.</param>
    /// <param name="itemSlot">The slot in which it is or was worn.</param>
    /// <param name="isEquipped">Whether it was put on; otherwise it was taken off.</param>
    /// <returns>The task.</returns>
    ValueTask AppearanceChangedAsync(Player changedPlayer, Item changedItem, byte itemSlot, bool isEquipped);
}
