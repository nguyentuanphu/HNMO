// <copyright file="AccountBlocks.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Collections.Concurrent;
using System.Text.Encodings.Web;
using System.Text.Json;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Limits;

/// <summary>Stands in for the ban list of the moderation.</summary>
/// <remarks>Missing: the blocks are only known until this process ends, and only in it.</remarks>
public sealed class AccountBlocks : IAccountBlocks
{
    private static readonly JsonSerializerOptions JsonOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private readonly ConcurrentDictionary<(BlockKind Kind, string Name), List<AccountBlock>> _blocks = new();
    private readonly ConcurrentDictionary<string, byte> _deletedNames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets the list which all servers of this process use.</summary>
    public static AccountBlocks Instance { get; } = new();

    /// <summary>Recalculates the account state implied by the longest remaining active account block.</summary>
    /// <param name="longestActiveBlock">The longest remaining active block, or <c>null</c> if none remain.</param>
    /// <returns><see cref="AccountState.Normal"/> when none remain, <see cref="AccountState.Banned"/> for a permanent block, or <see cref="AccountState.TemporarilyBanned"/> for a timed block.</returns>
    public static AccountState RecalculateAccountState(AccountBlock? longestActiveBlock)
        => longestActiveBlock switch
        {
            null => AccountState.Normal,
            { End: null } => AccountState.Banned,
            _ => AccountState.TemporarilyBanned,
        };

    /// <inheritdoc />
    public ValueTask<AccountBlock?> GetLoginBlockAsync(string loginName, string? address, string? device, DateTime now)
        => new(this.Find(BlockKind.Account, loginName, now) ?? this.Find(BlockKind.Address, address, now) ?? this.Find(BlockKind.Device, device, now));

    /// <inheritdoc />
    public ValueTask<AccountBlock?> GetCharacterBlockAsync(string characterName, DateTime now) => new(this.Find(BlockKind.Character, characterName, now));

    /// <inheritdoc />
    public ValueTask<AccountBlock?> GetMuteAsync(string loginName, string? characterName, DateTime now)
        => new(this.Find(BlockKind.AccountMute, loginName, now) ?? this.Find(BlockKind.CharacterMute, characterName, now));

    /// <inheritdoc />
    public ValueTask<bool> HasOnlyEndedAsync(BlockKind kind, string name, DateTime now)
    {
        if (!this._blocks.TryGetValue(GetKey(kind, name), out var list))
        {
            return new(false);
        }

        lock (list)
        {
            return new(list.Count > 0 && !list.Any(b => IsActive(b, now)));
        }
    }

    /// <inheritdoc />
    public ValueTask<bool> IsDeletedAsync(string loginName) => new(this._deletedNames.ContainsKey(loginName));

    /// <inheritdoc />
    public ValueTask MarkDeletedAsync(string loginName)
    {
        this.MarkDeleted(loginName);
        return default;
    }

    /// <summary>Marks an account login name as deleted so it cannot be unbanned via chat commands or reused.</summary>
    /// <param name="loginName">The login name.</param>
    public void MarkDeleted(string loginName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(loginName);
        this._deletedNames.TryAdd(loginName, 0);
    }

    /// <inheritdoc />
    public BlockNotice CreateNotice(AccountBlock block)
    {
        var json = JsonSerializer.Serialize(new { kind = block.Kind.ToString(), reasonEn = block.Reason, reasonVi = block.VietnameseReason, end = block.End }, JsonOptions);

        // The list of HNMO also has texts for the others.
        return block is { Kind: BlockKind.Character, End: null }
            ? new(json, $"Character is banned (Permanent). Reason: {block.Reason}", $"Nhân vật đang bị khóa (Vĩnh viễn). Lý do: {block.VietnameseReason}")
            : new(json, block.Reason, block.VietnameseReason);
    }

    /// <inheritdoc />
    public ValueTask AddAsync(string name, AccountBlock block, DateTime now)
    {
        var list = this._blocks.GetOrAdd(GetKey(block.Kind, name), _ => []);
        lock (list)
        {
            if (!list.Any(b => IsActive(b, now)))
            {
                list.Add(block);
            }
        }

        return default;
    }

    /// <inheritdoc />
    public ValueTask AddRecordAsync(string name, AccountBlock block, DateTime now)
    {
        var list = this._blocks.GetOrAdd(GetKey(block.Kind, name), _ => []);
        lock (list)
        {
            if (!list.Contains(block))
            {
                list.Add(block);
            }
        }

        return default;
    }

    /// <inheritdoc />
    public ValueTask RemoveAsync(BlockKind kind, string name, AccountBlock block)
    {
        if (this._blocks.TryGetValue(GetKey(kind, name), out var list))
        {
            lock (list)
            {
                list.Remove(block);
            }
        }

        return default;
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<AccountBlock>> GetActiveBlocksAsync(BlockKind kind, string name, DateTime now)
    {
        if (!this._blocks.TryGetValue(GetKey(kind, name), out var list))
        {
            return new(Array.Empty<AccountBlock>());
        }

        lock (list)
        {
            return new(list.Where(b => IsActive(b, now)).ToArray());
        }
    }

    /// <inheritdoc />
    public ValueTask<AccountBlock?> GetLongestActiveBlockAsync(BlockKind kind, string name, DateTime now)
        => new(this.Find(kind, name, now));

    private static bool IsActive(AccountBlock block, DateTime now) => block.End is not { } end || end > now;

    private static (BlockKind Kind, string Name) GetKey(BlockKind kind, string name) => (kind, name.ToUpperInvariant());

    private static AccountBlock? PickLongestActive(List<AccountBlock> list, DateTime now)
    {
        AccountBlock? best = null;
        foreach (var block in list)
        {
            if (!IsActive(block, now))
            {
                continue;
            }

            if (best is null)
            {
                best = block;
                continue;
            }

            if (block.End is null)
            {
                best = block;
                break;
            }

            if (best.End is { } bestEnd && block.End.Value > bestEnd)
            {
                best = block;
            }
        }

        return best;
    }

    private AccountBlock? Find(BlockKind kind, string? name, DateTime now)
    {
        if (name is null || !this._blocks.TryGetValue(GetKey(kind, name), out var list))
        {
            return null;
        }

        lock (list)
        {
            return PickLongestActive(list, now);
        }
    }
}
