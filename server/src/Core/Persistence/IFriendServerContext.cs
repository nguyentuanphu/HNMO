// <copyright file="IFriendServerContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;
using HNMO.Interfaces;

/// <summary>A context for the friends of the characters.</summary>
/// <remarks>The parameters and results are the ones which the friend server uses. Unconfirmed: the result of <see cref="DeleteAsync(string,string,CancellationToken)"/>.</remarks>
public interface IFriendServerContext : IContext
{
    /// <summary>Creates a friendship whose request is open.</summary>
    /// <param name="characterName">The name of the character who asks.</param>
    /// <param name="friendName">The name of the friend.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The friendship. An unknown character has the empty identifier.</returns>
    ValueTask<Friend> CreateNewFriendAsync(string characterName, string friendName, CancellationToken cancellationToken = default);

    /// <summary>Determines whether there is a character.</summary>
    /// <param name="characterName">The name of the character.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c>, if there is one.</returns>
    ValueTask<bool> CharacterExistsAsync(string characterName, CancellationToken cancellationToken = default);

    /// <summary>Gets a friendship.</summary>
    /// <param name="characterName">The name of the character.</param>
    /// <param name="friendName">The name of the friend.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The friendship, if there is one.</returns>
    ValueTask<Friend?> GetFriendByNamesAsync(string characterName, string friendName, CancellationToken cancellationToken = default);

    /// <summary>Gets the friendships of a character with the names.</summary>
    /// <param name="characterId">The identifier of the character.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The friendships.</returns>
    ValueTask<IEnumerable<FriendViewItem>> GetFriendsAsync(Guid characterId, CancellationToken cancellationToken = default);

    /// <summary>Gets the names of the friends of a character.</summary>
    /// <param name="characterId">The identifier of the character.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The names. Unconfirmed: also of the ones who haven't answered yet.</returns>
    ValueTask<IEnumerable<string>> GetFriendNamesAsync(Guid characterId, CancellationToken cancellationToken = default);

    /// <summary>Deletes a friendship, but not the one in the other direction.</summary>
    /// <param name="characterName">The name of the character.</param>
    /// <param name="friendName">The name of the friend.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    ValueTask DeleteAsync(string characterName, string friendName, CancellationToken cancellationToken = default);

    /// <summary>Gets the names of the ones who wait for an answer of a character.</summary>
    /// <param name="characterId">The identifier of the character.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The names.</returns>
    ValueTask<IEnumerable<string>> GetOpenFriendRequesterNamesAsync(Guid characterId, CancellationToken cancellationToken = default);
}
