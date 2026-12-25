// <copyright file="AccountSafetyStore.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AccountSafety;

using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text.Json;
using HNMO.Persistence;

/// <summary>
/// Keeps the <see cref="AccountSafetyStoreData"/>; with a file, it outlasts a restart of the server. All game servers,
/// the admin panel and the website of a process share one store per file (<see cref="Open"/>).
/// </summary>
/// <remarks>
/// <para>
/// Several processes (a second game process of the Realm, a separate website/admin process) can use the same database,
/// each with its own store. So that none of them overwrites the others' changes with an old copy of an account
/// (<see cref="AccountSafetyEngine"/> calls <see cref="Update{T}"/> and <see cref="AppendLogin"/>), on a backend with
/// versioned rows (<see cref="IHnmoVersionedRowBackend"/>: PostgreSQL and the in-memory backend):
/// </para>
/// <list type="bullet">
/// <item>The login history is append-only: one row per login (<c>accountSafety.login</c>, scope
/// <c>login|ticks|id</c>), inserted only when it doesn't exist, never rewritten. Old rows past the history length are
/// deleted by key; a row another process added since is never touched.</item>
/// <item>The rest of the account (item locks, second password tries and lockout, baseline, trades) stays one row
/// (<c>accountSafety.account</c>) with a version. A change is kept as an operation; saving reads the latest row,
/// re-applies this process's pending operations to it and writes it only if the version is still the one read. On a
/// conflict it starts again (at most <see cref="MaxSaveAttempts"/> times; then the operations stay pending for the next
/// save). A newer write is never replaced by an old copy.</item>
/// <item>Changes are taken as saved only after the backend committed them; a failed save keeps them pending, and the
/// retry writes them once (a login row has its own key, so a retry can't add it twice).</item>
/// <item>Accounts written by older versions (the whole record with its logins in one row, or in the JSON file) are
/// read as they are; their logins are moved to login rows by the first save of the account, in the same transaction
/// as its versioned write.</item>
/// </list>
/// <para>
/// Backends without versions (only test doubles) keep the former behaviour: the whole account is written as one row.
/// </para>
/// </remarks>
public sealed class AccountSafetyStore
{
    /// <summary>The most logins kept per account.</summary>
    public const int MaxLoginsKept = 500;

    /// <summary>The most save attempts on version conflicts before the changes stay pending.</summary>
    public const int MaxSaveAttempts = 8;

    private const string FeatureAccounts = "accountSafety.account";
    private const string FeatureLogins = "accountSafety.login";
    private const string SectionKey = "accountSafety";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    private static readonly ConcurrentDictionary<string, AccountSafetyStore> Shared = new(StringComparer.Ordinal);

    private readonly HnmoStateStore? _stateStore;
    private readonly IHnmoPlayerStateRowBackend _rowBackend;
    private readonly IHnmoVersionedRowBackend? _versioned;
    private readonly HnmoFeatureRowSync<SafetyAccountRecord> _accountSync = new();
    private readonly Dictionary<string, AccountState> _states = new(StringComparer.Ordinal);
    private readonly HashSet<string> _pending = new(StringComparer.Ordinal);
    private readonly HashSet<string> _directDirty = new(StringComparer.Ordinal);
    private bool _directAll;
    private bool _changed;

    /// <summary>
    /// Initializes a new instance of the <see cref="AccountSafetyStore"/> class.
    /// </summary>
    /// <param name="filePath">The file; <c>null</c> keeps the data in memory only.</param>
    public AccountSafetyStore(string? filePath = null)
    {
        this._stateStore = HnmoStateStore.Open(filePath, SectionKey);
        this._rowBackend = HnmoPlayerStateRowStoreRegistry.GetBackend(this._stateStore?.FilePath);
        this._versioned = this._stateStore is null ? null : this._rowBackend as IHnmoVersionedRowBackend;
        this.Data = new AccountSafetyStoreData();
        if (this._versioned is null)
        {
            this.Data = this.Load();
        }
        else
        {
            this.LoadVersioned();
        }
    }

