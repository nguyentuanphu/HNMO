// <copyright file="IChatViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views;

/// <summary>
/// Shows chat messages.
/// </summary>
public interface IChatViewPlugIn : IViewPlugIn
{
    /// <summary>Shows a chat message.</summary>
    /// <param name="message">The message.</param>
    /// <param name="sender">The name of the sender.</param>
    /// <param name="type">The kind of message.</param>
    /// <returns>The task.</returns>
    ValueTask ChatMessageAsync(string message, string sender, ChatMessageType type);
}
