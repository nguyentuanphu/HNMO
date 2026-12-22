// <copyright file="IFriendDeletedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Messenger;

/// <summary>
/// Shows that a friend is no longer in the list.
/// </summary>
public interface IFriendDeletedPlugIn : IViewPlugIn
{
    /// <summary>Removes the friend from the list.</summary>
    /// <param name="deletedFriend">The name of the friend.</param>
    /// <returns>The task.</returns>
    ValueTask FriendDeletedAsync(string deletedFriend);
}
