// <copyright file="IGameServerContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Interfaces;

/// <summary>The game of a server which knows other servers.</summary>
public interface IGameServerContext : IGameContext
{
    /// <summary>Is raised when the number of logged in players may have changed.</summary>
    event EventHandler? LoggedInPlayerCountChanged
    {
        add { }
        remove { }
    }

    /// <summary>Gets the number of the server.</summary>
    byte Id { get; }

    /// <summary>Gets what knows the guilds.</summary>
    IGuildServer GuildServer { get; }

    /// <summary>Gets what knows who is connected.</summary>
    ILoginServer LoginServer { get; }

    /// <summary>Gets what knows the friends.</summary>
    IFriendServer FriendServer { get; }

    /// <summary>Gets what tells the other servers about events.</summary>
    IEventPublisher EventPublisher { get; }

    /// <summary>Gets the settings of the server.</summary>
    GameServerConfiguration ServerConfiguration { get; }

    /// <summary>Gets what finds maps on other servers; <c>null</c> if the players only go to maps of this one.</summary>
    IMapHostLocator? MapHostLocator => null;

    /// <summary>Gets the number of clients which haven't logged in yet.</summary>
    int WaitingForLoginCount => 0;

    /// <summary>Gets the number of players which the server list and the host see.</summary>
    int LoadIndicatorPlayerCount => 0;

    /// <summary>Gets a value indicating whether players can fight against each other on this server.</summary>
    bool PvpEnabled => true;

    /// <summary>Gets what an account needs to play on this server.</summary>
    IEnumerable<AttributeRequirement> JoinRequirements => [];

    /// <summary>Keeps a place free for somebody who is just logging in. Bots don't take any place.</summary>
    /// <returns><c>false</c>, if the server is full.</returns>
    bool TryReserveLoginPlace() => true;

    /// <summary>Gives a place back which was kept free, after the login or its failure.</summary>
    void ReleaseLoginPlace()
    {
    }

    /// <summary>Determines whether two guilds are hostile, themselves or through their alliances.</summary>
    /// <param name="guildId">The number of a guild.</param>
    /// <param name="otherGuildId">The number of the other guild.</param>
    /// <returns><c>true</c> if so.</returns>
    bool AreGuildsRival(uint guildId, uint otherGuildId);
}
