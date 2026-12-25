// <copyright file="FriendServerContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Collections.Generic;
using System.Threading;
using HNMO.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Stored = HNMO.Persistence.EntityFramework.Model;

/// <summary>The context for the friends of the characters.</summary>
/// <param name="context">The context of the database.</param>
/// <param name="repositoryProvider">The provider of the repositories.</param>
/// <param name="logger">The logger.</param>
/// <remarks>
/// The requests see what is stored, not the changes of this context. Of the characters, it may only read the names. Unconfirmed: a
/// friendship with a character who doesn't exist isn't found, as in memory.
/// </remarks>
public class FriendServerContext(FriendContext context, NonCachingRepositoryProvider repositoryProvider, ILogger<FriendServerContext> logger) : EntityFrameworkContextBase(context, repositoryProvider, logger, null, true), IFriendServerContext
{
    private IQueryable<CharacterName> Characters => this.Context.Set<CharacterName>().AsNoTracking();

    private IQueryable<FriendViewItem> Friends
        => from friend in this.Context.Set<Stored.Friend>()
           join character in this.Characters on friend.CharacterId equals character.Id
           join other in this.Characters on friend.FriendId equals other.Id
           select new FriendViewItem
           {
               Id = friend.Id,
               CharacterId = friend.CharacterId,
               FriendId = friend.FriendId,
               Accepted = friend.Accepted,
               RequestOpen = friend.RequestOpen,
               CharacterName = character.Name,
               FriendName = other.Name,
           };

    /// <inheritdoc />
    /// <remarks>The two characters are a key of the friendship, so they have to be known before it comes into the context.</remarks>
    public async ValueTask<Friend> CreateNewFriendAsync(string characterName, string friendName, CancellationToken cancellationToken = default)
    {
        var friend = new Stored.Friend
        {
            Id = GuidV7.NewGuid(),
            CharacterId = await this.FindCharacterIdAsync(characterName, cancellationToken).ConfigureAwait(false),
            FriendId = await this.FindCharacterIdAsync(friendName, cancellationToken).ConfigureAwait(false),
            RequestOpen = true,
        };
        this.Context.Add(friend);
        return friend;
    }

    /// <inheritdoc />
    public async ValueTask<bool> CharacterExistsAsync(string characterName, CancellationToken cancellationToken = default)
        => await this.Characters.AnyAsync(x => x.Name == characterName, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<Friend?> GetFriendByNamesAsync(string characterName, string friendName, CancellationToken cancellationToken = default)
    {
        var id = await this.Friends.Where(x => x.CharacterName == characterName && x.FriendName == friendName).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return id is null ? null : await ((IContext)this).GetByIdAsync<Friend>(id.Value, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<IEnumerable<FriendViewItem>> GetFriendsAsync(Guid characterId, CancellationToken cancellationToken = default)
        => await this.Friends.Where(x => x.CharacterId == characterId).ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<IEnumerable<string>> GetFriendNamesAsync(Guid characterId, CancellationToken cancellationToken = default)
        => await this.Friends.Where(x => x.CharacterId == characterId).Select(x => x.FriendName).ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask DeleteAsync(string characterName, string friendName, CancellationToken cancellationToken = default)
    {
        if (await this.GetFriendByNamesAsync(characterName, friendName, cancellationToken).ConfigureAwait(false) is { } friend)
        {
            await ((IContext)this).DeleteAsync(friend).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<IEnumerable<string>> GetOpenFriendRequesterNamesAsync(Guid characterId, CancellationToken cancellationToken = default)
        => await this.Context.Set<Stored.Friend>().Where(x => x.FriendId == characterId && x.RequestOpen)
            .Join(this.Characters, x => x.CharacterId, x => x.Id, (_, character) => character.Name)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    private async ValueTask<Guid> FindCharacterIdAsync(string name, CancellationToken cancellationToken)
        => await this.Characters.Where(x => x.Name == name).Select(x => x.Id).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
}