    /// <summary>Gets or sets how long an account is read again from the backend before a read (other processes' changes).</summary>
    public static TimeSpan ReadRefreshInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Gets the lock which every access holds.</summary>
    public object Lock { get; } = new();

    /// <summary>Gets the data: the accounts as this process sees them (the saved state with its pending changes).</summary>
    public AccountSafetyStoreData Data { get; }

    /// <summary>Gets the row backend backing per-account safety state.</summary>
    public IHnmoPlayerStateRowBackend RowBackend => this._rowBackend;

    /// <summary>Gets or sets the days of login history kept (<see cref="AccountSafetyConfiguration.LoginHistoryDays"/>).</summary>
    public int LoginHistoryDays { get; set; } = 30;

    /// <summary>
    /// Gets the shared store of a configured file name (relative to the server's folder).
    /// </summary>
    /// <param name="fileName">The configured file name; empty for a store in memory.</param>
    /// <returns>The store.</returns>
    public static AccountSafetyStore Open(string? fileName)
    {
        var path = string.IsNullOrWhiteSpace(fileName) ? string.Empty : Path.GetFullPath(fileName.Trim(), AppContext.BaseDirectory);
        return Shared.GetOrAdd(path, p => new AccountSafetyStore(p.Length == 0 ? null : p));
    }

    /// <summary>
    /// Marks data edited directly in <see cref="Data"/> as changed (tools and tests; the engine uses
    /// <see cref="Update{T}"/>). With versioned rows, the edited fields (not the logins) are written over the latest row.
    /// </summary>
    public void Changed()
    {
        this._accountSync.MarkFullScanPending();
        this._directAll = true;
        this._changed = true;
    }

    /// <summary>Marks a single account edited directly in <see cref="Data"/> (see <see cref="Changed"/>).</summary>
    /// <param name="loginName">Account login key.</param>
    public void MarkAccountDirty(string loginName)
    {
        this._accountSync.MarkDirty(loginName);
        this._directDirty.Add(loginName);
        this._changed = true;
    }

    /// <summary>
    /// Gets an account as this process sees it. With versioned rows it's read again from the backend first when
    /// <paramref name="refresh"/> is set, or when it was last read longer than <see cref="ReadRefreshInterval"/> ago.
    /// The caller holds <see cref="Lock"/> and doesn't change the record (see <see cref="Update{T}"/>).
    /// </summary>
    /// <param name="key">The login key (lower case).</param>
    /// <param name="refresh">Whether to read it again in any case.</param>
    /// <returns>The account; <c>null</c> when it isn't known.</returns>
    public SafetyAccountRecord? Find(string key, bool refresh = false)
    {
        if (this._versioned is not null)
        {
            var state = this.State(key);
            if (refresh || DateTime.UtcNow - state.RefreshedAtUtc >= ReadRefreshInterval)
            {
                this.Refresh(key, state);
            }

            if (state.CommittedJson is null && state.Version is null && state.LoginRows.Count == 0 && state.Ops.Count == 0
                && state.PendingLogins.Count == 0 && !this.Data.Accounts.ContainsKey(key))
            {
                // An unknown name (e.g. a failed login with a made-up one) leaves nothing behind.
                this._states.Remove(key);
            }
        }

        return this.Data.Accounts.GetValueOrDefault(key);
    }

    /// <summary>
    /// Changes an account: the change is applied to this process's copy now, and kept as an operation which the next
    /// save applies again to the latest saved account (so changes of other processes stay). The caller holds
    /// <see cref="Lock"/>. The change has to depend only on the record it gets and the values it captured.
    /// </summary>
    /// <typeparam name="T">The type of the result.</typeparam>
    /// <param name="key">The login key (lower case).</param>
    /// <param name="create">Whether an unknown account is created; otherwise <paramref name="missing"/> is returned.</param>
    /// <param name="change">The change; returns its result and whether it changed the record.</param>
    /// <param name="missing">The result for an unknown account.</param>
    /// <param name="refresh">Whether to read the account again from the backend first.</param>
    /// <returns>The result.</returns>
    public T Update<T>(string key, bool create, Func<SafetyAccountRecord, (T Result, bool Changed)> change, T missing, bool refresh = true)
    {
        var record = this.Find(key, refresh);
        var created = false;
        if (record is null)
        {
            if (!create)
            {
                return missing;
            }

            record = new SafetyAccountRecord();
            this.Data.Accounts[key] = record;
            created = true;
        }

        var (result, changed) = change(record);
        if (!changed && !created)
        {
            return result;
        }

        if (this._versioned is not null)
        {
            this.State(key).Ops.Add(r => change(r).Changed);
            this._pending.Add(key);
        }
        else
        {
            this._accountSync.MarkDirty(key);
        }

        this._changed = true;
        return result;
    }

