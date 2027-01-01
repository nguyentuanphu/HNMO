// <copyright file="IAccountBlocks.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

/// <summary>The list of who is blocked. All times are in UTC.</summary>
public interface IAccountBlocks
{
    /// <summary>Gets what prevents a login: a block of the account, of the address or of the device, in this order.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="address">The address, if it's known.</param>
    /// <param name="device">The device, if it's known.</param>
    /// <param name="now">The present time.</param>
    /// <returns>The block; <c>null</c> if there is none any more.</returns>
    ValueTask<AccountBlock?> GetLoginBlockAsync(string loginName, string? address, string? device, DateTime now);

    /// <summary>Gets the block of a character.</summary>
    /// <param name="characterName">The name of the character.</param>
    /// <param name="now">The present time.</param>
    /// <returns>The block; <c>null</c> if there is none any more.</returns>
    ValueTask<AccountBlock?> GetCharacterBlockAsync(string characterName, DateTime now);

    /// <summary>Gets what prevents somebody from chatting.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="characterName">The name of the character, if one is played.</param>
    /// <param name="now">The present time.</param>
    /// <returns>The block; <c>null</c> if there is none any more.</returns>
    ValueTask<AccountBlock?> GetMuteAsync(string loginName, string? characterName, DateTime now);

    /// <summary>Determines whether there were blocks of an account or a character, but all of them ran out.</summary>
    /// <param name="kind">The kind: <see cref="BlockKind.Account"/> or <see cref="BlockKind.Character"/>.</param>
    /// <param name="name">The name.</param>
    /// <param name="now">The present time.</param>
    /// <returns><c>false</c> if one still counts, or if there never was one.</returns>
    ValueTask<bool> HasOnlyEndedAsync(BlockKind kind, string name, DateTime now);

    /// <summary>Determines whether an account was deleted in the administration. Only there it can come back.</summary>
    /// <param name="loginName">The login name.</param>
    /// <returns><c>true</c> if so.</returns>
    ValueTask<bool> IsDeletedAsync(string loginName);

    /// <summary>Makes what a player is told about a block.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The notice.</returns>
    BlockNotice CreateNotice(AccountBlock block);

    /// <summary>Blocks somebody, unless an active block already exists for the same key.</summary>
    /// <param name="name">The login name, the name of the character, the address or the device.</param>
    /// <param name="block">The block.</param>
    /// <param name="now">The present time.</param>
    /// <returns>The task.</returns>
    ValueTask AddAsync(string name, AccountBlock block, DateTime now);

    /// <summary>Appends a block record to the multi-ban list for the key without replacing existing active blocks.</summary>
    /// <param name="name">The login name, the name of the character, the address or the device.</param>
    /// <param name="block">The block.</param>
    /// <param name="now">The present time.</param>
    /// <returns>The task.</returns>
    ValueTask AddRecordAsync(string name, AccountBlock block, DateTime now) => this.AddAsync(name, block, now);

    /// <summary>Lifts a specific block record for the given key.</summary>
    /// <param name="kind">The block kind.</param>
    /// <param name="name">The login name, character name, address, or device.</param>
    /// <param name="block">The exact block record to remove.</param>
    /// <returns>The task.</returns>
    ValueTask RemoveAsync(BlockKind kind, string name, AccountBlock block) => default;

    /// <summary>Lifts a moderation record early while preserving its audit history. Both actor and reason are required.</summary>
    /// <param name="kind">The block kind.</param>
    /// <param name="name">The login name, character name, address, or device.</param>
    /// <param name="block">The record to lift.</param>
    /// <param name="liftedBy">The name of who lifted the record (required, non-blank).</param>
    /// <param name="liftReason">The reason for lifting early (required, non-blank).</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <returns><c>true</c> if a matching unlifted record was found and lifted; otherwise <c>false</c>.</returns>
    ValueTask<bool> LiftAsync(BlockKind kind, string name, AccountBlock block, string liftedBy, string liftReason, DateTime nowUtc) => new(false);

    /// <summary>Gets all moderation records (active, expired, and lifted) for the given key.</summary>
    /// <param name="kind">The block kind.</param>
    /// <param name="name">The login name, character name, address, or device.</param>
    /// <returns>All stored records for the key.</returns>
    ValueTask<IReadOnlyList<AccountBlock>> GetAllRecordsAsync(BlockKind kind, string name)
        => new(Array.Empty<AccountBlock>());

    /// <summary>Registers a callback invoked when an active login/entry ban is issued so running sessions are closed.</summary>
    /// <param name="kicker">The callback receiving the issued ban event.</param>
    void RegisterSessionKicker(Func<ModerationBanIssued, ValueTask> kicker)
    {
    }

    /// <summary>Refreshes shared cross-season account bans and notifies session kickers for any newly active bans.</summary>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <returns>The task.</returns>
    ValueTask CheckSharedAccountBansAsync(DateTime nowUtc) => default;

    /// <summary>Gets all currently active blocks for the given key.</summary>
    /// <param name="kind">The block kind.</param>
    /// <param name="name">The login name, character name, address, or device.</param>
    /// <param name="now">The present time.</param>
    /// <returns>The active blocks.</returns>
    ValueTask<IReadOnlyList<AccountBlock>> GetActiveBlocksAsync(BlockKind kind, string name, DateTime now)
        => new(Array.Empty<AccountBlock>());

    /// <summary>Gets the longest remaining active block (permanent preferred over timed) for the given key.</summary>
    /// <param name="kind">The block kind.</param>
    /// <param name="name">The login name, character name, address, or device.</param>
    /// <param name="now">The present time.</param>
    /// <returns>The longest active block, or <c>null</c> if none remain active.</returns>
    ValueTask<AccountBlock?> GetLongestActiveBlockAsync(BlockKind kind, string name, DateTime now)
        => new((AccountBlock?)null);

    /// <summary>Marks an account login name as deleted so it cannot be unbanned via chat commands or reused.</summary>
    /// <param name="loginName">The login name.</param>
    /// <returns>The task.</returns>
    ValueTask MarkDeletedAsync(string loginName) => default;
}
