// <copyright file="PlayerRankingStatsStore.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PlayerRanking;

using System.Collections.Concurrent;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// Thread-safe store persisting per-character lifetime PK defeats and accumulated play time
/// via <see cref="HnmoPlayerStateRowStoreRegistry"/> and <see cref="HnmoStateStore"/>.
/// </summary>
public sealed class PlayerRankingStatsStore
{
    /// <summary>Section key inside <see cref="HnmoStateStore"/>.</summary>
    public const string SectionKey = "playerRanking";

    /// <summary>Row feature key inside <see cref="IHnmoPlayerStateRowBackend"/>.</summary>
    public const string FeatureCharacters = "playerRanking.character";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    private static readonly object DefaultScope = new();
    private static readonly ConditionalWeakTable<object, ConcurrentDictionary<string, PlayerRankingStatsStore>> ScopedStores = new();

    private readonly object _gate = new();
    private readonly HnmoStateStore? _stateStore;
    private readonly IHnmoPlayerStateRowBackend _rowBackend;
    private readonly HnmoFeatureRowSync<PlayerRankingStatsRecord> _charSync = new();
    private readonly PlayerRankingStatsData _data;

    /// <summary>Initializes a new instance of the <see cref="PlayerRankingStatsStore"/> class.</summary>
    /// <param name="filePath">Optional state file key or path; null uses in-memory only.</param>
    public PlayerRankingStatsStore(string? filePath = null)
    {
        this._stateStore = HnmoStateStore.Open(filePath, SectionKey);
        this._rowBackend = HnmoPlayerStateRowStoreRegistry.GetBackend(this._stateStore?.FilePath);
        this._data = this.Load();
    }

    /// <summary>Opens or returns the shared store for the given file name or isolated instance when blank.</summary>
    /// <param name="fileName">Configured state file path or name.</param>
    /// <returns>The store instance.</returns>
    public static PlayerRankingStatsStore Open(string? fileName)
    {
        var key = string.IsNullOrWhiteSpace(fileName) ? string.Empty : fileName.Trim();
        if (key.Length == 0)
        {
            return new PlayerRankingStatsStore(null);
        }

        var resolved = HnmoStateStore.ResolveStateFilePath(key) ?? Path.GetFullPath(key, AppContext.BaseDirectory);
        var scopeKey = (object?)TestWorldScope.Current ?? DefaultScope;
        var cache = ScopedStores.GetOrCreateValue(scopeKey);
        return cache.GetOrAdd(resolved, static p => new PlayerRankingStatsStore(p));
    }

