// <copyright file="GremoryCaseStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GremoryCase;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>The outcome of adding a reward.</summary>
/// <param name="Added">Whether the reward was written.</param>
/// <param name="Id">The new reward's id.</param>
/// <param name="Removed">The rewards removed (expired ones, and the oldest to keep the 50 cap).</param>
/// <param name="Error">
/// Why it wasn't written, or <c>null</c>: <c>invalid</c>, <c>unknownItem</c>, <c>conflict</c> (the id belongs to another
/// reward), <c>dbError</c> (not written), or <c>uncertain</c> (the database couldn't tell whether it was written).
/// </param>
public sealed record GremoryCaseAddResult(bool Added, Guid Id, IReadOnlyList<Guid> Removed, string? Error)
{
    /// <summary>Gets the rewards removed to keep the cap, after the new reward was written (the player is told).</summary>
    public IReadOnlyList<GremoryCaseEntry> Evicted { get; init; } = [];

    /// <summary>Gets a value indicating whether nobody knows if the reward was written.</summary>
    public bool Uncertain => this.Error == GremoryCaseStore.UncertainError;
}

/// <summary>
/// The Gremory Case storage (Season 9's reward storage, also kept on Season 6.3). Every reward is a waiting row
/// (<see cref="AssetOperation"/>, kind <see cref="Kind"/>, pending count 1) in the Realm's own game database, so the
/// two Realms never see each other's rewards. A claim takes the row's pending count in the same database transaction
/// which puts the item in the bag (<see cref="GremoryCaseClaim"/>); removing an expired or capped reward does the same
/// without an item. A taken row stays as the history of the reward.
/// </summary>
/// <remarks>
/// The reference suite's rules: a character sees its own rewards and the account's; at most <see cref="MaximumPerView"/>
/// in one view, adding one more removes the oldest first; expired rewards are removed (the reference SQL never checks
/// expiry, its game server does). The reference identifies a reward by item, slot number and a random auth code; here
/// the row's id and the random auth code.
/// </remarks>
public static class GremoryCaseStore
{
    /// <summary>The kind of a reward's waiting row.</summary>
    public const string Kind = "gremory-case";

    /// <summary>The kind of the row which records a claim.</summary>
    public const string ClaimKind = "gremory-case-claim";

    /// <summary>The kind of the row which records an expired or capped reward's removal.</summary>
    public const string RemovedKind = "gremory-case-removed";

    /// <summary>The most rewards one character sees (its own and the account's).</summary>
    public const int MaximumPerView = 50;

    /// <summary>The waiting key of account-wide rewards.</summary>
    public const string AccountKey = "a";

    /// <summary>The error of an add whose outcome the database couldn't tell.</summary>
    public const string UncertainError = "uncertain";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    /// <summary>Gets or sets the clock (tests).</summary>
    public static Func<DateTime> UtcNow { get; set; } = () => DateTime.UtcNow;

    /// <summary>Gets or sets the Realm of this server (tests); by default <see cref="HnmoSeasonInstance.Current"/>.</summary>
    public static Func<string> CurrentRealm { get; set; } = () => HnmoSeasonInstance.Current;

    /// <summary>The waiting key of a character's rewards.</summary>
    /// <param name="characterId">The character.</param>
    /// <returns>The key.</returns>
    public static string CharacterKey(Guid characterId) => "c:" + characterId.ToString("N");

    /// <summary>The id of the claim row of a reward: the same for every attempt, so a claim is written at most once.</summary>
    /// <param name="rewardId">The reward.</param>
    /// <returns>The id.</returns>
    public static Guid ClaimIdOf(Guid rewardId) => IdOf($"{ClaimKind}|{rewardId:N}");

    /// <summary>The id of the removal row of a reward.</summary>
    /// <param name="rewardId">The reward.</param>
    /// <returns>The id.</returns>
    public static Guid RemovalIdOf(Guid rewardId) => IdOf($"{RemovedKind}|{rewardId:N}");

