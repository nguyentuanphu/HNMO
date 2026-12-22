// <copyright file="GuildServerInMemoryContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.InMemory;

using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using Guild = HNMO.DataModel.Entities.Guild;

/// <summary>The guilds in memory.</summary>
/// <param name="provider">The provider of the repositories.</param>
public class GuildServerInMemoryContext(InMemoryRepositoryProvider provider) : InMemoryContext(provider), IGuildServerContext
{
    /// <inheritdoc />
    public async ValueTask<bool> GuildWithNameExistsAsync(string guildName, CancellationToken cancellationToken = default)
        => await this.GetPersistentGuildIdByNameAsync(guildName, cancellationToken).ConfigureAwait(false) is not null;

    /// <inheritdoc />
    public async ValueTask<Guid?> GetPersistentGuildIdByNameAsync(string guildName, CancellationToken cancellationToken = default)
    {
        var guilds = (await this.GetAsync<Guild>(cancellationToken).ConfigureAwait(false)).Where(x => string.Equals(x.Name, guildName, StringComparison.OrdinalIgnoreCase)).ToList();
        return (guilds.FirstOrDefault(x => x.Name == guildName) ?? guilds.FirstOrDefault())?.Id;
    }

    /// <inheritdoc />
    /// <remarks>Unconfirmed: a guild without a name has an empty one here.</remarks>
    public async ValueTask<IReadOnlyDictionary<Guid, string>> GetPersistentGuildNamesAsync(IReadOnlyCollection<Guid> guildIds, CancellationToken cancellationToken = default)
        => (await this.GetAsync<Guild>(cancellationToken).ConfigureAwait(false)).Where(x => guildIds.Contains(x.Id)).ToDictionary(x => x.Id, x => x.Name ?? string.Empty);

    /// <inheritdoc />
    public async ValueTask<IReadOnlyDictionary<Guid, string>> GetMemberNamesAsync(Guid guildId, CancellationToken cancellationToken = default)
        => (await this.GetMembersAsync(x => x.Id == guildId, cancellationToken).ConfigureAwait(false)).ToDictionary(x => x.Character.Id, x => x.Character.Name);

    /// <inheritdoc />
    public async ValueTask<IReadOnlyDictionary<Guid, string>> GetGuildMasterNamesAsync(IReadOnlyCollection<Guid> guildIds, CancellationToken cancellationToken = default)
        => (await this.GetMembersAsync(x => guildIds.Contains(x.Id), cancellationToken).ConfigureAwait(false))
            .Where(x => x.Position == GuildPosition.GuildMaster)
            .DistinctBy(x => x.Guild.Id)
            .ToDictionary(x => x.Guild.Id, x => x.Character.Name);

    /// <inheritdoc />
    public async ValueTask<GuildMembership?> GetGuildMembershipAsync(string characterName, CancellationToken cancellationToken = default)
        => (await this.GetMembersAsync(_ => true, cancellationToken).ConfigureAwait(false))
            .Where(x => x.Character.Name == characterName)
            .Select(x => new GuildMembership(x.Guild.Id, x.Guild.Name ?? string.Empty, x.Position))
            .FirstOrDefault();

    /// <inheritdoc />
    public async ValueTask<IEnumerable<Guild>> GetAlliancesAsync(Guid allianceMasterId, CancellationToken cancellationToken = default)
        => (await this.GetAsync<Guild>(cancellationToken).ConfigureAwait(false)).Where(x => x.AllianceGuild?.GetId() == allianceMasterId).ToList();

    /// <inheritdoc />
    /// <remarks>Unconfirmed: the order is the one of the current language.</remarks>
    public async ValueTask<IEnumerable<Guild>> GetGuildsOrderedByNameAsync(int skip, int count, CancellationToken cancellationToken = default)
        => (await this.GetAsync<Guild>(cancellationToken).ConfigureAwait(false)).OrderBy(x => x.Name).Skip(skip).Take(count).ToList();

    /// <inheritdoc />
    public async ValueTask<IEnumerable<Guild>> SearchGuildsAsync(string text, int skip, int count, CancellationToken cancellationToken = default)
        => (await this.GetAsync<Guild>(cancellationToken).ConfigureAwait(false))
            .Where(x => x.Name?.Contains(text, StringComparison.InvariantCultureIgnoreCase) is true)
            .OrderBy(x => x.Name)
            .Skip(skip)
            .Take(count)
            .ToList();

    /// <inheritdoc />
    public async ValueTask<IReadOnlyCollection<Guid>> GetAllianceMasterIdsAsync(CancellationToken cancellationToken = default)
        => (await this.GetAsync<Guild>(cancellationToken).ConfigureAwait(false)).Select(x => x.AllianceGuild).OfType<Interfaces.Guild>().Select(x => x.GetId()).Distinct().ToList();

    /// <inheritdoc />
    /// <remarks>It compares in another way than <see cref="SearchGuildsAsync"/>. The spec wants both.</remarks>
    public async ValueTask<int> CountGuildsAsync(string text, CancellationToken cancellationToken = default)
        => (await this.GetAsync<Guild>(cancellationToken).ConfigureAwait(false)).Count(x => x.Name?.Contains(text, StringComparison.OrdinalIgnoreCase) is true);

    /// <inheritdoc />
    public async ValueTask<GuildStatistics> GetGuildStatisticsAsync(CancellationToken cancellationToken = default)
        => new(
            (await this.GetAsync<Guild>(cancellationToken).ConfigureAwait(false)).Count(),
            (await this.GetAllianceMasterIdsAsync(cancellationToken).ConfigureAwait(false)).Count);

    private async ValueTask<IEnumerable<(Guild Guild, GuildPosition Position, Character Character)>> GetMembersAsync(Func<Guild, bool> condition, CancellationToken cancellationToken)
    {
        var characters = (await this.GetAsync<Character>(cancellationToken).ConfigureAwait(false)).ToList();
        return (from guild in await this.GetAsync<Guild>(cancellationToken).ConfigureAwait(false)
                where condition(guild)
                from member in guild.Members
                join character in characters on member.Id equals character.Id
                select (guild, member.Status, character)).ToList();
    }
}
