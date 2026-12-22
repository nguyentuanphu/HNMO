// <copyright file="IFriendAddedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Messenger;

/// <summary>
/// Shows new friends.
/// </summary>
public interface IFriendAddedPlugIn : IViewPlugIn
{
    /// <summary>Adds a friend to the list.</summary>
    /// <param name="friendName">The name of the friend.</param>
    /// <returns>The task.</returns>
    ValueTask FriendAddedAsync(string friendName);
}
