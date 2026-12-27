// <copyright file="LiveCharacterSessionTracker.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Offline;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.LiveView;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// The reasons why an offline session ends itself.
/// </summary>
public enum LiveStopReason
{
    /// <summary>The offline mode isn't available anymore.</summary>
    Unavailable,

    /// <summary>The character can't pay the fee anymore.</summary>
    NoZen,

    /// <summary>The character died.</summary>
    Died,

    /// <summary>The allowed time is over.</summary>
    TimeUp,

    /// <summary>Everything in the store is sold.</summary>
    SoldOut,
}

/// <summary>
/// Thread-safe per-session tracker recording offline farming stats, bounded 200-entry loot ring buffer,
/// Zen runway estimates, and 30-day Sydney-calendar daily history.
/// </summary>
public sealed class LiveCharacterSessionTracker
{
    /// <summary>Maximum number of recent loot entries retained in memory.</summary>
    public const int MaxLootEntries = 200;

    /// <summary>Maximum number of daily history entries retained.</summary>
    public const int MaxDailyHistoryDays = 30;

    /// <summary>Inventory slot index where the 8x8 bag grid begins.</summary>
    public const int BagFirstSlot = 12;

    /// <summary>Bag grid columns.</summary>
    public const int BagCols = 8;

    /// <summary>Bag grid rows.</summary>
    public const int BagRows = 8;

    /// <summary>Maximum number of alerts kept for the readers of the live view.</summary>
    public const int MaxAlertEntries = 50;

    private readonly System.Threading.Lock _gate = new();
    private readonly LinkedList<LiveLootEntry> _lootRing = new();
    private readonly LinkedList<LiveAlertEntry> _alertRing = new();
    private readonly Dictionary<LiveAlertEventType, DateTimeOffset> _lastAlerts = [];
    private readonly Dictionary<string, LiveDailyHistoryEntry> _unsavedDays = new(StringComparer.Ordinal);
    private readonly List<(string CharacterName, LiveDailyHistoryEntry Day)> _unsavedOfOthers = [];
    private DateTimeOffset _startedUtc;
    private long _expGained;
    private long _zenGained;
    private long _zenSpent;
    private int _kills;
    private int _deaths;
    private int _rareDrops;
    private int _activeSeconds;
    private long _lootSequence;
    private long _alertSequence;
    private string _sessionId = Guid.NewGuid().ToString("N");
    private string? _characterName;

