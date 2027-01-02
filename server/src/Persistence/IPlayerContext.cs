// <copyright file="IPlayerContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;

/// <summary>
/// Persistence context which is used by in-game players.
/// </summary>
public interface IPlayerContext : IContext
{
    /// <summary>Gets a value indicating whether feature-state row writes can share this context's database transaction.</summary>
    bool SupportsTransactionalFeatureStateWrites => false;

    /// <summary>Saves pending context changes alongside feature-state row upserts and deletes in one transaction when supported.</summary>
    /// <param name="upserts">Feature rows to upsert.</param>
    /// <param name="deletes">Feature row keys to delete.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> if committed; otherwise <c>false</c>.</returns>
    ValueTask<bool> SaveChangesWithFeatureStatesAsync(
        IReadOnlyList<HnmoFeatureRow> upserts,
        IReadOnlyList<(string Feature, string ScopeId)> deletes,
        CancellationToken cancellationToken = default)
        => this.SaveChangesAsync(cancellationToken);

    /// <summary>
    /// Gets the letter body by the id of its header.
    /// </summary>
    /// <param name="headerId">The id of its header.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// The body of the header.
    /// </returns>
    ValueTask<LetterBody?> GetLetterBodyByHeaderIdAsync(Guid headerId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Determines if the letter can be saved.
    /// </summary>
    /// <param name="letterHeader">The letter header.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    ///   <c>True</c>, if successful; Otherwise, <c>false</c>.
    /// </returns>
    ValueTask<bool> CanSaveLetterAsync(LetterHeader letterHeader, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the number of letters in the mailbox of a character, to refuse a letter to a full mailbox.
    /// </summary>
    /// <param name="receiverName">The name of the character.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of letters; 0 if the context can't tell.</returns>
    ValueTask<int> GetLetterCountAsync(string receiverName, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

    /// <summary>
    /// Determines whether any account already uses <paramref name="loginName"/> (case-insensitively).
    /// </summary>
    /// <param name="loginName">The candidate login name.</param>
    /// <param name="excludeAccountId">An optional account ID to exclude (for renames).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> if another account with that login name already exists; otherwise <c>false</c>.</returns>
    ValueTask<bool> AccountLoginNameExistsAsync(string loginName, Guid? excludeAccountId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

    /// <summary>
    /// Determines whether any character already uses <paramref name="characterName"/> (case-insensitively).
    /// </summary>
    /// <param name="characterName">The candidate character name.</param>
    /// <param name="excludeCharacterId">An optional character ID to exclude (for renames).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> if another character with that name already exists; otherwise <c>false</c>.</returns>
    ValueTask<bool> CharacterNameExistsAsync(string characterName, Guid? excludeCharacterId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

    /// <summary>
    /// Returns the character slots currently persisted in the database for <paramref name="accountId"/>,
    /// excluding <paramref name="excludeCharacterId"/> when specified.
    /// </summary>
    /// <param name="accountId">The owning account identifier.</param>
    /// <param name="excludeCharacterId">An optional character ID to exclude (for edits).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The persisted <c>CharacterSlot</c> values for that account.</returns>
    ValueTask<IReadOnlyList<byte>> GetUsedCharacterSlotsAsync(Guid accountId, Guid? excludeCharacterId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<byte>>([]);

    /// <summary>
    /// Returns the distinct <see cref="Account"/> IDs that own at least one item whose <see cref="Item.Serial"/>
    /// is in <paramref name="serials"/> (in their vault or any character's inventory), without loading full account graphs.
    /// </summary>
    /// <param name="serials">The item serials to look up.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Matching account IDs.</returns>
    ValueTask<IReadOnlyList<Guid>> GetAccountIdsWithItemSerialsAsync(IReadOnlyCollection<Guid> serials, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Guid>>([]);

    /// <summary>
    /// Returns the subset of <paramref name="serials"/> that still exist on any <see cref="Item"/> in persistence,
    /// or <see langword="null"/> when the context does not support serial existence queries.
    /// </summary>
    /// <param name="serials">The item serials to check.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Existing serials, or <see langword="null"/> if unsupported.</returns>
    ValueTask<IReadOnlySet<Guid>?> GetExistingItemSerialsAsync(IReadOnlyCollection<Guid> serials, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlySet<Guid>?>(null);

    /// <summary>
    /// Returns the <see cref="Account.LoginName"/> for <paramref name="accountId"/> without loading the full account graph.
    /// </summary>
    /// <param name="accountId">The account ID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The login name, or <see langword="null"/> if not found.</returns>
    ValueTask<string?> GetAccountLoginNameByIdAsync(Guid accountId, CancellationToken cancellationToken = default) => ValueTask.FromResult<string?>(null);

    /// <summary>
    /// Authenticates the account by login name and password, returning minimal account state.
    /// This is a lightweight alternative to <see cref="GetAccountByLoginNameAsync(string, string, CancellationToken)"/>
    /// that avoids loading the full account data.
    /// </summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="password">The password.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// The <see cref="AccountState"/> if credentials are valid; otherwise, null.
    /// </returns>
    ValueTask<AccountState?> AuthenticateAsync(string loginName, string password, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the account by login name if the password is correct.
    /// </summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="password">The password.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// The account, if the password is correct. Otherwise, null.
    /// </returns>
    ValueTask<Account?> GetAccountByLoginNameAsync(string loginName, string password, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the account by login name.
    /// </summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// The account, if exists. Otherwise, null.
    /// </returns>
    ValueTask<Account?> GetAccountByLoginNameAsync(string loginName, CancellationToken cancellationToken = default);

    /// <summary>Determines whether any non-template, non-bot account uses <paramref name="loginName"/> ignoring case.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> if a case-insensitive match exists.</returns>
    async ValueTask<bool> AccountExistsIgnoreCaseAsync(string loginName, CancellationToken cancellationToken = default)
        => await this.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false) is not null;

    /// <summary>
    /// Updates only the persisted <see cref="Account.LanguageIsoCode"/> column for the matching account
    /// without flushing other tracked entities.
    /// </summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="languageIsoCode">The two-letter ISO language code.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> if an account row was updated; otherwise <c>false</c>.</returns>
    ValueTask<bool> SetAccountLanguageAsync(string loginName, string languageIsoCode, CancellationToken cancellationToken = default)
        => ValueTask.FromResult(false);

    /// <summary>
    /// Gets the accounts ordered by login name.
    /// </summary>
    /// <param name="skip">The skip count.</param>
    /// <param name="count">The count.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// The account objects, without dependent data.
    /// </returns>
    ValueTask<IEnumerable<Account>> GetAccountsOrderedByLoginNameAsync(int skip, int count, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the accounts which contain the search term in their login name or in one of
    /// their character names, ordered by login name.
    /// </summary>
    /// <param name="searchTerm">The search term.</param>
    /// <param name="skip">The skip count.</param>
    /// <param name="count">The count.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// The account objects, without dependent data.
    /// </returns>
    ValueTask<IEnumerable<Account>> SearchAccountsAsync(string searchTerm, int skip, int count, CancellationToken cancellationToken = default);

    /// <summary>Finds currently eligible accounts among a bounded set of canonical login keys.</summary>
    /// <param name="loginNames">Canonical logins from private records.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The input logins that are neither banned, bots, nor templates.</returns>
    async ValueTask<IReadOnlySet<string>> ReadEligibleAccountKeysAsync(IEnumerable<string> loginNames, CancellationToken cancellationToken = default)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var login in loginNames.Distinct(StringComparer.OrdinalIgnoreCase).Take(100))
        {
            if (await this.GetAccountByLoginNameAsync(login, cancellationToken).ConfigureAwait(false) is
                { IsBot: false, IsTemplate: false, State: not (AccountState.Banned or AccountState.TemporarilyBanned) })
            {
                result.Add(login);
            }
        }

        return result;
    }

    /// <summary>
    /// Gets login names and character names belonging to bot accounts without loading full account graphs.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The bot account login names and bot character names.</returns>
    async ValueTask<IReadOnlySet<string>> ReadBotAccountKeysAsync(CancellationToken cancellationToken = default)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        const int pageSize = 500;
        for (var skip = 0; ; skip += pageSize)
        {
            var page = (await this.GetAccountsOrderedByLoginNameAsync(skip, pageSize, cancellationToken).ConfigureAwait(false)).ToArray();
            foreach (var account in page)
            {
                if (!account.IsBot)
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(account.LoginName))
                {
                    keys.Add(account.LoginName);
                }

                foreach (var character in account.Characters)
                {
                    if (!string.IsNullOrWhiteSpace(character.Name))
                    {
                        keys.Add(character.Name);
                    }
                }
            }

            if (page.Length < pageSize)
            {
                break;
            }
        }

        return keys;
    }

    /// <summary>Searches login names, e-mail addresses and character names with an optional state filter.</summary>
    /// <param name="text">The case-insensitive search term.</param>
    /// <param name="state">The optional account state.</param>
    /// <param name="offset">The number of matches to skip.</param>
    /// <param name="limit">The maximum number of matches.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The matching account page and total count.</returns>
    ValueTask<(IReadOnlyList<Account> Accounts, int Total)> SearchAccountPageAsync(string text, AccountState? state, int offset, int limit, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets statistics about the player accounts.
    /// </summary>
    /// <param name="registeredSince">The point in time (UTC) since which registered accounts are counted as new.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The statistics about the player accounts.</returns>
    ValueTask<AccountStatistics> GetAccountStatisticsAsync(DateTime registeredSince, CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks whether at least one character exists on an account that is neither a bot nor a template.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token to cancel the asynchronous operation.</param>
    /// <returns><c>true</c> if at least one real character exists; otherwise, <c>false</c>.</returns>
    async ValueTask<bool> HasRealCharactersAsync(CancellationToken cancellationToken = default)
        => (await this.GetAccountStatisticsAsync(DateTime.UtcNow, cancellationToken).ConfigureAwait(false)).CharacterCount > 0;

    /// <summary>
    /// Gets the leaderboard of the specified mini games, with the characters ordered by their total score.
    /// </summary>
    /// <remarks>
    /// Characters of template and bot accounts are not included.
    /// </remarks>
    /// <param name="miniGameIds">The identifiers of the mini game definitions, e.g. all levels of Blood Castle.</param>
    /// <param name="since">The optional point in time (UTC) since which finished games are counted.</param>
    /// <param name="count">The maximum number of characters.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The best characters, ordered by their total score.</returns>
    ValueTask<IReadOnlyList<MiniGameRankingSummary>> GetMiniGameLeaderboardAsync(IReadOnlyCollection<Guid> miniGameIds, DateTime? since, int count, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the account by character name.
    /// </summary>
    /// <param name="characterName">The character name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// The account; Otherwise, null.
    /// </returns>
    ValueTask<Account?> GetAccountByCharacterNameAsync(string characterName, CancellationToken cancellationToken = default);

    /// <summary>Reads private ownership for a bounded set of ranking candidates.</summary>
    /// <param name="characterNames">Character names from existing ranking or moderation records.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Character IDs, character names, and private account keys and states.</returns>
    async ValueTask<IReadOnlyList<(Guid CharacterId, string Character, string Account, AccountState State)>> ReadRankingOwnersAsync(
        IEnumerable<string> characterNames, CancellationToken cancellationToken = default)
    {
        var owners = new List<(Guid, string, string, AccountState)>();
        foreach (var name in characterNames.Distinct(StringComparer.OrdinalIgnoreCase).Take(100))
        {
            if (await this.GetAccountByCharacterNameAsync(name, cancellationToken).ConfigureAwait(false) is { IsBot: false, IsTemplate: false } account)
            {
                var characterId = account.Characters.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))?.Id ?? Guid.Empty;
                owners.Add((characterId, name, account.LoginName, account.State));
            }
        }

        return owners;
    }

    /// <summary>
    /// Reads private ownership for a bounded set of level/reset character ranking candidates, optionally including bots.
    /// Must only be used for the public level/reset ranking board — never for Hall of Fame, prizes, or moderation.
    /// </summary>
    /// <param name="characterNames">Character names from the character ranking board.</param>
    /// <param name="includeBots">Whether bot accounts are included alongside real player accounts.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Character IDs, character names, and private account keys and states.</returns>
    async ValueTask<IReadOnlyList<(Guid CharacterId, string Character, string Account, AccountState State)>> ReadCharacterRankingOwnersAsync(
        IEnumerable<string> characterNames, bool includeBots, CancellationToken cancellationToken = default)
    {
        if (!includeBots)
        {
            return await this.ReadRankingOwnersAsync(characterNames, cancellationToken).ConfigureAwait(false);
        }

        var owners = new List<(Guid, string, string, AccountState)>();
        foreach (var name in characterNames.Distinct(StringComparer.OrdinalIgnoreCase).Take(100))
        {
            if (await this.GetAccountByCharacterNameAsync(name, cancellationToken).ConfigureAwait(false) is { IsTemplate: false } account)
            {
                var characterId = account.Characters.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))?.Id ?? Guid.Empty;
                owners.Add((characterId, name, account.LoginName, account.State));
            }
        }

        return owners;
    }

    /// <summary>Reads current character names and private ownership for recorded character IDs.</summary>
    /// <param name="characterIds">Character IDs from stored Hall of Fame records.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Character IDs, current character names, and private account keys and states.</returns>
    ValueTask<IReadOnlyList<(Guid CharacterId, string Character, string Account, AccountState State)>> ReadCharactersByIdsAsync(
        IEnumerable<Guid> characterIds, CancellationToken cancellationToken = default)
        => ValueTask.FromResult<IReadOnlyList<(Guid, string, string, AccountState)>>([]);

    /// <summary>
    /// Gets the identifier of the account of a character, without loading the account.
    /// </summary>
    /// <param name="characterName">The character name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The identifier of the account; Otherwise, null, if the character doesn't exist.</returns>
    ValueTask<Guid?> GetAccountIdByCharacterNameAsync(string characterName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets pending Castle Siege rewards for a character.
    /// </summary>
    /// <param name="characterId">The persistent character identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The pending Castle Siege rewards.</returns>
    ValueTask<IReadOnlyList<CastleSiegePendingReward>> GetPendingCastleSiegeRewardsAsync(
        Guid characterId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the items of the cash shop storage of an account, ordered by the time they were added.
    /// </summary>
    /// <param name="accountId">The persistent account identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The items of the cash shop storage.</returns>
    ValueTask<IReadOnlyList<CashShopStorageItem>> GetCashShopStorageItemsAsync(
        Guid accountId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the grants of cash shop coins to an account which are not applied yet, ordered by the time they were granted.
    /// </summary>
    /// <param name="accountId">The persistent account identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The pending grants.</returns>
    ValueTask<IReadOnlyList<CashShopCoinGrant>> GetPendingCashShopCoinGrantsAsync(
        Guid accountId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the latest grants of cash shop coins to an account, including the applied ones, ordered from the newest to the oldest.
    /// </summary>
    /// <param name="accountId">The persistent account identifier.</param>
    /// <param name="maximumCount">The maximum number of grants.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The latest grants.</returns>
    ValueTask<IReadOnlyList<CashShopCoinGrant>> GetLatestCashShopCoinGrantsAsync(
        Guid accountId,
        int maximumCount,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets one bounded page of an account's complete retained coin history.
    /// </summary>
    /// <param name="accountId">The authenticated account identifier.</param>
    /// <param name="offset">The number of older entries to skip.</param>
    /// <param name="maximumCount">The page size, between one and 101.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The entries, newest first with a stable identifier tie-breaker.</returns>
    ValueTask<IReadOnlyList<CashShopCoinGrant>> GetCashShopCoinHistoryAsync(Guid accountId, int offset, int maximumCount, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the Jewel Bank balances of an account, read from the database (not tracked).
    /// </summary>
    /// <param name="accountId">The account.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The balances above zero, by jewel key.</returns>
    ValueTask<IReadOnlyDictionary<string, int>> GetJewelBankBalancesAsync(Guid accountId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the receipt of an operation, read from the database with a connection of its own (not tracked), so that it
    /// tells whether an attempt whose commit answer was lost went through.
    /// </summary>
    /// <param name="operationId">The operation's identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The receipt, or <c>null</c> when the operation wasn't committed.</returns>
    ValueTask<AssetOperation?> GetAssetOperationAsync(Guid operationId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the operations of an account with something left to deliver, oldest first (not tracked).
    /// </summary>
    /// <param name="accountId">The account.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The operations.</returns>
    ValueTask<IReadOnlyList<AssetOperation>> GetPendingAssetOperationsAsync(Guid accountId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets recent committed asset operations, newest first, optionally filtered by <paramref name="kinds"/> (not tracked).
    /// </summary>
    /// <param name="maximumCount">The maximum number of receipts to return.</param>
    /// <param name="kinds">Optional operation kinds filter; when empty or <c>null</c>, returns all kinds.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Recent receipts with their account login names.</returns>
    ValueTask<IReadOnlyList<AssetOperationSummary>> GetRecentAssetOperationsAsync(int maximumCount, IReadOnlyCollection<string>? kinds = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves the context's changes together with an asset operation in one database transaction: its receipt, its
    /// relative balance changes and its delivery are written, or nothing is. A second attempt with the same identifier
    /// reports <see cref="AssetCommitStatus.AlreadyCommitted"/> or <see cref="AssetCommitStatus.Conflict"/> and writes
    /// nothing. An exception leaves the outcome open: read it with <see cref="GetAssetOperationAsync"/> before retrying
    /// or taking the change back, and then call <see cref="AcceptChangesOfCommittedOperation"/> when it was committed.
    /// </summary>
    /// <param name="request">The operation.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The outcome.</returns>
    ValueTask<AssetCommitStatus> SaveChangesWithAssetOperationAsync(AssetOperationRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks the context's pending changes as saved after <see cref="GetAssetOperationAsync"/> showed that an attempt
    /// whose commit answer was lost went through, so the next save doesn't write them a second time.
    /// </summary>
    void AcceptChangesOfCommittedOperation();

    /// <summary>
    /// Gets the grant of cash shop coins with the specified reference.
    /// </summary>
    /// <param name="reference">The reference of the granting system.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The grant; Otherwise, null, if no grant has the reference.</returns>
    ValueTask<CashShopCoinGrant?> GetCashShopCoinGrantByReferenceAsync(
        string reference,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the identifier of an account by its login name, without loading the account.
    /// </summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The identifier of the account; Otherwise, null, if the account doesn't exist.</returns>
    ValueTask<Guid?> GetAccountIdByLoginNameAsync(string loginName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the status of a character, e.g. if it's a game master, without loading the account.
    /// </summary>
    /// <param name="characterName">The name of the character.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The status; Otherwise, null, if the character doesn't exist.</returns>
    ValueTask<CharacterStatus?> GetCharacterStatusAsync(string characterName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the time until which the chat of an account is banned, without loading the account.
    /// </summary>
    /// <param name="accountId">The persistent account identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The time until which the chat is banned; or <c>null</c>, if it isn't banned.</returns>
    ValueTask<DateTime?> GetAccountChatBanUntilAsync(
        Guid accountId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the bindings of the chat of a guild and of the chat of its alliance to channels of external
    /// services, without loading the bindings of other guilds.
    /// </summary>
    /// <param name="guildId">The persistent identifier of the guild; its <see cref="GuildChatScope.Guild"/> binding is returned.</param>
    /// <param name="allianceMasterGuildId">The persistent identifier of the master guild of the alliance; its <see cref="GuildChatScope.Alliance"/> binding is returned.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The bindings, at most one per scope.</returns>
    ValueTask<IReadOnlyList<GuildChatBinding>> GetGuildChatBindingsAsync(
        Guid guildId,
        Guid allianceMasterGuildId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically counts one Lord's Mix in the castle siege data, if the limit isn't reached yet. The limit holds for
    /// all game servers which use the same database.
    /// </summary>
    /// <param name="siegeDataId">The identifier of the castle siege data.</param>
    /// <param name="limit">The maximum count.</param>
    /// <param name="isLimitPerDay">If set to <c>true</c>, a count of another day starts again at zero.</param>
    /// <param name="day">
    /// The calendar date of the mix for a limit per day, or the moment of the mix for a limit per siege cycle; with the UTC kind.
    /// </param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c>, if the mix was counted; <c>false</c>, if the limit is reached.</returns>
    ValueTask<bool> TryCountLordsMixAsync(Guid siegeDataId, int limit, bool isLimitPerDay, DateTime day, CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically takes back one count of <see cref="TryCountLordsMixAsync"/>, if the count still belongs to its day.
    /// </summary>
    /// <param name="siegeDataId">The identifier of the castle siege data.</param>
    /// <param name="day">The calendar date or the moment with which the mix was counted.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    ValueTask ReleaseLordsMixAsync(Guid siegeDataId, DateTime day, CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically sets the count of the Lord's Mix to zero, if the last mix was counted before the end of a siege. So
    /// it can be called again for the same siege, e.g. by another game server, without erasing a later mix.
    /// </summary>
    /// <param name="siegeDataId">The identifier of the castle siege data.</param>
    /// <param name="siegeEndUtc">The end of the siege, in UTC.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    ValueTask ResetLordsMixAsync(Guid siegeDataId, DateTime siegeEndUtc, CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically consumes an unexpired link code and replaces the user's previous link.
    /// A rejected code must leave every existing link unchanged.
    /// </summary>
    /// <param name="provider">The external service.</param>
    /// <param name="codeHash">The hash of the one-time code.</param>
    /// <param name="nowUtc">The current UTC time.</param>
    /// <param name="externalUserId">The external user identifier.</param>
    /// <param name="externalUserName">The external user name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The account, character and replaced user; or null if the code was rejected.</returns>
    ValueTask<(Guid AccountId, string? CharacterName, string? PreviousUserId)?> TryLinkAccountAsync(
        string provider,
        string codeHash,
        DateTime nowUtc,
        string externalUserId,
        string externalUserName,
        CancellationToken cancellationToken);

    /// <summary>
    /// Gets the link of an account to a user of an external service.
    /// </summary>
    /// <param name="accountId">The persistent account identifier.</param>
    /// <param name="provider">The name of the external service, e.g. <c>discord</c>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The link; Otherwise, null, if the account has no link to the service.</returns>
    ValueTask<AccountExternalLink?> GetAccountExternalLinkAsync(
        Guid accountId,
        string provider,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the link of a user of an external service to an account.
    /// </summary>
    /// <param name="provider">The name of the external service, e.g. <c>discord</c>.</param>
    /// <param name="externalUserId">The identifier of the user in the external service.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The link; Otherwise, null, if the user isn't linked.</returns>
    ValueTask<AccountExternalLink?> GetAccountExternalLinkByUserAsync(
        string provider,
        string externalUserId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the link with a pending one-time code.
    /// </summary>
    /// <param name="provider">The name of the external service, e.g. <c>discord</c>.</param>
    /// <param name="codeHash">The hash of the code.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The link; Otherwise, null, if no link has the code.</returns>
    ValueTask<AccountExternalLink?> GetAccountExternalLinkByCodeAsync(
        string provider,
        string codeHash,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the identifiers of the accounts of characters, without loading the accounts.
    /// </summary>
    /// <param name="characterNames">The names of the characters.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The identifiers of the accounts by the names of the existing characters.</returns>
    ValueTask<IReadOnlyDictionary<string, Guid>> GetAccountIdsByCharacterNamesAsync(
        IReadOnlyCollection<string> characterNames,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the links of accounts to users of an external service.
    /// </summary>
    /// <param name="provider">The name of the external service, e.g. <c>discord</c>.</param>
    /// <param name="accountIds">The persistent account identifiers.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The links.</returns>
    ValueTask<IReadOnlyList<AccountExternalLink>> GetAccountExternalLinksAsync(
        string provider,
        IReadOnlyCollection<Guid> accountIds,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the links of an account to users of external services.
    /// </summary>
    /// <param name="accountId">The persistent account identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The links.</returns>
    ValueTask<IReadOnlyList<AccountExternalLink>> GetAccountExternalLinksAsync(
        Guid accountId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the gens membership of a character.
    /// </summary>
    /// <param name="characterId">The persistent character identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The gens membership; Otherwise, null, if the character never joined a gens.</returns>
    ValueTask<GensMember?> GetGensMemberAsync(
        Guid characterId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the count of the recent kills of a gens member by another gens member.
    /// </summary>
    /// <param name="killerId">The persistent identifier of the killing character.</param>
    /// <param name="victimId">The persistent identifier of the killed character.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The kill count; Otherwise, null, if the killer didn't kill the victim yet.</returns>
    ValueTask<GensAbuse?> GetGensAbuseAsync(
        Guid killerId,
        Guid victimId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the ranking of the characters of players, ordered by resets, master level, level and experience.
    /// Characters of bots, templates and game masters are not ranked.
    /// </summary>
    /// <remarks>
    /// The levels are attributes of the characters; their definitions are passed, because they are defined by the game logic.
    /// </remarks>
    /// <param name="levelAttributeId">The identifier of the attribute definition of the level.</param>
    /// <param name="masterLevelAttributeId">The identifier of the attribute definition of the master level.</param>
    /// <param name="resetsAttributeId">The identifier of the attribute definition of the resets.</param>
    /// <param name="count">The maximum number of entries.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The best characters.</returns>
    ValueTask<IReadOnlyList<CharacterSummary>> GetCharacterRankingAsync(
        Guid levelAttributeId,
        Guid masterLevelAttributeId,
        Guid resetsAttributeId,
        int count,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the ranking of characters ordered by resets, master level, level and experience, optionally including bots.
    /// Characters of templates and game masters are never ranked.
    /// </summary>
    /// <param name="levelAttributeId">The identifier of the attribute definition of the level.</param>
    /// <param name="masterLevelAttributeId">The identifier of the attribute definition of the master level.</param>
    /// <param name="resetsAttributeId">The identifier of the attribute definition of the resets.</param>
    /// <param name="count">The maximum number of entries.</param>
    /// <param name="includeBots">Whether bot accounts are included on the ranking board.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The best characters.</returns>
    ValueTask<IReadOnlyList<CharacterSummary>> GetCharacterRankingAsync(
        Guid levelAttributeId,
        Guid masterLevelAttributeId,
        Guid resetsAttributeId,
        int count,
        bool includeBots,
        CancellationToken cancellationToken = default)
        => this.GetCharacterRankingAsync(levelAttributeId, masterLevelAttributeId, resetsAttributeId, count, cancellationToken);

    /// <summary>
    /// Determines whether the tracked entity for <paramref name="accountId"/> has uncommitted coin balance modifications
    /// (<see cref="Account.WCoinC"/>, <see cref="Account.WCoinP"/>, or <see cref="Account.GoblinPoints"/>).
    /// </summary>
    /// <param name="accountId">The persistent account identifier.</param>
    /// <returns><c>true</c> if any tracked coin balance property is modified; otherwise <c>false</c>.</returns>
    bool HasModifiedAccountCoins(Guid accountId) => false;

    /// <summary>
    /// Atomically applies relative coin deltas to an account row within <c>0..int.MaxValue</c>.
    /// </summary>
    /// <remarks>
    /// Implementations that do not support relative atomic updates return <see langword="null"/>.
    /// Callers must treat <see langword="null"/> as unapplied (missing account, blocked saves, dirty tracked coin edits, or out-of-bounds delta).
    /// </remarks>
    /// <param name="accountId">The persistent account identifier.</param>
    /// <param name="deltaC">The signed WCoin (C) delta.</param>
    /// <param name="deltaP">The signed WCoin (P) delta.</param>
    /// <param name="deltaG">The signed Goblin Points delta.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// The resulting balances when the account exists and every updated balance stays within <c>0..int.MaxValue</c>;
    /// otherwise <c>null</c> without modifying the row.
    /// </returns>
    ValueTask<CoinBalances?> TryAdjustAccountCoinsAsync(
        Guid accountId,
        int deltaC,
        int deltaP,
        int deltaG,
        CancellationToken cancellationToken = default) => ValueTask.FromResult<CoinBalances?>(null);

    /// <summary>
    /// Gets the summary of a character.
    /// </summary>
    /// <param name="characterName">The name of the character.</param>
    /// <param name="levelAttributeId">The identifier of the attribute definition of the level.</param>
    /// <param name="masterLevelAttributeId">The identifier of the attribute definition of the master level.</param>
    /// <param name="resetsAttributeId">The identifier of the attribute definition of the resets.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The summary of the character; or <see langword="null"/>, if it doesn't exist.</returns>
    ValueTask<CharacterSummary?> GetCharacterSummaryAsync(
        string characterName,
        Guid levelAttributeId,
        Guid masterLevelAttributeId,
        Guid resetsAttributeId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the top characters belonging to any of <paramref name="characterClassIds"/> ordered by resets, master level, and level.
    /// </summary>
    /// <param name="characterClassIds">The persistent class identifiers to match (typically a base class and its evolutions).</param>
    /// <param name="levelAttributeId">The identifier of the attribute definition of the level.</param>
    /// <param name="masterLevelAttributeId">The identifier of the attribute definition of the master level.</param>
    /// <param name="resetsAttributeId">The identifier of the attribute definition of the resets.</param>
    /// <param name="count">The maximum number of entries.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The best characters of the class line.</returns>
    ValueTask<IReadOnlyList<CharacterSummary>> GetCharacterRankingsByClassAsync(
        IReadOnlyCollection<Guid> characterClassIds,
        Guid levelAttributeId,
        Guid masterLevelAttributeId,
        Guid resetsAttributeId,
        int count,
        CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<CharacterSummary>>([]);

    /// <summary>
    /// Gets the top characters belonging to any of <paramref name="characterClassIds"/> ordered by resets, master level, and level, optionally including bots.
    /// Characters of templates and game masters are never ranked.
    /// </summary>
    /// <param name="characterClassIds">The persistent class identifiers to match (typically a base class and its evolutions).</param>
    /// <param name="levelAttributeId">The identifier of the attribute definition of the level.</param>
    /// <param name="masterLevelAttributeId">The identifier of the attribute definition of the master level.</param>
    /// <param name="resetsAttributeId">The identifier of the attribute definition of the resets.</param>
    /// <param name="count">The maximum number of entries.</param>
    /// <param name="includeBots">Whether bot accounts are included on the class ranking board.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The best characters of the class line.</returns>
    ValueTask<IReadOnlyList<CharacterSummary>> GetCharacterRankingsByClassAsync(
        IReadOnlyCollection<Guid> characterClassIds,
        Guid levelAttributeId,
        Guid masterLevelAttributeId,
        Guid resetsAttributeId,
        int count,
        bool includeBots,
        CancellationToken cancellationToken = default)
        => this.GetCharacterRankingsByClassAsync(characterClassIds, levelAttributeId, masterLevelAttributeId, resetsAttributeId, count, cancellationToken);

    /// <summary>
    /// Gets character summaries for <paramref name="characterNames"/>, excluding deleted/banned characters and bots/templates.
    /// </summary>
    /// <param name="characterNames">The character names to resolve.</param>
    /// <param name="levelAttributeId">The identifier of the attribute definition of the level.</param>
    /// <param name="masterLevelAttributeId">The identifier of the attribute definition of the master level.</param>
    /// <param name="resetsAttributeId">The identifier of the attribute definition of the resets.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Dictionary mapping character name (case-insensitive) to its summary.</returns>
    ValueTask<IReadOnlyDictionary<string, CharacterSummary>> GetCharacterSummariesByNamesAsync(
        IReadOnlyCollection<string> characterNames,
        Guid levelAttributeId,
        Guid masterLevelAttributeId,
        Guid resetsAttributeId,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<IReadOnlyDictionary<string, CharacterSummary>>(new Dictionary<string, CharacterSummary>(StringComparer.OrdinalIgnoreCase));
}
