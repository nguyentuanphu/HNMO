// <copyright file="GmPermissionStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.GameLogic.PlugIns;

/// <summary>Persistent GM/staff permission store with per-character group grants, unlisted-staff policy, daily item quota, and bounded newest-first audit trail.</summary>
public sealed class GmPermissionStore
{
    /// <summary>Default section key inside <see cref="IHnmoStateStore"/>.</summary>
    public const string SectionKey = "gmPermissions";

    /// <summary>Maximum number of structured audit entries retained.</summary>
    public const int MaxAuditEntries = 200;

    /// <summary>Default page size when reading audit entries.</summary>
    public const int DefaultAuditPageSize = 100;

    /// <summary>Minimum allowed page size when reading audit entries.</summary>
    public const int MinAuditPageSize = 1;

    /// <summary>Maximum allowed page size when reading audit entries.</summary>
    public const int MaxAuditPageSize = 200;

    /// <summary>Maximum character length stored in <see cref="StaffCommandAuditEntry.ShortenedText"/>.</summary>
    public const int MaxShortenedTextLength = 120;

    private readonly ConcurrentDictionary<string, HashSet<GmPermission>> _delegatedPermissions = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, int> _dailyItemCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, StaffPermissionEntry> _staffByCharacter = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _hostAdmins = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<StaffCommandAuditEntry> _structuredAudit = [];
    private readonly List<string> _auditLog = [];
    private readonly IHnmoStateStore? _stateStore;
    private readonly string? _fileName;
    private readonly Lock _sync = new();
    private bool _refuseUnlistedStaff = true;

    /// <summary>Initializes a new in-memory <see cref="GmPermissionStore"/> instance.</summary>
    public GmPermissionStore()
        : this(null, null)
    {
    }

    /// <summary>Initializes a new <see cref="GmPermissionStore"/> optionally backed by <paramref name="stateStore"/>.</summary>
    /// <param name="stateStore">Optional persistent state store.</param>
    /// <param name="fileName">Optional state file name.</param>
    public GmPermissionStore(IHnmoStateStore? stateStore, string? fileName = null)
    {
        this._stateStore = stateStore;
        this._fileName = string.IsNullOrWhiteSpace(fileName) ? null : fileName;
        this.LoadFromStore();
    }

    /// <summary>Gets or sets the daily item creation limit for delegated GMs.</summary>
    public int DailyItemCreationLimit { get; set; } = 20;

    /// <summary>Gets or sets a value indicating whether staff characters not present on the list are refused (default <c>true</c>).</summary>
    public bool RefuseUnlistedStaff
    {
        get
        {
            lock (this._sync)
            {
                return this._refuseUnlistedStaff;
            }
        }

        set
        {
            lock (this._sync)
            {
                this._refuseUnlistedStaff = value;
                this.PersistLocked();
            }
        }
    }

    /// <summary>Gets the number of structured audit entries currently retained (up to <see cref="MaxAuditEntries"/>).</summary>
    public int AuditEntryCount
    {
        get
        {
            lock (this._sync)
            {
                return this._structuredAudit.Count;
            }
        }
    }

    /// <summary>Creates a persistent <see cref="GmPermissionStore"/> backed by <paramref name="stateStore"/>.</summary>
    /// <param name="fileName">The state file name.</param>
    /// <param name="stateStore">Optional state store; defaults to <see cref="HnmoStateStore.Shared"/>.</param>
    /// <returns>The initialized persistent store.</returns>
    public static GmPermissionStore CreatePersistent(string fileName, IHnmoStateStore? stateStore = null)
        => new(stateStore ?? HnmoStateStore.Shared, fileName);

    /// <summary>Safely shortens raw command text for the audit trail.</summary>
    /// <param name="rawText">The raw text.</param>
    /// <returns>A single-line string bounded to <see cref="MaxShortenedTextLength"/> characters.</returns>
    public static string ShortenText(string? rawText)
    {
        if (string.IsNullOrEmpty(rawText))
        {
            return string.Empty;
        }

        var normalized = rawText.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return normalized.Length <= MaxShortenedTextLength
            ? normalized
            : string.Concat(normalized.AsSpan(0, MaxShortenedTextLength - 3), "...");
    }

