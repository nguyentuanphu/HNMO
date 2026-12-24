// <copyright file="ServerGame.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.World;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;

/// <summary>A game which knows on which server it runs.</summary>
/// <param name="world">The world whose configuration it uses.</param>
/// <param name="id">The number of the server.</param>
/// <param name="realm">The realm.</param>
internal sealed class ServerGame(PlayerWorld world, byte id, RealmKind realm) : GameContext(world.Configuration, world.PersistenceContextProvider, world.PlugInManager, world, realm, world.Clock), IGameServerContext
{
    /// <inheritdoc />
    public byte Id => id;

    /// <inheritdoc />
    public IGuildServer GuildServer => world.GuildServer;

    /// <inheritdoc />
    public ILoginServer LoginServer => ((IGameServerContext)world).LoginServer;

    /// <inheritdoc />
    public IFriendServer FriendServer => ((IGameServerContext)world).FriendServer;

    /// <inheritdoc />
    public IEventPublisher EventPublisher => world.EventPublisher;

    /// <inheritdoc />
    public GameServerConfiguration ServerConfiguration => ((IGameServerContext)world).ServerConfiguration;

    /// <inheritdoc />
    public bool PvpEnabled { get; init; } = true;

    /// <inheritdoc />
    public bool AreGuildsRival(uint guildId, uint otherGuildId) => false;
}
