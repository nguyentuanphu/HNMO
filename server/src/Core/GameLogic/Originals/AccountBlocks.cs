// <copyright file="AccountBlocks.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Collections.Concurrent;
using System.Text.Encodings.Web;
using System.Text.Json;
using HNMO.GameLogic.Limits;

/// <summary>Stands in for the ban list of the moderation.</summary>
/// <remarks>Missing: the blocks are only known until this process ends, and only in it.</remarks>
public sealed class AccountBlocks : IAccountBlocks
{
    private static readonly JsonSerializerOptions JsonOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private readonly ConcurrentDictionary<(BlockKind Kind, string Name), AccountBlock> _blocks = new();

    /// <summary>Gets the list which all servers of this process use.</summary>
    public static AccountBlocks Instance { get; } = new();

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
        => new(this._blocks.TryGetValue(GetKey(kind, name), out var block) && !IsActive(block, now));

    /// <inheritdoc />
    public ValueTask<bool> IsDeletedAsync(string loginName) => default;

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
        this._blocks.AddOrUpdate(GetKey(block.Kind, name), block, (_, old) => IsActive(old, now) ? old : block);
        return default;
    }

    private static bool IsActive(AccountBlock block, DateTime now) => block.End is not { } end || end > now;

    private static (BlockKind Kind, string Name) GetKey(BlockKind kind, string name) => (kind, name.ToUpperInvariant());

    private AccountBlock? Find(BlockKind kind, string? name, DateTime now)
        => name is not null && this._blocks.TryGetValue(GetKey(kind, name), out var block) && IsActive(block, now) ? block : null;
}
