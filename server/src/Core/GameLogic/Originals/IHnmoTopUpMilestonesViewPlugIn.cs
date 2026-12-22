// <copyright file="IHnmoTopUpMilestonesViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views;

/// <summary>
/// A view which HNMO has added to the game. This is a stand-in until the original file is moved here.
/// </summary>
public interface IHnmoTopUpMilestonesViewPlugIn : IViewPlugIn
{
    /// <summary>Shows: top up milestones.</summary>
    /// <param name="json">The content as JSON.</param>
    /// <param name="requested">If set to <c>true</c>, the player has asked for it.</param>
    /// <returns>The task.</returns>
    ValueTask ShowTopUpMilestonesAsync(string json, bool requested);
}
