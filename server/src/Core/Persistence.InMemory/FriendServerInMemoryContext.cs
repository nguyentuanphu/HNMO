// <copyright file="FriendServerInMemoryContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.InMemory;

using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;

/// <summary>The friends in memory. The names of the characters are compared exactly.</summary>
/// <param name="provider">The provider of the repositories.</param>
public class FriendServerInMemoryContext(InMemoryRepositoryProvider provider) : InMemoryContext(provider), IFriendServerContext
{
    /// <inheritdoc />
    public async ValueTask<Friend> CreateNewFriendAsync(string characterName, string friendName, CancellationToken cancellationToken = default)
    {
        var friend = this.CreateNew<Friend>();
        friend.CharacterId = await this.FindCharacterIdAsync(characterName, cancellationToken).ConfigureAwait(false) ?? Guid.Empty;
        friend.FriendId = await this.FindCharacterIdAsync(friendName, cancellationToken).ConfigureAwait(false) ?? Guid.Empty;
        friend.RequestOpen = true;
        return friend;
    }

    /// <inheritdoc />
    public async ValueTask<bool> CharacterExistsAsync(string characterName, CancellationToken cancellationToken = default)
        => await this.FindCharacterIdAsync(characterName, cancellationToken).ConfigureAwait(false) is not null;

    /// <inheritdoc />
    /// <remarks>Unconfirmed: a friendship with a character who doesn't exist isn't found.</remarks>
    public async ValueTask<Friend?> GetFriendByNamesAsync(string characterName, string friendName, CancellationToken cancellationToken = default)
    {
        if (await this.FindCharacterIdAsync(characterName, cancellationToken).ConfigureAwait(false) is not { } characterId
            || await this.FindCharacterIdAsync(friendName, cancellationToken).ConfigureAwait(false) is not { } friendId)
        {
            return null;
        }

        return (await this.GetAsync<Friend>(cancellationToken).ConfigureAwait(false)).FirstOrDefault(x => x.CharacterId == characterId && x.FriendId == friendId);
    }

    /// <inheritdoc />
    /// <remarks>Unconfirmed: friendships with a character who doesn't exist are left out.</remarks>
    public ValueTask<IEnumerable<FriendViewItem>> GetFriendsAsync(Guid characterId, CancellationToken cancellationToken = default)
        => this.GetViewAsync(x => x.CharacterId == characterId, cancellationToken);

    /// <inheritdoc />
    public async ValueTask<IEnumerable<string>> GetFriendNamesAsync(Guid characterId, CancellationToken cancellationToken = default)
        => (await this.GetFriendsAsync(characterId, cancellationToken).ConfigureAwait(false)).Select(x => x.FriendName);

    /// <inheritdoc />
    public async ValueTask DeleteAsync(string characterName, string friendName, CancellationToken cancellationToken = default)
    {
        if (await this.GetFriendByNamesAsync(characterName, friendName, cancellationToken).ConfigureAwait(false) is { } friend)
        {
            await this.DeleteAsync(friend).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<IEnumerable<string>> GetOpenFriendRequesterNamesAsync(Guid characterId, CancellationToken cancellationToken = default)
        => (from friend in await this.GetAsync<Friend>(cancellationToken).ConfigureAwait(false)
            where friend.FriendId == characterId && friend.RequestOpen
            join character in await this.GetAsync<Character>(cancellationToken).ConfigureAwait(false) on friend.CharacterId equals character.Id
            select character.Name).ToList();

    private async ValueTask<Guid?> FindCharacterIdAsync(string name, CancellationToken cancellationToken)
        => (await this.GetAsync<Character>(cancellationToken).ConfigureAwait(false)).FirstOrDefault(x => x.Name == name)?.Id;

    private async ValueTask<IEnumerable<FriendViewItem>> GetViewAsync(Func<Friend, bool> condition, CancellationToken cancellationToken)
    {
        var characters = (await this.GetAsync<Character>(cancellationToken).ConfigureAwait(false)).ToList();
        return (from friend in await this.GetAsync<Friend>(cancellationToken).ConfigureAwait(false)
                where condition(friend)
                join character in characters on friend.CharacterId equals character.Id
                join other in characters on friend.FriendId equals other.Id
                select new FriendViewItem
                {
                    Id = friend.Id,
                    CharacterId = friend.CharacterId,
                    FriendId = friend.FriendId,
                    Accepted = friend.Accepted,
                    RequestOpen = friend.RequestOpen,
                    CharacterName = character.Name,
                    FriendName = other.Name,
                }).ToList();
    }
}
