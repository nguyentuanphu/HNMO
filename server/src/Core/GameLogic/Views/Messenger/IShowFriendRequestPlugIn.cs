// <copyright file="IShowFriendRequestPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Messenger;

/// <summary>
/// Shows that somebody wants to be a friend.
/// </summary>
public interface IShowFriendRequestPlugIn : IViewPlugIn
{
    /// <summary>Shows the request.</summary>
    /// <param name="requester">The name of the player.</param>
    /// <returns>The task.</returns>
    ValueTask ShowFriendRequestAsync(string requester);
}
