// <copyright file="IDiscordIntegrationViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views;

/// <summary>
/// Shows what has to do with Discord.
/// </summary>
public interface IDiscordIntegrationViewPlugIn : IViewPlugIn
{
    /// <summary>Shows whether the account is linked, and which chats are mirrored.</summary>
    /// <param name="info">All about it.</param>
    /// <returns>The task.</returns>
    ValueTask ShowDiscordIntegrationInfoAsync(DiscordIntegrationInfo info);

    /// <summary>Shows a code to link the account.</summary>
    /// <param name="result">Whether there is a code.</param>
    /// <param name="code">The code; empty if there is none.</param>
    /// <param name="lifetime">How long it can be entered.</param>
    /// <returns>The task.</returns>
    ValueTask ShowLinkCodeAsync(LinkCodeResult result, string code, TimeSpan lifetime);

    /// <summary>Shows a message which was written in Discord.</summary>
    /// <param name="scope">For whom it is.</param>
    /// <param name="senderName">The name of the sender.</param>
    /// <param name="message">The message.</param>
    /// <returns><c>false</c> if the client hasn't asked for anything about Discord yet. Then it needs a usual message.</returns>
    ValueTask<bool> TryShowExternalChatMessageAsync(ExternalChatScope scope, string senderName, string message);
}
