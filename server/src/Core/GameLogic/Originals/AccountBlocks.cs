// <copyright file="AccountBlocks.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Collections.Concurrent;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlugIns;

/// <summary>Tracks account, character, mute, address, and device blocks plus deleted-account marks, optionally backed by <see cref="IHnmoStateStore"/>.</summary>
public sealed class AccountBlocks : IAccountBlocks
{
    /// <summary>Default section key inside <see cref="IHnmoStateStore"/>.</summary>
    public const string SectionKey = "accountBlocks";

    private static readonly JsonSerializerOptions JsonOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly ConcurrentDictionary<(BlockKind Kind, string Name), List<AccountBlock>> _blocks = new();
    private readonly ConcurrentDictionary<string, byte> _deletedNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly IHnmoStateStore? _stateStore;
    private readonly string? _fileName;
    private readonly Lock _persistGate = new();

    /// <summary>Initializes a new in-memory <see cref="AccountBlocks"/> instance.</summary>
    public AccountBlocks()
        : this(null, null)
    {
    }

    /// <summary>Initializes a new <see cref="AccountBlocks"/> instance optionally persisted via <paramref name="stateStore"/>.</summary>
    /// <param name="stateStore">Optional backing state store; when <c>null</c> or <paramref name="fileName"/> is blank, operates in memory only.</param>
    /// <param name="fileName">Optional state file name or rooted path.</param>
    public AccountBlocks(IHnmoStateStore? stateStore, string? fileName)
    {
        this._stateStore = stateStore;
        this._fileName = string.IsNullOrWhiteSpace(fileName) ? null : fileName;
        this.LoadFromStore();
    }

    /// <summary>Gets the shared process-wide block list.</summary>
    public static AccountBlocks Instance { get; } = new();

    /// <summary>Creates a persistent <see cref="AccountBlocks"/> backed by <see cref="HnmoStateStore"/>.</summary>
    /// <param name="fileName">The state file name or path.</param>
    /// <param name="stateStore">Optional custom state store; defaults to <see cref="HnmoStateStore.Shared"/>.</param>
    /// <returns>The hydrated persistent block list.</returns>
    public static AccountBlocks CreatePersistent(string fileName = HnmoSaveFolder.DefaultStateFileName, IHnmoStateStore? stateStore = null)
        => new(stateStore ?? HnmoStateStore.Shared, fileName);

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
        if (this._deletedNames.TryAdd(loginName.ToUpperInvariant(), 0))
        {
            this.PersistToStore();
        }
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
        var added = false;
        var list = this._blocks.GetOrAdd(GetKey(block.Kind, name), _ => []);
        lock (list)
        {
            if (!list.Any(b => IsActive(b, now)))
            {
                list.Add(block);
                added = true;
            }
        }

        if (added)
        {
            this.PersistToStore();
        }

        return default;
    }

    /// <inheritdoc />
    public ValueTask AddRecordAsync(string name, AccountBlock block, DateTime now)
    {
        var added = false;
        var list = this._blocks.GetOrAdd(GetKey(block.Kind, name), _ => []);
        lock (list)
        {
            if (!list.Contains(block))
            {
                list.Add(block);
                added = true;
            }
        }

        if (added)
        {
            this.PersistToStore();
        }

        return default;
    }

    /// <inheritdoc />
    public ValueTask RemoveAsync(BlockKind kind, string name, AccountBlock block)
    {
        var removed = false;
        if (this._blocks.TryGetValue(GetKey(kind, name), out var list))
        {
            lock (list)
            {
                removed = list.Remove(block);
            }
        }

        if (removed)
        {
            this.PersistToStore();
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

    private void LoadFromStore()
    {
        if (this._stateStore is null || this._fileName is null)
        {
            return;
        }

        var snapshot = this._stateStore.Read<PersistedState>(this._fileName, SectionKey);
        if (snapshot is null)
        {
            return;
        }

        foreach (var entry in snapshot.Blocks)
        {
            if (string.IsNullOrWhiteSpace(entry.Name))
            {
                continue;
            }

            var block = new AccountBlock(entry.Reason, entry.VietnameseReason, entry.Issuer, entry.EndUtc)
            {
                Kind = entry.Kind,
            };
            var list = this._blocks.GetOrAdd(GetKey(entry.Kind, entry.Name), _ => []);
            lock (list)
            {
                if (!list.Contains(block))
                {
                    list.Add(block);
                }
            }
        }

        foreach (var deleted in snapshot.DeletedNames)
        {
            if (!string.IsNullOrWhiteSpace(deleted))
            {
                this._deletedNames.TryAdd(deleted.ToUpperInvariant(), 0);
            }
        }
    }

    private void PersistToStore()
    {
        if (this._stateStore is null || this._fileName is null)
        {
            return;
        }

        lock (this._persistGate)
        {
            var records = new List<PersistedBlock>();
            foreach (var ((kind, name), list) in this._blocks)
            {
                lock (list)
                {
                    foreach (var block in list)
                    {
                        records.Add(new PersistedBlock
                        {
                            Kind = kind,
                            Name = name,
                            Reason = block.Reason,
                            VietnameseReason = block.VietnameseReason,
                            Issuer = block.Issuer,
                            EndUtc = block.End,
                        });
                    }
                }
            }

            var deleted = this._deletedNames.Keys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
            this._stateStore.Update<PersistedState>(
                this._fileName,
                SectionKey,
                _ => new PersistedState { Blocks = records, DeletedNames = deleted });
        }
    }

    private sealed class PersistedState
    {
        public List<PersistedBlock> Blocks { get; set; } = [];

        public List<string> DeletedNames { get; set; } = [];
    }

    private sealed class PersistedBlock
    {
        public BlockKind Kind { get; set; }

        public string Name { get; set; } = string.Empty;

        public string Reason { get; set; } = string.Empty;

        public string VietnameseReason { get; set; } = string.Empty;

        public string Issuer { get; set; } = string.Empty;

        public DateTime? EndUtc { get; set; }
    }
}
