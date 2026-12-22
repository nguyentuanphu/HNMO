// <copyright file="ChatMessageType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views;

/// <summary>
/// The kinds of chat messages.
/// </summary>
public enum ChatMessageType
{
    /// <summary>A message to everybody nearby.</summary>
    Normal,

    /// <summary>A message to a single player.</summary>
    Whisper,

    /// <summary>A message to the party.</summary>
    Party,

    /// <summary>A message to the guild.</summary>
    Guild,

    /// <summary>A message to the alliance of guilds.</summary>
    Alliance,

    /// <summary>A message to the members of the same gens.</summary>
    Gens,

    /// <summary>A notice to everybody.</summary>
    GlobalNotification,

    /// <summary>A chat command.</summary>
    Command,

    /// <summary>A message to all players in the game.</summary>
    World,
}
