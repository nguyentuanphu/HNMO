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

    /// <summary>Blocks somebody, unless the same is blocked already.</summary>
    /// <param name="name">The login name, the name of the character, the address or the device.</param>
    /// <param name="block">The block.</param>
    /// <param name="now">The present time.</param>
    /// <returns>The task.</returns>
    ValueTask AddAsync(string name, AccountBlock block, DateTime now);
}
