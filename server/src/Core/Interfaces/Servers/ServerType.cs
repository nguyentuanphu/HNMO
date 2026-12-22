// <copyright file="ServerType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>The kind of a server.</summary>
public enum ServerType
{
    /// <summary>The kind isn't known.</summary>
    Undefined = 0,

    /// <summary>A server on which players play.</summary>
    GameServer = 1,

    /// <summary>A server which shows the list of game servers.</summary>
    ConnectServer = 2,

    /// <summary>A server for private chats.</summary>
    ChatServer = 3,

    /// <summary>The connection to Discord.</summary>
    Discord = 4,
}
