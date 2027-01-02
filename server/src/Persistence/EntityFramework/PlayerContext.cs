// <copyright file="PlayerContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Data;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

/// <summary>
/// Persistence context which is used by in-game players.
/// </summary>
internal class PlayerContext : CachingEntityFrameworkContext, IPlayerContext, ISettledAssetOperationReader
{
    private readonly ILogger _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="PlayerContext" /> class.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <param name="repositoryProvider">The repository provider.</param>
    /// <param name="logger">The logger.</param>
    public PlayerContext(DbContext context, IContextAwareRepositoryProvider repositoryProvider, ILogger<PlayerContext> logger)
        : base(context, repositoryProvider, null, logger)
    {
        this._logger = logger;
    }

    /// <inheritdoc/>
    public async ValueTask<DataModel.Entities.LetterBody?> GetLetterBodyByHeaderIdAsync(Guid headerId, CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using var context = this.RepositoryProvider.ContextStack.UseContext(this);
        if (this.RepositoryProvider.GetRepository<LetterBody, LetterBodyRepository>() is { } repository)
        {
            return await repository.GetBodyByHeaderIdAsync(headerId, cancellationToken).ConfigureAwait(false);
        }

        return null;
    }

    /// <inheritdoc/>
    public async ValueTask<bool> CanSaveLetterAsync(Interfaces.LetterHeader letterHeader, CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        if (letterHeader is not Model.LetterHeader persistentHeader)
        {
            return false;
        }

        var receiverId = await this.Context.Set<Character>()
            .Where(c => c.Name == letterHeader.ReceiverName)
            .Select(c => (Guid?)c.Id)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (receiverId is not { } id)
        {
            return false;
        }

        // Just the foreign key is required to save the letter, so we don't load and track the whole receiver.
        persistentHeader.ReceiverId = id;
        return true;
    }

    /// <inheritdoc />
    public async ValueTask<int> GetLetterCountAsync(string receiverName, CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        return await this.Context.Set<LetterHeader>()
            .CountAsync(letter => letter.Receiver!.Name == receiverName, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<bool> TryCountLordsMixAsync(Guid siegeDataId, int limit, bool isLimitPerDay, DateTime day, CancellationToken cancellationToken = default)
    {
        if (limit <= 0)
        {
            return false;
        }

        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);

        // One conditional statement: the database checks the limit again after waiting for a concurrent update.
        var counted = await this.Context.Set<CastleSiegeData>()
            .Where(data => data.Id == siegeDataId
                           && (data.LordsMixCount < limit || (isLimitPerDay && (data.LordsMixCountDate == null || data.LordsMixCountDate != day))))
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(data => data.LordsMixCount, data => isLimitPerDay && (data.LordsMixCountDate == null || data.LordsMixCountDate != day) ? 1 : data.LordsMixCount + 1)
                    .SetProperty(data => data.LordsMixCountDate, day),
                cancellationToken)
            .ConfigureAwait(false);
        return counted == 1;
    }

    /// <inheritdoc />
    public async ValueTask ReleaseLordsMixAsync(Guid siegeDataId, DateTime day, CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        await this.Context.Set<CastleSiegeData>()
            .Where(data => data.Id == siegeDataId && data.LordsMixCount > 0 && data.LordsMixCountDate == day)
            .ExecuteUpdateAsync(setters => setters.SetProperty(data => data.LordsMixCount, data => data.LordsMixCount - 1), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask ResetLordsMixAsync(Guid siegeDataId, DateTime siegeEndUtc, CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        await this.Context.Set<CastleSiegeData>()
            .Where(data => data.Id == siegeDataId
                           && data.LordsMixCount > 0
                           && (data.LordsMixCountDate == null || data.LordsMixCountDate < siegeEndUtc))
            .ExecuteUpdateAsync(setters => setters.SetProperty(data => data.LordsMixCount, 0), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<(Guid AccountId, string? CharacterName, string? PreviousUserId)?> TryLinkAccountAsync(
        string provider,
        string codeHash,
        DateTime nowUtc,
        string externalUserId,
        string externalUserName,
        CancellationToken cancellationToken)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await this.Context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var links = this.Context.Set<AccountExternalLink>();
        var pending = await links.AsNoTracking()
            .FirstOrDefaultAsync(link => link.Provider == provider && link.CodeHash == codeHash && link.CodeExpiresAt >= nowUtc, cancellationToken)
            .ConfigureAwait(false);
        if (pending is null)
        {
            return null;
        }

        // Deletion and consumption commit together. A losing redeemer rolls back the deletion, too.
        await links.Where(link => link.Provider == provider && link.ExternalUserId == externalUserId && link.AccountId != pending.AccountId)
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        var consumed = await links.Where(link => link.Id == pending.Id && link.CodeHash == codeHash && link.CodeExpiresAt >= nowUtc)
            .ExecuteUpdateAsync(
                setters => setters
                .SetProperty(link => link.ExternalUserId, externalUserId)
                .SetProperty(link => link.ExternalUserName, externalUserName)
                .SetProperty(link => link.LinkedAt, nowUtc)
                .SetProperty(link => link.CodeHash, (string?)null)
                .SetProperty(link => link.CodeExpiresAt, (DateTime?)null),
                cancellationToken)
            .ConfigureAwait(false);
        if (consumed != 1)
        {
            return null;
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return (pending.AccountId, pending.CharacterName, pending.ExternalUserId == externalUserId ? null : pending.ExternalUserId);
    }

    /// <inheritdoc />
    public async ValueTask<DataModel.Entities.AccountState?> AuthenticateAsync(string loginName, string password, CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            if (this.RepositoryProvider.GetRepository<Account, AccountRepository>() is { } accountRepository)
            {
                return await accountRepository.AuthenticateAsync(loginName, password, cancellationToken).ConfigureAwait(false);
            }
        }

        return null;
    }

    /// <inheritdoc />
    public async ValueTask<DataModel.Entities.Account?> GetAccountByLoginNameAsync(string loginName, string password, CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            if (this.RepositoryProvider.GetRepository<Account, AccountRepository>() is { } accountRepository)
            {
                return await accountRepository.GetAccountByLoginNameAsync(loginName, password, cancellationToken).ConfigureAwait(false);
            }
        }

        return null;
    }

    /// <inheritdoc />
    public async ValueTask<DataModel.Entities.Account?> GetAccountByLoginNameAsync(string loginName, CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            if (this.RepositoryProvider.GetRepository<Account, AccountRepository>() is { } accountRepository)
            {
                return await accountRepository.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false);
            }
        }

        return null;
    }

