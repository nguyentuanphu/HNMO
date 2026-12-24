// <copyright file="AccountBlocks.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Collections.Concurrent;
using HNMO.GameLogic.Limits;

/// <summary>Stands in for the ban list of the moderation.</summary>
/// <remarks>Missing: the blocks are only known until this process ends, and only in it.</remarks>
public sealed class AccountBlocks : IAccountBlocks
{
    private readonly ConcurrentDictionary<string, AccountBlock> _blocks = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets the list which all servers of this process use.</summary>
    public static AccountBlocks Instance { get; } = new();

    /// <inheritdoc />
    public ValueTask<AccountBlock?> GetAsync(string loginName, DateTime now)
        => new(this._blocks.TryGetValue(loginName, out var block) && IsActive(block, now) ? block : null);

    /// <inheritdoc />
    public ValueTask AddAsync(string loginName, AccountBlock block, DateTime now)
    {
        this._blocks.AddOrUpdate(loginName, block, (_, old) => IsActive(old, now) ? old : block);
        return default;
    }

    private static bool IsActive(AccountBlock block, DateTime now) => block.End is not { } end || end > now;
}
