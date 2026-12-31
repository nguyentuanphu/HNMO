// <copyright file="IPlayerContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;

/// <summary>A context for the account of a player.</summary>
/// <remarks>
/// Unconfirmed: the parameters and results, because the spec has only the names. The other members of the catalog are missing,
/// because the spec doesn't say what they do.
/// </remarks>
public interface IPlayerContext : IContext
{
    /// <summary>Determines whether a letter can be saved.</summary>
    /// <param name="letter">The letter.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c>, if it can be saved.</returns>
    ValueTask<bool> CanSaveLetterAsync(LetterHeader letter, CancellationToken cancellationToken = default);

    /// <summary>Counts the letters of a character.</summary>
    /// <param name="receiverName">The exact name of the character.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of letters; 0 if the storage can't count them.</returns>
    ValueTask<int> GetLetterCountAsync(string receiverName, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

    /// <summary>Gets the content of a letter.</summary>
    /// <param name="headerId">The identifier of the header.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The content, if there is one.</returns>
    ValueTask<LetterBody?> GetLetterBodyByHeaderIdAsync(Guid headerId, CancellationToken cancellationToken = default);

    /// <summary>Determines whether another account has a login name, in upper or lower case.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="excludeId">The identifier of the account which may have it.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c>, if the name is taken.</returns>
    ValueTask<bool> AccountLoginNameExistsAsync(string loginName, Guid? excludeId = null, CancellationToken cancellationToken = default);

    /// <summary>Determines whether another character has a name, in upper or lower case.</summary>
    /// <param name="characterName">The name.</param>
    /// <param name="excludeId">The identifier of the character which may have it.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c>, if the name is taken.</returns>
    ValueTask<bool> CharacterNameExistsAsync(string characterName, Guid? excludeId = null, CancellationToken cancellationToken = default);

    /// <summary>Determines whether a person has an account, in upper or lower case. Templates and bots don't count.</summary>
    /// <param name="loginName">The login name. Spaces around it are ignored.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c>, if there is one.</returns>
    ValueTask<bool> AccountExistsIgnoreCaseAsync(string loginName, CancellationToken cancellationToken = default);

    /// <summary>Checks the login of a player.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="password">The password.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The state of the account, if the login is right.</returns>
    ValueTask<AccountState?> AuthenticateAsync(string loginName, string password, CancellationToken cancellationToken = default);

    /// <summary>Gets the account of a player who logs in.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="password">The password.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The account, if the login is right.</returns>
    ValueTask<Account?> GetAccountByLoginNameAsync(string loginName, string password, CancellationToken cancellationToken = default);

    /// <summary>Gets an account. The exact name comes before one in other letters.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The account, if there is one.</returns>
    ValueTask<Account?> GetAccountByLoginNameAsync(string loginName, CancellationToken cancellationToken = default);

    /// <summary>Gets a part of all accounts, ordered by their login names.</summary>
    /// <param name="skip">How many accounts come before.</param>
    /// <param name="count">The highest number of accounts.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The accounts.</returns>
    ValueTask<IReadOnlyList<Account>> GetAccountsOrderedByLoginNameAsync(int skip, int count, CancellationToken cancellationToken = default);

    /// <summary>Gets the identifier of an account. The exact name comes before one in other letters.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The identifier, if there is such an account.</returns>
    ValueTask<Guid?> GetAccountIdByLoginNameAsync(string loginName, CancellationToken cancellationToken = default);

    /// <summary>Gets the account of a character.</summary>
    /// <param name="characterName">The name of the character, in upper or lower case.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The account, if there is such a character.</returns>
    ValueTask<Account?> GetAccountByCharacterNameAsync(string characterName, CancellationToken cancellationToken = default);

    /// <summary>Gets the best characters.</summary>
    /// <param name="count">The highest number of characters.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The characters, the best first.</returns>
    ValueTask<IReadOnlyList<CharacterSummary>> GetCharacterRankingAsync(int count, CancellationToken cancellationToken = default);

    /// <summary>Gets a character.</summary>
    /// <param name="characterName">The exact name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The character, if there is one which isn't a bot.</returns>
    ValueTask<CharacterSummary?> GetCharacterSummaryAsync(string characterName, CancellationToken cancellationToken = default);

    /// <summary>Gets the best characters in events.</summary>
    /// <param name="miniGameIds">The identifiers of the events.</param>
    /// <param name="since">The time of the first event which counts, if there is one.</param>
    /// <param name="count">The highest number of characters.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The characters, the best first.</returns>
    ValueTask<IReadOnlyList<MiniGameRankingSummary>> GetMiniGameLeaderboardAsync(IReadOnlyCollection<Guid> miniGameIds, DateTime? since, int count, CancellationToken cancellationToken = default);

    /// <summary>Gets the items of an account which wait in the shop, the oldest first.</summary>
    /// <param name="accountId">The identifier of the account.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The items.</returns>
    ValueTask<IReadOnlyList<CashShopStorageItem>> GetCashShopStorageItemsAsync(Guid accountId, CancellationToken cancellationToken = default);

    /// <summary>Gets the coins which an account hasn't got yet, the oldest first.</summary>
    /// <param name="accountId">The identifier of the account.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The coins.</returns>
    ValueTask<IReadOnlyList<CashShopCoinGrant>> GetPendingCashShopCoinGrantsAsync(Guid accountId, CancellationToken cancellationToken = default);

    /// <summary>Gets a part of the coins which an account got, the newest first.</summary>
    /// <param name="accountId">The identifier of the account.</param>
    /// <param name="offset">The number of entries before the part.</param>
    /// <param name="maximumCount">The number of entries, from 1 to 101.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The coins.</returns>
    ValueTask<IReadOnlyList<CashShopCoinGrant>> GetCashShopCoinHistoryAsync(Guid accountId, int offset, int maximumCount, CancellationToken cancellationToken = default);

    /// <summary>Checks whether a pending or historical coin grant with the exact <paramref name="reference"/> exists for <paramref name="accountId"/> using an indexed lookup.</summary>
    /// <param name="accountId">The identifier of the account.</param>
    /// <param name="reference">The unique grant reference.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> if a matching pending or historical grant exists; otherwise <c>false</c>.</returns>
    ValueTask<bool> HasCashShopCoinGrantAsync(Guid accountId, string reference, CancellationToken cancellationToken = default);

    /// <summary>Gets the jewels of an account.</summary>
    /// <param name="accountId">The identifier of the account.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The numbers above zero by the kinds of the jewels, in upper or lower case.</returns>
    ValueTask<IReadOnlyDictionary<string, int>> GetJewelBankBalancesAsync(Guid accountId, CancellationToken cancellationToken = default);

    /// <summary>Gets the last operations of an account, the newest first.</summary>
    /// <param name="accountId">The identifier of the account.</param>
    /// <param name="maximumCount">The highest number of operations.</param>
    /// <param name="kinds">The kinds in upper or lower case, or <c>null</c> for all.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The operations.</returns>
    ValueTask<IReadOnlyList<AssetOperationSummary>> GetRecentAssetOperationsAsync(Guid accountId, int maximumCount, IReadOnlyCollection<string>? kinds = null, CancellationToken cancellationToken = default);

    /// <summary>Saves the changes together with an operation, which is done once.</summary>
    /// <param name="request">The operation.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result.</returns>
    ValueTask<AssetCommitStatus> SaveChangesWithAssetOperationAsync(AssetOperationRequest request, CancellationToken cancellationToken = default);

    /// <summary>Gets an operation.</summary>
    /// <param name="operationId">The identifier of the operation.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The operation, if it was stored.</returns>
    ValueTask<AssetOperationSummary?> GetAssetOperationAsync(Guid operationId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks the open changes as saved. It's needed when the answer to a save was lost, and another context has found the operation.
    /// </summary>
    void AcceptChangesOfCommittedOperation();

    /// <summary>Links an account with a user of another service, by a code which works once.</summary>
    /// <param name="provider">The other service.</param>
    /// <param name="codeHash">The hash of the code.</param>
    /// <param name="nowUtc">The current time.</param>
    /// <param name="externalUserId">The identifier of the user.</param>
    /// <param name="externalUserName">The name of the user.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The account, its character and the user who was linked before, if it was another one. <c>null</c>, if the code isn't valid.</returns>
    ValueTask<(Guid AccountId, string? CharacterName, string? PreviousUserId)?> TryLinkAccountAsync(string provider, string codeHash, DateTime nowUtc, string externalUserId, string? externalUserName, CancellationToken cancellationToken = default);
}
