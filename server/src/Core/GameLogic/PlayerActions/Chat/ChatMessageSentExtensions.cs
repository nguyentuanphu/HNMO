// <copyright file="ChatMessageSentExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Chat;

using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views;

/// <summary>Tells the plug-ins about messages.</summary>
public static class ChatMessageSentExtensions
{
    /// <summary>Tells the plug-ins that a message was sent.</summary>
    /// <param name="sender">The player who has written it.</param>
    /// <param name="message">The message.</param>
    /// <param name="messageType">The kind of message.</param>
    /// <param name="receiver">The only player who sees it, if it was whispered.</param>
    /// <returns>The task.</returns>
    public static ValueTask NotifyChatMessageSentAsync(this Player sender, string message, ChatMessageType messageType, Player? receiver = null)
        => sender.GameContext.PlugInManager.GetPlugInPoint<IChatMessageSentPlugIn>()?.ChatMessageSentAsync(sender, message, messageType, receiver) ?? default;

    /// <summary>Asks the plug-ins whether others may see a message.</summary>
    /// <param name="sender">The player who has written it.</param>
    /// <param name="message">The message.</param>
    /// <param name="messageType">The kind of message.</param>
    /// <returns><c>false</c> if one of them prevents it.</returns>
    internal static async ValueTask<bool> MaySendAsync(this Player sender, string message, ChatMessageType messageType)
    {
        if (sender.GameContext.PlugInManager.GetPlugInPoint<IChatMessageReceivedPlugIn>() is not { } plugIn)
        {
            return true;
        }

        var args = new ChatMessageReceivedArgs(sender, message, messageType);
        await plugIn.ChatMessageReceivedAsync(args).ConfigureAwait(false);
        return !args.Cancel;
    }

    /// <summary>Asks the plug-ins whether the other player may see a whispered message.</summary>
    /// <param name="sender">The player who has written it.</param>
    /// <param name="message">The message.</param>
    /// <param name="receiver">The other player.</param>
    /// <returns><c>false</c> if one of them prevents it.</returns>
    internal static async ValueTask<bool> MayWhisperAsync(this Player sender, string message, Player receiver)
    {
        if (sender.GameContext.PlugInManager.GetPlugInPoint<IWhisperMessageReceivedPlugIn>() is not { } plugIn)
        {
            return true;
        }

        var args = new WhisperMessageReceivedArgs(sender, message, receiver);
        await plugIn.WhisperMessageReceivedAsync(args).ConfigureAwait(false);
        return !args.Cancel;
    }
}