    /// <summary>Reads a stored reward.</summary>
    /// <param name="detail">The row's detail.</param>
    /// <returns>The reward, or <c>null</c> when it can't be read.</returns>
    public static GremoryCaseReward? Read(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<GremoryCaseReward>(detail, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Gets whether a row is a reward which the view of <paramref name="characterId"/> contains.</summary>
    /// <param name="row">The row.</param>
    /// <param name="characterId">The character, or <c>null</c> for the account-only view.</param>
    /// <returns><c>true</c> when it is in the view.</returns>
    public static bool IsInView(AssetOperation row, Guid? characterId)
        => row.Kind == Kind && row.PendingCount > 0
           && (row.PendingKey == AccountKey || (characterId is { } id && row.PendingKey == CharacterKey(id)));

    /// <summary>
    /// Lists the rewards of one character's view (account rewards first, then the character's, oldest first), after
    /// removing the expired ones. Reads and writes with contexts of its own.
    /// </summary>
    /// <param name="persistence">The Realm's persistence.</param>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="accountId">The account.</param>
    /// <param name="characterId">The character, or <c>null</c> for the account's rewards only.</param>
    /// <param name="logger">The logger.</param>
    /// <returns>The rewards.</returns>
    public static async ValueTask<IReadOnlyList<GremoryCaseEntry>> ListAsync(IPersistenceContextProvider persistence, GameConfiguration configuration, Guid accountId, Guid? characterId, ILogger logger)
    {
        var rows = await ReadRowsAsync(persistence, configuration, accountId).ConfigureAwait(false);
        var now = UtcNow();
        var realm = CurrentRealm();
        var entries = new List<GremoryCaseEntry>();
        foreach (var row in rows.Where(r => IsInView(r, characterId)))
        {
            if (Read(row.Detail) is not { } reward || !string.Equals(reward.Realm, realm, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (reward.IsExpired(now))
            {
                await RemoveAsync(persistence, configuration, accountId, row.Id, "expired", logger).ConfigureAwait(false);
                continue;
            }

            entries.Add(new GremoryCaseEntry(row.Id, reward, row.CreatedAt));
        }

        return entries
            .OrderBy(e => e.Reward.Storage == GremoryCaseStorage.Account ? 0 : 1)
            .ThenBy(e => e.Reward.ReceivedAtUnixMs)
            .ThenBy(e => e.Id)
            .ToList();
    }

    /// <summary>
    /// Lists every waiting reward of an account in this Realm (all characters and the account), for the admin panel.
    /// Expired ones are shown as they are; they are removed when a character opens the window.
    /// </summary>
    /// <param name="persistence">The Realm's persistence.</param>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="accountId">The account.</param>
    /// <returns>The rewards.</returns>
    public static async ValueTask<IReadOnlyList<GremoryCaseEntry>> ListAccountAsync(IPersistenceContextProvider persistence, GameConfiguration configuration, Guid accountId)
    {
        var rows = await ReadRowsAsync(persistence, configuration, accountId).ConfigureAwait(false);
        var realm = CurrentRealm();
        return rows.Where(r => r.Kind == Kind && r.PendingCount > 0)
            .Select(r => (Row: r, Reward: Read(r.Detail)))
            .Where(r => r.Reward is not null && string.Equals(r.Reward.Realm, realm, StringComparison.OrdinalIgnoreCase))
            .Select(r => new GremoryCaseEntry(r.Row.Id, r.Reward!, r.Row.CreatedAt))
            .OrderBy(e => e.Reward.Storage == GremoryCaseStorage.Account ? 0 : 1)
            .ThenBy(e => e.Reward.CharacterName)
            .ThenBy(e => e.Reward.ReceivedAtUnixMs)
            .ToList();
    }

    /// <summary>
    /// Adds a reward. When a view which the reward joins already holds <see cref="MaximumPerView"/> rewards, the
    /// oldest of that view is removed first (as in the reference suite). Expired rewards of the account are removed too.
    /// </summary>
    /// <param name="persistence">The Realm's persistence.</param>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="accountId">The account.</param>
    /// <param name="storage">The storage.</param>
    /// <param name="characterId">The character of a character reward.</param>
    /// <param name="characterName">The character's name (shown in the admin panel).</param>
    /// <param name="item">The item.</param>
    /// <param name="source">The source.</param>
    /// <param name="expiresInDays">Days until it expires; 0 or less = never.</param>
    /// <param name="gift">Gift data (K3) of a gift: bound, given by and reason; <c>null</c> for an event reward.</param>
    /// <param name="operationSource">Who writes the row (<c>game</c> or <c>admin</c>).</param>
    /// <param name="logger">The logger.</param>
    /// <param name="rewardId">The reward's id; a new one when <c>null</c>. The same id written twice adds it once.</param>
    /// <returns>The outcome.</returns>
    public static async ValueTask<GremoryCaseAddResult> AddAsync(
        IPersistenceContextProvider persistence,
        GameConfiguration configuration,
        Guid accountId,
        GremoryCaseStorage storage,
        Guid? characterId,
        string? characterName,
        GremoryCaseItem item,
        GremoryCaseSource source,
        int expiresInDays,
        (bool Bound, string GrantedBy, string Reason)? gift,
        string operationSource,
        ILogger logger,
        Guid? rewardId = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (accountId == Guid.Empty || !Enum.IsDefined(storage) || (storage == GremoryCaseStorage.Character && (characterId is null || characterId == Guid.Empty)))
        {
            return new(false, Guid.Empty, [], "invalid");
        }

        if (item.FindDefinition(configuration) is null)
        {
            return new(false, Guid.Empty, [], "unknownItem");
        }

        var now = UtcNow();
        var nowMs = new DateTimeOffset(now, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var id = rewardId ?? Guid.NewGuid();
        var reward = new GremoryCaseReward
        {
            Realm = CurrentRealm(),
            Storage = storage,
            CharacterId = storage == GremoryCaseStorage.Character ? characterId : null,
            CharacterName = storage == GremoryCaseStorage.Character ? characterName : null,
            Source = source,
            AuthCode = RandomNumberGenerator.GetInt32(1, int.MaxValue),
            Item = item,
            ReceivedAtUnixMs = nowMs,
            ExpiresAtUnixMs = expiresInDays > 0 ? nowMs + ((long)expiresInDays * 24 * 3600 * 1000) : null,
            IsGift = gift is not null,
            Bound = gift?.Bound ?? false,
            GrantedBy = gift?.GrantedBy ?? SourceActor(source),
            Reason = gift?.Reason ?? string.Empty,
        };

        // The payload hash names what the reward is: the same id with another item, storage, character or bound choice
        // is a conflict, never a false "added".
        var payloadHash = PayloadHashOf(id, storage, reward.CharacterId, item, reward.Bound, source);
        var removed = new List<Guid>();
        IReadOnlyList<(AssetOperation Row, GremoryCaseReward Reward)> evict = [];
        AssetCommitStatus status;
        try
        {
            var rows = await ReadRowsAsync(persistence, configuration, accountId).ConfigureAwait(false);
            var waiting = new List<(AssetOperation Row, GremoryCaseReward Reward)>();
            foreach (var row in rows.Where(r => r.Kind == Kind && r.PendingCount > 0))
            {
                if (row.Id == id)
                {
                    // Written before (a retried add): nothing more; another reward under this id is a conflict.
                    return row.PayloadHash == payloadHash ? new(true, id, [], null) : new(false, id, [], "conflict");
                }

                if (Read(row.Detail) is not { } existing)
                {
                    continue;
                }

                if (existing.IsExpired(now))
                {
                    if (await RemoveAsync(persistence, configuration, accountId, row.Id, "expired", logger).ConfigureAwait(false))
                    {
                        removed.Add(row.Id);
                    }

                    continue;
                }

                waiting.Add((row, existing));
            }

            var toEvict = RowsToEvict(waiting, reward).ToHashSet();
            evict = waiting.Where(w => toEvict.Contains(w.Row.Id)).ToList();
            var detail = JsonSerializer.Serialize(reward, JsonOptions);
            var key = storage == GremoryCaseStorage.Account ? AccountKey : CharacterKey(characterId!.Value);
            var request = new AssetOperationRequest(id, accountId, Kind, payloadHash, operationSource, detail, [], key, 1);
            using var context = persistence.CreateNewPlayerContext(configuration);
            status = await context.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The write failed or its answer was lost: the receipt tells whether it went through.
            logger.LogWarning(ex, "Gremory Case: the reward {Reward} for account {Account} failed or lost its answer; reading the receipt.", id, accountId);
            try
            {
                using var check = persistence.CreateNewPlayerContext(configuration);
                var receipt = await check.GetAssetOperationAsync(id).ConfigureAwait(false);
                status = receipt is null ? AssetCommitStatus.Refused : receipt.PayloadHash == payloadHash ? AssetCommitStatus.Committed : AssetCommitStatus.Conflict;
            }
            catch (Exception readError) when (readError is not OperationCanceledException)
            {
                logger.LogError(readError, "Gremory Case: nobody knows whether the reward {Reward} (item {Group}:{Number}) for account {Account} was written. The host should check it.", id, item.Group, item.Number, accountId);
                return new(false, id, removed, UncertainError);
            }
        }

        if (status == AssetCommitStatus.AlreadyCommitted)
        {
            // Written and taken (claimed or removed) before: nothing to do again.
            return new(true, id, removed, null);
        }

        if (status != AssetCommitStatus.Committed)
        {
            logger.LogWarning("Gremory Case: the reward {Reward} for account {Account} wasn't written ({Status}).", id, accountId, status);
            return new(false, id, removed, status == AssetCommitStatus.Conflict ? "conflict" : "dbError");
        }

        // Only now, with the new reward written, the oldest of an over-full view go.
        var evicted = new List<GremoryCaseEntry>();
        foreach (var (row, old) in evict)
        {
            if (await RemoveAsync(persistence, configuration, accountId, row.Id, "cap", logger).ConfigureAwait(false))
            {
                removed.Add(row.Id);
                evicted.Add(new GremoryCaseEntry(row.Id, old, row.CreatedAt));
            }
        }

        return new(true, id, removed, null) { Evicted = evicted };
    }

    /// <summary>
    /// The waiting rewards which adding a reward to a view would remove to keep the cap (for the admin give preview).
    /// </summary>
    /// <param name="persistence">The Realm's persistence.</param>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="accountId">The account.</param>
    /// <param name="storage">The storage of the new reward.</param>
    /// <param name="characterId">The character of a character reward.</param>
    /// <returns>The rewards which would be removed, oldest first.</returns>
    public static async ValueTask<IReadOnlyList<GremoryCaseEntry>> PreviewEvictionAsync(IPersistenceContextProvider persistence, GameConfiguration configuration, Guid accountId, GremoryCaseStorage storage, Guid? characterId)
    {
        var now = UtcNow();
        var realm = CurrentRealm();
        var rows = await ReadRowsAsync(persistence, configuration, accountId).ConfigureAwait(false);
        var waiting = rows.Where(r => r.Kind == Kind && r.PendingCount > 0)
            .Select(r => (Row: r, Reward: Read(r.Detail)!))
            .Where(w => w.Reward is not null && !w.Reward.IsExpired(now) && string.Equals(w.Reward.Realm, realm, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var added = new GremoryCaseReward { Storage = storage, CharacterId = storage == GremoryCaseStorage.Character ? characterId : null, Item = new GremoryCaseItem() };
        var ids = RowsToEvict(waiting, added).ToHashSet();
        return waiting.Where(w => ids.Contains(w.Row.Id))
            .OrderBy(w => w.Reward.ReceivedAtUnixMs)
            .Select(w => new GremoryCaseEntry(w.Row.Id, w.Reward, w.Row.CreatedAt))
            .ToList();
    }

    /// <summary>
    /// Removes the character-storage rewards of a deleted character (as in the reference suite); account rewards stay.
    /// </summary>
    /// <param name="persistence">The Realm's persistence.</param>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="accountId">The account.</param>
    /// <param name="characterId">The deleted character.</param>
    /// <param name="logger">The logger.</param>
    /// <returns>The number of removed rewards.</returns>
    public static async ValueTask<int> RemoveCharacterAsync(IPersistenceContextProvider persistence, GameConfiguration configuration, Guid accountId, Guid characterId, ILogger logger)
    {
        var rows = await ReadRowsAsync(persistence, configuration, accountId).ConfigureAwait(false);
        var count = 0;
        foreach (var row in rows.Where(r => r.Kind == Kind && r.PendingCount > 0 && r.PendingKey == CharacterKey(characterId)))
        {
            if (await RemoveAsync(persistence, configuration, accountId, row.Id, "characterDeleted", logger).ConfigureAwait(false))
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>The payload hash of a reward: its id, storage, character, item, bound choice and source.</summary>
    /// <param name="id">The reward's id.</param>
    /// <param name="storage">The storage.</param>
    /// <param name="characterId">The character of a character reward.</param>
    /// <param name="item">The item.</param>
    /// <param name="bound">Whether it is bound.</param>
    /// <param name="source">The source.</param>
    /// <returns>The hash.</returns>
    internal static string PayloadHashOf(Guid id, GremoryCaseStorage storage, Guid? characterId, GremoryCaseItem item, bool bound, GremoryCaseSource source)
        => AssetOperationCommitter.PayloadHash($"{Kind}|{id:N}|{(int)storage}|{characterId:N}|{(int)source}|{bound}|{JsonSerializer.Serialize(item, JsonOptions)}");

    /// <summary>
    /// Stages a character Gremory Case reward <see cref="AssetOperation"/> inside <paramref name="player"/>'s persistence
    /// context so it commits atomically alongside item removal and external store updates.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item to store.</param>
    /// <param name="source">The source.</param>
    /// <param name="expiresInDays">Days until expiry (0 = never).</param>
    /// <param name="boundTag">Bound tag if the item is bound.</param>
    /// <returns>The staged reward id and operation entity, or <see langword="null"/> if invalid.</returns>
    internal static (Guid Id, AssetOperation Operation)? StageCharacterRewardInContext(
        Player player,
        Item item,
        GremoryCaseSource source,
        int expiresInDays,
        out GiftItemTag? boundTag)
    {
        boundTag = null;
        if (player.Account is not { } account || player.SelectedCharacter is not { } character || item.Definition is null)
        {
            return null;
        }

        var accountId = account.GetId();
        var characterId = character.GetId();
        if (accountId == Guid.Empty || characterId == Guid.Empty)
        {
            return null;
        }

        boundTag = item.Serial is { } serial && GiftItemRegistry.IsBound(serial) ? GiftItemRegistry.GetTag(serial) : null;
        var gremoryItem = GremoryCaseItem.From(item);
        var now = UtcNow();
        var nowMs = new DateTimeOffset(now, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var id = Guid.NewGuid();
        var reward = new GremoryCaseReward
        {
            Realm = CurrentRealm(),
            Storage = GremoryCaseStorage.Character,
            CharacterId = characterId,
            CharacterName = character.Name,
            Source = source,
            AuthCode = RandomNumberGenerator.GetInt32(1, int.MaxValue),
            Item = gremoryItem,
            ReceivedAtUnixMs = nowMs,
            ExpiresAtUnixMs = expiresInDays > 0 ? nowMs + ((long)expiresInDays * 24 * 3600 * 1000) : null,
            IsGift = boundTag is not null,
            Bound = boundTag is not null,
            GrantedBy = boundTag?.GrantedBy ?? SourceActor(source),
            Reason = boundTag is null ? string.Empty : (string.IsNullOrWhiteSpace(boundTag.Reason) ? "Bound item" : boundTag.Reason),
        };

        var op = player.PersistenceContext.CreateNew<AssetOperation>();
        op.Id = id;
        op.AccountId = accountId;
        op.Kind = Kind;
        op.PayloadHash = PayloadHashOf(id, GremoryCaseStorage.Character, characterId, gremoryItem, reward.Bound, source);
        op.Source = "game";
        op.Detail = JsonSerializer.Serialize(reward, JsonOptions);
        op.PendingKey = CharacterKey(characterId);
        op.PendingCount = 1;
        op.CreatedAt = now;
        return (id, op);
    }

    /// <summary>
    /// Removes a waiting reward (expired, over the cap, or by an admin), with a row of its own; a reward which was
    /// claimed or removed before stays as it is.
    /// </summary>
    /// <param name="persistence">The Realm's persistence.</param>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="accountId">The account.</param>
    /// <param name="rewardId">The reward.</param>
    /// <param name="reason">Why (<c>expired</c>, <c>cap</c>, ...).</param>
    /// <param name="logger">The logger.</param>
    /// <returns><c>true</c> when it was removed now.</returns>
    public static async ValueTask<bool> RemoveAsync(IPersistenceContextProvider persistence, GameConfiguration configuration, Guid accountId, Guid rewardId, string reason, ILogger logger)
    {
        var detail = JsonSerializer.Serialize(new { reward = rewardId.ToString("N"), reason }, JsonOptions);
        var request = new AssetOperationRequest(
            RemovalIdOf(rewardId),
            accountId,
            RemovedKind,
            AssetOperationCommitter.PayloadHash($"{RemovedKind}|{rewardId:N}"),
            "game",
            detail,
            [],
            DeliveredOperationId: rewardId,
            DeliveredCount: 1);
        try
        {
            using var context = persistence.CreateNewPlayerContext(configuration);
            var status = await context.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false);
            if (status == AssetCommitStatus.Committed)
            {
                logger.LogInformation("Gremory Case: reward {Reward} of account {Account} removed ({Reason}).", rewardId, accountId, reason);
                GremoryCaseService.ForgetBoundOrigin(rewardId, logger);
                return true;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Gremory Case: reward {Reward} couldn't be removed ({Reason}).", rewardId, reason);
        }

        return false;
    }

    /// <summary>
    /// The rewards to remove so that every view which the new reward joins holds at most <see cref="MaximumPerView"/>
    /// rewards with it: the oldest of an over-full view first.
    /// </summary>
    /// <param name="waiting">The waiting rewards of the account.</param>
    /// <param name="added">The reward to add.</param>
    /// <returns>The ids to remove.</returns>
    internal static IReadOnlyList<Guid> RowsToEvict(IReadOnlyList<(AssetOperation Row, GremoryCaseReward Reward)> waiting, GremoryCaseReward added)
    {
        var left = waiting.ToList();
        var evicted = new List<Guid>();

        // The views the new reward joins: its character's, or for an account reward every character's that has rewards
        // (and the account-only view).
        var views = added.Storage == GremoryCaseStorage.Character
            ? new List<Guid?> { added.CharacterId }
            : left.Where(w => w.Reward.Storage == GremoryCaseStorage.Character).Select(w => w.Reward.CharacterId).Distinct().Append(null).ToList();
        foreach (var view in views)
        {
            bool InView((AssetOperation Row, GremoryCaseReward Reward) w) => w.Row.PendingKey == AccountKey || (view is { } c && w.Row.PendingKey == CharacterKey(c));
            while (left.Count(InView) + 1 > MaximumPerView)
            {
                var oldest = left.Where(InView).OrderBy(w => w.Reward.ReceivedAtUnixMs).ThenBy(w => w.Row.CreatedAt).ThenBy(w => w.Row.Id).First();
                left.Remove(oldest);
                evicted.Add(oldest.Row.Id);
            }
        }

        return evicted;
    }

    private static string SourceActor(GremoryCaseSource source) => "event:" + source.ToString();

    private static async ValueTask<IReadOnlyList<AssetOperation>> ReadRowsAsync(IPersistenceContextProvider persistence, GameConfiguration configuration, Guid accountId)
    {
        using var context = persistence.CreateNewPlayerContext(configuration);
        return await context.GetPendingAssetOperationsAsync(accountId).ConfigureAwait(false);
    }

    private static Guid IdOf(string text) => new(SHA256.HashData(Encoding.UTF8.GetBytes(text)).AsSpan(0, 16));
}
