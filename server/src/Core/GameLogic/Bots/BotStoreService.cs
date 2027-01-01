// <copyright file="BotStoreService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using System.Globalization;
using System.Threading;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Engagement;

/// <summary>
/// Durable quota enforcement and bot-sold item marking for bots' personal stores.
/// Quotas fail closed on storage errors and stay consumed on unknown save outcomes.
/// Bot-sold marks fail closed (treated as bot-sold) when unreadable and advance a cleanup cursor past surviving marks.
/// </summary>
public sealed class BotStoreService
{
    /// <summary>State store section key for optimistic daily quotas.</summary>
    public const string QuotaSectionKey = "botStoreQuotas";

    /// <summary>State store section key for durable bot-sold item serial marks.</summary>
    public const string SoldMarksSectionKey = "botSoldMarks";

    /// <summary>State store section key for persisted bot-store host settings.</summary>
    public const string SettingsSectionKey = "botStoreSettings";

    private readonly IHnmoStateStore _stateStore;
    private readonly Lock _cleanupLock = new();
    private DateTime _lastCleanupUtc = DateTime.MinValue;

    /// <summary>Initializes a new instance of the <see cref="BotStoreService"/> class.</summary>
    /// <param name="stateStore">The persistent state store.</param>
    /// <param name="configuration">Optional configuration (off by default).</param>
    public BotStoreService(IHnmoStateStore? stateStore = null, BotStoreConfiguration? configuration = null)
    {
        this._stateStore = stateStore ?? FileHnmoStateStore.Instance;
        this.Configuration = configuration ?? new BotStoreConfiguration();
        this.LoadPersistedSettings();
    }

    /// <summary>Gets or sets the bot-store configuration.</summary>
    public BotStoreConfiguration Configuration { get; set; }

    /// <summary>Persists current host settings (<see cref="BotStoreConfiguration.Enabled"/>, daily cap, time zone) so they survive restarts.</summary>
    public void SaveConfiguration()
    {
        var snapshot = new BotStoreConfiguration
        {
            Enabled = this.Configuration.Enabled,
            NormalDailyAccountCap = Math.Max(0, this.Configuration.NormalDailyAccountCap),
            TimeZoneId = this.Configuration.TimeZoneId,
            FileName = this.Configuration.FileName,
        };
        this._stateStore.Update<BotStoreConfiguration>(this.Configuration.FileName, SettingsSectionKey, _ => snapshot);
    }

    /// <summary>Reloads persisted host settings from the state store when present (leaves safe defaults if unreadable).</summary>
    public void LoadPersistedSettings()
    {
        BotStoreConfiguration? saved;
        try
        {
            saved = this._stateStore.Read<BotStoreConfiguration>(this.Configuration.FileName, SettingsSectionKey);
        }
#pragma warning disable CA1031 // Fail closed with default disabled settings if storage is temporarily unreadable on startup.
        catch
#pragma warning restore CA1031
        {
            return;
        }

        if (saved is null)
        {
            return;
        }

        this.Configuration.Enabled = saved.Enabled;
        this.Configuration.NormalDailyAccountCap = Math.Max(0, saved.NormalDailyAccountCap);
        this.Configuration.TimeZoneId = saved.TimeZoneId ?? string.Empty;
    }

    /// <summary>Reserves one daily purchase quota slot (fails closed on storage error).</summary>
    /// <param name="accountKey">The buyer account key.</param>
    /// <param name="seasonKey">The season key.</param>
    /// <param name="isSpecialWare">Whether the item is a special ware (single Bless/Soul/Chaos or excellent).</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <param name="reservation">The reserved quota key/day descriptor when approved.</param>
    /// <returns><c>true</c> if reserved; <c>false</c> if capped or storage failed.</returns>
    public bool TryReserveQuota(
        string accountKey,
        string seasonKey,
        bool isSpecialWare,
        DateTime utcNow,
        out (string DayKey, string AccountKey, string SeasonKey, bool IsSpecial) reservation)
    {
        var dayKey = EngagementTime.GetLocalDayKey(utcNow, this.Configuration.TimeZoneId);
        reservation = (dayKey, accountKey, seasonKey, isSpecialWare);
        if (string.IsNullOrWhiteSpace(accountKey) || string.IsNullOrWhiteSpace(seasonKey))
        {
            return false;
        }

        try
        {
            var approved = false;
            var normalKey = $"{dayKey}:{accountKey}";
            var seasonDayKey = $"{dayKey}:{seasonKey}";
            var normalCap = Math.Max(0, this.Configuration.NormalDailyAccountCap);

            this._stateStore.Update<BotStoreQuotaState>(this.Configuration.FileName, QuotaSectionKey, current =>
            {
                var next = current ?? new BotStoreQuotaState();
                next.NormalByAccountDay.TryGetValue(normalKey, out var normalUsed);
                if (normalUsed >= normalCap)
                {
                    approved = false;
                    return next;
                }

                if (isSpecialWare)
                {
                    next.SpecialByAccountDay.TryGetValue(normalKey, out var specialAccUsed);
                    next.SpecialBySeasonDay.TryGetValue(seasonDayKey, out var specialSeasonUsed);
                    if (specialAccUsed >= BotStoreConfiguration.SpecialDailyAccountCap
                        || specialSeasonUsed >= BotStoreConfiguration.SpecialDailySeasonCap)
                    {
                        approved = false;
                        return next;
                    }

                    next.SpecialByAccountDay[normalKey] = specialAccUsed + 1;
                    next.SpecialBySeasonDay[seasonDayKey] = specialSeasonUsed + 1;
                }

                next.NormalByAccountDay[normalKey] = normalUsed + 1;
                next.Version++;
                approved = true;
                return next;
            });

            return approved;
        }
#pragma warning disable CA1031 // Storage errors must fail closed and refuse the sale.
        catch
#pragma warning restore CA1031
        {
            return false;
        }
    }

