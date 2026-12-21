// <copyright file="ChatRoomClientUpdateType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ChatServer;

/// <summary>
/// Identifies whether a chat-room roster delta represents a join or departure.
/// </summary>
public enum ChatRoomClientUpdateType : byte
{
    /// <summary>
    /// A participant joined the chat room.
    /// </summary>
    Joined = 0,

    /// <summary>
    /// A participant left the chat room.
    /// </summary>
    Left = 1,
}