    /// <summary>
    /// Adds a login to an account's history (append-only). The caller holds <see cref="Lock"/>.
    /// </summary>
    /// <param name="key">The login key (lower case).</param>
    /// <param name="entry">The login.</param>
    public void AppendLogin(string key, SafetyLoginEntry entry)
    {
        if (this._versioned is not null)
        {
            var state = this.State(key);
            state.PendingLogins.Add((NewLoginId(key, entry.AtUtc), entry));
            this._pending.Add(key);
            this._changed = true;
            this.Build(key, state);
            return;
        }

        if (!this.Data.Accounts.TryGetValue(key, out var record))
        {
            record = new SafetyAccountRecord();
            this.Data.Accounts[key] = record;
        }

        record.Logins.Insert(0, entry);
        var oldest = entry.AtUtc.AddDays(-Math.Max(1, this.LoginHistoryDays));
        record.Logins.RemoveAll(l => l.AtUtc < oldest);
        if (record.Logins.Count > MaxLoginsKept)
        {
            record.Logins.RemoveRange(MaxLoginsKept, record.Logins.Count - MaxLoginsKept);
        }

        this._accountSync.MarkDirty(key);
        this._changed = true;
    }

    /// <summary>
    /// Saves the data when it changed. The caller holds <see cref="Lock"/>. When the backend fails (or the versions
    /// keep conflicting), the exception is thrown and the changes stay pending for the next save.
    /// </summary>
    public void SaveIfChanged()
    {
        if (!this._changed)
        {
            return;
        }

        if (this._stateStore is null)
        {
            this.ClearPending();
            this._changed = false;
            return;
        }

        if (this._versioned is null)
        {
            this._accountSync.SaveChanges(this._rowBackend, FeatureAccounts, this.Data.Accounts, JsonOptions, useDirtySetOnly: true);
            this._directAll = false;
            this._directDirty.Clear();
            this._changed = false;
            return;
        }

        this.TakeDirectEdits();
        Exception? failure = null;
        foreach (var key in this._pending.ToList())
        {
            try
            {
                this.SaveAccount(key, this.State(key));
                this._pending.Remove(key);
            }
            catch (Exception ex)
            {
                failure ??= ex;
            }
        }

        this._changed = this._pending.Count > 0;
        if (failure is not null)
        {
            throw failure;
        }
    }

    private static string NewLoginId(string key, DateTime atUtc) =>
        string.Create(CultureInfo.InvariantCulture, $"{key}|{atUtc.Ticks:D19}|{Guid.NewGuid():N}");

    private static string LegacyLoginId(string key, DateTime atUtc, int index) =>
        string.Create(CultureInfo.InvariantCulture, $"{key}|{atUtc.Ticks:D19}|legacy{index:D3}");

    private static string? AccountKeyOfLogin(string scopeId)
    {
        var last = scopeId.LastIndexOf('|');
        var middle = last > 0 ? scopeId.LastIndexOf('|', last - 1) : -1;
        return middle > 0 ? scopeId[..middle] : null;
    }

