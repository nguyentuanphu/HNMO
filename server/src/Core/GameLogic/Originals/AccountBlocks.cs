// <copyright file="AccountBlocks.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// Tracks all six moderation record kinds (account login, character entry, account mute, character mute,
/// network address, and device) with host-keyed HMAC-SHA256 digests for addresses/devices, EN/VI notices
/// containing host-timezone and UTC expiry times, audit-preserving early lifts, immediate read-time expiry,
/// cross-season shared account bans, and live session-kick hooks.
/// </summary>
public sealed class AccountBlocks : IAccountBlocks
{
    /// <summary>Default section key inside <see cref="IHnmoStateStore"/>.</summary>
    public const string SectionKey = "accountBlocks";

    /// <summary>Default section key inside the cross-season shared account-ban store.</summary>
    public const string SharedAccountBansSectionKey = "sharedAccountBans";

    /// <summary>Default file name for cross-season shared account login bans under <c>save/</c>.</summary>
    public const string DefaultSharedAccountBansFileName = "hnmo-account-bans.json";

    /// <summary>Default file name for the host-local HMAC-SHA256 key under <c>save/</c>.</summary>
    public const string DefaultHmacKeyFileName = "moderation-hmac.key";

    /// <summary>Default host time zone identifier (matching the repository convention).</summary>
    public const string DefaultHostTimeZoneId = "Australia/Sydney";

    /// <summary>Interval for checking shared cross-season account bans against online sessions.</summary>
    public static readonly TimeSpan SharedAccountBanCheckInterval = TimeSpan.FromSeconds(15);

    private const string DigestPrefix = "hmac256:";
    private const int HmacKeyByteLength = 32;

    private static readonly JsonSerializerOptions JsonOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly ConcurrentDictionary<(BlockKind Kind, string Key), List<AccountBlock>> _blocks = new();
    private readonly ConcurrentDictionary<string, byte> _deletedNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<(string AccountKey, AccountBlock Block), byte> _pendingSharedAccountKicks = new();
    private readonly List<Func<ModerationBanIssued, ValueTask>> _sessionKickers = [];
    private readonly Lock _kickerGate = new();
    private readonly IHnmoStateStore? _stateStore;
    private readonly string? _fileName;
    private readonly IHnmoStateStore? _sharedAccountBanStore;
    private readonly string? _sharedAccountBanFileName;
    private readonly byte[]? _hmacKey;
    private readonly string? _keyId;
    private readonly bool _isHostKeyInvalid;
    private readonly ILogger? _logger;
    private readonly Lock _persistGate = new();

    /// <summary>Initializes a new in-memory <see cref="AccountBlocks"/> instance.</summary>
    public AccountBlocks()
        : this(null, null)
    {
    }

    /// <summary>Initializes a new <see cref="AccountBlocks"/> instance optionally persisted via <paramref name="stateStore"/>.</summary>
    /// <param name="stateStore">Optional backing state store; when <c>null</c> or <paramref name="fileName"/> is blank, operates in memory only.</param>
    /// <param name="fileName">Optional state file name or rooted path.</param>
    /// <param name="sharedAccountBanStore">Optional cross-season state store used to share <see cref="BlockKind.Account"/> bans across all seasons.</param>
    /// <param name="sharedAccountBanFileName">Optional file name or rooted path for the shared cross-season account-ban store.</param>
    /// <param name="hmacKeyPath">Optional explicit path for the host-local HMAC-SHA256 key file.</param>
    /// <param name="logger">Optional logger notified on load when active address/device records cannot be checked with the current host key.</param>
    public AccountBlocks(
        IHnmoStateStore? stateStore,
        string? fileName,
        IHnmoStateStore? sharedAccountBanStore = null,
        string? sharedAccountBanFileName = null,
        string? hmacKeyPath = null,
        ILogger? logger = null)
    {
        this._stateStore = stateStore;
        this._fileName = string.IsNullOrWhiteSpace(fileName) ? null : fileName;
        this._sharedAccountBanStore = sharedAccountBanStore;
        this._sharedAccountBanFileName = string.IsNullOrWhiteSpace(sharedAccountBanFileName) ? null : sharedAccountBanFileName;
        var (key, isInvalid, keyPath, actualLength) = LoadOrCreateHostKey(this._stateStore, this._fileName, hmacKeyPath);
        this._hmacKey = key;
        this._isHostKeyInvalid = isInvalid;
        this._keyId = key is null ? null : ComputeKeyId(key);
        this._logger = logger;
        if (this._isHostKeyInvalid)
        {
            this._logger?.LogError(
                "Host moderation HMAC key file '{KeyPath}' is invalid or corrupt (length {ActualLength}, expected {ExpectedLength}). The file was kept untouched; address and device entries cannot be verified until the operator repairs it.",
                keyPath,
                actualLength,
                HmacKeyByteLength);
        }

        this.LoadFromStore();
        this.RefreshSharedAccountBans(queueNewActiveForKick: false, DateTime.UtcNow);
    }

