// <copyright file="UnpaidCoinGrantStore.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Missions;

using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using System.Threading;

/// <summary>
/// The list of coin grants which couldn't be saved, in the state file of the season. An entry stays until its grant is
/// in the coins history; the reference makes sure that it counts once, however often it is tried.
/// </summary>
public sealed class UnpaidCoinGrantStore
{
    private const string SectionKey = "unpaidCoinGrants";
    private static readonly TimeSpan FirstDelay = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan LongestDelay = TimeSpan.FromHours(1);
    private static readonly TimeSpan WithoutAccountDelay = TimeSpan.FromDays(1);
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    private static readonly ConcurrentDictionary<string, UnpaidCoinGrantStore> Shared = new(StringComparer.Ordinal);
    private static readonly AsyncLocal<UnpaidCoinGrantStore?> TestList = new();

    private readonly Lock _lock = new();
    private readonly HnmoStateStore? _stateStore;
    private readonly List<UnpaidCoinGrant> _entries;
    private bool _changed;

    /// <summary>Initializes a new instance of the <see cref="UnpaidCoinGrantStore"/> class.</summary>
    /// <param name="filePath">The state file, or <c>null</c> to keep the list in memory only.</param>
    public UnpaidCoinGrantStore(string? filePath)
    {
        this._stateStore = HnmoStateStore.Open(filePath, SectionKey);
        this._entries = this._stateStore?.ReadSection<List<UnpaidCoinGrant>>(SectionKey, JsonOptions) ?? [];
    }

    /// <summary>
    /// Gets or sets the list which is used instead of the one of the state file (tests). Only the test which sets it sees it,
    /// so the timers of game contexts which other tests left running can't try its entries.
    /// </summary>
    internal static UnpaidCoinGrantStore? CurrentForTests
    {
        get => TestList.Value;
        set => TestList.Value = value;
    }

    /// <summary>Gets the list of this program.</summary>
    public static UnpaidCoinGrantStore Current =>
        CurrentForTests ?? Shared.GetOrAdd(HnmoStateStore.StateFileName, static file => new UnpaidCoinGrantStore(file));

    /// <summary>Gets the gate which keeps the game servers of this program from trying the list at the same time.</summary>
    internal SemaphoreSlim RetryGate { get; } = new(1, 1);

    /// <summary>Gets the entries.</summary>
    /// <returns>A copy of the list.</returns>
    public IReadOnlyList<UnpaidCoinGrant> All()
    {
        lock (this._lock)
        {
            return this._entries.ToList();
        }
    }

    /// <summary>Writes a grant down. A reference which is there already stays as it is.</summary>
    /// <param name="grant">The grant.</param>
    /// <param name="grantedBy">The name in the coins history's "granted by" column.</param>
    /// <param name="utcNow">The current time.</param>
    /// <returns><c>false</c>, if the list couldn't be written to the disk; it is kept in memory and written with the next change.</returns>
    public bool Add(CoinGrant grant, string grantedBy, DateTime utcNow)
    {
        lock (this._lock)
        {
            if (!this._entries.Exists(e => e.Reference == grant.Reference))
            {
                this._entries.Add(new UnpaidCoinGrant
                {
                    LoginName = grant.LoginName,
                    CoinType = grant.CoinType,
                    Amount = grant.Amount,
                    Reason = grant.Reason,
                    Reference = grant.Reference,
                    GrantedBy = grantedBy,
                    CreatedUtc = utcNow,
                    NextAttemptUtc = utcNow + FirstDelay,
                });
                this._changed = true;
            }

            return this.SaveIfChanged();
        }
    }

    /// <summary>Takes a grant off the list.</summary>
    /// <param name="reference">Its reference.</param>
    /// <returns><c>false</c>, if the list couldn't be written to the disk.</returns>
    public bool Remove(string reference)
    {
        lock (this._lock)
        {
            this._changed |= this._entries.RemoveAll(e => e.Reference == reference) > 0;
            return this.SaveIfChanged();
        }
    }

    /// <summary>Gets the entries which are due, the longest waiting first.</summary>
    /// <param name="utcNow">The current time.</param>
    /// <returns>The entries.</returns>
    public IReadOnlyList<UnpaidCoinGrant> Due(DateTime utcNow)
    {
        lock (this._lock)
        {
            return this._entries.Where(e => e.NextAttemptUtc <= utcNow).OrderBy(e => e.NextAttemptUtc).ToList();
        }
    }

    /// <summary>Puts the next attempt of a grant off: 2 minutes, then twice as long each time, up to an hour.</summary>
    /// <param name="reference">Its reference.</param>
    /// <param name="utcNow">The current time.</param>
    public void Postpone(string reference, DateTime utcNow)
    {
        lock (this._lock)
        {
            if (this._entries.Find(e => e.Reference == reference) is not { } entry)
            {
                return;
            }

            entry.Attempts++;
            entry.IsWithoutAccount = false;
            var delay = FirstDelay * Math.Pow(2, Math.Min(entry.Attempts, 10));
            entry.NextAttemptUtc = utcNow + (delay < LongestDelay ? delay : LongestDelay);
            this._changed = true;
            this.SaveIfChanged();
        }
    }

    /// <summary>
    /// Keeps a grant whose account isn't there and tries it once a day: the account may have got another login name, or
    /// the shared database isn't the one it was. Nothing happens when the grant isn't on the list.
    /// </summary>
    /// <param name="reference">Its reference.</param>
    /// <param name="utcNow">The current time.</param>
    /// <returns><c>true</c>, if the grant is on the list.</returns>
    public bool KeepWithoutAccount(string reference, DateTime utcNow)
    {
        lock (this._lock)
        {
            if (this._entries.Find(e => e.Reference == reference) is not { } entry)
            {
                return false;
            }

            entry.Attempts++;
            entry.IsWithoutAccount = true;
            entry.NextAttemptUtc = utcNow + WithoutAccountDelay;
            this._changed = true;
            this.SaveIfChanged();
            return true;
        }
    }

    /// <summary>Makes every entry due at once.</summary>
    public void MakeAllDue()
    {
        lock (this._lock)
        {
            foreach (var entry in this._entries)
            {
                entry.NextAttemptUtc = DateTime.MinValue;
            }
        }
    }

    private bool SaveIfChanged()
    {
        if (!this._changed || this._stateStore is null)
        {
            return true;
        }

        try
        {
            this._stateStore.WriteSection(SectionKey, this._entries, JsonOptions);
            this._changed = false;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