    private static SafetyAccountRecord? ReadRecord(string? json)
    {
        if (json is null)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<SafetyAccountRecord>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static Dictionary<string, SafetyLoginEntry> ReadLogins(IEnumerable<HnmoFeatureRow> rows)
    {
        var logins = new Dictionary<string, SafetyLoginEntry>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            try
            {
                if (JsonSerializer.Deserialize<SafetyLoginEntry>(row.PayloadJson, JsonOptions) is { } entry)
                {
                    logins[row.ScopeId] = entry;
                }
            }
            catch (JsonException)
            {
                // A corrupt login row is skipped.
            }
        }

        return logins;
    }

    private static string FieldsWithoutLogins(SafetyAccountRecord record) => JsonSerializer.Serialize(
        new SafetyAccountRecord
        {
            Baseline = record.Baseline,
            Trades = record.Trades,
            Locks = record.Locks,
            WrongTries = record.WrongTries,
            LockedOutUntilUtc = record.LockedOutUntilUtc,
            PinChangedAtUtc = record.PinChangedAtUtc,
        },
        JsonOptions);

    private AccountState State(string key)
    {
        if (!this._states.TryGetValue(key, out var state))
        {
            state = new AccountState();
            this._states[key] = state;
        }

        return state;
    }

    private void ClearPending()
    {
        foreach (var key in this._pending)
        {
            var state = this.State(key);
            state.Ops.Clear();
            state.PendingLogins.Clear();
        }

        this._pending.Clear();
        this._directAll = false;
        this._directDirty.Clear();
    }

    /// <summary>Turns direct edits of <see cref="Data"/> into operations which write the edited fields.</summary>
    private void TakeDirectEdits()
    {
        var keys = this._directAll ? this.Data.Accounts.Keys.ToList() : this._directDirty.ToList();
        this._directAll = false;
        this._directDirty.Clear();
        foreach (var key in keys)
        {
            if (!this.Data.Accounts.TryGetValue(key, out var edited))
            {
                continue;
            }

            var snapshot = FieldsWithoutLogins(edited);
            this.State(key).Ops.Add(r =>
            {
                var copy = ReadRecord(snapshot)!;
                var before = FieldsWithoutLogins(r);
                r.Baseline = copy.Baseline;
                r.Trades = copy.Trades;
                r.Locks = copy.Locks;
                r.WrongTries = copy.WrongTries;
                r.LockedOutUntilUtc = copy.LockedOutUntilUtc;
                r.PinChangedAtUtc = copy.PinChangedAtUtc;
                return !string.Equals(before, snapshot, StringComparison.Ordinal);
            });
            this._pending.Add(key);
        }
    }

    private void Refresh(string key, AccountState state)
    {
        try
        {
            var latest = this._versioned!.FindVersioned(FeatureAccounts, key);
            var rows = this._versioned.LoadScopeRows(FeatureLogins, key + "|");
            state.RefreshedAtUtc = DateTime.UtcNow;
            var sameLogins = rows.Count == state.LoginRows.Count && rows.All(r => state.LoginRows.ContainsKey(r.ScopeId));
            if (latest?.Version == state.Version && sameLogins)
            {
                // Nothing new: keep this process's copy as it is.
                return;
            }

            state.CommittedJson = latest is null ? null : ReadRecord(latest.Row.PayloadJson) is { } r ? JsonSerializer.Serialize(r, JsonOptions) : null;
            state.Version = latest?.Version;
            state.LoginRows = ReadLogins(rows);
            this.Build(key, state);
        }
        catch (Exception)
        {
            // The backend can't be read now: go on with this process's copy; a save reads the latest state again.
        }
    }

    /// <summary>Builds this process's copy of an account: the saved account, its pending operations and all logins.</summary>
    private void Build(string key, AccountState state)
    {
        var record = ReadRecord(state.CommittedJson) ?? new SafetyAccountRecord();
        var legacy = record.Logins;
        record.Logins = new List<SafetyLoginEntry>();
        foreach (var op in state.Ops)
        {
            op(record);
        }

        var all = new List<(string Id, SafetyLoginEntry Entry)>();
        all.AddRange(legacy.Select((l, i) => (LegacyLoginId(key, l.AtUtc, i), l)));
        all.AddRange(state.LoginRows.Select(kv => (kv.Key, kv.Value)));
        all.AddRange(state.PendingLogins);
        record.Logins = this.Kept(all).Select(l => l.Entry).ToList();

        if (state.CommittedJson is null && state.Ops.Count == 0 && record.Logins.Count == 0)
        {
            this.Data.Accounts.Remove(key);
        }
        else
        {
            this.Data.Accounts[key] = record;
        }
    }

