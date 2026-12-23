// <copyright file="IGameServerContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration;
using HNMO.Interfaces;

/// <summary>The game of a server which knows other servers.</summary>
public interface IGameServerContext : IGameContext
{
    /// <summary>Gets the number of the server.</summary>
    byte Id { get; }

    /// <summary>Gets what knows the guilds.</summary>
    IGuildServer GuildServer { get; }

    /// <summary>Gets what knows who is connected.</summary>
    ILoginServer LoginServer { get; }

    /// <summary>Gets what knows the friends.</summary>
    IFriendServer FriendServer { get; }

    /// <summary>Gets the settings of the server.</summary>
    GameServerConfiguration ServerConfiguration { get; }
}
