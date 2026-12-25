// <copyright file="GuildServerContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Collections.Generic;
using System.Threading;
using HNMO.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Guild = HNMO.DataModel.Entities.Guild;
using Stored = HNMO.Persistence.EntityFramework.Model;

/// <summary>The context for the guilds.</summary>
/// <param name="context">The context of the database.</param>
/// <param name="repositoryProvider">The provider of the repositories.</param>
/// <param name="logger">The logger.</param>
/// <remarks>
/// The requests see what is stored, not the changes of this context. Of the characters, it may only read the names. Unconfirmed: the
/// database orders the names, so the order depends on its language.
/// </remarks>
public class GuildServerContext(GuildContext context, NonCachingRepositoryProvider repositoryProvider, ILogger<GuildServerContext> logger) : EntityFrameworkContextBase(context, repositoryProvider, logger, null, true), IGuildServerContext
{
    private IQueryable<Stored.Guild> Guilds => this.Context.Set<Stored.Guild>().AsNoTracking();

    private IQueryable<MemberRow> Members
        => from member in this.Context.Set<Stored.GuildMember>().AsNoTracking()
           join guild in this.Guilds on member.GuildId equals guild.Id
           join character in this.Context.Set<CharacterName>().AsNoTracking() on member.Id equals character.Id
           select new MemberRow { GuildId = guild.Id, GuildName = guild.Name!, Position = member.Status, CharacterId = character.Id, CharacterName = character.Name };

    /// <inheritdoc />
    public async ValueTask<bool> GuildWithNameExistsAsync(string guildName, CancellationToken cancellationToken = default)
        => await this.Guilds.AnyAsync(x => x.Name!.ToLower() == EF.Parameter(guildName).ToLower(), cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<Guid?> GetPersistentGuildIdByNameAsync(string guildName, CancellationToken cancellationToken = default)
        => await this.Guilds.Where(x => x.Name!.ToLower() == EF.Parameter(guildName).ToLower())
            .OrderByDescending(x => x.Name == guildName)
            .Select(x => (Guid?)x.Id)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<IReadOnlyDictionary<Guid, string>> GetPersistentGuildNamesAsync(IReadOnlyCollection<Guid> guildIds, CancellationToken cancellationToken = default)
        => await this.Guilds.Where(x => guildIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name!, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<IReadOnlyDictionary<Guid, string>> GetMemberNamesAsync(Guid guildId, CancellationToken cancellationToken = default)
        => await this.Members.Where(x => x.GuildId == guildId).ToDictionaryAsync(x => x.CharacterId, x => x.CharacterName, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<IReadOnlyDictionary<Guid, string>> GetGuildMasterNamesAsync(IReadOnlyCollection<Guid> guildIds, CancellationToken cancellationToken = default)
        => (await this.Members.Where(x => guildIds.Contains(x.GuildId) && x.Position == GuildPosition.GuildMaster).ToListAsync(cancellationToken).ConfigureAwait(false))
            .DistinctBy(x => x.GuildId)
            .ToDictionary(x => x.GuildId, x => x.CharacterName);

    /// <inheritdoc />
    public async ValueTask<GuildMembership?> GetGuildMembershipAsync(string characterName, CancellationToken cancellationToken = default)
        => await this.Members.Where(x => x.CharacterName == characterName).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false) is { } member
            ? new GuildMembership(member.GuildId, member.GuildName, member.Position)
            : null;

    /// <inheritdoc />
    public ValueTask<IEnumerable<Guild>> GetAlliancesAsync(Guid allianceMasterId, CancellationToken cancellationToken = default)
        => this.LoadAsync(this.Guilds.Where(x => x.AllianceGuildId == allianceMasterId), cancellationToken);

    /// <inheritdoc />
    public ValueTask<IEnumerable<Guild>> GetGuildsOrderedByNameAsync(int skip, int count, CancellationToken cancellationToken = default)
        => this.LoadAsync(this.Guilds.OrderBy(x => x.Name).Skip(skip).Take(count), cancellationToken);

    /// <inheritdoc />
    public ValueTask<IEnumerable<Guild>> SearchGuildsAsync(string text, int skip, int count, CancellationToken cancellationToken = default)
        => this.LoadAsync(this.Search(text).OrderBy(x => x.Name).Skip(skip).Take(count), cancellationToken);

    /// <inheritdoc />
    public async ValueTask<IReadOnlyCollection<Guid>> GetAllianceMasterIdsAsync(CancellationToken cancellationToken = default)
        => await this.Guilds.Where(x => x.AllianceGuildId != null).Select(x => x.AllianceGuildId!.Value).Distinct().ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<int> CountGuildsAsync(string text, CancellationToken cancellationToken = default)
        => await this.Search(text).CountAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<GuildStatistics> GetGuildStatisticsAsync(CancellationToken cancellationToken = default)
        => new(await this.Guilds.CountAsync(cancellationToken).ConfigureAwait(false), (await this.GetAllianceMasterIdsAsync(cancellationToken).ConfigureAwait(false)).Count);

    private IQueryable<Stored.Guild> Search(string text) => this.Guilds.Where(x => x.Name!.ToLower().Contains(EF.Parameter(text).ToLower()));

    /// <summary>Loads each guild with its members into this context.</summary>
    private async ValueTask<IEnumerable<Guild>> LoadAsync(IQueryable<Stored.Guild> guilds, CancellationToken cancellationToken)
    {
        var result = new List<Guild>();
        foreach (var id in await guilds.Select(x => x.Id).ToListAsync(cancellationToken).ConfigureAwait(false))
        {
            if (await ((IContext)this).GetByIdAsync<Guild>(id, cancellationToken).ConfigureAwait(false) is { } guild)
            {
                result.Add(guild);
            }
        }

        return result;
    }

    /// <summary>A member with the names.</summary>
    private sealed class MemberRow
    {
        public Guid GuildId { get; init; }

        public required string GuildName { get; init; }

        public GuildPosition Position { get; init; }

        public Guid CharacterId { get; init; }

        public required string CharacterName { get; init; }
    }
}