    /// <summary>The logins kept: newest first (by time, then key), within the history days and the most kept.</summary>
    private List<(string Id, SafetyLoginEntry Entry)> Kept(IEnumerable<(string Id, SafetyLoginEntry Entry)> logins)
    {
        var sorted = logins
            .DistinctBy(l => l.Id, StringComparer.Ordinal)
            .OrderByDescending(l => l.Entry.AtUtc)
            .ThenByDescending(l => l.Id, StringComparer.Ordinal)
            .ToList();
        if (sorted.Count == 0)
        {
            return sorted;
        }

        var oldest = sorted[0].Entry.AtUtc.AddDays(-Math.Max(1, this.LoginHistoryDays));
        return sorted.Where(l => l.Entry.AtUtc >= oldest).Take(MaxLoginsKept).ToList();
    }

    /// <summary>
    /// Saves one account: reads the latest row and logins, re-applies the pending operations, writes the row only if
    /// its version is still the one read (else again), and inserts the pending logins.
    /// </summary>
    private void SaveAccount(string key, AccountState state)
    {
        if (state.Ops.Count == 0 && state.PendingLogins.Count == 0)
        {
            return;
        }

        var backend = this._versioned!;
        for (var attempt = 1; attempt <= MaxSaveAttempts; attempt++)
        {
            var latest = backend.FindVersioned(FeatureAccounts, key);
            var rows = ReadLogins(backend.LoadScopeRows(FeatureLogins, key + "|"));
            var record = ReadRecord(latest?.Row.PayloadJson) ?? new SafetyAccountRecord();

            // Logins of the old format (inside the account row) move to login rows with stable keys: when two processes
            // move them at the same time, they insert the same rows.
            var legacy = record.Logins.Select((l, i) => (Id: LegacyLoginId(key, l.AtUtc, i), Entry: l)).ToList();
            record.Logins = new List<SafetyLoginEntry>();
            var baseJson = JsonSerializer.Serialize(record, JsonOptions);
            foreach (var op in state.Ops)
            {
                op(record);
            }

            var json = JsonSerializer.Serialize(record, JsonOptions);
            var now = DateTime.UtcNow;
            var write = latest is null || legacy.Count > 0 || !string.Equals(baseJson, json, StringComparison.Ordinal)
                ? new HnmoVersionedWrite(new HnmoFeatureRow(FeatureAccounts, key, json, now), latest?.Version)
                : null;

            var kept = this.Kept(rows.Select(kv => (kv.Key, kv.Value)).Concat(legacy).Concat(state.PendingLogins))
                .Select(l => l.Id)
                .ToHashSet(StringComparer.Ordinal);
            var added = legacy.Where(l => kept.Contains(l.Id)).Concat(state.PendingLogins).ToList();
            var appends = added.Select(l => this.LoginRow(l.Id, l.Entry)).ToList();
            var deletes = rows.Keys.Where(id => !kept.Contains(id)).Select(id => (FeatureLogins, id)).ToList();

            if (!backend.TryCommit(write, appends, deletes))
            {
                // Another process wrote the account since it was read: read it again and re-apply.
                continue;
            }

            state.CommittedJson = write is null ? baseJson : json;
            state.Version = write is null ? latest?.Version : (latest?.Version ?? 0) + 1;
            foreach (var (_, id) in deletes)
            {
                rows.Remove(id);
            }

            foreach (var (id, entry) in added)
            {
                rows.TryAdd(id, entry);
            }

            state.LoginRows = rows;
            state.Ops.Clear();
            state.PendingLogins.Clear();
            state.RefreshedAtUtc = DateTime.UtcNow;
            this.Build(key, state);
            return;
        }

        throw new InvalidOperationException($"The account safety of '{key}' kept changing in another process ({MaxSaveAttempts} attempts); its changes stay pending for the next save.");
    }

