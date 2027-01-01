// <copyright file="OnboardingStore.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Onboarding;

using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;

/// <summary>
/// Where a character is in the new-player guide.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<OnboardingStatus>))]
public enum OnboardingStatus
{
    /// <summary>The character wasn't new when it was first seen: no guide, no kit.</summary>
    NotEligible,

    /// <summary>The guide runs.</summary>
    Active,

    /// <summary>Every step is done (the final reward was earned).</summary>
    Done,

    /// <summary>The player skipped the guide.</summary>
    Skipped,
}

/// <summary>
/// The result of <see cref="OnboardingStore.TryClaim"/>.
/// </summary>
public enum OnboardingClaim
{
    /// <summary>The key was free; it's claimed now.</summary>
    Claimed,

    /// <summary>The key was claimed before by the same holder.</summary>
    HeldBySame,

    /// <summary>The key is claimed by another holder.</summary>
    HeldByOther,

    /// <summary>Another season's database could not be read right now; try again later.</summary>
    Unavailable,
}

/// <summary>
/// Keeps the <see cref="OnboardingStoreData"/>; with a file, it outlasts a restart of the server. All game servers of a
/// process share one store per file (<see cref="Open"/>).
/// </summary>
public sealed class OnboardingStore
{
    private const string FeatureCharacters = "onboarding.char";
    private const string FeatureAccounts = "onboarding.account";
    private const string FeatureOwed = "onboarding.owed";
    private const string FeatureClaims = "onboarding.claim";
    private const string SectionKey = "onboarding";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    private static readonly ConcurrentDictionary<string, OnboardingStore> Shared = new(StringComparer.Ordinal);

    private readonly HnmoStateStore? _stateStore;
    private readonly IHnmoPlayerStateRowBackend _rowBackend;
    private readonly HnmoFeatureRowSync<OnboardingCharacterState> _charSync = new();
    private readonly HnmoFeatureRowSync<OnboardingAccountState> _accSync = new();
    private readonly HnmoFeatureRowSync<List<OnboardingOwedReward>> _owedSync = new();
    private readonly ConcurrentDictionary<string, string> _claimsInMemory = new(StringComparer.Ordinal);
    private DateTime _savedActivatedAtUtc;
    private bool _changed;

    /// <summary>
    /// Initializes a new instance of the <see cref="OnboardingStore"/> class.
    /// </summary>
    /// <param name="filePath">The file; <c>null</c> keeps the data in memory only.</param>
    /// <param name="nowUtc">The time to keep as the activation time of a new store.</param>
    public OnboardingStore(string? filePath = null, DateTime? nowUtc = null)
    {
        this._stateStore = HnmoStateStore.Open(filePath, SectionKey);
        this._rowBackend = HnmoPlayerStateRowStoreRegistry.GetBackend(this._stateStore?.FilePath);
        this.Data = this.Load();
        if (this.Data.ActivatedAtUtc == default)
        {
            this.Data.ActivatedAtUtc = nowUtc ?? DateTime.UtcNow;
            this._changed = true;
        }
    }

    /// <summary>Gets the lock which every access holds.</summary>
    public object Lock { get; } = new();

    /// <summary>Gets the file, if any.</summary>
    public string? FilePath => this._stateStore?.FilePath;

    /// <summary>Gets the data.</summary>
    public OnboardingStoreData Data { get; }

    /// <summary>
    /// Gets the shared store of a configured file name (relative to the server's folder).
    /// </summary>
    /// <param name="fileName">The configured file name; empty for a store in memory.</param>
    /// <returns>The store.</returns>
    public static OnboardingStore Open(string? fileName)
    {
        var path = string.IsNullOrWhiteSpace(fileName) ? string.Empty : Path.GetFullPath(fileName.Trim(), AppContext.BaseDirectory);
        return Shared.GetOrAdd(path, p => new OnboardingStore(p.Length == 0 ? null : p));
    }

    /// <summary>Marks the data as changed.</summary>
    public void Changed() => this._changed = true;

