// <copyright file="IChatRoomCreatedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Messenger;

using HNMO.Interfaces;

/// <summary>
/// Shows that a chat room is ready.
/// </summary>
public interface IChatRoomCreatedPlugIn : IViewPlugIn
{
    /// <summary>Shows how to enter the room.</summary>
    /// <param name="authenticationInfo">What the client needs to enter the room.</param>
    /// <param name="friendName">The name of the friend.</param>
    /// <param name="success">If set to <c>true</c>, it succeeded.</param>
    /// <returns>The task.</returns>
    ValueTask ChatRoomCreatedAsync(ChatServerAuthenticationInfo authenticationInfo, string friendName, bool success);
}