    private HnmoFeatureRow LoginRow(string id, SafetyLoginEntry entry) =>
        new(FeatureLogins, id, JsonSerializer.Serialize(entry, JsonOptions), entry.AtUtc, entry.AtUtc.AddDays(Math.Max(1, this.LoginHistoryDays)));

    private AccountSafetyStoreData Load()
    {
        if (this._stateStore is null)
        {
            return new AccountSafetyStoreData();
        }

        var data = this._stateStore.ReadSection<AccountSafetyStoreData>(SectionKey, JsonOptions) ?? new AccountSafetyStoreData();
        data.Accounts = new Dictionary<string, SafetyAccountRecord>(data.Accounts, StringComparer.Ordinal);
        if (this._accountSync.LoadOrMigrate(this._rowBackend, FeatureAccounts, data.Accounts, JsonOptions))
        {
            // Strip migrated per-account records from hnmo-state.json.
            this._stateStore.WriteSectionAfterMove(SectionKey, new AccountSafetyStoreData(), JsonOptions);
        }

        return data;
    }

    private void LoadVersioned()
    {
        var backend = this._versioned!;
        var legacyFile = this._stateStore!.ReadSection<AccountSafetyStoreData>(SectionKey, JsonOptions) ?? new AccountSafetyStoreData();
        var accounts = backend.LoadAllVersioned(FeatureAccounts);
        var logins = backend.LoadAll(FeatureLogins);
        if (accounts.Count == 0 && logins.Count == 0 && legacyFile.Accounts.Count > 0)
        {
            // First start: the accounts of the JSON file become rows as they are (their logins move on their first save).
            var now = DateTime.UtcNow;
            backend.UpsertBatch(
                legacyFile.Accounts.Select(kv => new HnmoFeatureRow(FeatureAccounts, kv.Key, JsonSerializer.Serialize(kv.Value, JsonOptions), now)).ToList(),
                []);
            this._stateStore.WriteSectionAfterMove(SectionKey, new AccountSafetyStoreData(), JsonOptions);
            accounts = backend.LoadAllVersioned(FeatureAccounts);
        }

        foreach (var row in accounts)
        {
            if (ReadRecord(row.Row.PayloadJson) is not { } record)
            {
                continue; // A corrupt row is skipped; the next change of the account writes it again.
            }

            var state = this.State(row.Row.ScopeId);
            state.CommittedJson = JsonSerializer.Serialize(record, JsonOptions);
            state.Version = row.Version;
        }

        foreach (var group in logins.GroupBy(r => AccountKeyOfLogin(r.ScopeId) ?? string.Empty))
        {
            if (group.Key.Length > 0)
            {
                this.State(group.Key).LoginRows = ReadLogins(group);
            }
        }

        var loadedAt = DateTime.UtcNow;
        foreach (var (key, state) in this._states)
        {
            state.RefreshedAtUtc = loadedAt;
            this.Build(key, state);
        }
    }

    /// <summary>What this process knows of an account in the backend, and its changes not saved yet.</summary>
    private sealed class AccountState
    {
        /// <summary>Gets or sets the saved account (normalized JSON); <c>null</c> when it has no row.</summary>
        public string? CommittedJson { get; set; }

        /// <summary>Gets or sets the version of the saved account row.</summary>
        public long? Version { get; set; }

        /// <summary>Gets or sets the saved login rows, by key.</summary>
        public Dictionary<string, SafetyLoginEntry> LoginRows { get; set; } = new(StringComparer.Ordinal);

        /// <summary>Gets the changes of the account row not saved yet, in order.</summary>
        public List<Func<SafetyAccountRecord, bool>> Ops { get; } = new();

        /// <summary>Gets the logins not saved yet.</summary>
        public List<(string Id, SafetyLoginEntry Entry)> PendingLogins { get; } = new();

        /// <summary>Gets or sets when the account was last read from the backend.</summary>
        public DateTime RefreshedAtUtc { get; set; }
    }
}