    /// <summary>Gets the shared process-wide block list.</summary>
    public static AccountBlocks Instance { get; } = new();

    /// <summary>Gets the short non-secret fingerprint of the current host HMAC key, or <c>null</c> when the key file is invalid or corrupt.</summary>
    public string? KeyId => this._keyId;

    /// <summary>Gets a value indicating whether the configured host HMAC key file was invalid or corrupt and kept untouched.</summary>
    public bool IsHostKeyInvalid => this._isHostKeyInvalid;

    /// <summary>Gets or sets the configured host time zone identifier used in player-facing ban notices.</summary>
    public string HostTimeZoneId { get; set; } = DefaultHostTimeZoneId;

    /// <summary>Creates a persistent <see cref="AccountBlocks"/> backed by <see cref="HnmoStateStore"/>.</summary>
    /// <param name="fileName">The state file name or path.</param>
    /// <param name="stateStore">Optional custom state store; defaults to <see cref="HnmoStateStore.Shared"/>.</param>
    /// <param name="sharedAccountBanStore">Optional cross-season state store for shared <see cref="BlockKind.Account"/> bans.</param>
    /// <param name="sharedAccountBanFileName">Optional file name or rooted path for the shared cross-season account-ban store.</param>
    /// <param name="hmacKeyPath">Optional explicit path for the host-local HMAC-SHA256 key file.</param>
    /// <param name="logger">Optional logger notified on load when active address/device records cannot be checked with the current host key.</param>
    /// <returns>The hydrated persistent block list.</returns>
    public static AccountBlocks CreatePersistent(
        string fileName = HnmoSaveFolder.DefaultStateFileName,
        IHnmoStateStore? stateStore = null,
        IHnmoStateStore? sharedAccountBanStore = null,
        string? sharedAccountBanFileName = null,
        string? hmacKeyPath = null,
        ILogger? logger = null)
        => new(stateStore ?? HnmoStateStore.Shared, fileName, sharedAccountBanStore, sharedAccountBanFileName, hmacKeyPath, logger);

    /// <summary>Computes a short non-secret SHA-256 fingerprint for a host HMAC key.</summary>
    /// <param name="key">The raw host key bytes.</param>
    /// <returns>An 8-character lowercase hexadecimal fingerprint exposing no key material.</returns>
    public static string ComputeKeyId(ReadOnlySpan<byte> key)
        => Convert.ToHexStringLower(SHA256.HashData(key))[..8];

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

    /// <summary>Resolves the host time zone using the configured ID, falling back to Sydney then UTC.</summary>
    /// <param name="configuredId">Optional configured IANA or Windows time zone ID.</param>
    /// <returns>The resolved <see cref="TimeZoneInfo"/>.</returns>
    public static TimeZoneInfo ResolveHostTimeZone(string? configuredId)
    {
        if (!string.IsNullOrWhiteSpace(configuredId) && TryFindTimeZone(configuredId.Trim()) is { } explicitTz)
        {
            return explicitTz;
        }

        return TryFindTimeZone("Australia/Sydney")
            ?? TryFindTimeZone("AUS Eastern Standard Time")
            ?? TimeZoneInfo.Utc;
    }

    /// <inheritdoc />
    public void RegisterSessionKicker(Func<ModerationBanIssued, ValueTask> kicker)
    {
        ArgumentNullException.ThrowIfNull(kicker);
        lock (this._kickerGate)
        {
            this._sessionKickers.Add(kicker);
        }
    }

