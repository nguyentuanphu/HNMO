// <copyright file="GameChatChannel.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>The channel of a chat message.</summary>
public enum GameChatChannel
{
    /// <summary>To everybody nearby.</summary>
    Public = 0,

    /// <summary>To one player.</summary>
    Whisper = 1,

    /// <summary>To the party.</summary>
    Party = 2,

    /// <summary>To the guild.</summary>
    Guild = 3,

    /// <summary>To the alliance.</summary>
    Alliance = 4,

    /// <summary>To the gens.</summary>
    Gens = 5,

    /// <summary>To all players.</summary>
    Global = 6,
}
