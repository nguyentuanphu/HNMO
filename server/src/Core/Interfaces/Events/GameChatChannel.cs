// <copyright file="GameChatChannel.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>The channel of a chat message.</summary>
public enum GameChatChannel
{
    /// <summary>The chat of a guild.</summary>
    Guild = 0,

    /// <summary>The chat of an alliance.</summary>
    Alliance = 1,

    /// <summary>The chat of the world.</summary>
    World = 2,
}
