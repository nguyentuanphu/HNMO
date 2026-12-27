// <copyright file="AccountDeletionStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.IO;
using System.Text.Json;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Persistence;

/// <summary>
/// Persists soft-deleted account metadata and the restorable retention window (default 30 days)
/// in <c>hnmo.player_feature_state</c> (<c>accounts.softDelete</c>).
/// </summary>
public sealed class AccountDeletionStore
{
    /// <summary>Feature key stored in <c>hnmo.player_feature_state</c>.</summary>
    public const string FeatureKey = "accounts.softDelete";

    /// <summary>Feature key for purged login tombstones.</summary>
    public const string TombstoneFeatureKey = "accounts.purgedTombstones";

    /// <summary>Feature key for last-login timestamps.</summary>
    public const string LastLoginFeatureKey = AccountLastLogin.FeatureKey;

    /// <summary>The <see cref="DeletedAccountRecord.DeletedBy"/> of the clean-up of inactive accounts.</summary>
    public const string MaintenanceActor = "maintenance";

    private const string SettingsRowKey = "__settings__";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static readonly object Gate = new();

    /// <summary>Represents a soft-deleted player account awaiting restore or permanent purge.</summary>
    public sealed class DeletedAccountRecord
    {
        /// <summary>Gets or sets the login name.</summary>
        public string LoginName { get; set; } = string.Empty;

        /// <summary>Gets or sets the UTC time when the account was soft-deleted.</summary>
        public DateTime DeletedAtUtc { get; set; }

        /// <summary>Gets or sets the UTC time after which the account may be permanently purged.</summary>
        public DateTime PurgeAfterUtc { get; set; }

        /// <summary>Gets or sets the admin actor who soft-deleted the account.</summary>
        public string DeletedBy { get; set; } = string.Empty;

        /// <summary>Gets or sets the required deletion reason.</summary>
        public string Reason { get; set; } = string.Empty;

        /// <summary>Gets or sets the account's previous <see cref="AccountState"/> before soft deletion.</summary>
        public AccountState PreviousState { get; set; } = AccountState.Normal;

        /// <summary>Gets or sets when the final deletion began. From then on the account can't be restored, only deleted completely.</summary>
        public DateTime? FinalDeletionStartedAtUtc { get; set; }

        /// <summary>Gets or sets the deleted account id saved before deletion so a retry never touches a re-registered account.</summary>
        public Guid? DeletedAccountId { get; set; }

        /// <summary>Gets or sets the deleted character ids saved before deletion for leftover cleanup retries.</summary>
        public List<Guid>? DeletedCharacterIds { get; set; }

        /// <summary>Gets or sets the deleted character names saved before deletion for leftover cleanup retries.</summary>
        public List<string>? DeletedCharacterNames { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the clean-up looked into the databases of all seasons before it wrote
        /// this note. Notes of earlier versions don't have it; they also stand for real players.
        /// </summary>
        public bool AllSeasonsChecked { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether a ban locked the account, because it wasn't locked when it was marked.
        /// Lifting that ban unlocks it again.
        /// </summary>
        public bool IsLockedByBan { get; set; }
    }

    private sealed class DeletionSettings
    {
        public int RetentionDays { get; set; } = 30;
    }

    /// <summary>Gets the configured retention days (default 30).</summary>
    /// <param name="statePath">Optional state file path override.</param>
    /// <returns>The retention days (1..3650).</returns>
    public static int GetRetentionDays(string? statePath = null)
    {
        lock (Gate)
        {
            var backend = ResolveBackend(statePath);
            backend.EnsureSchema();
            var rows = backend.LoadAll(FeatureKey);
            var settingsRow = rows.FirstOrDefault(r => string.Equals(r.ScopeId, SettingsRowKey, StringComparison.Ordinal));
            if (settingsRow is null)
            {
                return 30;
            }

            try
            {
                var parsed = JsonSerializer.Deserialize<DeletionSettings>(settingsRow.PayloadJson, JsonOptions);
                return Math.Clamp(parsed?.RetentionDays ?? 30, 1, 3650);
            }
            catch (JsonException)
            {
                return 30;
            }
        }
    }

    /// <summary>Sets the retention days (1..3650).</summary>
    /// <param name="days">Number of days before permanent removal.</param>
    /// <param name="statePath">Optional state file path override.</param>
    public static void SetRetentionDays(int days, string? statePath = null)
    {
        var clamped = Math.Clamp(days, 1, 3650);
        lock (Gate)
        {
            var backend = ResolveBackend(statePath);
            backend.EnsureSchema();
            var row = new HnmoFeatureRow(
                FeatureKey,
                SettingsRowKey,
                JsonSerializer.Serialize(new DeletionSettings { RetentionDays = clamped }, JsonOptions),
                DateTime.UtcNow,
                null);
            backend.UpsertBatch([row], []);
        }
    }

    /// <summary>Loads all soft-deleted account records.</summary>
    /// <param name="statePath">Optional state file path override.</param>
    /// <returns>The list of soft-deleted accounts.</returns>
    public static List<DeletedAccountRecord> LoadAll(string? statePath = null)
    {
        lock (Gate)
        {
            var backend = ResolveBackend(statePath);
            backend.EnsureSchema();
            var list = new List<DeletedAccountRecord>();
            foreach (var row in backend.LoadAll(FeatureKey))
            {
                if (string.Equals(row.ScopeId, SettingsRowKey, StringComparison.Ordinal))
                {
                    continue;
                }

                try
                {
                    var rec = JsonSerializer.Deserialize<DeletedAccountRecord>(row.PayloadJson, JsonOptions);
                    if (rec is not null && !string.IsNullOrWhiteSpace(rec.LoginName))
                    {
                        list.Add(rec);
                    }
                }
                catch (JsonException)
                {
                    // Ignore corrupt row.
                }
            }

            return list.OrderByDescending(r => r.DeletedAtUtc).ToList();
        }
    }

    /// <summary>Records a soft-deleted account.</summary>
    /// <param name="record">The record to persist.</param>
    /// <param name="statePath">Optional state file path override.</param>
    public static void Upsert(DeletedAccountRecord record, string? statePath = null)
    {
        ArgumentNullException.ThrowIfNull(record);
        lock (Gate)
        {
            var backend = ResolveBackend(statePath);
            backend.EnsureSchema();
            var row = new HnmoFeatureRow(
                FeatureKey,
                record.LoginName.Trim().ToLowerInvariant(),
                JsonSerializer.Serialize(record, JsonOptions),
                record.DeletedAtUtc,
                null);
            backend.UpsertBatch([row], []);
        }
    }

    /// <summary>Changes the state which a deleted account gets when it is restored, for example after the host banned it.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="state">The state after a restore.</param>
    /// <param name="lockedByBan">Whether a ban locks the account, and not the deletion.</param>
    /// <returns><c>true</c> if the account is marked as deleted.</returns>
    public static bool TryChangePreviousState(string loginName, AccountState state, bool lockedByBan = false)
    {
        lock (Gate)
        {
            if (FindByLogin(loginName) is not { } record)
            {
                return false;
            }

            record.PreviousState = state;
            record.IsLockedByBan = lockedByBan;
            Upsert(record);
            return true;
        }
    }

    /// <summary>Removes a soft-deleted account record (on restore or permanent deletion).</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="statePath">Optional state file path override.</param>
    public static void Remove(string loginName, string? statePath = null)
    {
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return;
        }

        lock (Gate)
        {
            var backend = ResolveBackend(statePath);
            backend.EnsureSchema();
            backend.UpsertBatch([], [(FeatureKey, loginName.Trim().ToLowerInvariant())]);
        }
    }

