// <copyright file="BridgedChatSender.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views;

/// <summary>Marks the names of those who write from outside of the game. No character can have such a name.</summary>
public static class BridgedChatSender
{
    private const char Mark = '@';

    /// <summary>Marks a name.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The name with the mark.</returns>
    public static string Create(string name) => Mark + name;

    /// <summary>Determines whether a message comes from outside of the game.</summary>
    /// <param name="sender">The sender of the message.</param>
    /// <returns><c>true</c> if it does.</returns>
    public static bool IsBridged(string sender) => sender.StartsWith(Mark);

    /// <summary>Gets the name without the mark.</summary>
    /// <param name="sender">The sender of the message.</param>
    /// <returns>The name.</returns>
    public static string GetName(string sender) => IsBridged(sender) ? sender[1..] : sender;
}
