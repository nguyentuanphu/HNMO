// <copyright file="IAccountBlocks.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

/// <summary>Knows the accounts which can't log in for a while. They are the same for all realms which share their accounts.</summary>
public interface IAccountBlocks
{
    /// <summary>Gets the block of an account.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="now">The present time.</param>
    /// <returns>The block; <c>null</c> if there is none any more.</returns>
    ValueTask<AccountBlock?> GetAsync(string loginName, DateTime now);

    /// <summary>Blocks an account, unless it's blocked already.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="block">The block.</param>
    /// <param name="now">The present time.</param>
    /// <returns>The task.</returns>
    ValueTask AddAsync(string loginName, AccountBlock block, DateTime now);
}