    /// <summary>Gets a snapshot of a character's ranking stats if present.</summary>
    /// <param name="characterName">The character name.</param>
    /// <returns>The cloned record, or <c>null</c>.</returns>
    public PlayerRankingStatsRecord? GetCharacter(string characterName)
    {
        if (string.IsNullOrWhiteSpace(characterName))
        {
            return null;
        }

        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            var key = NormalizeKey(characterName);
            return this._data.Characters.TryGetValue(key, out var rec) ? Clone(rec) : null;
        }
    }

    /// <summary>Increments defeated players count for <paramref name="characterName"/>.</summary>
    /// <param name="characterName">Killer character name.</param>
    /// <param name="utcNow">Timestamp of the defeat.</param>
    /// <param name="count">Delta to add (default 1).</param>
    public void RecordDefeatedPlayer(string characterName, DateTime utcNow, int count = 1)
    {
        if (string.IsNullOrWhiteSpace(characterName) || count <= 0)
        {
            return;
        }

        var display = characterName.Trim();
        var key = NormalizeKey(display);
        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            var rec = this.GetOrCreateMutable(key, display);
            rec.CharacterName = display;
            rec.DefeatedPlayers = checked(rec.DefeatedPlayers + count);
            rec.LastDefeatedUtcTicks = utcNow.Ticks;
            rec.CurrentStreak = (int)Math.Min(int.MaxValue, (long)rec.CurrentStreak + count);
            rec.BestStreak = Math.Max(rec.BestStreak, rec.CurrentStreak);
            this.SaveDirtyLocked([key]);
        }
    }

    /// <summary>Ends the row of defeated players of a character, because it was defeated itself. Its best row stays.</summary>
    /// <param name="characterName">The name of the defeated character.</param>
    public void EndStreak(string characterName)
    {
        if (string.IsNullOrWhiteSpace(characterName))
        {
            return;
        }

        var key = NormalizeKey(characterName);
        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            if (this._data.Characters.TryGetValue(key, out var rec) && rec.CurrentStreak != 0)
            {
                rec.CurrentStreak = 0;
                this.SaveDirtyLocked([key]);
            }
        }
    }

    /// <summary>Adds accumulated online play minutes for a batch of active characters.</summary>
    /// <param name="characterNames">Active online character names.</param>
    /// <param name="minutes">Minutes to add per character.</param>
    /// <param name="utcNow">Timestamp of the tick.</param>
    public void RecordPlayMinutes(IEnumerable<string> characterNames, long minutes, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(characterNames);
        if (minutes <= 0)
        {
            return;
        }

        var dirty = new HashSet<string>(StringComparer.Ordinal);
        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            foreach (var rawName in characterNames)
            {
                if (string.IsNullOrWhiteSpace(rawName))
                {
                    continue;
                }

                var display = rawName.Trim();
                var key = NormalizeKey(display);
                var rec = this.GetOrCreateMutable(key, display);
                rec.CharacterName = display;
                rec.PlayMinutes = checked(rec.PlayMinutes + minutes);
                rec.LastPlayTimeUtcTicks = utcNow.Ticks;
                dirty.Add(key);
            }

            if (dirty.Count > 0)
            {
                this.SaveDirtyLocked(dirty);
            }
        }
    }

    /// <summary>Removes any persisted ranking counters for a deleted character so a future character of the same name starts at zero.</summary>
    /// <param name="characterName">The deleted character's name.</param>
    /// <returns><c>true</c> if an existing entry was removed.</returns>
    public bool ForgetCharacter(string? characterName)
    {
        if (string.IsNullOrWhiteSpace(characterName))
        {
            return false;
        }

        var key = NormalizeKey(characterName);
        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            if (!this._data.Characters.Remove(key))
            {
                return false;
            }

            this.SaveDirtyLocked([key]);
            return true;
        }
    }

    /// <summary>Returns the top characters ordered by defeated players.</summary>
    /// <param name="maxCount">Maximum candidate records to return.</param>
    /// <returns>Sorted stats records with positive defeat counts.</returns>
    public IReadOnlyList<PlayerRankingStatsRecord> GetTopDefeated(int maxCount)
    {
        if (maxCount <= 0)
        {
            return [];
        }

        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            return this._data.Characters.Values
                .Where(r => r.DefeatedPlayers > 0)
                .OrderByDescending(r => r.DefeatedPlayers)
                .ThenBy(r => r.LastDefeatedUtcTicks == 0 ? long.MaxValue : r.LastDefeatedUtcTicks)
                .ThenBy(r => r.CharacterName, StringComparer.OrdinalIgnoreCase)
                .Take(maxCount)
                .Select(Clone)
                .ToList();
        }
    }

    /// <summary>Returns the top characters ordered by accumulated play minutes.</summary>
    /// <param name="maxCount">Maximum candidate records to return.</param>
    /// <returns>Sorted stats records with positive play time.</returns>
    public IReadOnlyList<PlayerRankingStatsRecord> GetTopPlayTime(int maxCount)
    {
        if (maxCount <= 0)
        {
            return [];
        }

        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            return this._data.Characters.Values
                .Where(r => r.PlayMinutes > 0)
                .OrderByDescending(r => r.PlayMinutes)
                .ThenBy(r => r.LastPlayTimeUtcTicks == 0 ? long.MaxValue : r.LastPlayTimeUtcTicks)
                .ThenBy(r => r.CharacterName, StringComparer.OrdinalIgnoreCase)
                .Take(maxCount)
                .Select(Clone)
                .ToList();
        }
    }

    private static string NormalizeKey(string characterName) => characterName.Trim().ToLowerInvariant();

    private static PlayerRankingStatsRecord Clone(PlayerRankingStatsRecord src) => new()
    {
        CharacterName = src.CharacterName,
        DefeatedPlayers = src.DefeatedPlayers,
        CurrentStreak = src.CurrentStreak,
        BestStreak = src.BestStreak,
        PlayMinutes = src.PlayMinutes,
        LastDefeatedUtcTicks = src.LastDefeatedUtcTicks,
        LastPlayTimeUtcTicks = src.LastPlayTimeUtcTicks,
    };

    private PlayerRankingStatsRecord GetOrCreateMutable(string key, string displayName)
    {
        if (!this._data.Characters.TryGetValue(key, out var rec))
        {
            rec = new PlayerRankingStatsRecord { CharacterName = displayName };
            this._data.Characters[key] = rec;
        }

        return rec;
    }

    private void SaveDirtyLocked(IEnumerable<string> keys)
    {
        if (this._stateStore is null)
        {
            return;
        }

        foreach (var key in keys)
        {
            this._charSync.MarkDirty(key);
        }

        this._charSync.SaveChanges(this._rowBackend, FeatureCharacters, this._data.Characters, JsonOptions, useDirtySetOnly: true);
    }

    private PlayerRankingStatsData Load()
    {
        if (this._stateStore is null)
        {
            return new PlayerRankingStatsData();
        }

        var data = this._stateStore.ReadSection<PlayerRankingStatsData>(SectionKey, JsonOptions) ?? new PlayerRankingStatsData();
        data.Characters = new Dictionary<string, PlayerRankingStatsRecord>(data.Characters, StringComparer.OrdinalIgnoreCase);
        if (this._charSync.LoadOrMigrate(this._rowBackend, FeatureCharacters, data.Characters, JsonOptions))
        {
            this._stateStore.WriteSectionAfterMove(SectionKey, new PlayerRankingStatsData(), JsonOptions);
        }

        return data;
    }
}

