// <copyright file="IItemStackedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;

/// <summary>Is called after a player has put items on others of their kind.</summary>
[Guid("FCDE60E9-6183-4833-BF59-CE907F9EECCD")]
[PlugInPoint("Item stacked", "Is called after a player has put items on others of their kind.")]
public interface IItemStackedPlugIn
{
    /// <summary>Is called when the amounts have changed.</summary>
    /// <param name="player">The player.</param>
    /// <param name="source">The item which was put on the other one. If nothing is left of it, it's already gone.</param>
    /// <param name="target">The other one.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: the parameters.</remarks>
    ValueTask ItemStackedAsync(Player player, Item source, Item target);
}