    /// <inheritdoc />
    public ValueTask<AccountBlock?> GetLoginBlockAsync(string loginName, string? address, string? device, DateTime now)
    {
        this.RefreshSharedAccountBans();
        return new(this.Find(BlockKind.Account, loginName, now) ?? this.Find(BlockKind.Address, address, now) ?? this.Find(BlockKind.Device, device, now));
    }

    /// <inheritdoc />
    public ValueTask<AccountBlock?> GetCharacterBlockAsync(string characterName, DateTime now)
        => new(this.Find(BlockKind.Character, characterName, now));

    /// <inheritdoc />
    public ValueTask<AccountBlock?> GetMuteAsync(string loginName, string? characterName, DateTime now)
        => new(this.Find(BlockKind.AccountMute, loginName, now) ?? this.Find(BlockKind.CharacterMute, characterName, now));

    /// <inheritdoc />
    public ValueTask<bool> HasOnlyEndedAsync(BlockKind kind, string name, DateTime now)
    {
        if (kind == BlockKind.Account)
        {
            this.RefreshSharedAccountBans();
        }

        if (!this._blocks.TryGetValue(this.GetKey(kind, name), out var list))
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
        ArgumentNullException.ThrowIfNull(block);
        var tz = ResolveHostTimeZone(this.HostTimeZoneId);
        var (labelEn, labelVi) = GetKindLabels(block.Kind);
        string? endUtcIso = null;
        string? endHostText = null;
        string text;
        string viText;

        if (block.End is { } end)
        {
            var utcEnd = ToUtc(end);
            var localEnd = TimeZoneInfo.ConvertTimeFromUtc(utcEnd, tz);
            endUtcIso = utcEnd.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            endHostText = $"{localEnd.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)} ({tz.Id})";
            text = $"{labelEn} (Until {endHostText} / {endUtcIso}). Reason: {block.Reason}";
            viText = $"{labelVi} (Đến {endHostText} / {endUtcIso}). Lý do: {block.VietnameseReason}";
        }
        else
        {
            text = $"{labelEn} (Permanent). Reason: {block.Reason}";
            viText = $"{labelVi} (Vĩnh viễn). Lý do: {block.VietnameseReason}";
        }

        // Keep kind, reasonEn, reasonVi, end as the leading JSON fields for existing client/test compatibility.
        var json = JsonSerializer.Serialize(
            new
            {
                kind = block.Kind.ToString(),
                reasonEn = block.Reason,
                reasonVi = block.VietnameseReason,
                end = block.End,
                endUtc = endUtcIso,
                endHost = endHostText,
                hostTimeZone = tz.Id,
                issuedBy = block.Issuer,
                issuedAtUtc = block.IssuedAtUtc == default ? (DateTime?)null : ToUtc(block.IssuedAtUtc),
            },
            JsonOptions);

        return new(json, text, viText);
    }