    /// <inheritdoc />
    public async ValueTask<bool> AccountExistsIgnoreCaseAsync(string loginName, CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        var normalized = loginName.Trim().ToLowerInvariant();
        return await this.Context.Set<Account>()
            .AsNoTracking()
            .AnyAsync(a => !a.IsTemplate && !a.IsBot && a.LoginName.ToLower() == normalized, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<bool> SetAccountLanguageAsync(string loginName, string languageIsoCode, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(loginName) || string.IsNullOrWhiteSpace(languageIsoCode))
        {
            return false;
        }

        var trimmed = loginName.Trim();
        var normalized = trimmed.ToLowerInvariant();
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        var candidates = await this.Context.Set<Account>()
            .AsNoTracking()
            .Where(a => !a.IsTemplate && !a.IsBot && a.LoginName.ToLower() == normalized)
            .OrderBy(a => a.Id)
            .Select(a => new { a.Id, a.LoginName })
            .Take(2)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (candidates.Count == 0)
        {
            return false;
        }

        Guid targetId;
        if (candidates.Count == 1)
        {
            targetId = candidates[0].Id;
        }
        else if (candidates.FirstOrDefault(c => c.LoginName == trimmed) is { } exact)
        {
            targetId = exact.Id;
        }
        else
        {
            return false;
        }

        var updated = await this.Context.Set<Account>()
            .Where(a => a.Id == targetId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(a => a.LanguageIsoCode, languageIsoCode), cancellationToken)
            .ConfigureAwait(false);
        return updated > 0;
    }

    /// <inheritdoc />
    public async ValueTask<IEnumerable<DataModel.Entities.Account>> GetAccountsOrderedByLoginNameAsync(int skip, int count, CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            return await this.Context.Set<Account>().AsNoTracking().OrderBy(a => a.LoginName).Skip(skip).Take(count).ToListAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlySet<string>> ReadEligibleAccountKeysAsync(IEnumerable<string> loginNames, CancellationToken cancellationToken = default)
    {
        var keys = loginNames.Distinct(StringComparer.OrdinalIgnoreCase).Take(100).ToArray();
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        var eligible = await this.Context.Set<Account>().AsNoTracking()
            .Where(account => keys.Contains(account.LoginName) && !account.IsBot && !account.IsTemplate
                && account.State != DataModel.Entities.AccountState.Banned && account.State != DataModel.Entities.AccountState.TemporarilyBanned)
            .Select(account => account.LoginName)
            .ToArrayAsync(cancellationToken).ConfigureAwait(false);
        return eligible.ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlySet<string>> ReadBotAccountKeysAsync(CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        var botLogins = await this.Context.Set<Account>().AsNoTracking()
            .Where(account => account.IsBot && !string.IsNullOrEmpty(account.LoginName))
            .Select(account => account.LoginName)
            .ToArrayAsync(cancellationToken).ConfigureAwait(false);
        var botCharacters = await this.Context.Set<Account>().AsNoTracking()
            .Where(account => account.IsBot)
            .SelectMany(account => account.RawCharacters)
            .Where(character => !string.IsNullOrEmpty(character.Name))
            .Select(character => character.Name)
            .ToArrayAsync(cancellationToken).ConfigureAwait(false);
        var result = new HashSet<string>(botLogins, StringComparer.OrdinalIgnoreCase);
        result.UnionWith(botCharacters);
        return result;
    }

    /// <inheritdoc />
    public async ValueTask<IEnumerable<DataModel.Entities.Account>> SearchAccountsAsync(string searchTerm, int skip, int count, CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            // Invariant: this one runs in .NET, so it must not depend on the server's locale - in a
            // Turkish one, "I".ToLower() is a dotless "ı" and the term would match nothing. The
            // ToLower() calls inside the query below are a different matter: they are translated to
            // the database's own lower(), which is why they cannot take a culture.
            var term = searchTerm.ToLowerInvariant();
            return await this.Context.Set<Account>().AsNoTracking()
                .Where(a => a.LoginName.ToLower().Contains(term)
                            || a.RawCharacters.Any(c => c.Name.ToLower().Contains(term)))
                .OrderBy(a => a.LoginName)
                .Skip(skip)
                .Take(count)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<(IReadOnlyList<DataModel.Entities.Account> Accounts, int Total)> SearchAccountPageAsync(string text, DataModel.Entities.AccountState? state, int offset, int limit, CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using var scope = this.RepositoryProvider.ContextStack.UseContext(this);
        var term = text.ToLowerInvariant();
        var query = this.Context.Set<Account>().AsNoTracking()
            .Where(a => (state == null || a.State == state)
                && (a.LoginName.ToLower().Contains(term) || a.EMail.ToLower().Contains(term)
                    || a.RawCharacters.Any(c => c.Name.ToLower().Contains(term))));
        var total = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        var accounts = await query.OrderBy(a => a.LoginName).ThenBy(a => a.Id).Skip(offset).Take(limit).ToListAsync(cancellationToken).ConfigureAwait(false);
        return (accounts, total);
    }

    /// <inheritdoc />
    public async ValueTask<AccountStatistics> GetAccountStatisticsAsync(DateTime registeredSince, CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            var accounts = this.Context.Set<Account>().AsNoTracking().Where(a => !a.IsTemplate && !a.IsBot);
            var accountCount = await accounts.CountAsync(cancellationToken).ConfigureAwait(false);
            var newAccountCount = await accounts.CountAsync(a => a.RegistrationDate >= registeredSince, cancellationToken).ConfigureAwait(false);
            var bannedAccountCount = await accounts
                .CountAsync(a => a.State == DataModel.Entities.AccountState.Banned || a.State == DataModel.Entities.AccountState.TemporarilyBanned, cancellationToken)
                .ConfigureAwait(false);
            var characterCount = await accounts.SelectMany(a => a.RawCharacters).CountAsync(cancellationToken).ConfigureAwait(false);
            return new AccountStatistics(accountCount, newAccountCount, bannedAccountCount, characterCount);
        }
    }

    /// <inheritdoc />
    public async ValueTask<bool> HasRealCharactersAsync(CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            return await this.Context.Set<Account>()
                .AsNoTracking()
                .Where(a => !a.IsTemplate && !a.IsBot)
                .SelectMany(a => a.RawCharacters)
                .AnyAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<MiniGameRankingSummary>> GetMiniGameLeaderboardAsync(IReadOnlyCollection<Guid> miniGameIds, DateTime? since, int count, CancellationToken cancellationToken = default)
    {
        if (miniGameIds.Count == 0 || count <= 0)
        {
            return [];
        }

        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            return await CreateMiniGameLeaderboardQuery(this.Context, miniGameIds, since, count)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<DataModel.Entities.Account?> GetAccountByCharacterNameAsync(string characterName, CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            if (this.RepositoryProvider.GetRepository<Account, AccountRepository>() is { } accountRepository)
            {
                return await accountRepository.GetAccountByCharacterNameAsync(characterName, cancellationToken).ConfigureAwait(false);
            }
        }

        return null;
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<(Guid CharacterId, string Character, string Account, DataModel.Entities.AccountState State)>> ReadRankingOwnersAsync(
        IEnumerable<string> characterNames, CancellationToken cancellationToken = default)
    {
        var names = characterNames.Distinct(StringComparer.OrdinalIgnoreCase).Take(100).ToArray();
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        var owners = await this.Context.Set<Account>().AsNoTracking()
            .Where(account => !account.IsBot && !account.IsTemplate)
            .SelectMany(account => account.RawCharacters.Where(character => names.Contains(character.Name)),
                (account, character) => new { character.Id, character.Name, account.LoginName, account.State })
            .Take(100).ToListAsync(cancellationToken).ConfigureAwait(false);
        return owners.Select(owner => (owner.Id, owner.Name, owner.LoginName, owner.State)).ToArray();
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<(Guid CharacterId, string Character, string Account, DataModel.Entities.AccountState State)>> ReadCharacterRankingOwnersAsync(
        IEnumerable<string> characterNames, bool includeBots, CancellationToken cancellationToken = default)
    {
        if (!includeBots)
        {
            return await this.ReadRankingOwnersAsync(characterNames, cancellationToken).ConfigureAwait(false);
        }

        var names = characterNames.Distinct(StringComparer.OrdinalIgnoreCase).Take(100).ToArray();
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        var owners = await this.Context.Set<Account>().AsNoTracking()
            .Where(account => !account.IsTemplate)
            .SelectMany(account => account.RawCharacters.Where(character => names.Contains(character.Name)),
                (account, character) => new { character.Id, character.Name, account.LoginName, account.State })
            .Take(100).ToListAsync(cancellationToken).ConfigureAwait(false);
        return owners.Select(owner => (owner.Id, owner.Name, owner.LoginName, owner.State)).ToArray();
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<(Guid CharacterId, string Character, string Account, DataModel.Entities.AccountState State)>> ReadCharactersByIdsAsync(
        IEnumerable<Guid> characterIds, CancellationToken cancellationToken = default)
    {
        var ids = characterIds.Where(id => id != Guid.Empty).Distinct().Take(100).ToArray();
        if (ids.Length == 0)
        {
            return [];
        }

        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        var owners = await this.Context.Set<Account>().AsNoTracking()
            .Where(account => !account.IsBot && !account.IsTemplate)
            .SelectMany(account => account.RawCharacters.Where(character => ids.Contains(character.Id)),
                (account, character) => new { character.Id, character.Name, account.LoginName, account.State })
            .Take(100).ToListAsync(cancellationToken).ConfigureAwait(false);
        return owners.Select(owner => (owner.Id, owner.Name, owner.LoginName, owner.State)).ToArray();
    }

    /// <inheritdoc />
    public async ValueTask<Guid?> GetAccountIdByCharacterNameAsync(string characterName, CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            return await this.Context.Set<Account>()
                .Where(account => account.RawCharacters.Any(character => character.Name == characterName))
                .Select(account => (Guid?)account.Id)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<DataModel.Entities.CastleSiegePendingReward>> GetPendingCastleSiegeRewardsAsync(
        Guid characterId,
        CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            return await this.Context.Set<CastleSiegePendingReward>()
                .Where(reward => reward.CharacterId == characterId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<DataModel.Entities.CashShopStorageItem>> GetCashShopStorageItemsAsync(
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            return await this.Context.Set<CashShopStorageItem>()
                .Where(item => item.AccountId == accountId)
                .OrderBy(item => item.AddedAt)
                .ThenBy(item => item.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<DataModel.Entities.CashShopCoinGrant>> GetPendingCashShopCoinGrantsAsync(
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            return await this.Context.Set<CashShopCoinGrant>()
                .Where(grant => grant.AccountId == accountId && grant.AppliedAt == null)
                .OrderBy(grant => grant.CreatedAt)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<DataModel.Entities.CashShopCoinGrant>> GetLatestCashShopCoinGrantsAsync(
        Guid accountId,
        int maximumCount,
        CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            return await this.Context.Set<CashShopCoinGrant>()
                .Where(grant => grant.AccountId == accountId)
                .OrderByDescending(grant => grant.CreatedAt)
                .Take(maximumCount)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<DataModel.Entities.CashShopCoinGrant>> GetCashShopCoinHistoryAsync(Guid accountId, int offset, int maximumCount, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumCount, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maximumCount, 101);
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            return await this.Context.Set<CashShopCoinGrant>()
                .Where(grant => grant.AccountId == accountId)
                .OrderByDescending(grant => grant.CreatedAt)
                .ThenByDescending(grant => grant.Id)
                .Skip(offset)
                .Take(maximumCount)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<DataModel.Entities.CashShopCoinGrant?> GetCashShopCoinGrantByReferenceAsync(
        string reference,
        CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            return await this.Context.Set<CashShopCoinGrant>()
                .FirstOrDefaultAsync(grant => grant.Reference == reference, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyDictionary<string, int>> GetJewelBankBalancesAsync(Guid accountId, CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        return await this.Context.Set<JewelBankBalance>().AsNoTracking()
            .Where(balance => balance.AccountId == accountId && balance.Count > 0)
            .ToDictionaryAsync(balance => balance.JewelKey, balance => balance.Count, StringComparer.OrdinalIgnoreCase, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<DataModel.Entities.AssetOperation?> GetAssetOperationAsync(Guid operationId, CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        return await this.Context.Set<AssetOperation>().AsNoTracking()
            .FirstOrDefaultAsync(operation => operation.Id == operationId, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<DataModel.Entities.AssetOperation?> GetSettledAssetOperationAsync(Guid operationId, CancellationToken cancellationToken = default)
    {
        using (await this.LockAsync(cancellationToken).ConfigureAwait(false))
        {
            await using var transaction = await this.Context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await SettledAssetOperationProbe.WaitForOpenWriterAsync(
                this.Context.Database.GetDbConnection(),
                transaction.GetDbTransaction(),
                operationId,
                cancellationToken).ConfigureAwait(false);
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
        }

        return await this.GetAssetOperationAsync(operationId, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<DataModel.Entities.AssetOperation>> GetPendingAssetOperationsAsync(Guid accountId, CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        return await this.Context.Set<AssetOperation>().AsNoTracking()
            .Where(operation => operation.AccountId == accountId && operation.PendingCount > 0)
            .OrderBy(operation => operation.CreatedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<AssetOperationSummary>> GetRecentAssetOperationsAsync(int maximumCount, IReadOnlyCollection<string>? kinds = null, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumCount, 1);
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        var query = this.Context.Set<AssetOperation>().AsNoTracking();
        if (kinds is { Count: > 0 })
        {
            query = query.Where(operation => kinds.Contains(operation.Kind));
        }

        var rows = await (from operation in query
                          join account in this.Context.Set<Account>().AsNoTracking() on operation.AccountId equals account.Id into accounts
                          from account in accounts.DefaultIfEmpty()
                          orderby operation.CreatedAt descending, operation.Id descending
                          select new
                          {
                              operation.Id,
                              operation.AccountId,
                              LoginName = account != null ? account.LoginName : operation.AccountId.ToString("N"),
                              operation.Kind,
                              operation.Detail,
                              operation.PendingKey,
                              operation.PendingCount,
                              operation.Source,
                              operation.CreatedAt,
                          })
            .Take(maximumCount)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows
            .Select(r => new AssetOperationSummary(r.Id, r.AccountId, r.LoginName, r.Kind, r.Detail, r.PendingKey, r.PendingCount, r.Source, r.CreatedAt))
            .ToList();
    }

    /// <inheritdoc />
    public async ValueTask<AssetCommitStatus> SaveChangesWithAssetOperationAsync(AssetOperationRequest request, CancellationToken cancellationToken = default)
    {
        var status = AssetCommitStatus.Refused;
        var added = new List<object>();
        async ValueTask<bool> WriteFirstAsync(EntityDataContext context, CancellationToken token)
        {
            if (await context.Set<AssetOperation>().AsNoTracking()
                    .FirstOrDefaultAsync(operation => operation.Id == request.OperationId, token).ConfigureAwait(false) is { } earlier)
            {
                status = earlier.PayloadHash == request.PayloadHash && earlier.AccountId == request.AccountId
                    ? AssetCommitStatus.AlreadyCommitted
                    : AssetCommitStatus.Conflict;
                return false;
            }

            foreach (var delta in request.JewelDeltas)
            {
                var key = delta.JewelKey;
                var change = delta.Delta;
                var capacity = delta.Capacity;

                // Relative and conditional: a concurrent writer can't be overwritten, and the row stays locked until
                // the commit.
                var changed = await context.Set<JewelBankBalance>()
                    .Where(balance => balance.AccountId == request.AccountId && balance.JewelKey == key
                                      && balance.Count + change >= 0 && balance.Count + change <= capacity)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(balance => balance.Count, balance => balance.Count + change), token)
                    .ConfigureAwait(false);
                if (changed == 1)
                {
                    continue;
                }

                var exists = await context.Set<JewelBankBalance>().AsNoTracking()
                    .AnyAsync(balance => balance.AccountId == request.AccountId && balance.JewelKey == key, token).ConfigureAwait(false);
                if (exists || change < 0 || change > capacity)
                {
                    status = AssetCommitStatus.Refused;
                    return false;
                }

                // The first deposit of this kind: a concurrent first deposit fails on the unique index, and the caller
                // reads the outcome and tries again.
                var balanceRow = new JewelBankBalance { Id = GuidV7.NewGuid() };
                context.Add(balanceRow);
                balanceRow.AccountId = request.AccountId;
                balanceRow.JewelKey = key;
                balanceRow.Count = change;
                added.Add(balanceRow);
            }

            if (request.DeliveredOperationId is { } deliveredId && request.DeliveredCount > 0)
            {
                var count = request.DeliveredCount;
                var taken = await context.Set<AssetOperation>()
                    .Where(operation => operation.Id == deliveredId && operation.AccountId == request.AccountId && operation.PendingCount >= count)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(operation => operation.PendingCount, operation => operation.PendingCount - count), token)
                    .ConfigureAwait(false);
                if (taken != 1)
                {
                    status = AssetCommitStatus.Refused;
                    return false;
                }
            }

            var receipt = new AssetOperation { Id = request.OperationId };
            context.Add(receipt);
            receipt.AccountId = request.AccountId;
            receipt.Kind = request.Kind;
            receipt.PayloadHash = request.PayloadHash;
            receipt.Source = request.Source;
            receipt.Detail = request.Detail;
            receipt.PendingKey = request.PendingKey;
            receipt.PendingCount = Math.Max(0, request.PendingCount);
            receipt.CreatedAt = DateTime.UtcNow;
            added.Add(receipt);

            if (request.FeatureState is { } featureState)
            {
                await UpsertFeatureStateInTransactionAsync(context, featureState, token).ConfigureAwait(false);
            }

            if (request.TransactionalAction is { } transactionalAction)
            {
                var dbConnection = context.Database.GetDbConnection();
                var dbTransaction = context.Database.CurrentTransaction?.GetDbTransaction();
                if (!await transactionalAction(dbConnection, dbTransaction, token).ConfigureAwait(false))
                {
                    status = AssetCommitStatus.Refused;
                    return false;
                }
            }

            status = AssetCommitStatus.Committed;
            return true;
        }

        if (request.FeatureState is not null && PersistenceContextProvider.ResolveConnectionString() is { } connStr)
        {
            new PostgresHnmoPlayerStateRowBackend(connStr).EnsureSchema();
        }

        return await this.SaveChangesInTransactionAsync(WriteFirstAsync, added, cancellationToken).ConfigureAwait(false)
            ? AssetCommitStatus.Committed
            : status;
    }

    /// <inheritdoc />
    public bool SupportsTransactionalFeatureStateWrites => true;

    /// <inheritdoc />
    public async ValueTask<bool> SaveChangesWithFeatureStatesAsync(
        IReadOnlyList<HnmoFeatureRow> upserts,
        IReadOnlyList<(string Feature, string ScopeId)> deletes,
        CancellationToken cancellationToken = default)
    {
        if (upserts.Count == 0 && deletes.Count == 0)
        {
            return await this.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        if (PersistenceContextProvider.ResolveConnectionString() is { } connStr)
        {
            new PostgresHnmoPlayerStateRowBackend(connStr).EnsureSchema();
        }

        async ValueTask<bool> WriteFeatureStatesAsync(EntityDataContext context, CancellationToken token)
        {
            foreach (var row in upserts)
            {
                await UpsertFeatureStateInTransactionAsync(
                    context,
                    new FeatureStateWrite(row.Feature, row.ScopeId, row.PayloadJson, row.UpdatedAtUtc, ExpiresAtUtc: row.ExpiresAtUtc),
                    token).ConfigureAwait(false);
            }

            foreach (var (feature, scopeId) in deletes)
            {
                await DeleteFeatureStateInTransactionAsync(context, feature, scopeId, token).ConfigureAwait(false);
            }

            return true;
        }

        return await this.SaveChangesInTransactionAsync(WriteFeatureStatesAsync, [], cancellationToken).ConfigureAwait(false);
    }

    private static async ValueTask DeleteFeatureStateInTransactionAsync(EntityDataContext context, string feature, string scopeId, CancellationToken token)
    {
        var conn = context.Database.GetDbConnection();
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        cmd.CommandText = "DELETE FROM hnmo.player_feature_state WHERE feature = @f AND scope_id = @s";
        var pF = cmd.CreateParameter();
        pF.ParameterName = "@f";
        pF.Value = feature;
        cmd.Parameters.Add(pF);
        var pS = cmd.CreateParameter();
        pS.ParameterName = "@s";
        pS.Value = scopeId;
        cmd.Parameters.Add(pS);
        await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
    }

    internal const string UpsertFeatureStateSql = """
        INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc, expires_at_utc, version)
        VALUES (@f, @s, @p::jsonb, @u, @e, 1)
        ON CONFLICT (feature, scope_id) DO UPDATE
        SET payload_json = EXCLUDED.payload_json,
            updated_at_utc = EXCLUDED.updated_at_utc,
            expires_at_utc = EXCLUDED.expires_at_utc,
            version = hnmo.player_feature_state.version + 1
        """;

    private static async ValueTask UpsertFeatureStateInTransactionAsync(EntityDataContext context, FeatureStateWrite fs, CancellationToken token)
    {
        var conn = context.Database.GetDbConnection();
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        cmd.CommandText = UpsertFeatureStateSql;
        var pF = cmd.CreateParameter();
        pF.ParameterName = "@f";
        pF.Value = fs.Feature;
        cmd.Parameters.Add(pF);
        var pS = cmd.CreateParameter();
        pS.ParameterName = "@s";
        pS.Value = fs.ScopeId;
        cmd.Parameters.Add(pS);
        var pP = cmd.CreateParameter();
        pP.ParameterName = "@p";
        pP.Value = fs.PayloadJson;
        cmd.Parameters.Add(pP);
        var pU = cmd.CreateParameter();
        pU.ParameterName = "@u";
        pU.Value = DateTime.SpecifyKind(fs.UpdatedAtUtc, DateTimeKind.Utc);
        cmd.Parameters.Add(pU);
        var pE = cmd.CreateParameter();
        pE.ParameterName = "@e";
        pE.Value = fs.ExpiresAtUtc is { } exp ? DateTime.SpecifyKind(exp, DateTimeKind.Utc) : DBNull.Value;
        cmd.Parameters.Add(pE);
        await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void AcceptChangesOfCommittedOperation() => this.AcceptAllChanges();

    /// <inheritdoc />
    public async ValueTask<Guid?> GetAccountIdByLoginNameAsync(string loginName, CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            var lowered = loginName.ToLowerInvariant();
            var matches = await this.Context.Set<Account>()
                .Where(account => account.LoginName.ToLower() == lowered)
                .Select(account => new { account.Id, account.LoginName })
                .Take(2)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            if (matches.Count > 1)
            {
                this._logger.LogWarning("Refused ambiguous case-insensitive login lookup: multiple accounts matched.");
                return null;
            }

            return matches.Count == 1 ? matches[0].Id : null;
        }
    }

    /// <inheritdoc />
    public async ValueTask<bool> AccountLoginNameExistsAsync(string loginName, Guid? excludeAccountId = null, CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            var lowered = loginName.ToLowerInvariant();
            return await this.Context.Set<Account>()
                .AnyAsync(
                    account => account.LoginName.ToLower() == lowered && (excludeAccountId == null || account.Id != excludeAccountId.Value),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<bool> CharacterNameExistsAsync(string characterName, Guid? excludeCharacterId = null, CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            var lowered = characterName.ToLowerInvariant();
            return await this.Context.Set<Character>()
                .AnyAsync(
                    character => character.Name.ToLower() == lowered && (excludeCharacterId == null || character.Id != excludeCharacterId.Value),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<byte>> GetUsedCharacterSlotsAsync(Guid accountId, Guid? excludeCharacterId = null, CancellationToken cancellationToken = default)
    {
        if (accountId == Guid.Empty)
        {
            return [];
        }

        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            return await this.Context.Set<Character>()
                .AsNoTracking()
                .Where(character =>
                    EF.Property<Guid?>(character, "AccountId") == accountId
                    && (excludeCharacterId == null || character.Id != excludeCharacterId.Value))
                .Select(character => character.CharacterSlot)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<DataModel.Entities.CharacterStatus?> GetCharacterStatusAsync(string characterName, CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            return await this.Context.Set<Character>()
                .Where(character => character.Name == characterName)
                .Select(character => (DataModel.Entities.CharacterStatus?)character.CharacterStatus)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<DateTime?> GetAccountChatBanUntilAsync(
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            return await this.Context.Set<Account>()
                .Where(account => account.Id == accountId)
                .Select(account => account.ChatBanUntil)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<DataModel.Entities.GuildChatBinding>> GetGuildChatBindingsAsync(
        Guid guildId,
        Guid allianceMasterGuildId,
        CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            return await CreateGuildChatBindingsQuery(this.Context, guildId, allianceMasterGuildId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<DataModel.Entities.AccountExternalLink?> GetAccountExternalLinkAsync(
        Guid accountId,
        string provider,
        CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            return await this.Context.Set<AccountExternalLink>()
                .FirstOrDefaultAsync(link => link.AccountId == accountId && link.Provider == provider, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<DataModel.Entities.AccountExternalLink?> GetAccountExternalLinkByUserAsync(
        string provider,
        string externalUserId,
        CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            return await this.Context.Set<AccountExternalLink>()
                .FirstOrDefaultAsync(link => link.Provider == provider && link.ExternalUserId == externalUserId, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<DataModel.Entities.AccountExternalLink?> GetAccountExternalLinkByCodeAsync(
        string provider,
        string codeHash,
        CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            return await this.Context.Set<AccountExternalLink>()
                .FirstOrDefaultAsync(link => link.Provider == provider && link.CodeHash == codeHash, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyDictionary<string, Guid>> GetAccountIdsByCharacterNamesAsync(
        IReadOnlyCollection<string> characterNames,
        CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            var rows = await CreateAccountIdsByCharacterNamesQuery(this.Context.Set<Account>(), characterNames)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            return rows.ToDictionary(row => row.Name, row => row.AccountId);
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlySet<Guid>?> GetExistingItemSerialsAsync(
        IReadOnlyCollection<Guid> serials,
        CancellationToken cancellationToken = default)
    {
        if (serials.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var serialList = serials.ToArray();
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            var found = await this.Context.Set<Item>()
                .AsNoTracking()
                .Where(item => item.Serial != null && serialList.Contains(item.Serial.Value))
                .Select(item => item.Serial!.Value)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            var foundSet = found.ToHashSet();

            // Items moved into the Event Inventory leave data.Item and live in pending event-inventory AssetOperation snapshots.
            var missing = serialList.Where(s => !foundSet.Contains(s)).ToArray();
            if (missing.Length > 0)
            {
                var pendingEventDetails = await this.Context.Set<AssetOperation>()
                    .AsNoTracking()
                    .Where(op => op.Kind == "event-inventory" && op.PendingCount > 0 && op.Detail != null)
                    .Select(op => op.Detail!)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                foreach (var detail in pendingEventDetails)
                {
                    foreach (var serial in missing)
                    {
                        if (detail.Contains(serial.ToString("D"), StringComparison.OrdinalIgnoreCase))
                        {
                            foundSet.Add(serial);
                        }
                    }
                }
            }

            return foundSet;
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<Guid>> GetAccountIdsWithItemSerialsAsync(
        IReadOnlyCollection<Guid> serials,
        CancellationToken cancellationToken = default)
    {
        if (serials.Count == 0)
        {
            return [];
        }

        var serialList = serials.ToArray();
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            var storageIds = await this.Context.Set<Item>()
                .AsNoTracking()
                .Where(item => item.ItemStorageId != null && item.Serial != null && serialList.Contains(item.Serial.Value))
                .Select(item => item.ItemStorageId!.Value)
                .Distinct()
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            if (storageIds.Count == 0)
            {
                return [];
            }

            var vaultAccounts = await this.Context.Set<Account>()
                .AsNoTracking()
                .Where(a => a.VaultId != null && storageIds.Contains(a.VaultId.Value))
                .Select(a => a.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            var charAccounts = await this.Context.Set<Character>()
                .AsNoTracking()
                .Where(c => EF.Property<Guid?>(c, "AccountId") != null
                    && EF.Property<Guid?>(c, "InventoryId") != null
                    && storageIds.Contains(EF.Property<Guid?>(c, "InventoryId")!.Value))
                .Select(c => EF.Property<Guid?>(c, "AccountId")!.Value)
                .Distinct()
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return vaultAccounts.Concat(charAccounts).Distinct().ToArray();
        }
    }

    /// <inheritdoc />
    public async ValueTask<string?> GetAccountLoginNameByIdAsync(
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        if (accountId == Guid.Empty)
        {
            return null;
        }

        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            return await this.Context.Set<Account>()
                .AsNoTracking()
                .Where(a => a.Id == accountId)
                .Select(a => a.LoginName)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<DataModel.Entities.AccountExternalLink>> GetAccountExternalLinksAsync(
        string provider,
        IReadOnlyCollection<Guid> accountIds,
        CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            return await this.Context.Set<AccountExternalLink>()
                .Where(link => link.Provider == provider && accountIds.Contains(link.AccountId))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<DataModel.Entities.AccountExternalLink>> GetAccountExternalLinksAsync(
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            return await this.Context.Set<AccountExternalLink>()
                .Where(link => link.AccountId == accountId)
                .OrderBy(link => link.Provider)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<DataModel.Entities.GensMember?> GetGensMemberAsync(
        Guid characterId,
        CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            return await this.Context.Set<GensMember>()
                .FirstOrDefaultAsync(member => member.CharacterId == characterId, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<CharacterSummary>> GetCharacterRankingAsync(
        Guid levelAttributeId,
        Guid masterLevelAttributeId,
        Guid resetsAttributeId,
        int count,
        CancellationToken cancellationToken = default)
        => this.GetCharacterRankingAsync(levelAttributeId, masterLevelAttributeId, resetsAttributeId, count, includeBots: false, cancellationToken);

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<CharacterSummary>> GetCharacterRankingAsync(
        Guid levelAttributeId,
        Guid masterLevelAttributeId,
        Guid resetsAttributeId,
        int count,
        bool includeBots,
        CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            var entries = await CreateCharacterRankingQuery(this.Context.Set<Account>(), levelAttributeId, masterLevelAttributeId, resetsAttributeId, count, includeBots)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var classNames = await this.GetCharacterClassNamesAsync(cancellationToken).ConfigureAwait(false);
            return entries
                .Select(entry => new CharacterSummary(entry.Name, ClassNameOf(classNames, entry.ClassId), (int)entry.Level, (int)entry.MasterLevel, (int)entry.Resets))
                .ToList();
        }
    }

    /// <inheritdoc />
    public async ValueTask<CharacterSummary?> GetCharacterSummaryAsync(
        string characterName,
        Guid levelAttributeId,
        Guid masterLevelAttributeId,
        Guid resetsAttributeId,
        CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            var characters = this.Context.Set<Account>()
                .Where(account => !account.IsBot)
                .SelectMany(account => account.RawCharacters)
                .Where(character => character.Name == characterName);
            var entry = await CreateCharacterSummaryQuery(characters, levelAttributeId, masterLevelAttributeId, resetsAttributeId)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            if (entry is null)
            {
                return null;
            }

            var classNames = await this.GetCharacterClassNamesAsync(cancellationToken).ConfigureAwait(false);
            return new CharacterSummary(entry.Name, ClassNameOf(classNames, entry.ClassId), (int)entry.Level, (int)entry.MasterLevel, (int)entry.Resets);
        }
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<CharacterSummary>> GetCharacterRankingsByClassAsync(
        IReadOnlyCollection<Guid> characterClassIds,
        Guid levelAttributeId,
        Guid masterLevelAttributeId,
        Guid resetsAttributeId,
        int count,
        CancellationToken cancellationToken = default)
        => this.GetCharacterRankingsByClassAsync(characterClassIds, levelAttributeId, masterLevelAttributeId, resetsAttributeId, count, includeBots: false, cancellationToken);

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<CharacterSummary>> GetCharacterRankingsByClassAsync(
        IReadOnlyCollection<Guid> characterClassIds,
        Guid levelAttributeId,
        Guid masterLevelAttributeId,
        Guid resetsAttributeId,
        int count,
        bool includeBots,
        CancellationToken cancellationToken = default)
    {
        if (characterClassIds.Count == 0 || count <= 0)
        {
            return [];
        }

        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            var entries = await CreateCharacterRankingByClassQuery(this.Context.Set<Account>(), characterClassIds, levelAttributeId, masterLevelAttributeId, resetsAttributeId, count, includeBots)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var classNames = await this.GetCharacterClassNamesAsync(cancellationToken).ConfigureAwait(false);
            return entries
                .Select(entry => new CharacterSummary(entry.Name, ClassNameOf(classNames, entry.ClassId), (int)entry.Level, (int)entry.MasterLevel, (int)entry.Resets))
                .ToList();
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyDictionary<string, CharacterSummary>> GetCharacterSummariesByNamesAsync(
        IReadOnlyCollection<string> characterNames,
        Guid levelAttributeId,
        Guid masterLevelAttributeId,
        Guid resetsAttributeId,
        CancellationToken cancellationToken = default)
    {
        if (characterNames.Count == 0)
        {
            return new Dictionary<string, CharacterSummary>(StringComparer.OrdinalIgnoreCase);
        }

        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            var entries = await CreateCharacterSummariesByNamesQuery(this.Context.Set<Account>(), characterNames, levelAttributeId, masterLevelAttributeId, resetsAttributeId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var classNames = await this.GetCharacterClassNamesAsync(cancellationToken).ConfigureAwait(false);
            var result = new Dictionary<string, CharacterSummary>(entries.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries)
            {
                result.TryAdd(entry.Name, new CharacterSummary(entry.Name, ClassNameOf(classNames, entry.ClassId), (int)entry.Level, (int)entry.MasterLevel, (int)entry.Resets));
            }

            return result;
        }
    }

    /// <summary>
    /// Parameterized relative SQL update for <see cref="TryAdjustAccountCoinsAsync"/>. Uses <c>bigint</c>
    /// arithmetic and enforces <c>0..2147483647</c> to avoid <c>int4</c> wraparound and lost updates.
    /// </summary>
    internal const string AdjustAccountCoinsSql = """
        UPDATE data."Account"
        SET "WCoinC" = ("WCoinC"::bigint + @c)::int,
            "WCoinP" = ("WCoinP"::bigint + @p)::int,
            "GoblinPoints" = ("GoblinPoints"::bigint + @g)::int
        WHERE "Id" = @id
          AND ("WCoinC"::bigint + @c) BETWEEN 0 AND 2147483647
          AND ("WCoinP"::bigint + @p) BETWEEN 0 AND 2147483647
          AND ("GoblinPoints"::bigint + @g) BETWEEN 0 AND 2147483647
        RETURNING "WCoinC", "WCoinP", "GoblinPoints";
        """;

    /// <summary>
    /// Parameterized balance query used by <see cref="TryAdjustAccountCoinsAsync"/> when all deltas are zero.
    /// </summary>
    internal const string SelectAccountCoinsSql = """
        SELECT "WCoinC", "WCoinP", "GoblinPoints"
        FROM data."Account"
        WHERE "Id" = @id
          AND "WCoinC" BETWEEN 0 AND 2147483647
          AND "WCoinP" BETWEEN 0 AND 2147483647
          AND "GoblinPoints" BETWEEN 0 AND 2147483647;
        """;

    /// <inheritdoc />
    public bool HasModifiedAccountCoins(Guid accountId)
    {
        if (accountId == Guid.Empty)
        {
            return false;
        }

        var entry = this.FindTrackedAccountEntry(accountId);
        return entry is not null && HasModifiedAccountCoins(entry);
    }

    /// <inheritdoc />
    public async ValueTask<CoinBalances?> TryAdjustAccountCoinsAsync(
        Guid accountId,
        int deltaC,
        int deltaP,
        int deltaG,
        CancellationToken cancellationToken = default)
    {
        if (accountId == Guid.Empty)
        {
            return null;
        }

        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        if (this.SavesBlocked)
        {
            this._logger.LogWarning("Refused TryAdjustAccountCoinsAsync for account {AccountId}: context saves are blocked.", accountId);
            return null;
        }

        var isNoOp = deltaC == 0 && deltaP == 0 && deltaG == 0;
        if (!isNoOp && this.FindTrackedAccountEntry(accountId) is { } trackedEntry && HasModifiedAccountCoins(trackedEntry))
        {
            this._logger.LogWarning("Refused TryAdjustAccountCoinsAsync for account {AccountId}: tracked entity has uncommitted coin modifications.", accountId);
            return null;
        }

        var connection = this.Context.Database.GetDbConnection();
        var opened = false;
        if (connection.State != ConnectionState.Open)
        {
            await this.Context.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            opened = true;
        }

        try
        {
            await using var cmd = connection.CreateCommand();
            cmd.Transaction = this.Context.Database.CurrentTransaction?.GetDbTransaction();
            cmd.CommandText = isNoOp ? SelectAccountCoinsSql : AdjustAccountCoinsSql;

            var pId = cmd.CreateParameter();
            pId.ParameterName = "@id";
            pId.DbType = DbType.Guid;
            pId.Value = accountId;
            cmd.Parameters.Add(pId);

            if (!isNoOp)
            {
                AddInt32Parameter(cmd, "@c", deltaC);
                AddInt32Parameter(cmd, "@p", deltaP);
                AddInt32Parameter(cmd, "@g", deltaG);
            }

            CoinBalances? updated;
            await using (var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                updated = await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
                    ? new CoinBalances(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2))
                    : null;
            }

            if (updated is { } balances && !isNoOp)
            {
                this.SyncTrackedAccountCoins(accountId, balances);
            }

            return updated;
        }
        finally
        {
            if (opened)
            {
                await this.Context.Database.CloseConnectionAsync().ConfigureAwait(false);
            }
        }
    }

    private static void AddInt32Parameter(IDbCommand command, string name, int value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.DbType = DbType.Int32;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    private static bool HasModifiedAccountCoins(EntityEntry<Account> entry)
        => entry.Property(a => a.WCoinC).IsModified
           || entry.Property(a => a.WCoinP).IsModified
           || entry.Property(a => a.GoblinPoints).IsModified;

    private EntityEntry<Account>? FindTrackedAccountEntry(Guid accountId)
        => this.Context.ChangeTracker.Entries<Account>()
            .FirstOrDefault(e => e.Entity.Id == accountId && e.State is not EntityState.Detached and not EntityState.Added and not EntityState.Deleted);

    internal void SyncTrackedAccountCoins(Guid accountId, CoinBalances balances)
    {
        var entry = this.FindTrackedAccountEntry(accountId);
        if (entry is null)
        {
            return;
        }

        // Keep both current and original values aligned with the committed DB row so a later unrelated
        // SaveChangesAsync() does not overwrite concurrent coin changes back to stale values.
        // Never overwrite a property carrying uncommitted edits (defense-in-depth).
        this.SyncCoinProperty(accountId, entry.Property(a => a.WCoinC), balances.WCoinC);
        this.SyncCoinProperty(accountId, entry.Property(a => a.WCoinP), balances.WCoinP);
        this.SyncCoinProperty(accountId, entry.Property(a => a.GoblinPoints), balances.GoblinPoints);
    }

    private void SyncCoinProperty(Guid accountId, PropertyEntry<Account, int> property, int committedValue)
    {
        Debug.Assert(!property.IsModified, $"Refusing to overwrite modified coin property {property.Metadata.Name}.");
        if (property.IsModified)
        {
            this._logger.LogWarning(
                "Skipped syncing coin property {PropertyName} for account {AccountId}: uncommitted local modification detected.",
                property.Metadata.Name,
                accountId);
            return;
        }

        property.CurrentValue = committedValue;
        property.OriginalValue = committedValue;
        property.IsModified = false;
    }

    /// <inheritdoc />
    public async ValueTask<DataModel.Entities.GensAbuse?> GetGensAbuseAsync(
        Guid killerId,
        Guid victimId,
        CancellationToken cancellationToken = default)
    {
        using var l = await this.LockAsync(cancellationToken).ConfigureAwait(false);
        using (this.RepositoryProvider.ContextStack.UseContext(this))
        {
            return await this.Context.Set<GensAbuse>()
                .FirstOrDefaultAsync(abuse => abuse.KillerId == killerId && abuse.VictimId == victimId, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Creates the query of <see cref="GetGuildChatBindingsAsync"/>.
    /// </summary>
    /// <param name="context">The database context.</param>
    /// <param name="guildId">The persistent identifier of the guild.</param>
    /// <param name="allianceMasterGuildId">The persistent identifier of the master guild of the alliance.</param>
    /// <returns>The query.</returns>
    internal static IQueryable<GuildChatBinding> CreateGuildChatBindingsQuery(DbContext context, Guid guildId, Guid allianceMasterGuildId)
    {
        return context.Set<GuildChatBinding>()
            .Where(binding => (binding.GuildId == guildId && binding.Scope == DataModel.Entities.GuildChatScope.Guild)
                              || (binding.GuildId == allianceMasterGuildId && binding.Scope == DataModel.Entities.GuildChatScope.Alliance));
    }

    /// <summary>
    /// Creates the query of <see cref="GetMiniGameLeaderboardAsync"/>.
    /// </summary>
    /// <param name="context">The database context.</param>
    /// <param name="miniGameIds">The identifiers of the mini game definitions.</param>
    /// <param name="since">The optional point in time (UTC) since which finished games are counted.</param>
    /// <param name="count">The maximum number of characters.</param>
    /// <returns>The query.</returns>
    internal static IQueryable<MiniGameRankingSummary> CreateMiniGameLeaderboardQuery(DbContext context, IReadOnlyCollection<Guid> miniGameIds, DateTime? since, int count)
    {
        var characters = context.Set<Account>()
            .Where(account => !account.IsTemplate && !account.IsBot)
            .SelectMany(account => account.RawCharacters);
        var scores = context.Set<MiniGameRankingEntry>()
            .Where(entry => entry.MiniGameId != null && miniGameIds.Contains(entry.MiniGameId.Value) && (since == null || entry.Timestamp >= since))
            .GroupBy(entry => entry.CharacterId)
            .Select(group => new
            {
                CharacterId = group.Key,
                TotalScore = group.Sum(entry => (long)entry.Score),
                BestScore = group.Max(entry => entry.Score),
                GameCount = group.Count(),
            });

        // EF can't order by the members of the projected record, so the ordering happens before the projection.
        return (from score in scores
                join character in characters on score.CharacterId equals (Guid?)character.Id
                orderby score.TotalScore descending, score.BestScore descending, character.Name
                select new { score, character.Id, character.Name, character.CharacterClassId })
            .Take(count)
            .Select(row => new MiniGameRankingSummary(row.Id, row.Name, row.CharacterClassId, row.score.TotalScore, row.score.BestScore, row.score.GameCount))
            .AsNoTracking();
    }

    /// <summary>
    /// Creates the query of the identifiers of the accounts of characters.
    /// </summary>
    /// <param name="accounts">The accounts.</param>
    /// <param name="characterNames">The names of the characters.</param>
    /// <returns>The query.</returns>
    internal static IQueryable<CharacterAccountRow> CreateAccountIdsByCharacterNamesQuery(IQueryable<Account> accounts, IReadOnlyCollection<string> characterNames)
    {
        return from account in accounts
               from character in account.RawCharacters
               where characterNames.Contains(character.Name)
               select new CharacterAccountRow(character.Name, account.Id);
    }

    /// <summary>
    /// Creates the query of the character ranking.
    /// </summary>
    /// <param name="accounts">The accounts.</param>
    /// <param name="levelAttributeId">The identifier of the attribute definition of the level.</param>
    /// <param name="masterLevelAttributeId">The identifier of the attribute definition of the master level.</param>
    /// <param name="resetsAttributeId">The identifier of the attribute definition of the resets.</param>
    /// <param name="count">The maximum number of entries.</param>
    /// <param name="includeBots">Whether bot accounts are included on the ranking board.</param>
    /// <returns>The query.</returns>
    internal static IQueryable<CharacterRankingRow> CreateCharacterRankingQuery(
        IQueryable<Account> accounts,
        Guid levelAttributeId,
        Guid masterLevelAttributeId,
        Guid resetsAttributeId,
        int count,
        bool includeBots = false)
    {
        // EF can't order by the members of the projected record, so the ordering happens before the projection.
        var characters = accounts
            .Where(account => !account.IsTemplate && (includeBots || !account.IsBot))
            .SelectMany(account => account.RawCharacters)
            .Where(character => character.CharacterStatus == DataModel.Entities.CharacterStatus.Normal)
            .OrderByDescending(character => character.RawAttributes.Where(a => a.DefinitionId == resetsAttributeId).Select(a => (float?)a.Value).FirstOrDefault() ?? 0f)
            .ThenByDescending(character => character.RawAttributes.Where(a => a.DefinitionId == masterLevelAttributeId).Select(a => (float?)a.Value).FirstOrDefault() ?? 0f)
            .ThenByDescending(character => character.RawAttributes.Where(a => a.DefinitionId == levelAttributeId).Select(a => (float?)a.Value).FirstOrDefault() ?? 0f)
            .ThenByDescending(character => character.MasterExperience)
            .ThenByDescending(character => character.Experience)
            .Take(count);

        return CreateCharacterSummaryQuery(characters, levelAttributeId, masterLevelAttributeId, resetsAttributeId);
    }

    /// <summary>
    /// Creates the query of the character ranking filtered to a character class family.
    /// </summary>
    /// <param name="accounts">The accounts.</param>
    /// <param name="characterClassIds">The class identifiers in the class line.</param>
    /// <param name="levelAttributeId">The identifier of the attribute definition of the level.</param>
    /// <param name="masterLevelAttributeId">The identifier of the attribute definition of the master level.</param>
    /// <param name="resetsAttributeId">The identifier of the attribute definition of the resets.</param>
    /// <param name="count">The maximum number of entries.</param>
    /// <param name="includeBots">Whether bot accounts are included on the class ranking board.</param>
    /// <returns>The query.</returns>
    internal static IQueryable<CharacterRankingRow> CreateCharacterRankingByClassQuery(
        IQueryable<Account> accounts,
        IReadOnlyCollection<Guid> characterClassIds,
        Guid levelAttributeId,
        Guid masterLevelAttributeId,
        Guid resetsAttributeId,
        int count,
        bool includeBots = false)
    {
        var characters = accounts
            .Where(account => !account.IsTemplate && (includeBots || !account.IsBot))
            .SelectMany(account => account.RawCharacters)
            .Where(character => character.CharacterStatus == DataModel.Entities.CharacterStatus.Normal
                && character.CharacterClassId != null
                && characterClassIds.Contains(character.CharacterClassId.Value))
            .OrderByDescending(character => character.RawAttributes.Where(a => a.DefinitionId == resetsAttributeId).Select(a => (float?)a.Value).FirstOrDefault() ?? 0f)
            .ThenByDescending(character => character.RawAttributes.Where(a => a.DefinitionId == masterLevelAttributeId).Select(a => (float?)a.Value).FirstOrDefault() ?? 0f)
            .ThenByDescending(character => character.RawAttributes.Where(a => a.DefinitionId == levelAttributeId).Select(a => (float?)a.Value).FirstOrDefault() ?? 0f)
            .ThenByDescending(character => character.MasterExperience)
            .ThenByDescending(character => character.Experience)
            .Take(count);

        return CreateCharacterSummaryQuery(characters, levelAttributeId, masterLevelAttributeId, resetsAttributeId);
    }

    /// <summary>
    /// Creates the query of character summaries by character names.
    /// </summary>
    /// <param name="accounts">The accounts.</param>
    /// <param name="characterNames">The character names.</param>
    /// <param name="levelAttributeId">The identifier of the attribute definition of the level.</param>
    /// <param name="masterLevelAttributeId">The identifier of the attribute definition of the master level.</param>
    /// <param name="resetsAttributeId">The identifier of the attribute definition of the resets.</param>
    /// <returns>The query.</returns>
    internal static IQueryable<CharacterRankingRow> CreateCharacterSummariesByNamesQuery(
        IQueryable<Account> accounts,
        IReadOnlyCollection<string> characterNames,
        Guid levelAttributeId,
        Guid masterLevelAttributeId,
        Guid resetsAttributeId)
    {
        var characters = accounts
            .Where(account => !account.IsBot && !account.IsTemplate)
            .SelectMany(account => account.RawCharacters)
            .Where(character => character.CharacterStatus == DataModel.Entities.CharacterStatus.Normal
                && characterNames.Contains(character.Name));

        return CreateCharacterSummaryQuery(characters, levelAttributeId, masterLevelAttributeId, resetsAttributeId);
    }

    /// <summary>
    /// Creates the query which projects the characters to their summary.
    /// </summary>
    /// <param name="characters">The characters.</param>
    /// <param name="levelAttributeId">The identifier of the attribute definition of the level.</param>
    /// <param name="masterLevelAttributeId">The identifier of the attribute definition of the master level.</param>
    /// <param name="resetsAttributeId">The identifier of the attribute definition of the resets.</param>
    /// <returns>The query.</returns>
    internal static IQueryable<CharacterRankingRow> CreateCharacterSummaryQuery(
        IQueryable<Character> characters,
        Guid levelAttributeId,
        Guid masterLevelAttributeId,
        Guid resetsAttributeId)
    {
        return characters.Select(character => new CharacterRankingRow(
            character.Name,
            character.CharacterClassId,
            character.RawAttributes.Where(a => a.DefinitionId == levelAttributeId).Select(a => (float?)a.Value).FirstOrDefault() ?? 0f,
            character.RawAttributes.Where(a => a.DefinitionId == masterLevelAttributeId).Select(a => (float?)a.Value).FirstOrDefault() ?? 0f,
            character.RawAttributes.Where(a => a.DefinitionId == resetsAttributeId).Select(a => (float?)a.Value).FirstOrDefault() ?? 0f));
    }

    private static string ClassNameOf(IReadOnlyDictionary<Guid, string> classNames, Guid? classId)
        => classId is { } id && classNames.TryGetValue(id, out var name) ? name : string.Empty;

    // The character classes are configuration, not part of this context's model: their names come from the
    // game configuration this context was created with (empty names for an empty configuration).
    private ValueTask<IReadOnlyDictionary<Guid, string>> GetCharacterClassNamesAsync(CancellationToken cancellationToken)
    {
        var classes = (this.Context as AccountContext)?.CurrentGameConfiguration?.RawCharacterClasses;
        IReadOnlyDictionary<Guid, string> names = classes is null
            ? new Dictionary<Guid, string>()
            : classes.GroupBy(characterClass => characterClass.Id).ToDictionary(group => group.Key, group => group.First().Name.ToString() ?? string.Empty);
        return ValueTask.FromResult(names);
    }
}