    /// <summary>
    /// Claims a key in the database, so that only one of several processes on the same database hands out what the key
    /// stands for (e.g. the starter kit of a character). The claim is a row which is inserted only when its key doesn't
    /// exist yet: the primary key (feature, scope) of the row table decides, also between two processes at the same
    /// time. A claim is never changed or deleted.
    /// </summary>
    /// <remarks>
    /// The data of this store (<see cref="Data"/>) is read once at the start, so it doesn't know what another process
    /// handed out since; the claim does. A store without a database (memory only) belongs to one process: it keeps its
    /// claims in memory, so that two logins at the same time in this process get the same answers as on a database.
    /// The caller doesn't hold <see cref="Lock"/>: a claim on a database is a round trip.
    /// </remarks>
    /// <param name="key">The key, e.g. <c>kit|characterId</c>.</param>
    /// <param name="holder">Who claims it, e.g. the character id.</param>
    /// <param name="nowUtc">The time.</param>
    /// <returns>The result.</returns>
    public OnboardingClaim TryClaim(string key, string holder, DateTime nowUtc)
        => this.TryClaimCore(this._rowBackend, key, holder, nowUtc, []);

    /// <summary>
    /// Claims an account-scoped key in the shared account row backend when configured (falling back to any existing
    /// local claim so rewards already given before multi-season sharing still count).
    /// </summary>
    /// <param name="key">The claim key.</param>
    /// <param name="holder">Who claims it.</param>
    /// <param name="nowUtc">The time.</param>
    /// <returns>The result.</returns>
    public OnboardingClaim TryClaimAccount(string key, string holder, DateTime nowUtc)
    {
        var accountBackend = this.AccountBackend;
        if (!ReferenceEquals(accountBackend, this._rowBackend)
            && this._stateStore is not null)
        {
            if (this._rowBackend is IHnmoVersionedRowBackend localBackend
                && localBackend.FindVersioned(FeatureClaims, key) is { } existingLocal)
            {
                if (accountBackend is IHnmoVersionedRowBackend sharedBackend)
                {
                    _ = sharedBackend.TryCommit(new HnmoVersionedWrite(existingLocal.Row, null), [], [], []);
                }

                var existingHolder = JsonSerializer.Deserialize<ClaimPayload>(existingLocal.Row.PayloadJson, JsonOptions)?.Holder;
                return string.Equals(existingHolder, holder, StringComparison.Ordinal) ? OnboardingClaim.HeldBySame : OnboardingClaim.HeldByOther;
            }

            foreach (var otherBackend in HnmoPlayerStateRowStoreRegistry.GetOtherSeasonBackends())
            {
                if (ReferenceEquals(otherBackend, accountBackend) || ReferenceEquals(otherBackend, this._rowBackend))
                {
                    continue;
                }

                try
                {
                    if (otherBackend is IHnmoVersionedRowBackend versionedOther
                        && versionedOther.FindVersioned(FeatureClaims, key) is { } existingOther)
                    {
                        if (accountBackend is IHnmoVersionedRowBackend sharedBackend)
                        {
                            _ = sharedBackend.TryCommit(new HnmoVersionedWrite(existingOther.Row, null), [], [], []);
                        }

                        var existingHolder = JsonSerializer.Deserialize<ClaimPayload>(existingOther.Row.PayloadJson, JsonOptions)?.Holder;
                        return string.Equals(existingHolder, holder, StringComparison.Ordinal) ? OnboardingClaim.HeldBySame : OnboardingClaim.HeldByOther;
                    }
                }
                catch (Exception ex) when (HnmoPlayerStateRowStoreRegistry.IsMissingDatabaseException(ex))
                {
                    // Another season's DB does not exist on this host.
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.TraceWarning(
                        $"Onboarding: could not read another season's marks ({ex.GetType().Name}: {ex.Message}); account gifts wait.");
                    return OnboardingClaim.Unavailable;
                }
            }
        }

        if (ReferenceEquals(accountBackend, this._rowBackend))
        {
            return this.TryClaimCore(accountBackend, key, holder, nowUtc, []);
        }

        try
        {
            return this.TryClaimCore(accountBackend, key, holder, nowUtc, []);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning(
                $"Onboarding: could not reach shared account database ({ex.GetType().Name}: {ex.Message}); account gifts wait.");
            return OnboardingClaim.Unavailable;
        }
    }

