// <copyright file="PlayerContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Collections.Generic;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Stored = HNMO.Persistence.EntityFramework.Model;

/// <summary>The context for the accounts of the players. The definitions come from the memory.</summary>
/// <param name="context">The context of the database.</param>
/// <param name="repositoryProvider">The provider of the repositories.</param>
/// <param name="logger">The logger.</param>
/// <remarks>
/// Names are compared by the database, so that they fit to its indexes. Unconfirmed: the lists of the shop have the objects of this
/// context with their unsaved changes; the history doesn't.
/// </remarks>
public class PlayerContext(AccountContext context, CacheAwareRepositoryProvider repositoryProvider, ILogger<PlayerContext> logger) : CachingEntityFrameworkContext(context, repositoryProvider, logger), IPlayerContext
{
    private const int MaximumHistoryCount = 101;

    // The identifiers of the attributes are the ones of the statistics in the spec of the game logic.
    private static readonly Guid LevelId = new("560931AD-0901-4342-B7F4-FD2E2FCC0563");
    private static readonly Guid MasterLevelId = new("70CD8C10-391A-4C51-9AA4-A854600E3A9F");
    private static readonly Guid ResetsId = new("89A891A7-F9F9-4AB5-AF36-12056E53A5F7");

    private IQueryable<Stored.Account> Accounts => this.Context.Set<Stored.Account>().AsNoTracking();

    private IQueryable<Stored.Character> Characters => this.Context.Set<Stored.Character>().AsNoTracking();

    /// <inheritdoc />
    /// <remarks>The letter gets the identifier of its receiver, because the name isn't stored. Without such a character it can't be saved.</remarks>
    public async ValueTask<bool> CanSaveLetterAsync(LetterHeader letter, CancellationToken cancellationToken = default)
    {
        var id = await this.Characters.Where(x => x.Name == letter.ReceiverName).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (id is null || letter is not Stored.LetterHeader header)
        {
            return false;
        }

        header.ReceiverId = id.Value;
        return true;
    }