    /// <summary>Initializes a new instance of the <see cref="LiveCharacterSessionTracker"/> class.</summary>
    /// <param name="startedUtc">Session start timestamp in UTC.</param>
    public LiveCharacterSessionTracker(DateTimeOffset? startedUtc = null)
    {
        this._startedUtc = startedUtc ?? DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// Gets or sets a value indicating whether the player left the game on their own; then no alert about a lost connection is sent.
    /// </summary>
    public bool LeftOnPurpose { get; set; }

    /// <summary>
    /// Gets or sets the reason why an offline session ended itself, or <see langword="null"/>.
    /// </summary>
    public LiveStopReason? StopReason { get; set; }

    /// <summary>
    /// Gets the identifier of the session.
    /// </summary>
    public string SessionId
    {
        get
        {
            lock (this._gate)
            {
                return this._sessionId;
            }
        }
    }

    /// <summary>
    /// Gets the start of the session.
    /// </summary>
    public DateTimeOffset StartedUtc
    {
        get
        {
            lock (this._gate)
            {
                return this._startedUtc;
            }
        }
    }

    /// <summary>
    /// Gets the number of rare drops of the session.
    /// </summary>
    public int RareDrops => Volatile.Read(ref this._rareDrops);

    /// <summary>
    /// Gets the seconds in which the character was in the world in this session.
    /// </summary>
    public int ActiveSeconds => Volatile.Read(ref this._activeSeconds);

    /// <summary>Resets session counters at the given start timestamp.</summary>
    /// <param name="startedUtc">Session start timestamp in UTC.</param>
    public void Reset(DateTimeOffset startedUtc)
    {
        lock (this._gate)
        {
            this._startedUtc = startedUtc;
            this._expGained = 0;
            this._zenGained = 0;
            this._zenSpent = 0;
            this._kills = 0;
            this._deaths = 0;
            this._rareDrops = 0;
            this._activeSeconds = 0;
            this._lootSequence = 0;
            this._alertSequence = 0;
            this._sessionId = Guid.NewGuid().ToString("N");
            this._lootRing.Clear();
            this._alertRing.Clear();
            this._lastAlerts.Clear();
            this._unsavedDays.Clear();
        }
    }

    /// <summary>Records EXP gained during the session.</summary>
    /// <param name="amount">Non-negative EXP delta.</param>
    /// <param name="nowUtc">Optional timestamp for daily bucket aggregation.</param>
    public void RecordExp(long amount, DateTimeOffset? nowUtc = null)
    {
        if (amount <= 0)
        {
            return;
        }

        lock (this._gate)
        {
            this._expGained += amount;
            this.UpdateDaily(nowUtc ?? DateTimeOffset.UtcNow, d => d with { ExpGained = d.ExpGained + amount });
        }
    }

    /// <summary>Records Zen picked up during the session.</summary>
    /// <param name="amount">Non-negative Zen delta.</param>
    /// <param name="nowUtc">Optional timestamp for daily bucket aggregation.</param>
    public void RecordZenGained(long amount, DateTimeOffset? nowUtc = null)
    {
        if (amount <= 0)
        {
            return;
        }

        lock (this._gate)
        {
            this._zenGained += amount;
            this.UpdateDaily(nowUtc ?? DateTimeOffset.UtcNow, d => d with { ZenGained = d.ZenGained + amount });
        }
    }

    /// <summary>Records Zen spent on offline fees or repairs.</summary>
    /// <param name="amount">Non-negative Zen delta.</param>
    /// <param name="nowUtc">Optional timestamp for daily bucket aggregation.</param>
    public void RecordZenSpent(long amount, DateTimeOffset? nowUtc = null)
    {
        if (amount <= 0)
        {
            return;
        }

        lock (this._gate)
        {
            this._zenSpent += amount;
            this.UpdateDaily(nowUtc ?? DateTimeOffset.UtcNow, d => d with { ZenSpent = d.ZenSpent + amount });
        }
    }

    /// <summary>Records a monster kill.</summary>
    /// <param name="nowUtc">Optional timestamp for daily bucket aggregation.</param>
    public void RecordKill(DateTimeOffset? nowUtc = null)
    {
        lock (this._gate)
        {
            this._kills++;
            this.UpdateDaily(nowUtc ?? DateTimeOffset.UtcNow, d => d with { Kills = d.Kills + 1 });
        }
    }

    /// <summary>Records a death.</summary>
    /// <param name="nowUtc">Optional timestamp for daily bucket aggregation.</param>
    public void RecordDeath(DateTimeOffset? nowUtc = null)
    {
        lock (this._gate)
        {
            this._deaths++;
            this.UpdateDaily(nowUtc ?? DateTimeOffset.UtcNow, d => d with { Deaths = d.Deaths + 1 });
        }
    }

    /// <summary>Records a picked-up item into the bounded 200-entry loot ring buffer.</summary>
    /// <param name="item">Rendered item snapshot.</param>
    /// <param name="nowUtc">Pickup timestamp in UTC.</param>
    public void RecordLoot(LiveItemSnapshot item, DateTimeOffset? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        var ts = nowUtc ?? DateTimeOffset.UtcNow;
        var tags = BuildFilterTags(item);
        lock (this._gate)
        {
            this._lootRing.AddFirst(new LiveLootEntry(ts, tags, item, ++this._lootSequence));
            while (this._lootRing.Count > MaxLootEntries)
            {
                this._lootRing.RemoveLast();
            }

            if (tags.Count > 0)
            {
                this._rareDrops++;
                this.UpdateDaily(ts, d => d with { RareDrops = d.RareDrops + 1 });
            }
        }
    }

    /// <summary>Returns recent loot entries filtered by <c>all</c>, <c>rare</c>, <c>excellent</c>, <c>ancient</c>, or <c>jewels</c>.</summary>
    /// <param name="filter">Filter string.</param>
    /// <returns>Newest-first matching loot entries.</returns>
    public IReadOnlyList<LiveLootEntry> GetLoot(string? filter = "all")
    {
        var normalized = string.IsNullOrWhiteSpace(filter) ? "all" : filter.Trim().ToLowerInvariant();
        lock (this._gate)
        {
            if (normalized == "all")
            {
                return this._lootRing.ToList();
            }

            return this._lootRing
                .Where(e => e.FilterTags.Contains(normalized, StringComparer.OrdinalIgnoreCase))
                .ToList();
        }
    }

    /// <summary>
    /// Gets a value indicating whether the entry with these tags is a rare drop.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c>, if the item is a jewel, excellent or ancient.</returns>
    public static bool IsRare(LiveItemSnapshot item) => BuildFilterTags(item).Count > 0;

    /// <summary>
    /// Starts a new session when another character is played than before.
    /// </summary>
    /// <param name="characterName">The name of the played character.</param>
    /// <param name="nowUtc">The current time.</param>
    public void EnsureCharacter(string characterName, DateTimeOffset nowUtc)
    {
        lock (this._gate)
        {
            if (this._characterName is null)
            {
                this._characterName = characterName;
                return;
            }

            if (this._characterName != characterName)
            {
                var previousName = this._characterName;
                this._unsavedOfOthers.AddRange(this._unsavedDays.Values.Select(day => (previousName, day)));
                this._characterName = characterName;
                this.LeftOnPurpose = false;
                this.StopReason = null;
                this.Reset(nowUtc);
            }
        }
    }

    /// <summary>
    /// Counts the time in which the character is in the world.
    /// </summary>
    /// <param name="seconds">The seconds since the last call.</param>
    /// <param name="nowUtc">The current time.</param>
    public void RecordActiveTime(int seconds, DateTimeOffset nowUtc)
    {
        if (seconds <= 0)
        {
            return;
        }

        lock (this._gate)
        {
            this._activeSeconds += seconds;
            this.UpdateDaily(nowUtc, d => d with { ActiveSeconds = d.ActiveSeconds + seconds });
        }
    }

    /// <summary>
    /// Records an alert, unless there was one of the same kind a short time ago.
    /// </summary>
    /// <param name="alert">The alert; its sequence number is set here.</param>
    /// <param name="type">The kind of the alert.</param>
    /// <param name="quietTime">The time in which the same kind isn't reported again.</param>
    /// <returns>The recorded alert, or <see langword="null"/>.</returns>
    public LiveAlertEntry? RecordAlert(LiveAlertEntry alert, LiveAlertEventType type, TimeSpan quietTime)
    {
        ArgumentNullException.ThrowIfNull(alert);
        lock (this._gate)
        {
            if (this._lastAlerts.TryGetValue(type, out var last) && alert.TimestampUtc - last < quietTime)
            {
                return null;
            }

            this._lastAlerts[type] = alert.TimestampUtc;
            var recorded = alert with { Sequence = ++this._alertSequence };
            this._alertRing.AddLast(recorded);
            while (this._alertRing.Count > MaxAlertEntries)
            {
                this._alertRing.RemoveFirst();
            }

            return recorded;
        }
    }

    /// <summary>
    /// Gets what happened after the sequence numbers a reader already knows.
    /// </summary>
    /// <param name="sessionId">The session the reader knows; when it's another one, the numbers don't count.</param>
    /// <param name="lootAfter">The last known loot number.</param>
    /// <param name="alertsAfter">The last known alert number.</param>
    /// <returns>The news, oldest first.</returns>
    public LiveCharacterNews GetNews(string? sessionId, long lootAfter, long alertsAfter)
    {
        lock (this._gate)
        {
            // A new reader gets the loot with its own request; it starts with what happens from now on.
            var isKnown = string.Equals(sessionId, this._sessionId, StringComparison.Ordinal);
            var isNewReader = string.IsNullOrEmpty(sessionId);
            var firstLoot = isKnown ? lootAfter : isNewReader ? this._lootSequence : 0;
            var firstAlert = isKnown ? alertsAfter : isNewReader ? this._alertSequence : 0;
            return new LiveCharacterNews(
                this._sessionId,
                this._lootRing.TakeWhile(e => e.Sequence > firstLoot).Reverse().ToList(),
                this._lootSequence,
                this._alertRing.Where(e => e.Sequence > firstAlert).ToList(),
                this._alertSequence);
        }
    }

    /// <summary>
    /// Takes what was counted since the last call, to be added to the saved history.
    /// </summary>
    /// <returns>The counted values per character and day.</returns>
    public IReadOnlyList<(string CharacterName, LiveDailyHistoryEntry Day)> TakeUnsavedDays()
    {
        lock (this._gate)
        {
            if (this._characterName is not { } characterName || (this._unsavedDays.Count == 0 && this._unsavedOfOthers.Count == 0))
            {
                return [];
            }

            var result = this._unsavedOfOthers.Concat(this._unsavedDays.Values.Select(day => (characterName, day))).ToList();
            this._unsavedOfOthers.Clear();
            this._unsavedDays.Clear();
            return result;
        }
    }

    /// <summary>Computes estimated EXP/hour and Zen runway seconds.</summary>
    /// <param name="currentZen">Current Zen balance.</param>
    /// <param name="zenPerInterval">Zen fee deducted per billing interval (0 when free/exempt).</param>
    /// <param name="interval">Billing interval duration.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <returns>Aggregated metrics tuple.</returns>
    public (long ExpGained, double ExpPerHour, long ZenGained, long ZenSpent, int Kills, int Deaths, int? TimeRemainingSeconds, bool OfflineTimeEnding) GetMetrics(
        long currentZen,
        long zenPerInterval,
        TimeSpan interval,
        DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        var runway = ComputeZenRunwaySeconds(currentZen, zenPerInterval, interval);
        var ending = IsOfflineTimeEnding(runway);
        lock (this._gate)
        {
            var elapsedHours = Math.Max((now - this._startedUtc).TotalHours, 1.0 / 3600.0);
            var expPerHour = this._expGained / elapsedHours;
            return (this._expGained, Math.Round(expPerHour, 1), this._zenGained, this._zenSpent, this._kills, this._deaths, runway, ending);
        }
    }

    /// <summary>Estimates remaining offline seconds based on Zen balance and billing interval.</summary>
    /// <param name="currentZen">Current Zen balance.</param>
    /// <param name="zenPerInterval">Fee charged per interval.</param>
    /// <param name="interval">Billing interval.</param>
    /// <returns>Estimated seconds remaining, or <see langword="null"/> if free/unbounded.</returns>
    public static int? ComputeZenRunwaySeconds(long currentZen, long zenPerInterval, TimeSpan interval)
    {
        if (zenPerInterval <= 0 || interval <= TimeSpan.Zero)
        {
            return null;
        }

        if (currentZen <= 0)
        {
            return 0;
        }

        var intervalsLeft = currentZen / (double)zenPerInterval;
        var seconds = intervalsLeft * interval.TotalSeconds;
        return seconds >= int.MaxValue ? int.MaxValue : (int)Math.Floor(seconds);
    }

    /// <summary>Returns <see langword="true"/> when <paramref name="timeRemainingSeconds"/> is strictly below 30 minutes (1800s).</summary>
    /// <param name="timeRemainingSeconds">Estimated remaining seconds.</param>
    /// <returns><see langword="true"/> when <see cref="LiveAlertEventType.OfflineTimeEnding"/> should fire.</returns>
    public static bool IsOfflineTimeEnding(int? timeRemainingSeconds)
        => timeRemainingSeconds is < LiveViewConfig.OfflineTimeEndingThresholdSeconds;

    /// <summary>Formats a UTC timestamp as a Sydney calendar date (<c>yyyy-MM-dd</c>).</summary>
    /// <param name="utc">UTC timestamp.</param>
    /// <returns>Sydney date key.</returns>
    public static string ToSydneyDateKey(DateTimeOffset utc)
    {
        var zone = HnmoTime.ResolveZone("Australia/Sydney");
        var local = TimeZoneInfo.ConvertTimeFromUtc(utc.UtcDateTime, zone);
        return local.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    }

    private static IReadOnlyList<string> BuildFilterTags(LiveItemSnapshot item)
    {
        var tags = new List<string>(4);
        if (item.IsJewel)
        {
            tags.Add("jewels");
        }

        if (item.ExcellentFlags != 0)
        {
            tags.Add("excellent");
        }

        if (!string.IsNullOrWhiteSpace(item.AncientSet))
        {
            tags.Add("ancient");
        }

        if (item.IsJewel
            || item.ExcellentFlags != 0
            || !string.IsNullOrWhiteSpace(item.AncientSet)
            || string.Equals(item.Rarity, "rare", StringComparison.OrdinalIgnoreCase))
        {
            tags.Add("rare");
        }

        return tags;
    }

    private void UpdateDaily(DateTimeOffset timestampUtc, Func<LiveDailyHistoryEntry, LiveDailyHistoryEntry> mutate)
    {
        var dateKey = ToSydneyDateKey(timestampUtc);
        this._unsavedDays[dateKey] = mutate(this._unsavedDays.GetValueOrDefault(dateKey) ?? new LiveDailyHistoryEntry(dateKey, 0, 0, 0, 0, 0, 0, 0));
    }
}

/// <summary>
/// Builds <see cref="LiveItemSnapshot"/> instances with exact bag grid coordinates and rendering metadata
/// so the browser renders real game item artwork from the owning realm's data pack.
/// </summary>
public static class LiveItemSnapshotBuilder
{
    /// <summary>Maps an inventory slot index (&gt;= 12) onto its 0-based (GridX, GridY) position in the 8x8 bag.</summary>
    /// <param name="slot">Inventory slot index.</param>
    /// <returns>(GridX, GridY), or (-1, -1) if not a bag slot.</returns>
    public static (int GridX, int GridY) SlotToGrid(int slot)
    {
        if (slot < LiveCharacterSessionTracker.BagFirstSlot
            || slot >= HNMO.DataModel.InventoryConstants.FirstStoreItemSlotIndex)
        {
            return (-1, -1);
        }

        var offset = slot - LiveCharacterSessionTracker.BagFirstSlot;
        return (offset % LiveCharacterSessionTracker.BagCols, offset / LiveCharacterSessionTracker.BagCols);
    }

