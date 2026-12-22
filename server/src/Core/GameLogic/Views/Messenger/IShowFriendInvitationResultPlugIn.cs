// <copyright file="IShowFriendInvitationResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Messenger;

/// <summary>
/// Shows the result of inviting a friend into a chat room.
/// </summary>
public interface IShowFriendInvitationResultPlugIn : IViewPlugIn
{
    /// <summary>Shows the result.</summary>
    /// <param name="result">If set to <c>true</c>, it succeeded.</param>
    /// <param name="requestId">The number of the request, which the client has given.</param>
    /// <returns>The task.</returns>
    ValueTask ShowFriendInvitationResultAsync(bool result, uint requestId);
}