    /// <summary>Finds a soft-deleted record by login name (case-insensitive).</summary>
    public static DeletedAccountRecord? FindByLogin(string loginName, string? statePath = null)
    {
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return null;
        }

        return LoadAll(statePath).FirstOrDefault(r => string.Equals(r.LoginName, loginName.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Records a tombstone so a purged login name cannot be re-registered onto old S9/Arena data.</summary>
    public static void RecordPurgedTombstone(string loginName, DateTime utcNow, string? statePath = null)
    {
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return;
        }

        lock (Gate)
        {
            var backend = ResolveBackend(statePath);
            backend.EnsureSchema();
            var normalized = loginName.Trim().ToLowerInvariant();
            var row = new HnmoFeatureRow(
                TombstoneFeatureKey,
                normalized,
                JsonSerializer.Serialize(new { loginName = normalized, purgedAtUtc = utcNow }, JsonOptions),
                utcNow,
                null);
            backend.UpsertBatch([row], []);
        }
    }

    /// <summary>Returns whether a login name was permanently purged and tombstoned.</summary>
    public static bool IsPurgedTombstone(string loginName, string? statePath = null)
    {
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return false;
        }

        lock (Gate)
        {
            var backend = ResolveBackend(statePath);
            backend.EnsureSchema();
            var normalized = loginName.Trim().ToLowerInvariant();
            return backend.LoadAll(TombstoneFeatureKey).Any(r => string.Equals(r.ScopeId, normalized, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>Returns a case-insensitive map of recorded last-login timestamps.</summary>
    public static Dictionary<string, DateTime> LoadLastLogins(string? statePath = null)
    {
        lock (Gate)
        {
            var backend = ResolveBackend(statePath);
            backend.EnsureSchema();
            var map = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in backend.LoadAll(LastLoginFeatureKey))
            {
                map[row.ScopeId] = row.UpdatedAtUtc;
            }

            return map;
        }
    }

    private static IHnmoPlayerStateRowBackend ResolveBackend(string? statePath)
    {
        if (string.IsNullOrWhiteSpace(statePath)
            && SharedAccountStore.Current is ISharedPersistenceContextProvider shared
            && shared.RowBackend is { } sharedBackend)
        {
            return sharedBackend;
        }

        return HnmoPlayerStateRowStoreRegistry.GetBackend(ResolvePath(statePath));
    }

    private static string ResolvePath(string? statePath)
    {
        var key = string.IsNullOrWhiteSpace(statePath) ? HnmoStateStore.StateFileName : statePath.Trim();
        return HnmoStateStore.ResolveStateFilePath(key) ?? Path.GetFullPath(HnmoStateStore.StateFileName);
    }
}
