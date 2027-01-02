// <copyright file="GuildServer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GuildServer;

using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>
/// Manages persistent guilds, role caps, guild scores, alliances, and transitive rivalry broadcasts for one realm.
/// </summary>
public class GuildServer : IGuildServer, IIdempotentGuildScoreServer
{
    /// <summary>Maximum number of applied score operation identifiers retained in memory for idempotent retries.</summary>
    public const int MaxAppliedScoreOperations = 4096;

    /// <summary>
    /// Special server identifier indicating that a guild member is currently offline.
    /// </summary>
    public static readonly byte OfflineServerId = (byte)SpecialServerId.Offline;

    /// <summary>Default inactivity window after which an absent Guild Master may be succeeded automatically.</summary>
    public static readonly TimeSpan DefaultMasterAbsenceThreshold = TimeSpan.FromDays(30);

    private readonly IGuildChangePublisher _publisher;
    private readonly IPersistenceContextProvider _persistenceProvider;
    private readonly ILogger<GuildServer> _logger;
    private readonly IdGenerator _runtimeIdAllocator = new(1, int.MaxValue)
    {
        ReUseSetting = ReUsePolicy.ReUseWhenExceeded,
    };

    private readonly SemaphoreSlim _coordinationGate = new(1, 1);
    private readonly ConcurrentDictionary<uint, ResidentGuildRecord> _guildsByRuntimeId = new();
    private readonly ConcurrentDictionary<Guid, ResidentGuildRecord> _guildsByPersistentId = new();
    private readonly HashSet<Guid> _loadedAllianceMasters = [];
    private readonly HashSet<Guid> _appliedScoreOperationIds = [];
    private readonly Queue<Guid> _appliedScoreOperationOrder = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="GuildServer"/> class.
    /// </summary>
    /// <param name="changePublisher">The publisher used to notify game servers of guild changes.</param>
    /// <param name="persistenceContextProvider">The persistence context factory.</param>
    /// <param name="logger">The logger instance.</param>
    public GuildServer(
        IGuildChangePublisher changePublisher,
        IPersistenceContextProvider persistenceContextProvider,
        ILogger<GuildServer> logger)
    {
        ArgumentNullException.ThrowIfNull(changePublisher);
        ArgumentNullException.ThrowIfNull(persistenceContextProvider);
        ArgumentNullException.ThrowIfNull(logger);

        this._publisher = changePublisher;
        this._persistenceProvider = persistenceContextProvider;
        this._logger = logger;
    }

    /// <inheritdoc />
    public async ValueTask<bool> GuildExistsAsync(string guildName)
    {
        using var store = this._persistenceProvider.CreateNewGuildContext();
        return await store.GuildWithNameExistsAsync(guildName).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask<Guild?> GetGuildAsync(uint guildId)
    {
        this._guildsByRuntimeId.TryGetValue(guildId, out var record);
        return ValueTask.FromResult<Guild?>(record?.Entity);
    }

    /// <inheritdoc />
    public async ValueTask<uint> GetGuildIdAsync(Guid guildId)
    {
        if (guildId == Guid.Empty)
        {
            return 0;
        }

        if (this._guildsByPersistentId.TryGetValue(guildId, out var fastHit))
        {
            return fastHit.RuntimeId;
        }

        await this._coordinationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var record = await this.EnsureGuildLoadedUnlockedAsync(guildId).ConfigureAwait(false);
            return record?.RuntimeId ?? 0;
        }
        finally
        {
            this._coordinationGate.Release();
        }
    }

    /// <inheritdoc />
    public ValueTask<Guid?> GetPersistentGuildIdAsync(uint guildId)
    {
        return ValueTask.FromResult(
            this._guildsByRuntimeId.TryGetValue(guildId, out var record)
                ? (Guid?)record.PersistentId
                : null);
    }