    /// <summary>
    /// Atomically claims <paramref name="key"/> for <paramref name="holder"/> and, when claimed, persists
    /// <paramref name="owedList"/> for <paramref name="characterId"/> in the same database transaction.
    /// </summary>
    /// <param name="key">The claim key.</param>
    /// <param name="holder">The holder id.</param>
    /// <param name="nowUtc">The time.</param>
    /// <param name="characterId">The character id whose owed rewards are persisted.</param>
    /// <param name="owedList">The updated owed reward list.</param>
    /// <returns>The claim result.</returns>
    public OnboardingClaim TryClaimWithOwed(
        string key,
        string holder,
        DateTime nowUtc,
        string characterId,
        IReadOnlyList<OnboardingOwedReward> owedList)
    {
        var upserts = this._stateStore is not null && this._rowBackend is IHnmoVersionedRowBackend
            ? new[] { new HnmoFeatureRow(FeatureOwed, characterId, JsonSerializer.Serialize(owedList, JsonOptions), nowUtc, null) }
            : Array.Empty<HnmoFeatureRow>();
        return this.TryClaimCore(this._rowBackend, key, holder, nowUtc, upserts);
    }

    private OnboardingClaim TryClaimCore(
        IHnmoPlayerStateRowBackend targetBackend,
        string key,
        string holder,
        DateTime nowUtc,
        IReadOnlyList<HnmoFeatureRow> upserts)
    {
        if (this._stateStore is null || targetBackend is not IHnmoVersionedRowBackend backend)
        {
            if (this._claimsInMemory.TryAdd(key, holder))
            {
                return OnboardingClaim.Claimed;
            }

            return string.Equals(this._claimsInMemory[key], holder, StringComparison.Ordinal) ? OnboardingClaim.HeldBySame : OnboardingClaim.HeldByOther;
        }

        var payload = JsonSerializer.Serialize(new ClaimPayload(holder, nowUtc), JsonOptions);
        var row = new HnmoFeatureRow(FeatureClaims, key, payload, nowUtc, null);
        if (backend.TryCommit(new HnmoVersionedWrite(row, null), [], [], upserts))
        {
            return OnboardingClaim.Claimed;
        }

        var existing = backend.FindVersioned(FeatureClaims, key);
        var existingHolder = existing is null ? null : JsonSerializer.Deserialize<ClaimPayload>(existing.Row.PayloadJson, JsonOptions)?.Holder;
        return string.Equals(existingHolder, holder, StringComparison.Ordinal) ? OnboardingClaim.HeldBySame : OnboardingClaim.HeldByOther;
    }

    private IHnmoPlayerStateRowBackend AccountBackend => (SharedAccountStore.Current as ISharedPersistenceContextProvider)?.RowBackend ?? this._rowBackend;

    /// <summary>
    /// Saves the data when it changed. The caller holds <see cref="Lock"/>.
    /// </summary>
    public void SaveIfChanged()
    {
        if (!this._changed || this._stateStore is null)
        {
            this._changed = false;
            return;
        }

        this._charSync.SaveChanges(this._rowBackend, FeatureCharacters, this.Data.Characters, JsonOptions, useDirtySetOnly: true);
        this._accSync.SaveChanges(this.AccountBackend, FeatureAccounts, this.Data.Accounts, JsonOptions, useDirtySetOnly: true);
        this._owedSync.SaveChanges(this._rowBackend, FeatureOwed, this.Data.Owed, JsonOptions, useDirtySetOnly: true);
        if (this._savedActivatedAtUtc != this.Data.ActivatedAtUtc)
        {
            try
            {
                this._stateStore.WriteSection(SectionKey, new OnboardingStoreData { ActivatedAtUtc = this.Data.ActivatedAtUtc }, JsonOptions);
                this._savedActivatedAtUtc = this.Data.ActivatedAtUtc;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Saved with next change.
            }
        }

        this._changed = false;
    }

