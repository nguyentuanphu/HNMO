// <copyright file="IPersistenceContextProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using HNMO.DataModel.Configuration;

/// <summary>Creates the contexts.</summary>
/// <remarks>Unconfirmed: the types of the results.</remarks>
public interface IPersistenceContextProvider
{
    /// <summary>Gets the provider of the repositories.</summary>
    IRepositoryProvider RepositoryProvider { get; }

    /// <summary>Creates a context without a configuration.</summary>
    /// <returns>The context.</returns>
    IContext CreateNewContext();

    /// <summary>Creates a context which takes the objects of the configuration from the given one.</summary>
    /// <param name="gameConfiguration">The configuration.</param>
    /// <returns>The context.</returns>
    IContext CreateNewContext(GameConfiguration gameConfiguration);

    /// <summary>Creates a context which loads the configuration.</summary>
    /// <returns>The context.</returns>
    IConfigurationContext CreateNewConfigurationContext();

    /// <summary>Creates a context for a trade.</summary>
    /// <returns>The context.</returns>
    IContext CreateNewTradeContext();

    /// <summary>Creates a context for the account of a player.</summary>
    /// <param name="gameConfiguration">The configuration of the game.</param>
    /// <returns>The context.</returns>
    IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration);

    /// <summary>Creates a context for the friends.</summary>
    /// <returns>The context.</returns>
    IFriendServerContext CreateNewFriendServerContext();

    /// <summary>Creates a context for the guilds.</summary>
    /// <returns>The context.</returns>
    IGuildServerContext CreateNewGuildContext();

    /// <summary>Creates a context with which objects of one type are edited.</summary>
    /// <param name="editType">The type.</param>
    /// <param name="useCache">If set to <c>true</c>, the objects of the configuration come from the cache.</param>
    /// <param name="gameConfiguration">The configuration.</param>
    /// <returns>The context.</returns>
    IContext CreateNewTypedContext(Type editType, bool useCache, GameConfiguration? gameConfiguration = null);
}