    /// <inheritdoc />
    public async ValueTask<Guid?> GetPersistentGuildIdByNameAsync(string guildName)
    {
        foreach (var loaded in this._guildsByRuntimeId.Values)
        {
            if (string.Equals(loaded.Entity.Name, guildName, StringComparison.OrdinalIgnoreCase))
            {
                return loaded.PersistentId;
            }
        }

        using var store = this._persistenceProvider.CreateNewGuildContext();
        return await store.GetPersistentGuildIdByNameAsync(guildName).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<string?> GetPersistentGuildNameAsync(Guid guildId)
    {
        if (guildId == Guid.Empty)
        {
            return null;
        }

        if (this._guildsByPersistentId.TryGetValue(guildId, out var loaded))
        {
            return loaded.Entity.Name;
        }

        using var store = this._persistenceProvider.CreateNewGuildContext();
        var map = await store.GetPersistentGuildNamesAsync([guildId]).ConfigureAwait(false);
        if (map is not null && map.TryGetValue(guildId, out var mappedName))
        {
            return mappedName;
        }

        var persisted = await store.GetByIdAsync<DataModel.Entities.Guild>(guildId).ConfigureAwait(false);
        return persisted?.Name;
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyDictionary<Guid, string>> GetPersistentGuildNamesAsync(IReadOnlyCollection<Guid> guildIds)
    {
        ArgumentNullException.ThrowIfNull(guildIds);
        if (guildIds.Count == 0)
        {
            return ImmutableDictionary<Guid, string>.Empty;
        }

        using var store = this._persistenceProvider.CreateNewGuildContext();
        return await store.GetPersistentGuildNamesAsync(guildIds).ConfigureAwait(false)
               ?? ImmutableDictionary<Guid, string>.Empty;
    }

    /// <inheritdoc />
    public ValueTask<Guid?> GetPersistentAllianceMasterGuildIdAsync(uint guildId)
    {
        if (!this._guildsByRuntimeId.TryGetValue(guildId, out var record))
        {
            return ValueTask.FromResult<Guid?>(null);
        }

        return ValueTask.FromResult<Guid?>(record.AllianceMasterGuid ?? record.PersistentId);
    }

    /// <inheritdoc />
    public ValueTask<uint> GetGuildIdByNameAsync(string guildName)
    {
        foreach (var record in this._guildsByRuntimeId.Values)
        {
            if (string.Equals(record.Entity.Name, guildName, StringComparison.OrdinalIgnoreCase))
            {
                return ValueTask.FromResult(record.RuntimeId);
            }
        }

        return ValueTask.FromResult(0U);
    }

    /// <inheritdoc />
    public async ValueTask<bool> CreateGuildAsync(string name, string masterName, Guid masterId, byte[] logo, byte serverId)
    {
        var store = this._persistenceProvider.CreateNewGuildContext();
        uint allocatedId;
        await this._coordinationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (this._guildsByRuntimeId.Values.Any(g => g.Roster.ContainsKey(masterId)))
            {
                this._logger.LogWarning("Character {CharacterId} is already in a guild.", masterId);
                store.Dispose();
                return false;
            }

            if (this._guildsByRuntimeId.Values.Any(g => string.Equals(g.Entity.Name, name, StringComparison.OrdinalIgnoreCase))
                || await store.GuildWithNameExistsAsync(name).ConfigureAwait(false))
            {
                this._logger.LogWarning("Cannot create duplicate guild {GuildName}.", name);
                store.Dispose();
                return false;
            }

            var entity = store.CreateNew<DataModel.Entities.Guild>();
            entity.Name = name;
            entity.Logo = logo;

            var masterMember = store.CreateNew<DataModel.Entities.GuildMember>(masterId);
            masterMember.Id = masterId;
            masterMember.Status = GuildPosition.GuildMaster;
            masterMember.GuildId = entity.Id;
            entity.Members?.Add(masterMember);

            if (!await store.SaveChangesAsync().ConfigureAwait(false))
            {
                store.Dispose();
                return false;
            }

            masterMember.GuildId = entity.Id;
            allocatedId = (uint)this._runtimeIdAllocator.GenerateId();
            var record = new ResidentGuildRecord(allocatedId, entity, store);
            record.Roster[masterId] = new GuildListEntry
            {
                PlayerName = masterName,
                PlayerPosition = GuildPosition.GuildMaster,
                ServerId = serverId,
            };
            this._guildsByRuntimeId[allocatedId] = record;
            this._guildsByPersistentId[entity.Id] = record;
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Failed to create guild {GuildName}.", name);
            store.Dispose();
            return false;
        }
        finally
        {
            this._coordinationGate.Release();
        }

        await this._publisher.AssignGuildToPlayerAsync(
            serverId,
            masterName,
            new GuildMemberStatus(allocatedId, GuildPosition.GuildMaster)).ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public async ValueTask<bool> CreateGuildMemberAsync(uint guildId, Guid characterId, string characterName, GuildPosition role, byte serverId)
    {
        var added = false;
        await this._coordinationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!this._guildsByRuntimeId.TryGetValue(guildId, out var record))
            {
                this._logger.LogWarning("Cannot add member to unknown runtime guild {GuildId}.", guildId);
                return false;
            }

            if (this._guildsByRuntimeId.Values.Any(g => g.Roster.ContainsKey(characterId)))
            {
                this._logger.LogWarning("Character {CharacterId} is already registered in a guild (target {GuildId}).", characterId, guildId);
                return false;
            }

            var createdMember = record.Context.CreateNew<DataModel.Entities.GuildMember>(characterId);
            createdMember.Id = characterId;
            createdMember.GuildId = record.PersistentId;
            createdMember.Status = role;
            record.Entity.Members?.Add(createdMember);

            try
            {
                if (!await record.Context.SaveChangesAsync().ConfigureAwait(false))
                {
                    record.Entity.Members?.Remove(createdMember);
                    await this.ReloadGuildRecordUnlockedAsync(record).ConfigureAwait(false);
                    return false;
                }
            }
            catch (Exception ex)
            {
                this._logger.LogError(ex, "Failed to save new member {CharacterId} in guild {GuildId}.", characterId, guildId);
                record.Entity.Members?.Remove(createdMember);
                await this.ReloadGuildRecordUnlockedAsync(record).ConfigureAwait(false);
                return false;
            }

            record.Roster[characterId] = new GuildListEntry
            {
                PlayerName = characterName,
                PlayerPosition = role,
                ServerId = serverId,
            };
            added = true;
        }
        finally
        {
            this._coordinationGate.Release();
        }

        if (added)
        {
            await this._publisher.AssignGuildToPlayerAsync(
                serverId,
                characterName,
                new GuildMemberStatus(guildId, role)).ConfigureAwait(false);
        }

        return added;
    }

    /// <inheritdoc />
    public async ValueTask ChangeGuildMemberPositionAsync(uint guildId, Guid characterId, GuildPosition role)
    {
        _ = await this.TryApplyRoleMutationAsync(guildId, characterId, role, maxBattleMasters: null).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<bool> ChangeGuildMemberPositionByNameAsync(uint guildId, string characterName, GuildPosition role, int masterTotalLevel)
    {
        Guid? matchedCharacterId = null;
        await this._coordinationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!this._guildsByRuntimeId.TryGetValue(guildId, out var record))
            {
                return false;
            }

            foreach (var pair in record.Roster)
            {
                if (string.Equals(pair.Value.PlayerName, characterName, StringComparison.OrdinalIgnoreCase))
                {
                    matchedCharacterId = pair.Key;
                    break;
                }
            }
        }
        finally
        {
            this._coordinationGate.Release();
        }

        if (!matchedCharacterId.HasValue)
        {
            return false;
        }

        var battleMasterCap = GuildRoleLimits.MaxBattleMasterCount(masterTotalLevel);
        return await this.TryApplyRoleMutationAsync(guildId, matchedCharacterId.Value, role, battleMasterCap).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask PlayerEnteredGameAsync(Guid characterId, string characterName, byte serverId)
    {
        ResidentGuildRecord? targetGuild = null;
        GuildPosition assignedRole = GuildPosition.Undefined;

        await this._coordinationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            foreach (var loaded in this._guildsByRuntimeId.Values)
            {
                if (loaded.Roster.ContainsKey(characterId))
                {
                    targetGuild = loaded;
                    break;
                }
            }

            if (targetGuild is null)
            {
                using var lookupStore = this._persistenceProvider.CreateNewGuildContext();
                var membership = await lookupStore.GetByIdAsync<DataModel.Entities.GuildMember>(characterId).ConfigureAwait(false);
                if (membership is null)
                {
                    return;
                }

                targetGuild = await this.EnsureGuildLoadedUnlockedAsync(membership.GuildId).ConfigureAwait(false);
                if (targetGuild is null)
                {
                    this._logger.LogWarning("Removing orphaned guild membership for character {CharacterId}.", characterId);
                    await lookupStore.DeleteAsync(membership).ConfigureAwait(false);
                    await lookupStore.SaveChangesAsync().ConfigureAwait(false);
                    return;
                }
            }

            if (!targetGuild.Roster.TryGetValue(characterId, out var rosterEntry))
            {
                var dbMember = targetGuild.FindPersistentMember(characterId);
                rosterEntry = new GuildListEntry
                {
                    PlayerName = characterName,
                    PlayerPosition = dbMember?.Status ?? GuildPosition.NormalMember,
                    ServerId = serverId,
                };
                targetGuild.Roster[characterId] = rosterEntry;
            }
            else
            {
                rosterEntry.PlayerName = characterName;
                rosterEntry.ServerId = serverId;
            }

            assignedRole = rosterEntry.PlayerPosition;
        }
        finally
        {
            this._coordinationGate.Release();
        }

