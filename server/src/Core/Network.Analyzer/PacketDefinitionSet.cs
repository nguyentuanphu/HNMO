// <copyright file="PacketDefinitionSet.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer;

/// <summary>The kinds of servers, each with its own packets.</summary>
public enum PacketDefinitionSet
{
    /// <summary>The packets of a game server.</summary>
    GameServer = 0,

    /// <summary>The packets of the connect server.</summary>
    ConnectServer = 1,

    /// <summary>The packets of the chat server.</summary>
    ChatServer = 2,
}