    private OnboardingStoreData Load()
    {
        if (this._stateStore is null)
        {
            return new OnboardingStoreData();
        }

        var data = this._stateStore.ReadSection<OnboardingStoreData>(SectionKey, JsonOptions) ?? new OnboardingStoreData();
        this._savedActivatedAtUtc = data.ActivatedAtUtc;
        data.Characters = new Dictionary<string, OnboardingCharacterState>(data.Characters, StringComparer.Ordinal);
        data.Accounts = new Dictionary<string, OnboardingAccountState>(data.Accounts, StringComparer.OrdinalIgnoreCase);
        data.Owed = new Dictionary<string, List<OnboardingOwedReward>>(data.Owed, StringComparer.Ordinal);

        var accountBackend = this.AccountBackend;
        var m1 = this._charSync.LoadOrMigrate(this._rowBackend, FeatureCharacters, data.Characters, JsonOptions);
        var m2 = this._accSync.LoadOrMigrate(accountBackend, FeatureAccounts, data.Accounts, JsonOptions);
        if (!ReferenceEquals(accountBackend, this._rowBackend))
        {
            var tookOver = this.TakeOverLegacyAccountRows(this._rowBackend, accountBackend, data.Accounts);
            foreach (var otherBackend in HnmoPlayerStateRowStoreRegistry.GetOtherSeasonBackends())
            {
                if (ReferenceEquals(otherBackend, accountBackend) || ReferenceEquals(otherBackend, this._rowBackend))
                {
                    continue;
                }

                try
                {
                    if (this.TakeOverLegacyAccountRows(otherBackend, accountBackend, data.Accounts))
                    {
                        tookOver = true;
                    }
                }
                catch (Exception ex) when (HnmoPlayerStateRowStoreRegistry.IsMissingDatabaseException(ex))
                {
                    // Another season's DB does not exist on this host.
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.TraceWarning(
                        $"Onboarding: could not read another season's marks during startup ({ex.GetType().Name}: {ex.Message}); will retry on claim.");
                }
            }

            if (tookOver)
            {
                this._accSync.SaveChanges(accountBackend, FeatureAccounts, data.Accounts, JsonOptions, useDirtySetOnly: true);
                this._changed = false;
            }
        }

        var m3 = this._owedSync.LoadOrMigrate(this._rowBackend, FeatureOwed, data.Owed, JsonOptions);
        if (m1 || m2 || m3)
        {
            this._stateStore.WriteSectionAfterMove(SectionKey, new OnboardingStoreData { ActivatedAtUtc = data.ActivatedAtUtc }, JsonOptions);
        }

        return data;
    }

    private static bool IsAccountScopedClaimKey(string key)
        => key.StartsWith("account|", StringComparison.Ordinal)
           || key.StartsWith("money|", StringComparison.Ordinal)
           || key.StartsWith("gift|", StringComparison.Ordinal);

    private bool TakeOverLegacyAccountRows(
        IHnmoPlayerStateRowBackend sourceBackend,
        IHnmoPlayerStateRowBackend accountBackend,
        Dictionary<string, OnboardingAccountState> targetAccounts)
    {
        var tookOver = false;
        var localAccounts = new Dictionary<string, OnboardingAccountState>(StringComparer.OrdinalIgnoreCase);
        var localSync = new HnmoFeatureRowSync<OnboardingAccountState>();
        localSync.LoadOrMigrate(sourceBackend, FeatureAccounts, localAccounts, JsonOptions);
        foreach (var (key, value) in localAccounts)
        {
            if (targetAccounts.TryAdd(key, value))
            {
                this._accSync.MarkDirty(key);
                this._changed = true;
                tookOver = true;
            }
        }

        if (accountBackend is IHnmoVersionedRowBackend sharedBackend)
        {
            foreach (var claimRow in sourceBackend.LoadAll(FeatureClaims))
            {
                if (IsAccountScopedClaimKey(claimRow.ScopeId))
                {
                    _ = sharedBackend.TryCommit(new HnmoVersionedWrite(claimRow, null), [], [], []);
                }
            }
        }

        return tookOver;
    }

    /// <summary>The content of a claim row.</summary>
    /// <param name="Holder">Who holds the claim.</param>
    /// <param name="ClaimedAtUtc">When it was claimed.</param>
    private sealed record ClaimPayload(string Holder, DateTime ClaimedAtUtc);
}
