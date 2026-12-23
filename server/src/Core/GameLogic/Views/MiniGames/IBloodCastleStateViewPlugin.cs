// <copyright file="IBloodCastleStateViewPlugin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.MiniGames;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.MiniGames;

/// <summary>Shows how far a game in the Blood Castle is.</summary>
public interface IBloodCastleStateViewPlugin : IViewPlugIn
{
    /// <summary>Shows how far the game is.</summary>
    /// <param name="status">How far it is.</param>
    /// <param name="remainingTime">The time which is left.</param>
    /// <param name="maxMonster">The number of monsters to kill.</param>
    /// <param name="curMonster">The number of monsters now.</param>
    /// <param name="questItemOwner">Who carries the item of the quest.</param>
    /// <param name="questItem">The item of the quest.</param>
    /// <returns>The task.</returns>
    ValueTask UpdateStateAsync(BloodCastleStatus status, TimeSpan remainingTime, int maxMonster, int curMonster, IIdentifiable? questItemOwner, Item? questItem);
}
