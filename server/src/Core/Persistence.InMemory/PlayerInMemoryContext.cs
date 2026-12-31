// <copyright file="PlayerInMemoryContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.InMemory;

using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.DataModel.Statistics;
using HNMO.Interfaces;

/// <summary>The accounts in memory. Its behaviour is the one of section 5.4 of the spec.</summary>
/// <param name="provider">The provider of the repositories.</param>
/// <param name="featureStateWriter">Writes the state of a feature of an operation.</param>
public class PlayerInMemoryContext(InMemoryRepositoryProvider provider, Action<FeatureStateWrite>? featureStateWriter = null) : InMemoryContext(provider), IPlayerContext
{
    private const int MaximumHistoryCount = 101;

    // The identifiers of the attributes are the ones of the statistics in the spec of the game logic.
    private static readonly Guid LevelId = new("560931AD-0901-4342-B7F4-FD2E2FCC0563");
    private static readonly Guid MasterLevelId = new("70CD8C10-391A-4C51-9AA4-A854600E3A9F");
    private static readonly Guid ResetsId = new("89A891A7-F9F9-4AB5-AF36-12056E53A5F7");

    /// <inheritdoc />
    public ValueTask<bool> CanSaveLetterAsync(LetterHeader letter, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

    /// <inheritdoc />
    public async ValueTask<int> GetLetterCountAsync(string receiverName, CancellationToken cancellationToken = default)
        => (await this.GetAsync<LetterHeader>(cancellationToken).ConfigureAwait(false)).Count(x => x.ReceiverName == receiverName);

    /// <inheritdoc />
    public async ValueTask<LetterBody?> GetLetterBodyByHeaderIdAsync(Guid headerId, CancellationToken cancellationToken = default)
        => (await this.GetAsync<LetterBody>(cancellationToken).ConfigureAwait(false)).FirstOrDefault(x => x.Header?.Id == headerId);

    /// <inheritdoc />
    public async ValueTask<bool> AccountLoginNameExistsAsync(string loginName, Guid? excludeId = null, CancellationToken cancellationToken = default)
        => (await this.GetAsync<Account>(cancellationToken).ConfigureAwait(false)).Any(x => IsSameName(x.LoginName, loginName) && x.GetId() != excludeId);

    /// <inheritdoc />
    public async ValueTask<bool> CharacterNameExistsAsync(string characterName, Guid? excludeId = null, CancellationToken cancellationToken = default)
        => (await this.GetAsync<Character>(cancellationToken).ConfigureAwait(false)).Any(x => IsSameName(x.Name, characterName) && x.Id != excludeId);

    /// <inheritdoc />
    public async ValueTask<bool> AccountExistsIgnoreCaseAsync(string loginName, CancellationToken cancellationToken = default)
        => (await this.GetAsync<Account>(cancellationToken).ConfigureAwait(false)).Any(x => IsPerson(x) && IsSameName(x.LoginName, loginName.Trim()));

    /// <inheritdoc />
    public async ValueTask<AccountState?> AuthenticateAsync(string loginName, string password, CancellationToken cancellationToken = default)
        => (await this.GetAccountByLoginNameAsync(loginName, password, cancellationToken).ConfigureAwait(false))?.State;

    /// <inheritdoc />
    /// <remarks>
    /// If several names differ only in upper and lower case, the exact one is needed. An unknown name is answered at once (question OQ-2 of the spec).
    /// Unconfirmed: an account without a password hash is an error.
    /// </remarks>
    public async ValueTask<Account?> GetAccountByLoginNameAsync(string loginName, string password, CancellationToken cancellationToken = default)
    {
        var accounts = await this.FindAccountsAsync(loginName, cancellationToken).ConfigureAwait(false);
        var account = accounts.Find(x => x.LoginName == loginName) ?? (accounts.Count == 1 ? accounts[0] : null);
        return account is not null && BCrypt.Net.BCrypt.Verify(password, account.PasswordHash) ? account : null;
    }

    /// <inheritdoc />
    public async ValueTask<Account?> GetAccountByLoginNameAsync(string loginName, CancellationToken cancellationToken = default)
    {
        var accounts = await this.FindAccountsAsync(loginName, cancellationToken).ConfigureAwait(false);
        return accounts.Find(x => x.LoginName == loginName) ?? accounts.FirstOrDefault();
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<Account>> GetAccountsOrderedByLoginNameAsync(int skip, int count, CancellationToken cancellationToken = default)
        => [.. (await this.GetAsync<Account>(cancellationToken).ConfigureAwait(false)).OrderBy(x => x.LoginName, StringComparer.Ordinal).Skip(skip).Take(count)];

    /// <inheritdoc />
    public async ValueTask<Guid?> GetAccountIdByLoginNameAsync(string loginName, CancellationToken cancellationToken = default)
        => (await this.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false))?.GetId();

    /// <inheritdoc />
    /// <remarks>Unconfirmed: the exact name comes before one in other letters.</remarks>
    public async ValueTask<Account?> GetAccountByCharacterNameAsync(string characterName, CancellationToken cancellationToken = default)
        => (await this.GetAsync<Account>(cancellationToken).ConfigureAwait(false))
            .Where(x => x.Characters.Any(c => IsSameName(c.Name, characterName)))
            .OrderByDescending(x => x.Characters.Any(c => c.Name == characterName))
            .FirstOrDefault();

    /// <inheritdoc />
    /// <remarks>Equal characters keep their order.</remarks>
    public async ValueTask<IReadOnlyList<CharacterSummary>> GetCharacterRankingAsync(int count, CancellationToken cancellationToken = default)
        => (await this.GetCharactersAsync(IsPerson, cancellationToken).ConfigureAwait(false))
            .Where(x => x.CharacterStatus == CharacterStatus.Normal)
            .Select(x => (Character: x, Summary: GetSummary(x)))
            .OrderByDescending(x => x.Summary.Resets)
            .ThenByDescending(x => x.Summary.MasterLevel)
            .ThenByDescending(x => x.Summary.Level)
            .ThenByDescending(x => x.Character.MasterExperience)
            .ThenByDescending(x => x.Character.Experience)
            .Take(count)
            .Select(x => x.Summary)
            .ToList();

    /// <inheritdoc />
    /// <remarks>Other than in the ranking, templates count (question OQ-14 of the spec).</remarks>
    public async ValueTask<CharacterSummary?> GetCharacterSummaryAsync(string characterName, CancellationToken cancellationToken = default)
        => (await this.GetCharactersAsync(x => !x.IsBot, cancellationToken).ConfigureAwait(false)).FirstOrDefault(x => x.Name == characterName) is { } character ? GetSummary(character) : null;

    /// <inheritdoc />
    /// <remarks>Unconfirmed: the names are compared by their characters, and a character without an account is left out.</remarks>
    public async ValueTask<IReadOnlyList<MiniGameRankingSummary>> GetMiniGameLeaderboardAsync(IReadOnlyCollection<Guid> miniGameIds, DateTime? since, int count, CancellationToken cancellationToken = default)
    {
        var characters = (await this.GetCharactersAsync(IsPerson, cancellationToken).ConfigureAwait(false)).ToDictionary(x => x.Id);
        return (await this.GetAsync<MiniGameRankingEntry>(cancellationToken).ConfigureAwait(false))
            .Where(x => x.MiniGame is { } game && miniGameIds.Contains(game.GetId()))
            .Where(x => since is null || x.Timestamp >= since)
            .Where(x => x.Character is { } character && characters.ContainsKey(character.Id))
            .GroupBy(x => x.Character!.Id)
            .Select(x => new MiniGameRankingSummary(characters[x.Key].Name, x.Sum(entry => (long)entry.Score), x.Max(entry => entry.Score), x.Count()))
            .OrderByDescending(x => x.TotalScore)
            .ThenByDescending(x => x.BestScore)
            .ThenBy(x => x.CharacterName, StringComparer.Ordinal)
            .Take(count)
            .ToList();
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<CashShopStorageItem>> GetCashShopStorageItemsAsync(Guid accountId, CancellationToken cancellationToken = default)
        => (await this.GetAsync<CashShopStorageItem>(cancellationToken).ConfigureAwait(false)).Where(x => x.AccountId == accountId).OrderBy(x => x.AddedAt).ThenBy(x => x.Id).ToList();

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<CashShopCoinGrant>> GetPendingCashShopCoinGrantsAsync(Guid accountId, CancellationToken cancellationToken = default)
        => (await this.GetAsync<CashShopCoinGrant>(cancellationToken).ConfigureAwait(false)).Where(x => x.AccountId == accountId && x.AppliedAt is null).OrderBy(x => x.CreatedAt).ToList();

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<CashShopCoinGrant>> GetCashShopCoinHistoryAsync(Guid accountId, int offset, int maximumCount, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumCount, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maximumCount, MaximumHistoryCount);
        return (await this.GetAsync<CashShopCoinGrant>(cancellationToken).ConfigureAwait(false))
            .Where(x => x.AccountId == accountId)
            .OrderByDescending(x => x.CreatedAt)
            .ThenByDescending(x => x.Id)
            .Skip(offset)
            .Take(maximumCount)
            .ToList();
    }

    /// <inheritdoc />
    public async ValueTask<bool> HasCashShopCoinGrantAsync(Guid accountId, string reference, CancellationToken cancellationToken = default)
        => !string.IsNullOrWhiteSpace(reference)
            && (await this.GetAsync<CashShopCoinGrant>(cancellationToken).ConfigureAwait(false))
                .Any(x => x.AccountId == accountId && string.Equals(x.Reference, reference, StringComparison.Ordinal));

    /// <inheritdoc />
    /// <remarks>Unconfirmed: two keys which differ only in upper and lower case are an error here.</remarks>
    public async ValueTask<IReadOnlyDictionary<string, int>> GetJewelBankBalancesAsync(Guid accountId, CancellationToken cancellationToken = default)
        => (await this.GetAsync<JewelBankBalance>(cancellationToken).ConfigureAwait(false)).Where(x => x.AccountId == accountId && x.Count > 0).ToDictionary(x => x.JewelKey, x => x.Count, StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc />
    /// <remarks>Unconfirmed: an empty list of kinds gives no operations.</remarks>
    public async ValueTask<IReadOnlyList<AssetOperationSummary>> GetRecentAssetOperationsAsync(Guid accountId, int maximumCount, IReadOnlyCollection<string>? kinds = null, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumCount, 1);
        return (await this.GetAsync<AssetOperation>(cancellationToken).ConfigureAwait(false))
            .Where(x => x.AccountId == accountId && (kinds is null || kinds.Contains(x.Kind, StringComparer.OrdinalIgnoreCase)))
            .OrderByDescending(x => x.CreatedAt)
            .ThenByDescending(x => x.Id)
            .Take(maximumCount)
            .Select(GetSummary)
            .ToList();
    }

    /// <inheritdoc />
    /// <remarks>
    /// The changes are saved before the jewels are written. The key of what waits isn't checked, and the sum of the jewels can get
    /// below zero because of its size (question OQ-6 of the spec).
    /// Unconfirmed: the result if the context is blocked while it waits; the error for a state which nobody can write, which comes before
    /// anything is saved; that several changes of one jewel are each compared with the number before; and that an operation with the
    /// empty identifier is an error only when the receipt is written, after the jewels.
    /// </remarks>
    public async ValueTask<AssetCommitStatus> SaveChangesWithAssetOperationAsync(AssetOperationRequest request, CancellationToken cancellationToken = default)
    {
        if (this.SavesBlocked)
        {
            return AssetCommitStatus.Refused;
        }

        await this.Provider.AccountLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await this.CommitAsync(request, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this.Provider.AccountLock.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask<AssetOperationSummary?> GetAssetOperationAsync(Guid operationId, CancellationToken cancellationToken = default)
        => await this.GetByIdAsync<AssetOperation>(operationId, cancellationToken).ConfigureAwait(false) is { } operation ? GetSummary(operation) : null;

    /// <inheritdoc />
    /// <remarks>In memory, everything is saved at once.</remarks>
    public void AcceptChangesOfCommittedOperation()
    {
    }

    /// <inheritdoc />
    /// <remarks>Unconfirmed: a context which may not save changes the link in memory anyway, and gives the usual result.</remarks>
    public async ValueTask<(Guid AccountId, string? CharacterName, string? PreviousUserId)?> TryLinkAccountAsync(string provider, string codeHash, DateTime nowUtc, string externalUserId, string? externalUserName, CancellationToken cancellationToken = default)
    {
        await this.Provider.AccountLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var links = (await this.GetAsync<AccountExternalLink>(cancellationToken).ConfigureAwait(false)).Where(x => x.Provider == provider).ToList();
            if (links.Find(x => x.CodeHash == codeHash) is not { CodeExpiresAt: { } expiresAt } link || expiresAt < nowUtc)
            {
                return null;
            }

            foreach (var other in links.Where(x => x.ExternalUserId == externalUserId && x.AccountId != link.AccountId))
            {
                await this.DeleteAsync(other).ConfigureAwait(false);
            }

            var previousUserId = link.ExternalUserId == externalUserId ? null : link.ExternalUserId;
            link.ExternalUserId = externalUserId;
            link.ExternalUserName = externalUserName;
            link.LinkedAt = nowUtc;
            link.CodeHash = null;
            link.CodeExpiresAt = null;
            await this.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return (link.AccountId, link.CharacterName, previousUserId);
        }
        finally
        {
            this.Provider.AccountLock.Release();
        }
    }

    private static bool IsSameName(string first, string second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private static bool IsPerson(Account account) => account is { IsBot: false, IsTemplate: false };

    private static AssetOperationSummary GetSummary(AssetOperation operation)
        => new(operation.Id, operation.Kind, operation.Source, operation.Detail, operation.PendingKey, operation.PendingCount, operation.CreatedAt);

    private static CharacterSummary GetSummary(Character character)
    {
        return new(character.Name, GetValue(ResetsId), GetValue(MasterLevelId), GetValue(LevelId));

        int GetValue(Guid id) => (int)(character.Attributes.FirstOrDefault(x => x.Definition?.Id == id)?.Value ?? 0);
    }

    private async ValueTask<List<Account>> FindAccountsAsync(string loginName, CancellationToken cancellationToken)
        => (await this.GetAsync<Account>(cancellationToken).ConfigureAwait(false)).Where(x => IsSameName(x.LoginName, loginName)).ToList();

    private async ValueTask<IEnumerable<Character>> GetCharactersAsync(Func<Account, bool> condition, CancellationToken cancellationToken)
        => (await this.GetAsync<Account>(cancellationToken).ConfigureAwait(false)).Where(condition).SelectMany(x => x.Characters);

    private async ValueTask<AssetCommitStatus> CommitAsync(AssetOperationRequest request, CancellationToken cancellationToken)
    {
        if (await this.GetByIdAsync<AssetOperation>(request.OperationId, cancellationToken).ConfigureAwait(false) is { } existing)
        {
            return existing.PayloadHash == request.PayloadHash && existing.AccountId == request.AccountId ? AssetCommitStatus.AlreadyCommitted : AssetCommitStatus.Conflict;
        }

        var balances = (await this.GetAsync<JewelBankBalance>(cancellationToken).ConfigureAwait(false)).Where(x => x.AccountId == request.AccountId).ToList();
        foreach (var delta in request.JewelDeltas)
        {
            var sum = unchecked((balances.Find(x => x.JewelKey == delta.JewelKey)?.Count ?? 0) + delta.Delta);
            if (sum < 0 || sum > delta.Capacity)
            {
                return AssetCommitStatus.Refused;
            }
        }

        AssetOperation? delivered = null;
        if (request.DeliveredCount > 0)
        {
            delivered = request.DeliveredOperationId is { } id ? await this.GetByIdAsync<AssetOperation>(id, cancellationToken).ConfigureAwait(false) : null;
            if (delivered is null || delivered.AccountId != request.AccountId || delivered.PendingCount < request.DeliveredCount)
            {
                return AssetCommitStatus.Refused;
            }
        }

        if (request.FeatureState is not null && featureStateWriter is null)
        {
            throw new InvalidOperationException("Nothing can write the state of the feature.");
        }

        if (!await this.SaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            return AssetCommitStatus.Refused;
        }

        foreach (var delta in request.JewelDeltas)
        {
            this.ApplyDelta(balances, request.AccountId, delta);
        }

        if (delivered is not null)
        {
            delivered.PendingCount -= request.DeliveredCount;
        }

        this.AddReceipt(request);
        if (request.FeatureState is { } state)
        {
            featureStateWriter!(state);
        }

        return AssetCommitStatus.Committed;
    }

    private void ApplyDelta(List<JewelBankBalance> balances, Guid accountId, JewelBankDelta delta)
    {
        if (balances.Find(x => x.JewelKey == delta.JewelKey) is not { } balance)
        {
            balance = this.CreateNew<JewelBankBalance>();
            balance.AccountId = accountId;
            balance.JewelKey = delta.JewelKey;
            balances.Add(balance);
        }

        balance.Count = unchecked(balance.Count + delta.Delta);
    }

    private void AddReceipt(AssetOperationRequest request)
    {
        var receipt = (AssetOperation)this.CreateNewWithId(typeof(AssetOperation), request.OperationId);
        receipt.AccountId = request.AccountId;
        receipt.Kind = request.Kind;
        receipt.PayloadHash = request.PayloadHash;
        receipt.Source = request.Source;
        receipt.Detail = request.Detail;
        receipt.PendingKey = request.PendingKey;
        receipt.PendingCount = Math.Max(0, request.PendingCount);
        receipt.CreatedAt = DateTime.UtcNow;
    }
}