    /// <summary>Releases a reserved quota slot after a confirmed failed or aborted purchase (never call on unknown save outcomes).</summary>
    /// <param name="reservation">The reservation returned by <see cref="TryReserveQuota"/>.</param>
    public void ReleaseQuota((string DayKey, string AccountKey, string SeasonKey, bool IsSpecial) reservation)
    {
        var normalKey = $"{reservation.DayKey}:{reservation.AccountKey}";
        var seasonDayKey = $"{reservation.DayKey}:{reservation.SeasonKey}";
        this._stateStore.Update<BotStoreQuotaState>(this.Configuration.FileName, QuotaSectionKey, current =>
        {
            var next = current ?? new BotStoreQuotaState();
            if (next.NormalByAccountDay.TryGetValue(normalKey, out var normalUsed) && normalUsed > 0)
            {
                next.NormalByAccountDay[normalKey] = normalUsed - 1;
            }

            if (reservation.IsSpecial)
            {
                if (next.SpecialByAccountDay.TryGetValue(normalKey, out var specialAccUsed) && specialAccUsed > 0)
                {
                    next.SpecialByAccountDay[normalKey] = specialAccUsed - 1;
                }

                if (next.SpecialBySeasonDay.TryGetValue(seasonDayKey, out var specialSeasonUsed) && specialSeasonUsed > 0)
                {
                    next.SpecialBySeasonDay[seasonDayKey] = specialSeasonUsed - 1;
                }
            }

            next.Version++;
            return next;
        });
    }

    /// <summary>Durably marks an item serial as bought from a bot store so it cannot be dismantled for jewels.</summary>
    /// <param name="serial">The item serial.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    public void MarkBotSold(Guid serial, DateTime utcNow)
    {
        if (serial == Guid.Empty)
        {
            return;
        }

        var nowUtc = utcNow.Kind == DateTimeKind.Utc ? utcNow : DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        this._stateStore.Update<BotSoldItemRegistryState>(this.Configuration.FileName, SoldMarksSectionKey, current =>
        {
            var next = current ?? new BotSoldItemRegistryState();
            next.Marks[serial] = nowUtc;
            return next;
        });
    }

    /// <summary>Checks whether <paramref name="serial"/> is marked bot-sold. Fails closed (returns <c>true</c>) if storage cannot be loaded.</summary>
    /// <param name="serial">The item serial.</param>
    /// <returns><c>true</c> if bot-sold or unreadable; otherwise <c>false</c>.</returns>
    public bool IsBotSold(Guid serial)
    {
        if (serial == Guid.Empty)
        {
            return false;
        }

        try
        {
            var state = this._stateStore.Read<BotSoldItemRegistryState>(this.Configuration.FileName, SoldMarksSectionKey);
            return state is not null && state.Marks.ContainsKey(serial);
        }
#pragma warning disable CA1031 // Unreadable bot-sold list must fail closed and refuse dismantling.
        catch
#pragma warning restore CA1031
        {
            return true;
        }
    }

    /// <summary>
    /// Runs periodic cleanup (at most every 10 minutes, up to 100 marks older than 10 minutes per pass),
    /// deleting marks only when <paramref name="serialExistsAnywhere"/> returns <c>false</c> (including event bags),
    /// and advancing the cursor past surviving marks so later stale marks never starve.
    /// </summary>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <param name="serialExistsAnywhere">Callback returning <c>true</c> when the serial still exists anywhere (inventory, vault, market, event bag, etc.).</param>
    /// <returns>Count of deleted marks.</returns>
    public int CleanupBotSoldMarks(DateTime utcNow, Func<Guid, bool> serialExistsAnywhere)
    {
        ArgumentNullException.ThrowIfNull(serialExistsAnywhere);
        var nowUtc = utcNow.Kind == DateTimeKind.Utc ? utcNow : DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        lock (this._cleanupLock)
        {
            if (nowUtc - this._lastCleanupUtc < BotStoreConfiguration.BotSoldCleanupInterval)
            {
                return 0;
            }

            this._lastCleanupUtc = nowUtc;
        }

        var cutoff = nowUtc - BotStoreConfiguration.BotSoldCleanupInterval;
        var deleted = 0;

        this._stateStore.Update<BotSoldItemRegistryState>(this.Configuration.FileName, SoldMarksSectionKey, current =>
        {
            var next = current ?? new BotSoldItemRegistryState();
            var eligible = next.Marks
                .Where(kv => kv.Value <= cutoff)
                .OrderBy(kv => kv.Value)
                .ThenBy(kv => kv.Key)
                .ToList();

            var batch = eligible
                .Where(kv => next.CursorSoldAtUtc is null
                    || kv.Value > next.CursorSoldAtUtc.Value
                    || (kv.Value == next.CursorSoldAtUtc.Value && kv.Key.CompareTo(next.CursorSerial ?? Guid.Empty) > 0))
                .Take(BotStoreConfiguration.BotSoldCleanupBatchSize)
                .ToList();

            if (batch.Count == 0 && eligible.Count > 0)
            {
                // Wrap cursor back to the beginning after scanning all eligible entries.
                next.CursorSoldAtUtc = null;
                next.CursorSerial = null;
                batch = eligible.Take(BotStoreConfiguration.BotSoldCleanupBatchSize).ToList();
            }

            foreach (var (serial, soldAt) in batch)
            {
                if (!serialExistsAnywhere(serial))
                {
                    next.Marks.Remove(serial);
                    deleted++;
                }

                next.CursorSoldAtUtc = soldAt;
                next.CursorSerial = serial;
            }

            return next;
        });

        return deleted;
    }
}
