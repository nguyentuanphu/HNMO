// <copyright file="IFriendStateUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Messenger;

/// <summary>
/// Shows where friends are.
/// </summary>
public interface IFriendStateUpdatePlugIn : IViewPlugIn
{
    /// <summary>Shows the state of a friend.</summary>
    /// <param name="friend">The name of the friend.</param>
    /// <param name="serverId">The number of the server where the friend is.</param>
    /// <returns>The task.</returns>
    ValueTask FriendStateUpdateAsync(string friend, int serverId);
}