    /// <summary>Grants full host-administrator status to <paramref name="loginName"/>.</summary>
    /// <param name="loginName">The account login name.</param>
    public void AddHostAdmin(string loginName)
    {
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return;
        }

        lock (this._sync)
        {
            this._hostAdmins.Add(loginName.Trim());
        }
    }

    /// <summary>Grants <paramref name="permissions"/> to delegated GM <paramref name="loginName"/>.</summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="permissions">The permissions to grant.</param>
    public void SetDelegatedPermissions(string loginName, params GmPermission[] permissions)
    {
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return;
        }

        this._delegatedPermissions[loginName.Trim()] = [.. permissions];
    }

    /// <summary>Creates or updates a per-character staff permission entry.</summary>
    /// <param name="characterName">The staff character name (must not be blank).</param>
    /// <param name="account">The owning account login name.</param>
    /// <param name="groups">The granted permission groups.</param>
    /// <param name="fullAccess"><c>true</c> for full access to all groups.</param>
    /// <param name="updatedBy">The actor making the change.</param>
    /// <param name="updatedAtUtc">The UTC timestamp of the change.</param>
    /// <param name="note">Optional note.</param>
    /// <returns>A copy of the stored entry.</returns>
    public StaffPermissionEntry SetStaffPermissions(
        string characterName,
        string account,
        IEnumerable<GmPermission> groups,
        bool fullAccess,
        string updatedBy,
        DateTime updatedAtUtc,
        string? note = null)
    {
        if (string.IsNullOrWhiteSpace(characterName))
        {
            throw new ArgumentException("Staff character name must not be blank.", nameof(characterName));
        }

        var entry = new StaffPermissionEntry
        {
            CharacterName = characterName.Trim(),
            Account = account?.Trim() ?? string.Empty,
            FullAccess = fullAccess,
            Groups = groups is null ? [] : [.. groups],
            UpdatedBy = updatedBy?.Trim() ?? string.Empty,
            UpdatedAtUtc = updatedAtUtc.ToUniversalTime(),
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
        };

        lock (this._sync)
        {
            this._staffByCharacter[entry.CharacterName] = CloneEntry(entry);
            this.PersistLocked();
        }

        return entry;
    }

    /// <summary>Attempts to create or update a per-character staff permission entry, rejecting blank character names cleanly.</summary>
    /// <param name="characterName">The staff character name.</param>
    /// <param name="account">The owning account login name.</param>
    /// <param name="groups">The granted permission groups.</param>
    /// <param name="fullAccess"><c>true</c> for full access.</param>
    /// <param name="updatedBy">The actor making the change.</param>
    /// <param name="updatedAtUtc">The UTC timestamp of the change.</param>
    /// <param name="note">Optional note.</param>
    /// <param name="entry">The stored entry when successful.</param>
    /// <param name="error">Error code when rejected.</param>
    /// <returns><c>true</c> if stored; <c>false</c> otherwise.</returns>
    public bool TrySetStaffPermissions(
        string? characterName,
        string? account,
        IEnumerable<GmPermission>? groups,
        bool fullAccess,
        string? updatedBy,
        DateTime updatedAtUtc,
        string? note,
        out StaffPermissionEntry? entry,
        out string error)
    {
        if (string.IsNullOrWhiteSpace(characterName))
        {
            entry = null;
            error = "blankCharacterName";
            return false;
        }

        entry = this.SetStaffPermissions(characterName, account ?? string.Empty, groups ?? [], fullAccess, updatedBy ?? string.Empty, updatedAtUtc, note);
        error = string.Empty;
        return true;
    }

    /// <summary>Removes a staff entry by character name.</summary>
    /// <param name="characterName">The staff character name.</param>
    /// <returns><c>true</c> if removed; <c>false</c> if blank or not present.</returns>
    public bool RemoveStaff(string? characterName)
    {
        if (string.IsNullOrWhiteSpace(characterName))
        {
            return false;
        }

        lock (this._sync)
        {
            if (!this._staffByCharacter.Remove(characterName.Trim()))
            {
                return false;
            }

            this.PersistLocked();
            return true;
        }
    }

    /// <summary>Gets the stored staff entry for <paramref name="characterName"/>, if present.</summary>
    /// <param name="characterName">The staff character name.</param>
    /// <returns>A copy of the entry, or <c>null</c>.</returns>
    public StaffPermissionEntry? GetStaffEntry(string? characterName)
    {
        if (string.IsNullOrWhiteSpace(characterName))
        {
            return null;
        }

        lock (this._sync)
        {
            return this._staffByCharacter.TryGetValue(characterName.Trim(), out var entry)
                ? CloneEntry(entry)
                : null;
        }
    }

    /// <summary>Gets a snapshot of all configured staff entries.</summary>
    /// <returns>Cloned entries ordered by character name.</returns>
    public IReadOnlyList<StaffPermissionEntry> GetAllStaffEntries()
    {
        lock (this._sync)
        {
            return [.. this._staffByCharacter.Values.OrderBy(e => e.CharacterName, StringComparer.OrdinalIgnoreCase).Select(CloneEntry)];
        }
    }

    /// <summary>Returns whether <paramref name="loginName"/> is a full host administrator.</summary>
    /// <param name="loginName">The account login name.</param>
    /// <returns><c>true</c> if host administrator.</returns>
    public bool IsFullHostAdmin(string? loginName)
    {
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return false;
        }

        lock (this._sync)
        {
            return this._hostAdmins.Contains(loginName.Trim());
        }
    }

    /// <summary>Evaluates whether the given character/account may execute <paramref name="commandKey"/> without recording an audit entry.</summary>
    /// <param name="characterName">The character name.</param>
    /// <param name="account">The owning account login name.</param>
    /// <param name="commandKey">The slash command key.</param>
    /// <returns>The allow/refuse outcome plus the required permission group.</returns>
    public StaffPermissionCheckResult CheckCommand(string? characterName, string? account, string commandKey)
    {
        var requiredGroup = GmCommandPermissionCatalog.Resolve(commandKey);
        var normalizedAccount = account?.Trim() ?? string.Empty;
        var normalizedChar = characterName?.Trim() ?? string.Empty;

        lock (this._sync)
        {
            if (!string.IsNullOrEmpty(normalizedAccount) && this._hostAdmins.Contains(normalizedAccount))
            {
                return new StaffPermissionCheckResult(true, requiredGroup, "hostAdmin");
            }

            if (!string.IsNullOrEmpty(normalizedChar) && this._staffByCharacter.TryGetValue(normalizedChar, out var entry))
            {
                if (!string.IsNullOrEmpty(entry.Account)
                    && !string.Equals(entry.Account, normalizedAccount, StringComparison.OrdinalIgnoreCase))
                {
                    return new StaffPermissionCheckResult(false, requiredGroup, "accountMismatch");
                }

                if (entry.FullAccess)
                {
                    return new StaffPermissionCheckResult(true, requiredGroup, "fullAccess");
                }

                return entry.Groups.Contains(requiredGroup)
                    ? new StaffPermissionCheckResult(true, requiredGroup, "groupGranted")
                    : new StaffPermissionCheckResult(false, requiredGroup, "missingGroup");
            }

            if (!string.IsNullOrEmpty(normalizedAccount)
                && this._delegatedPermissions.TryGetValue(normalizedAccount, out var legacyPerms))
            {
                return legacyPerms.Contains(requiredGroup)
                    ? new StaffPermissionCheckResult(true, requiredGroup, "delegatedLogin")
                    : new StaffPermissionCheckResult(false, requiredGroup, "missingGroup");
            }

            if (string.IsNullOrEmpty(normalizedAccount) && string.IsNullOrEmpty(normalizedChar))
            {
                return new StaffPermissionCheckResult(false, requiredGroup, "missingIdentity");
            }

            return this._refuseUnlistedStaff
                ? new StaffPermissionCheckResult(false, requiredGroup, "unlistedStaff")
                : new StaffPermissionCheckResult(true, requiredGroup, "unlistedAllowed");
        }
    }

    /// <summary>Authorizes <paramref name="loginName"/> for <paramref name="commandKey"/> and records an audit entry.</summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="commandKey">The command key.</param>
    /// <param name="rawMessage">The raw command text.</param>
    /// <param name="requiredPermission">The resolved required permission.</param>
    /// <returns><c>true</c> if authorized; otherwise <c>false</c>.</returns>
    public bool AuthorizeAndAudit(string? loginName, string commandKey, string rawMessage, out GmPermission requiredPermission)
        => this.AuthorizeAndAudit(null, loginName, commandKey, rawMessage, DateTime.UtcNow, out requiredPermission, out _);

    /// <summary>Authorizes a staff character/account for <paramref name="commandKey"/> and records both structured and legacy audit entries.</summary>
    /// <param name="characterName">The character name.</param>
    /// <param name="account">The owning account login name.</param>
    /// <param name="commandKey">The command key.</param>
    /// <param name="rawMessage">The raw command text.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <param name="requiredPermission">The resolved required permission.</param>
    /// <param name="reason">The decision reason code.</param>
    /// <returns><c>true</c> if authorized; otherwise <c>false</c>.</returns>
    public bool AuthorizeAndAudit(
        string? characterName,
        string? account,
        string commandKey,
        string rawMessage,
        DateTime utcNow,
        out GmPermission requiredPermission,
        out string reason)
    {
        var check = this.CheckCommand(characterName, account, commandKey);
        requiredPermission = check.RequiredGroup;
        reason = check.Reason;

        this.RecordStructuredAudit(utcNow, characterName, account, commandKey, rawMessage, check.RequiredGroup, check.Allowed, check.Reason);

        var actor = string.IsNullOrWhiteSpace(account) ? (characterName?.Trim() ?? "?") : account.Trim();
        var prefix = check.Allowed ? (check.Reason == "hostAdmin" ? "HOST" : "GM") : "DENIED";
        this.RecordAudit($"{prefix} {actor} {commandKey} ({check.Reason}): {ShortenText(rawMessage)}");
        return check.Allowed;
    }

    /// <summary>Checks whether delegated GM <paramref name="loginName"/> can create another item on <paramref name="utcNow"/>.</summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns><c>true</c> if within quota.</returns>
    public bool CanCreateItemToday(string loginName, DateTime utcNow)
    {
        var dayKey = $"{loginName.Trim().ToUpperInvariant()}:{utcNow:yyyy-MM-dd}";
        var count = this._dailyItemCounts.GetValueOrDefault(dayKey);
        return this.DailyItemCreationLimit <= 0 || count < this.DailyItemCreationLimit;
    }

    /// <summary>Increments today's created item count for <paramref name="loginName"/>.</summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    public void RecordCreatedItem(string loginName, DateTime utcNow)
    {
        var dayKey = $"{loginName.Trim().ToUpperInvariant()}:{utcNow:yyyy-MM-dd}";
        this._dailyItemCounts.AddOrUpdate(dayKey, 1, (_, c) => c + 1);
    }

    /// <summary>Appends a legacy plain-text audit entry.</summary>
    /// <param name="entry">The audit entry text.</param>
    public void RecordAudit(string entry)
    {
        lock (this._sync)
        {
            this._auditLog.Add(entry);
        }
    }

    /// <summary>Prepends a structured audit entry (newest first), retaining only the last <see cref="MaxAuditEntries"/> entries.</summary>
    /// <param name="utcTime">UTC timestamp.</param>
    /// <param name="character">Character name.</param>
    /// <param name="account">Account login name.</param>
    /// <param name="command">Command key.</param>
    /// <param name="rawText">Raw command text (safely shortened).</param>
    /// <param name="group">Required permission group.</param>
    /// <param name="allowed">Whether allowed.</param>
    /// <param name="reason">Decision reason code.</param>
    public void RecordStructuredAudit(
        DateTime utcTime,
        string? character,
        string? account,
        string command,
        string? rawText,
        GmPermission group,
        bool allowed,
        string reason)
    {
        var entry = new StaffCommandAuditEntry
        {
            UtcTime = utcTime.ToUniversalTime(),
            Character = character?.Trim() ?? string.Empty,
            Account = account?.Trim() ?? string.Empty,
            Command = command?.Trim() ?? string.Empty,
            ShortenedText = ShortenText(rawText),
            Group = group,
            Allowed = allowed,
            Reason = reason?.Trim() ?? string.Empty,
        };

        lock (this._sync)
        {
            this._structuredAudit.Insert(0, entry);
            if (this._structuredAudit.Count > MaxAuditEntries)
            {
                this._structuredAudit.RemoveRange(MaxAuditEntries, this._structuredAudit.Count - MaxAuditEntries);
            }

            this.PersistLocked();
        }
    }

    /// <summary>Returns a page of structured audit entries ordered newest first.</summary>
    /// <param name="page">1-based page number (values &lt; 1 clamp to 1).</param>
    /// <param name="pageSize">Entries per page (clamped to 1..200; defaults to 100).</param>
    /// <returns>The requested page of audit entries.</returns>
    public IReadOnlyList<StaffCommandAuditEntry> GetAuditPage(int page = 1, int pageSize = DefaultAuditPageSize)
    {
        var clampedPage = Math.Max(1, page);
        var clampedSize = Math.Clamp(pageSize, MinAuditPageSize, MaxAuditPageSize);
        var skip = (clampedPage - 1) * clampedSize;

        lock (this._sync)
        {
            if (skip >= this._structuredAudit.Count)
            {
                return [];
            }

            return [.. this._structuredAudit.Skip(skip).Take(clampedSize).Select(CloneAudit)];
        }
    }

    /// <summary>Gets a snapshot of recorded legacy plain-text audit entries.</summary>
    /// <returns>The audit entries.</returns>
    public IReadOnlyList<string> GetAuditSnapshot()
    {
        lock (this._sync)
        {
            return [.. this._auditLog];
        }
    }

    private static StaffPermissionEntry CloneEntry(StaffPermissionEntry entry) => new()
    {
        CharacterName = entry.CharacterName,
        Account = entry.Account,
        FullAccess = entry.FullAccess,
        Groups = [.. entry.Groups],
        UpdatedBy = entry.UpdatedBy,
        UpdatedAtUtc = entry.UpdatedAtUtc,
        Note = entry.Note,
    };

    private static StaffCommandAuditEntry CloneAudit(StaffCommandAuditEntry entry) => new()
    {
        UtcTime = entry.UtcTime,
        Character = entry.Character,
        Account = entry.Account,
        Command = entry.Command,
        ShortenedText = entry.ShortenedText,
        Group = entry.Group,
        Allowed = entry.Allowed,
        Reason = entry.Reason,
    };

    private void LoadFromStore()
    {
        if (this._stateStore is null || this._fileName is null)
        {
            return;
        }

        var loaded = this._stateStore.Read<StaffPermissionState>(this._fileName, SectionKey);
        if (loaded is null)
        {
            return;
        }

        lock (this._sync)
        {
            this._refuseUnlistedStaff = loaded.RefuseUnlistedStaff;
            this._staffByCharacter.Clear();
            foreach (var (key, value) in loaded.StaffByCharacter)
            {
                var name = string.IsNullOrWhiteSpace(value.CharacterName) ? key : value.CharacterName;
                if (!string.IsNullOrWhiteSpace(name))
                {
                    var clone = CloneEntry(value);
                    clone.CharacterName = name.Trim();
                    this._staffByCharacter[clone.CharacterName] = clone;
                }
            }

            this._structuredAudit.Clear();
            foreach (var entry in loaded.AuditTrail.OrderByDescending(e => e.UtcTime).Take(MaxAuditEntries))
            {
                this._structuredAudit.Add(CloneAudit(entry));
            }
        }
    }

    private void PersistLocked()
    {
        if (this._stateStore is null || this._fileName is null)
        {
            return;
        }

        var state = new StaffPermissionState
        {
            RefuseUnlistedStaff = this._refuseUnlistedStaff,
            StaffByCharacter = this._staffByCharacter.ToDictionary(kvp => kvp.Key, kvp => CloneEntry(kvp.Value), StringComparer.OrdinalIgnoreCase),
            AuditTrail = [.. this._structuredAudit.Take(MaxAuditEntries).Select(CloneAudit)],
        };

        _ = this._stateStore.Update<StaffPermissionState>(this._fileName, SectionKey, _ => state);
    }
}