        await this._publisher.AssignGuildToPlayerAsync(
            serverId,
            characterName,
            new GuildMemberStatus(targetGuild.RuntimeId, assignedRole)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask GuildMemberLeftGameAsync(uint guildId, Guid guildMemberId, byte serverId)
    {
        _ = serverId;
        await this._coordinationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!this._guildsByRuntimeId.TryGetValue(guildId, out var record))
            {
                return;
            }

            if (record.Roster.TryGetValue(guildMemberId, out var entry))
            {
                entry.ServerId = OfflineServerId;
            }

            if (record.AreAllMembersOffline && !record.AllianceMasterGuid.HasValue)
            {
                var priorRivalries = AllianceRivalryEvaluator.CaptureCanonicalRivalPairs(this._guildsByRuntimeId.Values.ToArray());
                this.DetachAndDisposeRecordUnlocked(record);
                await AllianceRivalryEvaluator.ReconcileAndPublishAsync(
                    priorRivalries,
                    this._guildsByRuntimeId.Values.ToArray(),
                    this._publisher).ConfigureAwait(false);
            }
        }
        finally
        {
            this._coordinationGate.Release();
        }
    }

    /// <inheritdoc />
    public ValueTask<IImmutableList<GuildListEntry>> GetGuildListAsync(uint guildId)
    {
        if (!this._guildsByRuntimeId.TryGetValue(guildId, out var record))
        {
            return ValueTask.FromResult<IImmutableList<GuildListEntry>>(ImmutableList<GuildListEntry>.Empty);
        }

        var sorted = record.Roster.Values
            .OrderBy(static item => item, GuildPositionComparer.Instance)
            .ToImmutableList();
        return ValueTask.FromResult<IImmutableList<GuildListEntry>>(sorted);
    }

    /// <inheritdoc />
    public async ValueTask KickMemberAsync(uint guildId, string playerName)
    {
        var deletedGuild = false;
        var kickedMember = false;
        await this._coordinationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!this._guildsByRuntimeId.TryGetValue(guildId, out var record))
            {
                this._logger.LogWarning("Cannot kick {PlayerName}: guild {GuildId} not loaded.", playerName, guildId);
                return;
            }

            Guid? targetCharacterId = null;
            GuildListEntry? targetEntry = null;
            foreach (var pair in record.Roster)
            {
                if (pair.Value.PlayerName == playerName)
                {
                    targetCharacterId = pair.Key;
                    targetEntry = pair.Value;
                    break;
                }
            }

            if (!targetCharacterId.HasValue || targetEntry is null)
            {
                this._logger.LogWarning("Member {PlayerName} not found in guild {GuildId}.", playerName, guildId);
                return;
            }

            if (targetEntry.PlayerPosition == GuildPosition.GuildMaster)
            {
                var priorRivalries = AllianceRivalryEvaluator.CaptureCanonicalRivalPairs(this._guildsByRuntimeId.Values.ToArray());
                var allianceCleanup = await this.TryClearAllianceForDeletedGuildUnlockedAsync(record).ConfigureAwait(false);
                if (!allianceCleanup.Succeeded)
                {
                    return;
                }

                // Alliance cleanup reloads affected records into clean contexts after its transaction commits.
                if (this._guildsByRuntimeId.TryGetValue(guildId, out var refreshedRecord))
                {
                    record = refreshedRecord;
                }

                try
                {
                    await record.Context.DeleteAsync(record.Entity).ConfigureAwait(false);
                    if (!await record.Context.SaveChangesAsync().ConfigureAwait(false))
                    {
                        await this.RollbackAllianceCleanupUnlockedAsync(allianceCleanup).ConfigureAwait(false);
                        await this.ReloadGuildRecordUnlockedAsync(record).ConfigureAwait(false);
                        return;
                    }
                }
                catch (Exception ex)
                {
                    this._logger.LogError(ex, "Failed to delete guild {GuildId} while kicking master {PlayerName}.", guildId, playerName);
                    await this.RollbackAllianceCleanupUnlockedAsync(allianceCleanup).ConfigureAwait(false);
                    await this.ReloadGuildRecordUnlockedAsync(record).ConfigureAwait(false);
                    return;
                }

                this.DetachAndDisposeRecordUnlocked(record);
                await this.PublishAllianceCleanupUnlockedAsync(allianceCleanup).ConfigureAwait(false);
                await AllianceRivalryEvaluator.ReconcileAndPublishAsync(
                    priorRivalries,
                    this._guildsByRuntimeId.Values.ToArray(),
                    this._publisher).ConfigureAwait(false);
                deletedGuild = true;
            }
            else
            {
                var persistentMember = record.FindPersistentMember(targetCharacterId.Value);
                if (persistentMember is not null)
                {
                    record.Entity.Members?.Remove(persistentMember);
                    try
                    {
                        await record.Context.DeleteAsync(persistentMember).ConfigureAwait(false);
                        if (!await record.Context.SaveChangesAsync().ConfigureAwait(false))
                        {
                            record.Entity.Members?.Add(persistentMember);
                            await this.ReloadGuildRecordUnlockedAsync(record).ConfigureAwait(false);
                            return;
                        }
                    }
                    catch (Exception ex)
                    {
                        this._logger.LogError(ex, "Failed to save removal of member {PlayerName} from guild {GuildId}.", playerName, guildId);
                        record.Entity.Members?.Add(persistentMember);
                        await this.ReloadGuildRecordUnlockedAsync(record).ConfigureAwait(false);
                        return;
                    }
                }

                record.Roster.TryRemove(targetCharacterId.Value, out _);
                kickedMember = true;
            }
        }
        finally
        {
            this._coordinationGate.Release();
        }

        if (deletedGuild)
        {
            await this._publisher.GuildDeletedAsync(guildId).ConfigureAwait(false);
        }
        else if (kickedMember)
        {
            await this._publisher.GuildPlayerKickedAsync(playerName).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<GuildPosition> GetGuildPositionAsync(Guid characterId)
    {
        foreach (var record in this._guildsByRuntimeId.Values)
        {
            if (record.Roster.TryGetValue(characterId, out var cachedEntry))
            {
                return cachedEntry.PlayerPosition;
            }
        }

        using var store = this._persistenceProvider.CreateNewGuildContext();
        var member = await store.GetByIdAsync<DataModel.Entities.GuildMember>(characterId).ConfigureAwait(false);
        return member?.Status ?? GuildPosition.Undefined;
    }

    /// <inheritdoc />
    public async ValueTask IncreaseGuildScoreAsync(uint guildId, int amount)
    {
        if (amount <= 0)
        {
            return;
        }

        await this._coordinationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!this._guildsByRuntimeId.TryGetValue(guildId, out var record))
            {
                return;
            }

            var priorScore = record.Entity.Score;
            record.Entity.Score += amount;
            try
            {
                if (!await record.Context.SaveChangesAsync().ConfigureAwait(false))
                {
                    record.Entity.Score = priorScore;
                    await this.ReloadGuildRecordUnlockedAsync(record).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                this._logger.LogError(ex, "Failed to save score change for guild {GuildId}.", guildId);
                record.Entity.Score = priorScore;
                await this.ReloadGuildRecordUnlockedAsync(record).ConfigureAwait(false);
            }
        }
        finally
        {
            this._coordinationGate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask IncreaseGuildScoreAsync(uint guildId, int amount, Guid operationId)
    {
        if (amount <= 0)
        {
            return;
        }

        await this._coordinationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (operationId != Guid.Empty && this._appliedScoreOperationIds.Contains(operationId))
            {
                return;
            }

            if (!this._guildsByRuntimeId.TryGetValue(guildId, out var record))
            {
                return;
            }

            var priorScore = record.Entity.Score;
            record.Entity.Score += amount;
            try
            {
                if (!await record.Context.SaveChangesAsync().ConfigureAwait(false))
                {
                    record.Entity.Score = priorScore;
                    await this.ReloadGuildRecordUnlockedAsync(record).ConfigureAwait(false);
                    throw new InvalidOperationException($"Failed to save score change for guild {guildId}.");
                }

                this.MarkScoreOperationAppliedUnlocked(operationId);
            }
            catch (Exception ex) when (ex is not InvalidOperationException || !ex.Message.StartsWith("Failed to save score change for guild ", StringComparison.Ordinal))
            {
                this._logger.LogError(ex, "Failed to save score change for guild {GuildId} (operation {OperationId}).", guildId, operationId);
                record.Entity.Score = priorScore;
                var reloadedScore = await this.ReloadGuildRecordAndGetScoreUnlockedAsync(record).ConfigureAwait(false);
                if (reloadedScore.HasValue && reloadedScore.Value >= priorScore + amount)
                {
                    this._logger.LogWarning("Confirmed guild score change for guild {GuildId} (operation {OperationId}) after save exception.", guildId, operationId);
                    this.MarkScoreOperationAppliedUnlocked(operationId);
                    return;
                }

                throw;
            }
        }
        finally
        {
            this._coordinationGate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask<AllianceCreationResult> CreateAllianceAsync(uint masterGuildId, uint targetGuildId)
    {
        await this._coordinationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (masterGuildId == targetGuildId)
            {
                return AllianceCreationResult.Error;
            }

            if (!this._guildsByRuntimeId.TryGetValue(masterGuildId, out var masterRecord))
            {
                return AllianceCreationResult.MasterGuildNotFound;
            }

            if (!this._guildsByRuntimeId.TryGetValue(targetGuildId, out var targetRecord))
            {
                return AllianceCreationResult.TargetGuildNotFound;
            }

            if (targetRecord.AllianceMasterGuid.HasValue)
            {
                return AllianceCreationResult.TargetGuildAlreadyInAlliance;
            }

            if (masterRecord.AllianceMasterGuid is { } existingMasterGuid && existingMasterGuid != masterRecord.PersistentId)
            {
                return AllianceCreationResult.TargetGuildAlreadyInAlliance;
            }

            var priorRivalries = AllianceRivalryEvaluator.CaptureCanonicalRivalPairs(this._guildsByRuntimeId.Values.ToArray());
            var newlyFormedAlliance = !masterRecord.AllianceMasterGuid.HasValue;
            var masterAllianceSaved = false;

            try
            {
                if (newlyFormedAlliance)
                {
                    masterRecord.Entity.AllianceGuild = masterRecord.Entity;
                    if (!await masterRecord.Context.SaveChangesAsync().ConfigureAwait(false))
                    {
                        masterRecord.Entity.AllianceGuild = null;
                        await this.ReloadGuildRecordUnlockedAsync(masterRecord).ConfigureAwait(false);
                        return AllianceCreationResult.Error;
                    }

                    masterAllianceSaved = true;
                }

                targetRecord.Entity.AllianceGuild = await targetRecord.GetOtherGuildAsync(masterRecord).ConfigureAwait(false);
                if (!await targetRecord.Context.SaveChangesAsync().ConfigureAwait(false))
                {
                    targetRecord.Entity.AllianceGuild = null;
                    await this.ReloadGuildRecordUnlockedAsync(targetRecord).ConfigureAwait(false);
                    if (masterAllianceSaved)
                    {
                        await this.RollbackMasterAllianceUnlockedAsync(masterRecord).ConfigureAwait(false);
                    }

                    return AllianceCreationResult.Error;
                }

                this._loadedAllianceMasters.Add(masterRecord.PersistentId);
            }
            catch (Exception ex)
            {
                this._logger.LogError(ex, "Failed to create alliance between {MasterId} and {TargetId}.", masterGuildId, targetGuildId);
                if (masterAllianceSaved)
                {
                    await this.RollbackMasterAllianceUnlockedAsync(masterRecord).ConfigureAwait(false);
                }
                else
                {
                    await this.ReloadGuildRecordUnlockedAsync(masterRecord).ConfigureAwait(false);
                }

                await this.ReloadGuildRecordUnlockedAsync(targetRecord).ConfigureAwait(false);
                return AllianceCreationResult.Error;
            }

            await AllianceRivalryEvaluator.ReconcileAndPublishAsync(
                priorRivalries,
                this._guildsByRuntimeId.Values.ToArray(),
                this._publisher).ConfigureAwait(false);

            if (newlyFormedAlliance)
            {
                await this._publisher.AllianceCreatedAsync(masterGuildId, masterGuildId).ConfigureAwait(false);
            }

            await this._publisher.AllianceCreatedAsync(masterGuildId, targetGuildId).ConfigureAwait(false);
            return AllianceCreationResult.Success;
        }
        finally
        {
            this._coordinationGate.Release();
        }
    }

    private async ValueTask RollbackMasterAllianceUnlockedAsync(ResidentGuildRecord masterRecord)
    {
        try
        {
            masterRecord.Entity.AllianceGuild = null;
            if (!await masterRecord.Context.SaveChangesAsync().ConfigureAwait(false))
            {
                this._logger.LogError("Failed to roll back newly formed alliance for master guild {GuildId}.", masterRecord.RuntimeId);
                await this.ReloadGuildRecordUnlockedAsync(masterRecord).ConfigureAwait(false);
            }
        }
        catch (Exception rollbackEx)
        {
            this._logger.LogError(rollbackEx, "Failed to roll back newly formed alliance for master guild {GuildId}.", masterRecord.RuntimeId);
            await this.ReloadGuildRecordUnlockedAsync(masterRecord).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<bool> RemoveAllianceAsync(uint targetGuildId)
    {
        await this._coordinationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await this.RemoveAllianceUnlockedAsync(targetGuildId).ConfigureAwait(false);
        }
        finally
        {
            this._coordinationGate.Release();
        }
    }

    /// <summary>
    /// Disbands the entire alliance headed by <paramref name="masterGuildId"/>.
    /// </summary>
    /// <param name="masterGuildId">The runtime identifier of the alliance master guild.</param>
    /// <returns><see langword="true"/> when an alliance existed and was disbanded; otherwise <see langword="false"/>.</returns>
    public async ValueTask<bool> DisbandAllianceAsync(uint masterGuildId)
    {
        await this._coordinationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await this.DisbandAllianceUnlockedAsync(masterGuildId).ConfigureAwait(false);
        }
        finally
        {
            this._coordinationGate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask<IImmutableList<AllianceGuildEntry>> GetAllianceGuildsAsync(uint guildId)
    {
        await this._coordinationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!this._guildsByRuntimeId.TryGetValue(guildId, out var record)
                || record.AllianceMasterGuid is not { } masterGuid)
            {
                return ImmutableList<AllianceGuildEntry>.Empty;
            }

            await this.EnsureAllianceMembersLoadedUnlockedAsync(masterGuid, record.Context).ConfigureAwait(false);

            var entries = this._guildsByRuntimeId.Values
                .Where(candidate => candidate.AllianceMasterGuid == masterGuid)
                .OrderBy(candidate => candidate.PersistentId == masterGuid ? 0 : 1)
                .ThenBy(candidate => candidate.RuntimeId)
                .Select(candidate => new AllianceGuildEntry(
                    candidate.RuntimeId,
                    candidate.Entity.Name ?? string.Empty,
                    candidate.Roster.Count,
                    (candidate.Entity.Logo ?? []).AsMemory()))
                .ToImmutableList();

            return entries;
        }
        finally
        {
            this._coordinationGate.Release();
        }
    }

    /// <inheritdoc />
    public ValueTask<bool> IsAllianceMasterAsync(uint guildId)
    {
        if (!this._guildsByRuntimeId.TryGetValue(guildId, out var record))
        {
            return ValueTask.FromResult(false);
        }

        return ValueTask.FromResult(record.AllianceMasterGuid == record.PersistentId);
    }

    /// <inheritdoc />
    public async ValueTask<bool> SetHostilityAsync(uint guildIdA, uint guildIdB, bool create)
    {
        await this._coordinationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!this._guildsByRuntimeId.TryGetValue(guildIdA, out var recordA))
            {
                return false;
            }

            ResidentGuildRecord? recordB = null;
            if (guildIdB != 0)
            {
                this._guildsByRuntimeId.TryGetValue(guildIdB, out recordB);
            }
            else if (!create && recordA.DirectHostileGuid is { } existingHostileGuid)
            {
                this._guildsByPersistentId.TryGetValue(existingHostileGuid, out recordB);
            }

            if (recordB is null || recordA.RuntimeId == recordB.RuntimeId)
            {
                return false;
            }

            var loadedSnapshot = this._guildsByRuntimeId.Values.ToArray();
            var groupIdsA = AllianceRivalryEvaluator.CollectGroupRuntimeIds(recordA, loadedSnapshot);
            var groupIdsB = AllianceRivalryEvaluator.CollectGroupRuntimeIds(recordB, loadedSnapshot);

            var previousA = recordA.Entity.Hostility;
            var previousB = recordB.Entity.Hostility;

            if (create)
            {
                var (enemyOfA, enemyOfB) = (await recordA.GetOtherGuildAsync(recordB).ConfigureAwait(false), await recordB.GetOtherGuildAsync(recordA).ConfigureAwait(false));
                recordA.Entity.Hostility = enemyOfA;
                recordB.Entity.Hostility = enemyOfB;

                var savedA = await recordA.Context.SaveChangesAsync().ConfigureAwait(false);
                if (!savedA)
                {
                    recordA.Entity.Hostility = previousA;
                    recordB.Entity.Hostility = previousB;
                    return false;
                }

                var savedB = await recordB.Context.SaveChangesAsync().ConfigureAwait(false);
                if (!savedB)
                {
                    recordA.Entity.Hostility = previousA;
                    recordB.Entity.Hostility = previousB;
                    await recordA.Context.SaveChangesAsync().ConfigureAwait(false);
                    return false;
                }

                await this._publisher.GuildHostilityChangedAsync(
                    recordA.RuntimeId,
                    groupIdsA,
                    recordB.RuntimeId,
                    groupIdsB,
                    true).ConfigureAwait(false);
                return true;
            }

            recordA.Entity.Hostility = null;
            recordB.Entity.Hostility = null;
            var clearedA = await recordA.Context.SaveChangesAsync().ConfigureAwait(false);
            if (!clearedA)
            {
                recordA.Entity.Hostility = previousA;
                recordB.Entity.Hostility = previousB;
                return false;
            }

            var clearedB = await recordB.Context.SaveChangesAsync().ConfigureAwait(false);
            if (!clearedB)
            {
                recordA.Entity.Hostility = previousA;
                recordB.Entity.Hostility = previousB;
                await recordA.Context.SaveChangesAsync().ConfigureAwait(false);
                return false;
            }

            if (!AllianceRivalryEvaluator.HasAnyCrossGroupHostility(recordA, recordB, loadedSnapshot))
            {
                await this._publisher.GuildHostilityChangedAsync(
                    recordA.RuntimeId,
                    groupIdsA,
                    recordB.RuntimeId,
                    groupIdsB,
                    false).ConfigureAwait(false);
            }

            return true;
        }
        finally
        {
            this._coordinationGate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask<GuildRelationship> GetGuildRelationshipAsync(uint guild1, uint guild2)
    {
        await this._coordinationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            this._guildsByRuntimeId.TryGetValue(guild1, out var first);
            this._guildsByRuntimeId.TryGetValue(guild2, out var second);
            return AllianceRivalryEvaluator.ComputeRelationship(first, second, this._guildsByRuntimeId.Values);
        }
        finally
        {
            this._coordinationGate.Release();
        }
    }

    /// <summary>Automatically promotes the highest-ranking eligible member when the Guild Master is absent past <paramref name="absenceThreshold"/>.</summary>
    /// <param name="guildId">The runtime guild identifier.</param>
    /// <param name="masterLastSeenUtc">When the current Guild Master was last active (UTC).</param>
    /// <param name="absenceThreshold">Minimum inactivity duration before succession triggers.</param>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <returns>The promoted member's character ID and name, or <c>null</c> when succession did not occur.</returns>
    public async ValueTask<(Guid CharacterId, string PlayerName)?> TryPromoteSuccessorIfMasterAbsentAsync(
        uint guildId,
        DateTime masterLastSeenUtc,
        TimeSpan absenceThreshold,
        DateTime utcNow)
    {
        if (absenceThreshold <= TimeSpan.Zero || utcNow.ToUniversalTime() - masterLastSeenUtc.ToUniversalTime() < absenceThreshold)
        {
            return null;
        }

        (Guid Id, string Name, byte ServerId)? promoted = null;
        (Guid Id, string Name, byte ServerId)? demoted = null;

        await this._coordinationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!this._guildsByRuntimeId.TryGetValue(guildId, out var record))
            {
                return null;
            }

            var masterPair = record.Roster.FirstOrDefault(p => p.Value.PlayerPosition == GuildPosition.GuildMaster);
            if (masterPair.Value is null || masterPair.Value.ServerId != OfflineServerId)
            {
                return null;
            }

            var successorPair = record.Roster
                .Where(p => p.Key != masterPair.Key && p.Value.PlayerPosition != GuildPosition.GuildMaster)
                .OrderBy(p => p.Value.PlayerPosition switch
                {
                    GuildPosition.AssistantMaster => 0,
                    GuildPosition.BattleMaster => 1,
                    _ => 2,
                })
                .ThenBy(p => p.Value.PlayerName, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            if (successorPair.Value is null)
            {
                return null;
            }

            var dbMaster = record.FindPersistentMember(masterPair.Key);
            var dbSuccessor = record.FindPersistentMember(successorPair.Key);
            if (dbMaster is null || dbSuccessor is null)
            {
                return null;
            }

            var priorMasterStatus = dbMaster.Status;
            var priorSuccessorStatus = dbSuccessor.Status;
            dbMaster.Status = GuildPosition.NormalMember;
            dbSuccessor.Status = GuildPosition.GuildMaster;

            try
            {
                if (!await record.Context.SaveChangesAsync().ConfigureAwait(false))
                {
                    dbMaster.Status = priorMasterStatus;
                    dbSuccessor.Status = priorSuccessorStatus;
                    await this.ReloadGuildRecordUnlockedAsync(record).ConfigureAwait(false);
                    return null;
                }
            }
            catch (Exception ex)
            {
                this._logger.LogError(ex, "Failed to persist Guild Master succession for guild {GuildId}.", guildId);
                dbMaster.Status = priorMasterStatus;
                dbSuccessor.Status = priorSuccessorStatus;
                await this.ReloadGuildRecordUnlockedAsync(record).ConfigureAwait(false);
                return null;
            }

            masterPair.Value.PlayerPosition = GuildPosition.NormalMember;
            successorPair.Value.PlayerPosition = GuildPosition.GuildMaster;
            demoted = (masterPair.Key, masterPair.Value.PlayerName ?? string.Empty, masterPair.Value.ServerId);
            promoted = (successorPair.Key, successorPair.Value.PlayerName ?? string.Empty, successorPair.Value.ServerId);
        }
        finally
        {
            this._coordinationGate.Release();
        }

        if (promoted is { } p && p.ServerId != OfflineServerId)
        {
            await this._publisher.AssignGuildToPlayerAsync(
                p.ServerId,
                p.Name,
                new GuildMemberStatus(guildId, GuildPosition.GuildMaster)).ConfigureAwait(false);
        }

        if (demoted is { } d && d.ServerId != OfflineServerId)
        {
            await this._publisher.AssignGuildToPlayerAsync(
                d.ServerId,
                d.Name,
                new GuildMemberStatus(guildId, GuildPosition.NormalMember)).ConfigureAwait(false);
        }

        return promoted is { } result ? (result.Id, result.Name) : null;
    }

    private static bool IsAssignablePosition(GuildPosition candidateRole) =>
        candidateRole is GuildPosition.NormalMember or GuildPosition.BattleMaster or GuildPosition.AssistantMaster;

    private async ValueTask<bool> TryApplyRoleMutationAsync(
        uint guildId,
        Guid characterId,
        GuildPosition targetRole,
        int? maxBattleMasters)
    {
        if (!IsAssignablePosition(targetRole))
        {
            return false;
        }

        byte notifyServerId = OfflineServerId;
        string? notifyPlayerName = null;
        await this._coordinationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!this._guildsByRuntimeId.TryGetValue(guildId, out var record)
                || !record.Roster.TryGetValue(characterId, out var rosterEntry))
            {
                return false;
            }

            var dbMember = record.FindPersistentMember(characterId);
            if (dbMember is null || dbMember.Status == GuildPosition.GuildMaster || rosterEntry.PlayerPosition == GuildPosition.GuildMaster)
            {
                return false;
            }

            if (targetRole == GuildPosition.AssistantMaster)
            {
                foreach (var pair in record.Roster)
                {
                    if (pair.Key != characterId && pair.Value.PlayerPosition == GuildPosition.AssistantMaster)
                    {
                        return false;
                    }
                }
            }
            else if (targetRole == GuildPosition.BattleMaster && maxBattleMasters.HasValue)
            {
                var otherBattleMasters = 0;
                foreach (var pair in record.Roster)
                {
                    if (pair.Key != characterId && pair.Value.PlayerPosition == GuildPosition.BattleMaster)
                    {
                        otherBattleMasters++;
                    }
                }

                if (otherBattleMasters >= maxBattleMasters.Value)
                {
                    return false;
                }
            }

            var priorStatus = dbMember.Status;
            dbMember.Status = targetRole;
            try
            {
                if (!await record.Context.SaveChangesAsync().ConfigureAwait(false))
                {
                    dbMember.Status = priorStatus;
                    await this.ReloadGuildRecordUnlockedAsync(record).ConfigureAwait(false);
                    return false;
                }
            }
            catch (Exception ex)
            {
                dbMember.Status = priorStatus;
                this._logger.LogError(ex, "Failed to save role change for character {CharacterId} in guild {GuildId}.", characterId, guildId);
                await this.ReloadGuildRecordUnlockedAsync(record).ConfigureAwait(false);
                return false;
            }

            rosterEntry.PlayerPosition = targetRole;
            notifyServerId = rosterEntry.ServerId;
            notifyPlayerName = rosterEntry.PlayerName;
        }
        finally
        {
            this._coordinationGate.Release();
        }

        if (notifyServerId != OfflineServerId && notifyPlayerName is not null)
        {
            await this._publisher.AssignGuildToPlayerAsync(
                notifyServerId,
                notifyPlayerName,
                new GuildMemberStatus(guildId, targetRole)).ConfigureAwait(false);
        }

        return true;
    }

    private async ValueTask<ResidentGuildRecord?> EnsureGuildLoadedUnlockedAsync(Guid persistentGuildId)
    {
        if (this._guildsByPersistentId.TryGetValue(persistentGuildId, out var alreadyLoaded))
        {
            return alreadyLoaded;
        }

        var priorRivalries = AllianceRivalryEvaluator.CaptureCanonicalRivalPairs(this._guildsByRuntimeId.Values.ToArray());
        var loaded = await this.LoadSingleGuildEntityUnlockedAsync(persistentGuildId).ConfigureAwait(false);
        if (loaded is null)
        {
            return null;
        }

        if (loaded.AllianceMasterGuid is { } masterGuid)
        {
            await this.EnsureAllianceMembersLoadedUnlockedAsync(masterGuid, loaded.Context).ConfigureAwait(false);
        }

        await AllianceRivalryEvaluator.ReconcileAndPublishAsync(
            priorRivalries,
            this._guildsByRuntimeId.Values.ToArray(),
            this._publisher).ConfigureAwait(false);
        return loaded;
    }

    private async ValueTask<ResidentGuildRecord?> LoadSingleGuildEntityUnlockedAsync(Guid persistentGuildId)
    {
        if (this._guildsByPersistentId.TryGetValue(persistentGuildId, out var existing))
        {
            return existing;
        }

        var dedicatedStore = this._persistenceProvider.CreateNewGuildContext();
        try
        {
            var entity = await dedicatedStore.GetByIdAsync<DataModel.Entities.Guild>(persistentGuildId).ConfigureAwait(false);
            if (entity is null)
            {
                dedicatedStore.Dispose();
                return null;
            }

            var runtimeId = (uint)this._runtimeIdAllocator.GenerateId();
            var record = new ResidentGuildRecord(runtimeId, entity, dedicatedStore);
            await record.LoadMemberNamesAsync().ConfigureAwait(false);
            this._guildsByRuntimeId[runtimeId] = record;
            this._guildsByPersistentId[entity.Id] = record;
            return record;
        }
        catch
        {
            dedicatedStore.Dispose();
            throw;
        }
    }

    /// <summary>Loads all guilds of an alliance.</summary>
    /// <remarks>
    /// A guild already brings its whole alliance when it's loaded. So the calls before a list is made, a guild leaves or an alliance ends
    /// usually find nothing to do, and a test can't notice when one of them is missing.
    /// </remarks>
    private async ValueTask EnsureAllianceMembersLoadedUnlockedAsync(Guid masterGuid, IGuildServerContext queryStore)
    {
        if (!this._loadedAllianceMasters.Add(masterGuid))
        {
            return;
        }

        _ = await this.LoadSingleGuildEntityUnlockedAsync(masterGuid).ConfigureAwait(false);
        var allies = await queryStore.GetAlliancesAsync(masterGuid).ConfigureAwait(false);
        if (allies is null)
        {
            return;
        }

        foreach (var ally in allies)
        {
            if (ally.Id != Guid.Empty && !this._guildsByPersistentId.ContainsKey(ally.Id))
            {
                _ = await this.LoadSingleGuildEntityUnlockedAsync(ally.Id).ConfigureAwait(false);
            }
        }
    }

    private async ValueTask<bool> RemoveAllianceUnlockedAsync(uint targetGuildId)
    {
        if (!this._guildsByRuntimeId.TryGetValue(targetGuildId, out var targetRecord)
            || targetRecord.AllianceMasterGuid is not { } masterGuid)
        {
            return false;
        }

        if (masterGuid == targetRecord.PersistentId)
        {
            return await this.DisbandAllianceUnlockedAsync(targetGuildId).ConfigureAwait(false);
        }

        await this.EnsureAllianceMembersLoadedUnlockedAsync(masterGuid, targetRecord.Context).ConfigureAwait(false);
        this._guildsByPersistentId.TryGetValue(masterGuid, out var masterRecord);
        var masterRuntimeId = masterRecord?.RuntimeId ?? 0U;

        var priorRivalries = AllianceRivalryEvaluator.CaptureCanonicalRivalPairs(this._guildsByRuntimeId.Values.ToArray());

        var remainingMembers = this._guildsByRuntimeId.Values
            .Where(candidate => candidate.AllianceMasterGuid == masterGuid && candidate.PersistentId != targetRecord.PersistentId)
            .ToArray();
        var dissolvesAlliance = remainingMembers.Length < 2;

        var membersToClear = new List<ResidentGuildRecord> { targetRecord };
        if (dissolvesAlliance)
        {
            membersToClear.AddRange(remainingMembers);
        }

        if (!await this.SaveAllianceChangesAtomicallyUnlockedAsync(membersToClear).ConfigureAwait(false))
        {
            return false;
        }

        if (masterRuntimeId != 0)
        {
            await this._publisher.AllianceDisbandedAsync(masterRuntimeId, targetGuildId).ConfigureAwait(false);
        }

        if (dissolvesAlliance && masterRecord is not null)
        {
            this._loadedAllianceMasters.Remove(masterGuid);
            await this._publisher.AllianceDisbandedAsync(masterRecord.RuntimeId, masterRecord.RuntimeId).ConfigureAwait(false);
        }

        await AllianceRivalryEvaluator.ReconcileAndPublishAsync(
            priorRivalries,
            this._guildsByRuntimeId.Values.ToArray(),
            this._publisher).ConfigureAwait(false);
        return true;
    }

    private async ValueTask<bool> DisbandAllianceUnlockedAsync(uint masterGuildId)
    {
        if (!this._guildsByRuntimeId.TryGetValue(masterGuildId, out var masterRecord)
            || masterRecord.AllianceMasterGuid != masterRecord.PersistentId)
        {
            return false;
        }

        var masterGuid = masterRecord.PersistentId;
        await this.EnsureAllianceMembersLoadedUnlockedAsync(masterGuid, masterRecord.Context).ConfigureAwait(false);
        var priorRivalries = AllianceRivalryEvaluator.CaptureCanonicalRivalPairs(this._guildsByRuntimeId.Values.ToArray());

        var membersToClear = this._guildsByRuntimeId.Values
            .Where(candidate => candidate.AllianceMasterGuid == masterGuid)
            .ToArray();

        if (!await this.SaveAllianceChangesAtomicallyUnlockedAsync(membersToClear).ConfigureAwait(false))
        {
            return false;
        }

        this._loadedAllianceMasters.Remove(masterGuid);
        await this._publisher.AllianceDisbandedAsync(masterGuildId, masterGuildId).ConfigureAwait(false);

        await AllianceRivalryEvaluator.ReconcileAndPublishAsync(
            priorRivalries,
            this._guildsByRuntimeId.Values.ToArray(),
            this._publisher).ConfigureAwait(false);
        return true;
    }

    private void MarkScoreOperationAppliedUnlocked(Guid operationId)
    {
        if (operationId == Guid.Empty || !this._appliedScoreOperationIds.Add(operationId))
        {
            return;
        }

        this._appliedScoreOperationOrder.Enqueue(operationId);
        while (this._appliedScoreOperationOrder.Count > MaxAppliedScoreOperations)
        {
            var evicted = this._appliedScoreOperationOrder.Dequeue();
            this._appliedScoreOperationIds.Remove(evicted);
        }
    }

    private async ValueTask<bool> SaveAllianceChangesAtomicallyUnlockedAsync(IReadOnlyList<ResidentGuildRecord> membersToClear)
    {
        if (membersToClear.Count == 0)
        {
            return true;
        }

        var staged = new List<(ResidentGuildRecord Record, DataModel.Entities.Guild Entity, Guild? PriorAlliance)>(membersToClear.Count);
        using var txStore = this._persistenceProvider.CreateNewGuildContext();
        try
        {
            foreach (var member in membersToClear)
            {
                var entity = await txStore.GetByIdAsync<DataModel.Entities.Guild>(member.PersistentId).ConfigureAwait(false);
                if (entity is null)
                {
                    foreach (var (_, stagedEntity, priorAlliance) in staged)
                    {
                        stagedEntity.AllianceGuild = priorAlliance;
                    }

                    this._logger.LogWarning("Cannot clear alliance links: guild {GuildId} was not found.", member.RuntimeId);
                    return false;
                }

                staged.Add((member, entity, entity.AllianceGuild));
                entity.AllianceGuild = null;
            }

            if (!await txStore.SaveChangesAsync().ConfigureAwait(false))
            {
                foreach (var (_, stagedEntity, priorAlliance) in staged)
                {
                    stagedEntity.AllianceGuild = priorAlliance;
                }

                foreach (var (member, _, _) in staged)
                {
                    await this.ReloadGuildRecordUnlockedAsync(member).ConfigureAwait(false);
                }

                return false;
            }
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Failed to save alliance removal transaction for {Count} guild(s).", membersToClear.Count);
            foreach (var (_, stagedEntity, priorAlliance) in staged)
            {
                stagedEntity.AllianceGuild = priorAlliance;
            }

            foreach (var (member, _, _) in staged)
            {
                await this.ReloadGuildRecordUnlockedAsync(member).ConfigureAwait(false);
            }

            return false;
        }

        foreach (var (member, _, _) in staged)
        {
            member.Entity.AllianceGuild = null;
            await this.ReloadGuildRecordUnlockedAsync(member).ConfigureAwait(false);
        }

        return true;
    }

    private ValueTask ReloadGuildRecordUnlockedAsync(ResidentGuildRecord record)
        => new(this.ReloadGuildRecordAndGetScoreUnlockedAsync(record).AsTask());

    private async ValueTask<int?> ReloadGuildRecordAndGetScoreUnlockedAsync(ResidentGuildRecord record)
    {
        IGuildServerContext? freshStore = null;
        try
        {
            freshStore = this._persistenceProvider.CreateNewGuildContext();
            var freshEntity = await freshStore.GetByIdAsync<DataModel.Entities.Guild>(record.PersistentId).ConfigureAwait(false);
            if (freshEntity is null)
            {
                freshStore.Dispose();
                return null;
            }

            var reloaded = new ResidentGuildRecord(record.RuntimeId, freshEntity, freshStore);
            freshStore = null;
            await reloaded.LoadMemberNamesAsync().ConfigureAwait(false);
            foreach (var (memberId, existingEntry) in record.Roster)
            {
                if (reloaded.Roster.TryGetValue(memberId, out var reloadedEntry) && existingEntry.ServerId != OfflineServerId)
                {
                    reloadedEntry.ServerId = existingEntry.ServerId;
                }
            }

            this._guildsByRuntimeId[record.RuntimeId] = reloaded;
            this._guildsByPersistentId[record.PersistentId] = reloaded;
            record.Dispose();
            return reloaded.Entity.Score;
        }
        catch (Exception ex)
        {
            freshStore?.Dispose();
            this._logger.LogWarning(ex, "Failed to reload guild {GuildId} after a save failure.", record.RuntimeId);
            return null;
        }
    }

    private async ValueTask<AllianceCleanupState> TryClearAllianceForDeletedGuildUnlockedAsync(ResidentGuildRecord record)
    {
        if (record.AllianceMasterGuid is not { } masterGuid)
        {
            return new(true, null, false, [], []);
        }

        await this.EnsureAllianceMembersLoadedUnlockedAsync(masterGuid, record.Context).ConfigureAwait(false);
        var wasLoadedMaster = this._loadedAllianceMasters.Contains(masterGuid);
        var modified = new List<(ResidentGuildRecord Record, Guild? PriorAlliance, Guid PriorMasterGuid)>();
        var events = new List<(uint MasterRuntimeId, uint TargetRuntimeId)>();
        List<ResidentGuildRecord> membersToClear;

        if (masterGuid == record.PersistentId)
        {
            membersToClear = this._guildsByRuntimeId.Values
                .Where(candidate => candidate.AllianceMasterGuid == masterGuid)
                .ToList();
            events.Add((record.RuntimeId, record.RuntimeId));
        }
        else
        {
            this._guildsByPersistentId.TryGetValue(masterGuid, out var masterRecord);
            var remainingMembers = this._guildsByRuntimeId.Values
                .Where(candidate => candidate.AllianceMasterGuid == masterGuid && candidate.PersistentId != record.PersistentId)
                .ToArray();
            membersToClear = [record];
            if (masterRecord is not null)
            {
                events.Add((masterRecord.RuntimeId, record.RuntimeId));
            }

            if (remainingMembers.Length < 2 && masterRecord is not null)
            {
                membersToClear.AddRange(remainingMembers);
                events.Add((masterRecord.RuntimeId, masterRecord.RuntimeId));
            }
        }

        foreach (var member in membersToClear)
        {
            modified.Add((member, member.Entity.AllianceGuild, masterGuid));
        }

        if (!await this.SaveAllianceChangesAtomicallyUnlockedAsync(membersToClear).ConfigureAwait(false))
        {
            return new(false, masterGuid, wasLoadedMaster, [], []);
        }

        return new(true, masterGuid, wasLoadedMaster, modified, events);
    }

    private async ValueTask RollbackAllianceCleanupUnlockedAsync(AllianceCleanupState cleanup)
    {
        if (cleanup.Modified.Count > 0)
        {
            var staged = new List<(ResidentGuildRecord Record, DataModel.Entities.Guild Entity, Guild? OriginalAlliance)>(cleanup.Modified.Count);
            using var txStore = this._persistenceProvider.CreateNewGuildContext();
            try
            {
                var loadedMasters = new Dictionary<Guid, DataModel.Entities.Guild?>();
                foreach (var (member, originalAlliance, priorMasterGuid) in cleanup.Modified)
                {
                    if (!loadedMasters.TryGetValue(priorMasterGuid, out var priorMaster))
                    {
                        priorMaster = await txStore.GetByIdAsync<DataModel.Entities.Guild>(priorMasterGuid).ConfigureAwait(false);
                        loadedMasters[priorMasterGuid] = priorMaster;
                    }

                    var entity = await txStore.GetByIdAsync<DataModel.Entities.Guild>(member.PersistentId).ConfigureAwait(false);
                    if (entity is null)
                    {
                        continue;
                    }

                    staged.Add((member, entity, originalAlliance));
                    entity.AllianceGuild = priorMaster;
                }

                if (!await txStore.SaveChangesAsync().ConfigureAwait(false))
                {
                    foreach (var (_, entity, _) in staged)
                    {
                        entity.AllianceGuild = null;
                    }
                }
                else
                {
                    foreach (var (member, _, originalAlliance) in staged)
                    {
                        var current = this._guildsByRuntimeId.TryGetValue(member.RuntimeId, out var active) ? active : member;
                        current.Entity.AllianceGuild = originalAlliance;
                    }
                }
            }
            catch (Exception ex)
            {
                this._logger.LogError(ex, "Failed to restore alliance links during rollback.");
                foreach (var (_, entity, _) in staged)
                {
                    entity.AllianceGuild = null;
                }
            }

            foreach (var (member, _, _) in cleanup.Modified)
            {
                var current = this._guildsByRuntimeId.TryGetValue(member.RuntimeId, out var active) ? active : member;
                await this.ReloadGuildRecordUnlockedAsync(current).ConfigureAwait(false);
            }
        }

        if (cleanup.MasterGuid is { } masterGuid && cleanup.WasLoadedMaster)
        {
            this._loadedAllianceMasters.Add(masterGuid);
        }
    }

    private async ValueTask PublishAllianceCleanupUnlockedAsync(AllianceCleanupState cleanup)
    {
        if (cleanup.MasterGuid is { } masterGuid && cleanup.Events.Any(e => e.MasterRuntimeId == e.TargetRuntimeId))
        {
            this._loadedAllianceMasters.Remove(masterGuid);
        }

        foreach (var (masterRuntimeId, targetRuntimeId) in cleanup.Events)
        {
            await this._publisher.AllianceDisbandedAsync(masterRuntimeId, targetRuntimeId).ConfigureAwait(false);
        }
    }

    private void DetachAndDisposeRecordUnlocked(ResidentGuildRecord record)
    {
        this._guildsByRuntimeId.TryRemove(record.RuntimeId, out _);
        this._guildsByPersistentId.TryRemove(record.PersistentId, out _);
        this._runtimeIdAllocator.GiveBack((int)record.RuntimeId);
        record.Dispose();
    }

    private sealed record AllianceCleanupState(
        bool Succeeded,
        Guid? MasterGuid,
        bool WasLoadedMaster,
        List<(ResidentGuildRecord Record, Guild? PriorAlliance, Guid PriorMasterGuid)> Modified,
        List<(uint MasterRuntimeId, uint TargetRuntimeId)> Events);
}