    /// <inheritdoc />
    public async ValueTask CheckSharedAccountBansAsync(DateTime nowUtc)
    {
        this.RefreshSharedAccountBans(queueNewActiveForKick: true, nowUtc);
        if (this._pendingSharedAccountKicks.IsEmpty)
        {
            return;
        }

        foreach (var entry in this._pendingSharedAccountKicks.Keys.ToArray())
        {
            if (!this._pendingSharedAccountKicks.TryRemove(entry, out _))
            {
                continue;
            }

            if (IsActive(entry.Block, nowUtc))
            {
                await this.NotifySessionKickersAsync(BlockKind.Account, entry.AccountKey, entry.Block).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask AddAsync(string name, AccountBlock block, DateTime now)
    {
        this.EnsureKeyUsableForWrite(block.Kind);
        var added = false;
        var stored = this.StampKeyId(block);
        var key = this.GetKey(stored.Kind, name);
        var list = this._blocks.GetOrAdd(key, _ => []);
        lock (list)
        {
            if (!list.Any(b => IsActive(b, now)))
            {
                list.Add(stored);
                added = true;
            }
        }

        if (added)
        {
            this.PersistToStore();
            if (stored.Kind == BlockKind.Account)
            {
                this.PersistSharedAccountRecords(key.Key);
            }

            if (IsActive(stored, now))
            {
                await this.NotifySessionKickersAsync(stored.Kind, key.Key, stored).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask AddRecordAsync(string name, AccountBlock block, DateTime now)
    {
        this.EnsureKeyUsableForWrite(block.Kind);
        var added = false;
        var stored = this.StampKeyId(block);
        var key = this.GetKey(stored.Kind, name);
        var list = this._blocks.GetOrAdd(key, _ => []);
        lock (list)
        {
            if (!list.Contains(stored))
            {
                list.Add(stored);
                added = true;
            }
        }

        if (added)
        {
            this.PersistToStore();
            if (stored.Kind == BlockKind.Account)
            {
                this.PersistSharedAccountRecords(key.Key);
            }

            if (IsActive(stored, now))
            {
                await this.NotifySessionKickersAsync(stored.Kind, key.Key, stored).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public ValueTask RemoveAsync(BlockKind kind, string name, AccountBlock block)
    {
        var removed = false;
        var key = this.GetKey(kind, name);
        if (this._blocks.TryGetValue(key, out var list))
        {
            lock (list)
            {
                var idx = list.FindIndex(existing => MatchesRecord(existing, block));
                if (idx >= 0)
                {
                    list.RemoveAt(idx);
                    removed = true;
                }
            }
        }

        if (removed)
        {
            this.PersistToStore();
            if (kind == BlockKind.Account)
            {
                this.PersistSharedAccountRecords(key.Key);
            }
        }

        return default;
    }

    /// <inheritdoc />
    public ValueTask<bool> LiftAsync(BlockKind kind, string name, AccountBlock block, string liftedBy, string liftReason, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentException.ThrowIfNullOrWhiteSpace(liftedBy);
        ArgumentException.ThrowIfNullOrWhiteSpace(liftReason);

        var lifted = false;
        if (kind == BlockKind.Account)
        {
            this.RefreshSharedAccountBans();
        }

        var key = this.GetKey(kind, name);
        if (this._blocks.TryGetValue(key, out var list))
        {
            lock (list)
            {
                var idx = list.FindIndex(existing => !existing.IsLifted && MatchesRecord(existing, block));
                if (idx >= 0)
                {
                    list[idx] = list[idx] with
                    {
                        LiftedBy = liftedBy.Trim(),
                        LiftReason = liftReason.Trim(),
                        LiftedAtUtc = ToUtc(nowUtc),
                    };
                    lifted = true;
                }
            }
        }

        if (lifted)
        {
            this.PersistToStore();
            if (kind == BlockKind.Account)
            {
                this.PersistSharedAccountRecords(key.Key);
            }
        }

        return new(lifted);
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<AccountBlock>> GetActiveBlocksAsync(BlockKind kind, string name, DateTime now)
    {
        if (kind == BlockKind.Account)
        {
            this.RefreshSharedAccountBans();
        }

        if (!this._blocks.TryGetValue(this.GetKey(kind, name), out var list))
        {
            return new(Array.Empty<AccountBlock>());
        }

        lock (list)
        {
            return new(list.Where(b => IsActive(b, now)).ToArray());
        }
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<AccountBlock>> GetAllRecordsAsync(BlockKind kind, string name)
    {
        if (kind == BlockKind.Account)
        {
            this.RefreshSharedAccountBans();
        }

        if (!this._blocks.TryGetValue(this.GetKey(kind, name), out var list))
        {
            return new(Array.Empty<AccountBlock>());
        }

        lock (list)
        {
            return new(list.ToArray());
        }
    }

    /// <inheritdoc />
    public ValueTask<AccountBlock?> GetLongestActiveBlockAsync(BlockKind kind, string name, DateTime now)
    {
        if (kind == BlockKind.Account)
        {
            this.RefreshSharedAccountBans();
        }

        return new(this.Find(kind, name, now));
    }

    /// <summary>Determines whether an active address or device entry cannot be verified with the current host key.</summary>
    /// <param name="block">The moderation record.</param>
    /// <param name="now">Optional UTC reference time; defaults to <see cref="DateTime.UtcNow"/>.</param>
    /// <returns><c>true</c> if the record is an active address/device entry whose stored <see cref="AccountBlock.KeyId"/> is missing or does not match <see cref="KeyId"/>.</returns>
    public bool CannotVerifyWithCurrentKey(AccountBlock block, DateTime? now = null)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (!IsHashedKind(block.Kind) || !IsActive(block, now ?? DateTime.UtcNow))
        {
            return false;
        }

        return this._isHostKeyInvalid
            || string.IsNullOrEmpty(this._keyId)
            || string.IsNullOrEmpty(block.KeyId)
            || !string.Equals(block.KeyId, this._keyId, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Formats one clear operator-facing line for a moderation record, including a warning when an active address/device entry can no longer be checked with the current host key.</summary>
    /// <param name="block">The moderation record.</param>
    /// <param name="vietnamese">Whether to format in Vietnamese instead of English.</param>
    /// <param name="now">Optional UTC reference time; defaults to <see cref="DateTime.UtcNow"/>.</param>
    /// <returns>The formatted summary line.</returns>
    public string FormatOperatorLine(AccountBlock block, bool vietnamese = false, DateTime? now = null)
    {
        ArgumentNullException.ThrowIfNull(block);
        var effectiveNow = now ?? DateTime.UtcNow;
        var (labelEn, labelVi) = GetKindLabels(block.Kind);
        var kindLabel = vietnamese ? labelVi : labelEn;
        var status = block.IsLifted
            ? (vietnamese ? "Đã gỡ" : "Lifted")
            : (block.End is { } end && end <= effectiveNow
                ? (vietnamese ? "Hết hạn" : "Expired")
                : (vietnamese ? "Đang hiệu lực" : "Active"));
        var expiry = block.End is { } endUtc
            ? ToUtc(endUtc).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)
            : (vietnamese ? "Vĩnh viễn" : "Permanent");
        var reason = vietnamese ? block.VietnameseReason : block.Reason;
        var line = $"{kindLabel} [{status}] ({expiry}) - {block.Issuer}: {reason}";
        if (this.CannotVerifyWithCurrentKey(block, effectiveNow))
        {
            var warning = this._isHostKeyInvalid
                ? (vietnamese
                    ? "[KHÔNG THỂ KIỂM TRA — tệp khóa máy chủ không hợp lệ/bị hỏng; được giữ nguyên]"
                    : "[UNVERIFIABLE — can't verify: host key file is invalid/corrupt; kept untouched]")
                : (vietnamese
                    ? "[KHÔNG THỂ KIỂM TRA — khóa máy chủ đã đổi hoặc bị mất; mục này không còn khớp nữa]"
                    : "[UNVERIFIABLE — host key changed or lost; this entry can no longer match]");
            return $"{line} {warning}";
        }

        return line;
    }

    /// <summary>Returns operator-facing summary lines for all stored moderation records, flagging any active address/device entries whose host key changed or was lost.</summary>
    /// <param name="vietnamese">Whether to format in Vietnamese instead of English.</param>
    /// <param name="now">Optional UTC reference time; defaults to <see cref="DateTime.UtcNow"/>.</param>
    /// <returns>The formatted operator summary lines.</returns>
    public IReadOnlyList<string> GetOperatorSummaryLines(bool vietnamese = false, DateTime? now = null)
    {
        this.RefreshSharedAccountBans();
        var effectiveNow = now ?? DateTime.UtcNow;
        var lines = new List<string>();
        foreach (var ((kind, storedKey), list) in this._blocks.OrderBy(e => e.Key.Kind).ThenBy(e => e.Key.Key, StringComparer.OrdinalIgnoreCase))
        {
            lock (list)
            {
                foreach (var block in list)
                {
                    var target = IsHashedKind(kind) && storedKey.Length > 20 ? storedKey[..20] + "…" : storedKey;
                    lines.Add($"{target} | {this.FormatOperatorLine(block, vietnamese, effectiveNow)}");
                }
            }
        }

        return lines;
    }

    /// <summary>Computes the stored key (host-keyed HMAC-SHA256 digest for addresses and devices; normalized upper-case name otherwise).</summary>
    /// <param name="kind">The block kind.</param>
    /// <param name="rawValue">The raw target value.</param>
    /// <returns>The storage key.</returns>
    internal string GetStorageKey(BlockKind kind, string rawValue) => this.GetKey(kind, rawValue).Key;

    private static bool IsHashedKind(BlockKind kind) => kind is BlockKind.Address or BlockKind.Device;

    private static bool IsActive(AccountBlock block, DateTime now)
        => !block.IsLifted && (block.End is not { } end || end > now);

    private static bool MatchesRecord(AccountBlock existing, AccountBlock candidate)
        => existing == candidate
            || (candidate.KeyId is null && existing with { KeyId = null } == candidate);

    private static DateTime ToUtc(DateTime value)
        => value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
        };

    private static (string En, string Vi) GetKindLabels(BlockKind kind) => kind switch
    {
        BlockKind.Account => ("Account login ban", "Khóa đăng nhập tài khoản"),
        BlockKind.Character => ("Character entry ban", "Khóa vào nhân vật"),
        BlockKind.AccountMute => ("Account chat mute", "Cấm chat tài khoản"),
        BlockKind.CharacterMute => ("Character chat mute", "Cấm chat nhân vật"),
        BlockKind.Address => ("Network address ban", "Khóa địa chỉ mạng"),
        BlockKind.Device => ("Device ban", "Khóa thiết bị"),
        _ => ("Moderation ban", "Lệnh xử phạt"),
    };

    private static TimeZoneInfo? TryFindTimeZone(string id)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (TimeZoneNotFoundException)
        {
            return null;
        }
        catch (InvalidTimeZoneException)
        {
            return null;
        }
    }

    private static (byte[]? Key, bool IsInvalid, string? Path, int ActualLength) LoadOrCreateHostKey(IHnmoStateStore? stateStore, string? fileName, string? explicitKeyPath)
    {
        string? resolvedPath = null;
        if (!string.IsNullOrWhiteSpace(explicitKeyPath))
        {
            resolvedPath = Path.GetFullPath(explicitKeyPath);
        }
        else if (stateStore is not null && !string.IsNullOrWhiteSpace(fileName))
        {
            var baseDir = Path.IsPathRooted(fileName)
                ? Path.GetDirectoryName(Path.GetFullPath(fileName))
                : HnmoSaveFolder.GetSaveRoot();
            if (!string.IsNullOrEmpty(baseDir))
            {
                resolvedPath = Path.Combine(baseDir, DefaultHmacKeyFileName);
            }
        }

        if (resolvedPath is null)
        {
            return (RandomNumberGenerator.GetBytes(HmacKeyByteLength), false, null, HmacKeyByteLength);
        }

        try
        {
            if (File.Exists(resolvedPath))
            {
                var existing = File.ReadAllBytes(resolvedPath);
                if (existing.Length == HmacKeyByteLength)
                {
                    return (existing, false, resolvedPath, existing.Length);
                }

                // Never overwrite a corrupt or wrong-length host key file; preserve it for operator recovery.
                return (null, true, resolvedPath, existing.Length);
            }

            var directory = Path.GetDirectoryName(resolvedPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var generated = RandomNumberGenerator.GetBytes(HmacKeyByteLength);
            var tempPath = $"{resolvedPath}.{Guid.NewGuid():N}.tmp";
            File.WriteAllBytes(tempPath, generated);
            try
            {
                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(tempPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }
            }
            catch (IOException)
            {
                // Best-effort permission tightening.
            }

            File.Move(tempPath, resolvedPath, overwrite: true);
            return (generated, false, resolvedPath, generated.Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (RandomNumberGenerator.GetBytes(HmacKeyByteLength), false, resolvedPath, 0);
        }
    }

    private static string NormalizeSensitiveTarget(BlockKind kind, string value)
    {
        var trimmed = value.Trim();
        if (kind == BlockKind.Address && IPAddress.TryParse(trimmed, out var parsed))
        {
            if (parsed.IsIPv4MappedToIPv6)
            {
                parsed = parsed.MapToIPv4();
            }

            return parsed.ToString().ToLowerInvariant();
        }

        return trimmed.ToUpperInvariant();
    }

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

    private static AccountBlock ToBlock(PersistedBlock entry)
        => new(entry.Reason, entry.VietnameseReason, entry.Issuer, entry.EndUtc)
        {
            Kind = entry.Kind,
            IssuedAtUtc = entry.IssuedAtUtc,
            LiftedBy = entry.LiftedBy,
            LiftedAtUtc = entry.LiftedAtUtc,
            LiftReason = entry.LiftReason,
            KeyId = entry.KeyId,
        };

    private static PersistedBlock ToPersisted(BlockKind kind, string storedKey, AccountBlock block)
        => new()
        {
            Kind = kind,
            Name = storedKey,
            Reason = block.Reason,
            VietnameseReason = block.VietnameseReason,
            Issuer = block.Issuer,
            EndUtc = block.End,
            IssuedAtUtc = block.IssuedAtUtc,
            LiftedBy = block.LiftedBy,
            LiftedAtUtc = block.LiftedAtUtc,
            LiftReason = block.LiftReason,
            KeyId = block.KeyId,
        };

    private AccountBlock StampKeyId(AccountBlock block)
        => IsHashedKind(block.Kind) && string.IsNullOrEmpty(block.KeyId)
            ? block with { KeyId = this._keyId }
            : block;

    private void EnsureKeyUsableForWrite(BlockKind kind)
    {
        if (IsHashedKind(kind) && this._isHostKeyInvalid)
        {
            throw new InvalidOperationException("Cannot add address or device moderation records while the host HMAC key file is invalid or corrupt; the existing file was kept untouched.");
        }
    }

    private (BlockKind Kind, string Key) GetKey(BlockKind kind, string name)
    {
        if (!IsHashedKind(kind))
        {
            return (kind, name.Trim().ToUpperInvariant());
        }

        if (name.StartsWith(DigestPrefix, StringComparison.Ordinal))
        {
            return (kind, name);
        }

        if (this._hmacKey is null)
        {
            return (kind, name.Trim());
        }

        return (kind, this.ComputeDigest(kind, name));
    }

    private string ComputeDigest(BlockKind kind, string rawValue)
    {
        var key = this._hmacKey ?? throw new InvalidOperationException("Host HMAC key is unavailable.");
        var normalized = NormalizeSensitiveTarget(kind, rawValue);
        var payload = Encoding.UTF8.GetBytes($"{(int)kind}:{normalized}");
        var mac = HMACSHA256.HashData(key, payload);
        return DigestPrefix + Convert.ToHexStringLower(mac);
    }

    private bool MatchesStoredKey(BlockKind kind, string storedKey, string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate) || (IsHashedKind(kind) && this._hmacKey is null))
        {
            return false;
        }

        var candidateKey = this.GetKey(kind, candidate).Key;
        var a = Encoding.UTF8.GetBytes(storedKey);
        var b = Encoding.UTF8.GetBytes(candidateKey);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    private AccountBlock? Find(BlockKind kind, string? name, DateTime now)
    {
        if (name is null || (IsHashedKind(kind) && this._hmacKey is null) || !this._blocks.TryGetValue(this.GetKey(kind, name), out var list))
        {
            return null;
        }

        lock (list)
        {
            return PickLongestActive(list, now);
        }
    }

    private async ValueTask NotifySessionKickersAsync(BlockKind kind, string storedKey, AccountBlock block)
    {
        if (kind is not (BlockKind.Account or BlockKind.Character or BlockKind.Address or BlockKind.Device))
        {
            return;
        }

        Func<ModerationBanIssued, ValueTask>[] kickers;
        lock (this._kickerGate)
        {
            if (this._sessionKickers.Count == 0)
            {
                return;
            }

            kickers = [.. this._sessionKickers];
        }

        var issued = new ModerationBanIssued(kind, block, candidate => this.MatchesStoredKey(kind, storedKey, candidate));
        foreach (var kicker in kickers)
        {
            try
            {
                await kicker(issued).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Session kick failure must not discard the stored moderation record.
            catch (Exception)
#pragma warning restore CA1031
            {
                // Best effort across registered servers.
            }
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

        var migratedRawSensitiveEntry = false;
        var unverifiableCount = 0;
        var nowUtc = DateTime.UtcNow;
        foreach (var entry in snapshot.Blocks)
        {
            if (string.IsNullOrWhiteSpace(entry.Name))
            {
                continue;
            }

            var block = ToBlock(entry);
            if (!this._isHostKeyInvalid && IsHashedKind(entry.Kind) && !entry.Name.StartsWith(DigestPrefix, StringComparison.Ordinal))
            {
                migratedRawSensitiveEntry = true;
                block = block with { KeyId = this._keyId };
            }

            var key = this.GetKey(entry.Kind, entry.Name);
            var list = this._blocks.GetOrAdd(key, _ => []);
            lock (list)
            {
                if (!list.Contains(block))
                {
                    list.Add(block);
                    if (this.CannotVerifyWithCurrentKey(block, nowUtc))
                    {
                        unverifiableCount++;
                    }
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

        if (migratedRawSensitiveEntry)
        {
            this.PersistToStore();
        }

        if (unverifiableCount > 0 && this._logger is not null && !this._isHostKeyInvalid)
        {
            this._logger.LogWarning(
                "{Count} active address/device moderation record(s) cannot be verified with the current host key ({KeyId}) because the key file was changed or lost.",
                unverifiableCount,
                this._keyId);
        }
    }

    private void RefreshSharedAccountBans() => this.RefreshSharedAccountBans(queueNewActiveForKick: true, DateTime.UtcNow);

    private void RefreshSharedAccountBans(bool queueNewActiveForKick, DateTime nowUtc)
    {
        if (this._sharedAccountBanStore is null || this._sharedAccountBanFileName is null)
        {
            return;
        }

        var snapshot = this._sharedAccountBanStore.Read<PersistedState>(this._sharedAccountBanFileName, SharedAccountBansSectionKey);
        if (snapshot is null)
        {
            return;
        }

        var sharedByAccount = new Dictionary<string, List<AccountBlock>>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in snapshot.Blocks)
        {
            if (entry.Kind != BlockKind.Account || string.IsNullOrWhiteSpace(entry.Name))
            {
                continue;
            }

            var upper = entry.Name.Trim().ToUpperInvariant();
            if (!sharedByAccount.TryGetValue(upper, out var accountList))
            {
                accountList = [];
                sharedByAccount[upper] = accountList;
            }

            var block = ToBlock(entry);
            if (!accountList.Contains(block))
            {
                accountList.Add(block);
            }
        }

        foreach (var existingKey in this._blocks.Keys.Where(k => k.Kind == BlockKind.Account && !sharedByAccount.ContainsKey(k.Key)).ToArray())
        {
            if (this._blocks.TryGetValue(existingKey, out var staleList))
            {
                lock (staleList)
                {
                    staleList.Clear();
                }
            }
        }

        foreach (var (accountKey, sharedList) in sharedByAccount)
        {
            var localList = this._blocks.GetOrAdd((BlockKind.Account, accountKey), _ => []);
            lock (localList)
            {
                if (queueNewActiveForKick)
                {
                    foreach (var block in sharedList)
                    {
                        if (IsActive(block, nowUtc) && !localList.Contains(block))
                        {
                            this._pendingSharedAccountKicks[(accountKey, block)] = 0;
                        }
                    }
                }

                localList.Clear();
                localList.AddRange(sharedList);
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
            foreach (var ((kind, storedKey), list) in this._blocks)
            {
                lock (list)
                {
                    foreach (var block in list)
                    {
                        records.Add(ToPersisted(kind, storedKey, block));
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

    private void PersistSharedAccountRecords(string accountKey)
    {
        if (this._sharedAccountBanStore is null || this._sharedAccountBanFileName is null)
        {
            return;
        }

        lock (this._persistGate)
        {
            var updatedForAccount = new List<PersistedBlock>();
            if (this._blocks.TryGetValue((BlockKind.Account, accountKey), out var list))
            {
                lock (list)
                {
                    foreach (var block in list)
                    {
                        updatedForAccount.Add(ToPersisted(BlockKind.Account, accountKey, block));
                    }
                }
            }

            this._sharedAccountBanStore.Update<PersistedState>(
                this._sharedAccountBanFileName,
                SharedAccountBansSectionKey,
                current =>
                {
                    var merged = current?.Blocks
                        .Where(b => !(b.Kind == BlockKind.Account && string.Equals(b.Name, accountKey, StringComparison.OrdinalIgnoreCase)))
                        .ToList() ?? [];
                    merged.AddRange(updatedForAccount);
                    return new PersistedState { Blocks = merged };
                });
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

        public DateTime IssuedAtUtc { get; set; }

        public string? LiftedBy { get; set; }

        public DateTime? LiftedAtUtc { get; set; }

        public string? LiftReason { get; set; }

        public string? KeyId { get; set; }
    }
}