    /// <summary>Builds a <see cref="LiveItemSnapshot"/> from an <see cref="Item"/> entity.</summary>
    /// <param name="item">The item entity.</param>
    /// <param name="realmKey">Owning realm key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
    /// <param name="slot">Slot index (default item's own slot, or -1 for loot feed).</param>
    /// <returns>The rendering snapshot.</returns>
    public static LiveItemSnapshot FromItem(Item item, string realmKey, int? slot = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        var effectiveSlot = slot ?? item.ItemSlot;
        var (gridX, gridY) = SlotToGrid(effectiveSlot);
        var def = item.Definition;
        var width = Math.Max(1, (int)(def?.Width ?? 1));
        var height = Math.Max(1, (int)(def?.Height ?? 1));
        var group = def?.Group ?? 0;
        var index = def?.Number ?? 0;
        var nameEn = def is null || string.IsNullOrWhiteSpace(LiveNames.English(def.Name)) ? $"Item {group}:{index}" : LiveNames.English(def.Name);
        var nameVi = def is null || string.IsNullOrWhiteSpace(LiveNames.Vietnamese(def.Name)) ? nameEn : LiveNames.Vietnamese(def.Name);
        var isJewel = IsJewelDefinition(group, index, nameEn);

        var hasSkill = item.HasSkill;
        var hasLuck = false;
        var optionLevel = 0;
        var excellentFlags = 0;
        string? harmony = null;
        var options = new List<string>();
        var socketOptions = new List<string>();

        if (item.ItemOptions is not null)
        {
            foreach (var link in item.ItemOptions)
            {
                var opt = link.ItemOption;
                var type = opt?.OptionType;
                if (type is null)
                {
                    continue;
                }

                var typeId = type.Id;
                if (typeId == ItemOptionTypes.Luck.Id)
                {
                    hasLuck = true;
                    options.Add("Luck");
                }
                else if (typeId == ItemOptionTypes.Option.Id)
                {
                    optionLevel = Math.Max(optionLevel, link.Level);
                    options.Add($"+{link.Level * 4}");
                }
                else if (typeId == ItemOptionTypes.Excellent.Id)
                {
                    var bit = opt?.Number ?? 0;
                    if (bit is >= 0 and < 31)
                    {
                        excellentFlags |= 1 << bit;
                    }
                    else
                    {
                        excellentFlags |= 1;
                    }

                    options.Add($"Exc:{opt?.PowerUpDefinition?.TargetAttribute?.Designation ?? bit.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
                }
                else if (typeId == ItemOptionTypes.HarmonyOption.Id)
                {
                    harmony = opt?.PowerUpDefinition?.TargetAttribute?.Designation ?? "Harmony";
                    options.Add(harmony);
                }
                else if (typeId == ItemOptionTypes.SocketOption.Id)
                {
                    socketOptions.Add(opt?.PowerUpDefinition?.TargetAttribute?.Designation ?? $"Socket {opt?.Number}");
                }
            }
        }

        string? ancientSet = null;
        var ancientBonus = 0;
        if (item.ItemSetGroups is { Count: > 0 })
        {
            var firstSet = item.ItemSetGroups.FirstOrDefault();
            if (firstSet?.ItemSetGroup is { } setGroup)
            {
                ancientSet = LiveNames.English(setGroup.Name);
                ancientBonus = Math.Max(1, firstSet.AncientSetDiscriminator);
            }
        }

        var rarity = !string.IsNullOrWhiteSpace(ancientSet)
            ? "ancient"
            : excellentFlags != 0
                ? "excellent"
                : isJewel
                    ? "jewel"
                    : (hasLuck || hasSkill || optionLevel > 0)
                        ? "magic"
                        : "normal";

        var serial = item.GetId() != Guid.Empty ? item.GetId().ToString("N") : null;
        var dataPack = HnmoSeasonInstance.AllSeasons.Any(s => string.Equals(s.Key, realmKey, StringComparison.OrdinalIgnoreCase))
            ? HnmoSeasonInstance.Parse(realmKey)
            : HnmoSeasonInstance.SeasonSix;

        return new LiveItemSnapshot(
            Slot: effectiveSlot,
            GridX: gridX,
            GridY: gridY,
            Width: width,
            Height: height,
            Group: group,
            Index: index,
            Level: item.Level,
            Durability: (int)Math.Round(item.Durability),
            MaxDurability: def?.Durability ?? 0,
            HasSkill: hasSkill,
            HasLuck: hasLuck,
            OptionLevel: optionLevel,
            ExcellentFlags: excellentFlags,
            AncientSet: ancientSet,
            AncientBonus: ancientBonus,
            HarmonyOption: harmony,
            SocketCount: item.SocketCount,
            SocketOptions: socketOptions,
            IsJewel: isJewel,
            Rarity: rarity,
            NameEn: nameEn,
            NameVi: nameVi,
            Options: options,
            Serial: serial,
            DataPack: dataPack,
            IsStackable: def is not null && item.IsStackable());
    }

    /// <summary>
    /// Builds the bag: the main part of the inventory and the bought extensions.
    /// </summary>
    /// <param name="bagItems">The items of the inventory, also the worn ones; those are left out.</param>
    /// <param name="realmKey">The key of the season.</param>
    /// <param name="extensions">The number of inventory extensions.</param>
    /// <returns>The bag.</returns>
    public static LiveBagSnapshot BuildBagSnapshot(IEnumerable<Item> bagItems, string realmKey, int extensions = 0)
    {
        ArgumentNullException.ThrowIfNull(bagItems);
        var snapshots = new List<LiveItemSnapshot>();
        var usedCells = 0;
        var endOfBag = HNMO.DataModel.InventoryConstants.GetInventorySize(extensions);
        var totalSlots = endOfBag - LiveCharacterSessionTracker.BagFirstSlot;
        foreach (var item in bagItems)
        {
            if (item.ItemSlot < LiveCharacterSessionTracker.BagFirstSlot || item.ItemSlot >= endOfBag)
            {
                continue;
            }

            var snap = FromItem(item, realmKey);
            snapshots.Add(snap);
            usedCells += snap.Width * snap.Height;
        }

        usedCells = Math.Min(usedCells, totalSlots);
        return new LiveBagSnapshot(
            Cols: LiveCharacterSessionTracker.BagCols,
            Rows: totalSlots / LiveCharacterSessionTracker.BagCols,
            UsedSlots: usedCells,
            TotalSlots: totalSlots,
            Full: usedCells >= totalSlots,
            Items: snapshots);
    }

    private static bool IsJewelDefinition(int group, int index, string name)
        => (group == 12 && index is 15 or 30 or 31 or 136 or 137 or 138 or 139 or 140 or 141 or 142 or 143)
           || (group == 14 && index is 13 or 14 or 16 or 22 or 31 or 41 or 42 or 43 or 44)
           || name.StartsWith("Jewel of ", StringComparison.OrdinalIgnoreCase);
}
