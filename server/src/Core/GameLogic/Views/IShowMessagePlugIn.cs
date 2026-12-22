// <copyright file="IShowMessagePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views;

using HNMO.Interfaces;

/// <summary>
/// Shows messages of the server.
/// </summary>
public interface IShowMessagePlugIn : IViewPlugIn
{
    /// <summary>Shows a message.</summary>
    /// <param name="message">The message.</param>
    /// <param name="messageType">The way in which the message is shown.</param>
    /// <returns>The task.</returns>
    ValueTask ShowMessageAsync(string message, MessageType messageType);
}
