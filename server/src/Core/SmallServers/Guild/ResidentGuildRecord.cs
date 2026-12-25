// <copyright file="ResidentGuildRecord.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GuildServer;

using System.Collections.Concurrent;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// Holds an in-memory guild entity, its dedicated persistence context, runtime identifier, and member presence entries.
/// </summary>
internal sealed class ResidentGuildRecord : IDisposable
{
    public ResidentGuildRecord(uint runtimeId, DataModel.Entities.Guild entity, IGuildServerContext context)
    {
        this.RuntimeId = runtimeId;
        this.Entity = entity;
        this.Context = context;
    }

    public uint RuntimeId { get; }

    public Guid PersistentId => this.Entity.Id;

    public DataModel.Entities.Guild Entity { get; }

    public IGuildServerContext Context { get; }

    public ConcurrentDictionary<Guid, GuildListEntry> Roster { get; } = new();

    public Guid? AllianceMasterGuid => (this.Entity.AllianceGuild as DataModel.Entities.Guild)?.Id switch
    {
        { } id when id != Guid.Empty => id,
        _ => null,
    };

    public Guid? DirectHostileGuid => (this.Entity.Hostility as DataModel.Entities.Guild)?.Id switch
    {
        { } id when id != Guid.Empty => id,
        _ => null,
    };

    public bool AreAllMembersOffline
    {
        get
        {
            foreach (var member in this.Roster.Values)
            {
                if (member.ServerId != GuildServer.OfflineServerId)
                {
                    return false;
                }
            }

            return true;
        }
    }

    public async ValueTask LoadMemberNamesAsync()
    {
        var namesByCharacterId = await this.Context.GetMemberNamesAsync(this.Entity.Id).ConfigureAwait(false);
        if (this.Entity.Members is null)
        {
            return;
        }

        foreach (var member in this.Entity.Members)
        {
            namesByCharacterId.TryGetValue(member.Id, out var resolvedName);
            this.Roster[member.Id] = new GuildListEntry
            {
                PlayerName = resolvedName,
                PlayerPosition = member.Status,
                ServerId = GuildServer.OfflineServerId,
            };
        }
    }

    /// <summary>Gets another guild as the context of this one knows it. The context may already have an object for it, and then it doesn't take a second one.</summary>
    /// <param name="other">The other guild.</param>
    /// <returns>The guild for the references of this one.</returns>
    public async ValueTask<DataModel.Entities.Guild> GetOtherGuildAsync(ResidentGuildRecord other)
        => await this.Context.GetByIdAsync<DataModel.Entities.Guild>(other.PersistentId).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"The guild {other.PersistentId} isn't stored.");

    public DataModel.Entities.GuildMember? FindPersistentMember(Guid characterId)
    {
        if (this.Entity.Members is null)
        {
            return null;
        }

        foreach (var candidate in this.Entity.Members)
        {
            if (candidate.Id == characterId)
            {
                return candidate;
            }
        }

        return null;
    }

    public void Dispose()
    {
        this.Context.Dispose();
    }
}