/// <summary>Persistent ranking counters for one character.</summary>
public sealed class PlayerRankingStatsRecord
{
    /// <summary>Gets or sets the character's display name.</summary>
    [JsonPropertyName(nameof(CharacterName))]
    public string CharacterName { get; set; } = string.Empty;

    /// <summary>Gets or sets the cumulative count of distinct player kills outside duels/events.</summary>
    [JsonPropertyName(nameof(DefeatedPlayers))]
    public int DefeatedPlayers { get; set; }

    /// <summary>Gets or sets the players who were defeated since the character was defeated itself by a player.</summary>
    [JsonPropertyName(nameof(CurrentStreak))]
    public int CurrentStreak { get; set; }

    /// <summary>Gets or sets the highest <see cref="CurrentStreak"/> so far.</summary>
    [JsonPropertyName(nameof(BestStreak))]
    public int BestStreak { get; set; }

    /// <summary>Gets or sets the cumulative active play time in minutes.</summary>
    [JsonPropertyName(nameof(PlayMinutes))]
    public long PlayMinutes { get; set; }

    /// <summary>Gets or sets the UTC ticks when the latest defeat count was achieved (for tie-breaking).</summary>
    [JsonPropertyName(nameof(LastDefeatedUtcTicks))]
    public long LastDefeatedUtcTicks { get; set; }

    /// <summary>Gets or sets the UTC ticks when the latest play-time minute was recorded (for tie-breaking).</summary>
    [JsonPropertyName(nameof(LastPlayTimeUtcTicks))]
    public long LastPlayTimeUtcTicks { get; set; }
}

/// <summary>Root serialization container for <see cref="PlayerRankingStatsStore"/>.</summary>
public sealed class PlayerRankingStatsData
{
    /// <summary>Gets or sets character stat records keyed by normalized character name.</summary>
    [JsonPropertyName(nameof(Characters))]
    public Dictionary<string, PlayerRankingStatsRecord> Characters { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