    /// <inheritdoc />
    public async ValueTask<int> GetLetterCountAsync(string receiverName, CancellationToken cancellationToken = default)
        => await this.Characters.Where(x => x.Name == receiverName).SelectMany(x => x.RawLetters).CountAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<LetterBody?> GetLetterBodyByHeaderIdAsync(Guid headerId, CancellationToken cancellationToken = default)
    {
        using var usage = this.RepositoryProvider.ContextStack.UseContext(this);
        return await ((LetterBodyRepository)this.RepositoryProvider.GetRepository(typeof(Stored.LetterBody))!).GetBodyByHeaderIdAsync(headerId, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<bool> AccountLoginNameExistsAsync(string loginName, Guid? excludeId = null, CancellationToken cancellationToken = default)
        => await this.Accounts.AnyAsync(x => x.LoginName.ToLower() == EF.Parameter(loginName).ToLower() && (excludeId == null || x.Id != excludeId), cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<bool> CharacterNameExistsAsync(string characterName, Guid? excludeId = null, CancellationToken cancellationToken = default)
        => await this.Characters.AnyAsync(x => x.Name.ToLower() == EF.Parameter(characterName).ToLower() && (excludeId == null || x.Id != excludeId), cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<bool> AccountExistsIgnoreCaseAsync(string loginName, CancellationToken cancellationToken = default)
    {
        var name = loginName.Trim();
        return await this.Accounts.AnyAsync(x => x.LoginName.ToLower() == EF.Parameter(name).ToLower() && !x.IsBot && !x.IsTemplate, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask<AccountState?> AuthenticateAsync(string loginName, string password, CancellationToken cancellationToken = default)
        => this.UseAccountsAsync(x => x.AuthenticateAsync(loginName, password, cancellationToken));

    /// <inheritdoc />
    public async ValueTask<Account?> GetAccountByLoginNameAsync(string loginName, string password, CancellationToken cancellationToken = default)
        => await this.UseAccountsAsync(x => x.GetAccountByLoginNameAsync(loginName, password, cancellationToken)).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<Account?> GetAccountByLoginNameAsync(string loginName, CancellationToken cancellationToken = default)
        => await this.UseAccountsAsync(x => x.GetAccountByLoginNameAsync(loginName, cancellationToken)).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<Account>> GetAccountsOrderedByLoginNameAsync(int skip, int count, CancellationToken cancellationToken = default)
    {
        var result = new List<Account>();
        foreach (var id in await this.Accounts.OrderBy(x => x.LoginName).Skip(skip).Take(count).Select(x => x.Id).ToListAsync(cancellationToken).ConfigureAwait(false))
        {
            if (await this.GetByIdAsync<Account>(id, cancellationToken).ConfigureAwait(false) is { } account)
            {
                result.Add(account);
            }
        }

        return result;
    }

    /// <inheritdoc />
    public ValueTask<Guid?> GetAccountIdByLoginNameAsync(string loginName, CancellationToken cancellationToken = default)
        => this.UseAccountsAsync(x => x.GetIdByLoginNameAsync(loginName, cancellationToken));

    /// <inheritdoc />
    /// <remarks>The exact name comes before one in other letters.</remarks>
    public async ValueTask<Account?> GetAccountByCharacterNameAsync(string characterName, CancellationToken cancellationToken = default)
    {
        var id = await this.Accounts.SelectMany(x => x.RawCharacters, (account, character) => new { account.Id, character.Name })
            .Where(x => x.Name.ToLower() == EF.Parameter(characterName).ToLower())
            .OrderByDescending(x => x.Name == characterName)
            .Select(x => (Guid?)x.Id)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return id is null ? null : await this.GetByIdAsync<Account>(id.Value, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<CharacterSummary>> GetCharacterRankingAsync(int count, CancellationToken cancellationToken = default)
        => [.. (await SelectRows(this.Accounts.Where(x => !x.IsBot && !x.IsTemplate).SelectMany(x => x.RawCharacters).Where(x => x.CharacterStatus == CharacterStatus.Normal))
            .OrderByDescending(x => x.Resets)
            .ThenByDescending(x => x.MasterLevel)
            .ThenByDescending(x => x.Level)
            .ThenByDescending(x => x.MasterExperience)
            .ThenByDescending(x => x.Experience)
            .Take(count)
            .ToListAsync(cancellationToken).ConfigureAwait(false)).Select(x => x.ToSummary())];

    /// <inheritdoc />
    /// <remarks>Unconfirmed: as in memory, templates count here.</remarks>
    public async ValueTask<CharacterSummary?> GetCharacterSummaryAsync(string characterName, CancellationToken cancellationToken = default)
        => (await SelectRows(this.Accounts.Where(x => !x.IsBot).SelectMany(x => x.RawCharacters).Where(x => x.Name == characterName)).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false))?.ToSummary();

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<MiniGameRankingSummary>> GetMiniGameLeaderboardAsync(IReadOnlyCollection<Guid> miniGameIds, DateTime? since, int count, CancellationToken cancellationToken = default)
    {
        var characters = this.Accounts.Where(x => !x.IsBot && !x.IsTemplate).SelectMany(x => x.RawCharacters);
        return await this.Context.Set<Stored.MiniGameRankingEntry>().AsNoTracking()
            .Where(x => miniGameIds.Contains(x.MiniGameId!.Value) && (since == null || x.Timestamp >= since))
            .Join(characters, x => x.CharacterId, x => x.Id, (entry, character) => new { character.Id, character.Name, entry.Score })
            .GroupBy(x => new { x.Id, x.Name })
            .Select(x => new { x.Key.Name, Total = x.Sum(y => (long)y.Score), Best = x.Max(y => y.Score), Runs = x.Count() })
            .OrderByDescending(x => x.Total)
            .ThenByDescending(x => x.Best)
            .ThenBy(x => x.Name)
            .Take(count)
            .Select(x => new MiniGameRankingSummary(x.Name, x.Total, x.Best, x.Runs))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<CashShopStorageItem>> GetCashShopStorageItemsAsync(Guid accountId, CancellationToken cancellationToken = default)
        => this.WithoutDeleted(await this.Context.Set<Stored.CashShopStorageItem>().Where(x => x.AccountId == accountId).OrderBy(x => x.AddedAt).ThenBy(x => x.Id).ToListAsync(cancellationToken).ConfigureAwait(false));

    /// <inheritdoc />
    /// <remarks>What this context has applied already isn't given again, also if it isn't saved.</remarks>
    public async ValueTask<IReadOnlyList<CashShopCoinGrant>> GetPendingCashShopCoinGrantsAsync(Guid accountId, CancellationToken cancellationToken = default)
        => this.WithoutDeleted((await this.Context.Set<Stored.CashShopCoinGrant>().Where(x => x.AccountId == accountId && x.AppliedAt == null).OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).ToListAsync(cancellationToken).ConfigureAwait(false))
            .Where(x => x.AppliedAt is null));

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<CashShopCoinGrant>> GetCashShopCoinHistoryAsync(Guid accountId, int offset, int maximumCount, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumCount, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maximumCount, MaximumHistoryCount);
        return await this.Context.Set<Stored.CashShopCoinGrant>().AsNoTracking().Where(x => x.AccountId == accountId)
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Skip(offset).Take(maximumCount)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<bool> HasCashShopCoinGrantAsync(Guid accountId, string reference, CancellationToken cancellationToken = default)
        => !string.IsNullOrWhiteSpace(reference)
            && await this.Context.Set<Stored.CashShopCoinGrant>().AsNoTracking()
                .AnyAsync(x => x.Reference == reference && x.AccountId == accountId, cancellationToken)
                .ConfigureAwait(false);

    /// <inheritdoc />
    /// <remarks>Keys which only differ in upper and lower case are stored apart, but the result has their sum.</remarks>
    public async ValueTask<IReadOnlyDictionary<string, int>> GetJewelBankBalancesAsync(Guid accountId, CancellationToken cancellationToken = default)
        => (await this.Context.Set<Stored.JewelBankBalance>().AsNoTracking().Where(x => x.AccountId == accountId && x.Count > 0)
            .Select(x => new { x.JewelKey, x.Count }).ToListAsync(cancellationToken).ConfigureAwait(false))
            .GroupBy(x => x.JewelKey, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => (int)Math.Min(int.MaxValue, x.Sum(y => (long)y.Count)), StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<AssetOperationSummary>> GetRecentAssetOperationsAsync(Guid accountId, int maximumCount, IReadOnlyCollection<string>? kinds = null, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumCount, 1);
        var operations = this.Context.Set<Stored.AssetOperation>().AsNoTracking().Where(x => x.AccountId == accountId);
        if (kinds is not null)
        {
            var lowerKinds = kinds.Select(x => x.ToLowerInvariant()).ToList();
            operations = operations.Where(x => lowerKinds.Contains(x.Kind.ToLower()));
        }

        return await SelectSummaries(operations.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Take(maximumCount)).ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<AssetOperationSummary?> GetAssetOperationAsync(Guid operationId, CancellationToken cancellationToken = default)
        => await SelectSummaries(this.Context.Set<Stored.AssetOperation>().AsNoTracking().Where(x => x.Id == operationId)).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    /// <remarks>The login of the accounts may not write origins, so that the store does it afterwards with the login of the owner. Origins are staged in the durable outbox before saving so they survive a crash between commit and origin write.</remarks>
    public override async ValueTask<bool> SaveChangesWithItemOriginsAsync(IReadOnlyList<ItemOriginRecord> origins, CancellationToken cancellationToken = default)
    {
        var batchId = await ItemTraceRegistry.StagePendingOriginsAsync(origins, cancellationToken).ConfigureAwait(false);
        bool saved;
        try
        {
            saved = await this.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (PersistenceConflictException)
        {
            await ItemTraceRegistry.DiscardPendingOriginsAsync(batchId, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        catch
        {
            if (this.LastSaveFailedBeforeCommit)
            {
                await ItemTraceRegistry.DiscardPendingOriginsAsync(batchId, CancellationToken.None).ConfigureAwait(false);
            }

            throw;
        }

        if (!saved)
        {
            await ItemTraceRegistry.DiscardPendingOriginsAsync(batchId, CancellationToken.None).ConfigureAwait(false);
            return false;
        }

        await ItemTraceRegistry.CommitPendingOriginsAsync(batchId, origins, CancellationToken.None).ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public void AcceptChangesOfCommittedOperation() => this.Context.ChangeTracker.AcceptAllChanges();

    /// <inheritdoc />
    /// <exception cref="PersistenceConflictException">The database has certainly stored nothing.</exception>
    public ValueTask<AssetCommitStatus> SaveChangesWithAssetOperationAsync(AssetOperationRequest request, CancellationToken cancellationToken = default)
        => this.SaveChangesWithAssetOperationAsync(request, [], cancellationToken);

    /// <summary>Saves the changes together with an operation, which is done once. Either everything is stored or nothing. After that, the origins of new items are stored.</summary>
    /// <param name="request">The operation.</param>
    /// <param name="origins">The origins of the items.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result.</returns>
    /// <exception cref="PersistenceConflictException">The database has certainly stored nothing.</exception>
    /// <remarks>
    /// Any other error of the database means that nobody knows whether it was stored. Operations of one account wait for each other.
    /// The kind of a repeated operation and the key of what waits aren't checked. The changes of the jewels are done one after the other.
    /// </remarks>
    public async ValueTask<AssetCommitStatus> SaveChangesWithAssetOperationAsync(AssetOperationRequest request, IReadOnlyList<ItemOriginRecord> origins, CancellationToken cancellationToken = default)
    {
        var batchId = await ItemTraceRegistry.StagePendingOriginsAsync(origins, cancellationToken).ConfigureAwait(false);
        var status = AssetCommitStatus.Refused;
        bool committed;
        try
        {
            committed = await this.SaveInTransactionAsync(PrepareAsync, () => this.AddReceiptAsync(request, cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        catch (PersistenceConflictException)
        {
            await ItemTraceRegistry.DiscardPendingOriginsAsync(batchId, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        catch
        {
            if (this.LastSaveFailedBeforeCommit)
            {
                await ItemTraceRegistry.DiscardPendingOriginsAsync(batchId, CancellationToken.None).ConfigureAwait(false);
            }

            throw;
        }

        if (!committed)
        {
            await ItemTraceRegistry.DiscardPendingOriginsAsync(batchId, CancellationToken.None).ConfigureAwait(false);
            return status;
        }

        await ItemTraceRegistry.CommitPendingOriginsAsync(batchId, origins, CancellationToken.None).ConfigureAwait(false);
        return AssetCommitStatus.Committed;

        async Task<bool> PrepareAsync()
        {
            await this.Context.Database.ExecuteSqlAsync($"""SELECT 1 FROM data."Account" WHERE "Id" = {request.AccountId} FOR UPDATE""", cancellationToken).ConfigureAwait(false);
            var existing = await this.Context.Set<Stored.AssetOperation>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == request.OperationId, cancellationToken).ConfigureAwait(false);
            if (existing is not null)
            {
                status = existing.PayloadHash == request.PayloadHash && existing.AccountId == request.AccountId ? AssetCommitStatus.AlreadyCommitted : AssetCommitStatus.Conflict;
                return false;
            }

            return await this.TryChangeJewelsAsync(request, cancellationToken).ConfigureAwait(false) && await this.TryDeliverAsync(request, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// It's stored at once, without the other changes of this context. Two requests with the same code wait for each other, so that only one gets it.
    /// Unconfirmed: a context which may not save gives nothing.
    /// </remarks>
    public async ValueTask<(Guid AccountId, string? CharacterName, string? PreviousUserId)?> TryLinkAccountAsync(string provider, string codeHash, DateTime nowUtc, string externalUserId, string? externalUserName, CancellationToken cancellationToken = default)
    {
        (Guid AccountId, string? CharacterName, string? PreviousUserId)? result = null;
        if (this.SavesBlocked)
        {
            return null;
        }

        await using var transaction = await this.Context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var links = this.Context.Set<Stored.AccountExternalLink>();
        var link = await links.FromSql($"""SELECT * FROM data."AccountExternalLink" WHERE "Provider" = {provider} AND "CodeHash" = {codeHash} FOR UPDATE""")
            .AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false) is [var first, ..] ? first : null;
        if (link?.CodeExpiresAt is { } expiresAt && expiresAt >= nowUtc)
        {
            try
            {
                await links.Where(x => x.Provider == provider && x.ExternalUserId == externalUserId && x.AccountId != link.AccountId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
                await links.Where(x => x.Id == link.Id).ExecuteUpdateAsync(
                    x => x.SetProperty(y => y.ExternalUserId, externalUserId).SetProperty(y => y.ExternalUserName, externalUserName).SetProperty(y => y.LinkedAt, nowUtc)
                        .SetProperty(y => y.CodeHash, (string?)null).SetProperty(y => y.CodeExpiresAt, (DateTime?)null),
                    cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (SaveErrors.IsRejected(ex))
            {
                throw new PersistenceConflictException("The account couldn't be linked.", ex);
            }

            result = (link.AccountId, link.CharacterName, link.ExternalUserId == externalUserId ? null : link.ExternalUserId);
        }

        return result;
    }

    /// <summary>Builds the parameterized upsert SQL for <c>hnmo.player_feature_state</c>, incrementing <c>version</c> on conflict.</summary>
    /// <param name="state">The feature state payload to insert or update.</param>
    /// <returns>A parameterized <see cref="FormattableString"/> suitable for <c>ExecuteSqlAsync</c>.</returns>
    internal static FormattableString BuildFeatureStateUpsertSql(FeatureStateWrite state)
        => $"""
            INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc, expires_at_utc)
            VALUES ({state.Feature}, {state.ScopeId}, {state.PayloadJson}::jsonb, {state.UpdatedAtUtc.ToUniversalTime()}, {state.ExpiresAtUtc?.ToUniversalTime()})
            ON CONFLICT (feature, scope_id) DO UPDATE SET payload_json = EXCLUDED.payload_json, updated_at_utc = EXCLUDED.updated_at_utc, expires_at_utc = EXCLUDED.expires_at_utc, version = hnmo.player_feature_state.version + 1
            """;

    /// <inheritdoc />
    protected override void ValidateBeforeSave()
    {
        this.Context.ChangeTracker.DetectChanges();
        foreach (var entry in this.Context.ChangeTracker.Entries<Stored.Item>())
        {
            if (entry.State is EntityState.Added or EntityState.Modified
                && (entry.Entity.ItemStorageId is null || entry.Entity.ItemStorageId == Guid.Empty))
            {
                throw new InvalidOperationException(
                    $"Refusing to save item {entry.Entity.Id} (slot {entry.Entity.ItemSlot}) without an attached ItemStorage. Attach temporary-storage items using AttachTemporaryItemsForSave before saving.");
            }
        }
    }

    private static IQueryable<AssetOperationSummary> SelectSummaries(IQueryable<Stored.AssetOperation> operations)
        => operations.Select(x => new AssetOperationSummary(x.Id, x.Kind, x.Source, x.Detail, x.PendingKey, x.PendingCount, x.CreatedAt));

    private static IQueryable<CharacterRankingRow> SelectRows(IQueryable<Stored.Character> characters)
        => characters.Select(x => new CharacterRankingRow
        {
            Name = x.Name,
            Resets = x.RawAttributes.Where(y => y.DefinitionId == ResetsId).Select(y => y.Value).FirstOrDefault(),
            MasterLevel = x.RawAttributes.Where(y => y.DefinitionId == MasterLevelId).Select(y => y.Value).FirstOrDefault(),
            Level = x.RawAttributes.Where(y => y.DefinitionId == LevelId).Select(y => y.Value).FirstOrDefault(),
            MasterExperience = x.MasterExperience,
            Experience = x.Experience,
        });

    private List<T> WithoutDeleted<T>(IEnumerable<T> items)
        where T : class
        => [.. items.Where(x => this.Context.Entry(x).State is not EntityState.Deleted)];

    private async ValueTask<TResult> UseAccountsAsync<TResult>(Func<AccountRepository, ValueTask<TResult>> action)
    {
        using var usage = this.RepositoryProvider.ContextStack.UseContext(this);
        return await action((AccountRepository)this.RepositoryProvider.GetRepository(typeof(Stored.Account))!).ConfigureAwait(false);
    }

    private async Task<bool> TryChangeJewelsAsync(AssetOperationRequest request, CancellationToken cancellationToken)
    {
        foreach (var delta in request.JewelDeltas)
        {
            var balance = await this.Context.Set<Stored.JewelBankBalance>().AsNoTracking().Where(x => x.AccountId == request.AccountId && x.JewelKey == delta.JewelKey)
                .Select(x => new { x.Id, x.Count }).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            var sum = (long)(balance?.Count ?? 0) + delta.Delta;
            if (sum < 0 || sum > delta.Capacity)
            {
                return false;
            }

            var id = balance?.Id ?? GuidV7.NewGuid();
            await this.Context.Database.ExecuteSqlAsync(
                $"""
                 INSERT INTO data."JewelBankBalance" ("Id", "AccountId", "JewelKey", "Count") VALUES ({id}, {request.AccountId}, {delta.JewelKey}, {(int)sum})
                 ON CONFLICT ("Id") DO UPDATE SET "Count" = EXCLUDED."Count"
                 """,
                cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    private async Task<bool> TryDeliverAsync(AssetOperationRequest request, CancellationToken cancellationToken)
        => request.DeliveredCount <= 0 || await this.Context.Set<Stored.AssetOperation>()
            .Where(x => x.Id == request.DeliveredOperationId && x.AccountId == request.AccountId && x.PendingCount >= request.DeliveredCount)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.PendingCount, y => y.PendingCount - request.DeliveredCount), cancellationToken).ConfigureAwait(false) == 1;

    /// <summary>Stores the operation, and the state of a feature, incrementing the state's version on conflict.</summary>
    private async Task AddReceiptAsync(AssetOperationRequest request, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var pendingCount = Math.Max(0, request.PendingCount);
        await this.Context.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO data."AssetOperation" ("Id", "AccountId", "Kind", "PayloadHash", "Source", "Detail", "PendingKey", "PendingCount", "CreatedAt")
             VALUES ({request.OperationId}, {request.AccountId}, {request.Kind}, {request.PayloadHash}, {request.Source}, {request.Detail}, {request.PendingKey}, {pendingCount}, {now})
             """,
            cancellationToken).ConfigureAwait(false);
        if (request.FeatureState is { } state)
        {
            await this.Context.Database.ExecuteSqlAsync(BuildFeatureStateUpsertSql(state), cancellationToken).ConfigureAwait(false);
        }
    }
}
