// <copyright file="MonsterKillCounterPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.MonsterKills;

using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;

/// <summary>
/// Configuration for <see cref="MonsterKillCounterPlugIn"/>.
/// </summary>
public sealed class MonsterKillCounterConfiguration
{
    /// <summary>Gets or sets a value indicating whether the monster kill counter is enabled on this host/season.</summary>
    public bool HostEnabled { get; set; } = true;

    /// <summary>Gets or sets an optional season name override (defaults to the current season: Season 6.3, Season 9, Arena, or Classic).</summary>
    public string? SeasonName { get; set; }

    /// <summary>Gets or sets an optional state file path for row-backend isolation (used in tests).</summary>
    internal string? StateFilePath { get; set; }
}

/// <summary>
/// Snapshot of a character's monster kill counts in the current season.
/// </summary>
/// <param name="Total">Total monsters killed by the character in this season.</param>
/// <param name="TopMonsters">Top killed monsters sorted by count descending.</param>
public sealed record CharacterKillSnapshot(long Total, IReadOnlyList<(short MonsterNumber, long Count)> TopMonsters);

/// <summary>
/// Tracks per-character, per-season monster kills in memory and persists dirty entries on normal character saves.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.MonsterKillCounterPlugIn_Name), Description = nameof(PlugInResources.MonsterKillCounterPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("E4C2B7A1-9F3D-4E8B-A1C6-5D2E9F4A7B8C")]
public sealed class MonsterKillCounterPlugIn :
    IAttackableGotKilledPlugIn,
    IPlayerStateChangedPlugIn,
    ISupportCustomConfiguration<MonsterKillCounterConfiguration>,
    ISupportDefaultCustomConfiguration
{
    private const string FeatureKey = "monster.kills";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    private static readonly ConditionalWeakTable<IGameContext, ServerKillStore> Stores = new();

    /// <inheritdoc />
    public MonsterKillCounterConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new MonsterKillCounterConfiguration();

    /// <summary>Resolves the canonical season display name for the current process.</summary>
    /// <param name="seasonKey">Optional <see cref="HnmoSeasonInstance"/> key override.</param>
    /// <returns>One of <c>Season 6.3</c>, <c>Season 9</c>, <c>Arena</c>, or <c>Classic</c>.</returns>
    public static string ResolveSeasonName(string? seasonKey = null)
    {
        var key = HnmoSeasonInstance.Parse(seasonKey ?? HnmoSeasonInstance.Current);
        return key switch
        {
            HnmoSeasonInstance.SeasonNine => "Season 9",
            HnmoSeasonInstance.Arena => "Arena",
            HnmoSeasonInstance.Classic => "Classic",
            _ => "Season 6.3",
        };
    }

    /// <summary>Gets the active <see cref="MonsterKillCounterPlugIn"/> for <paramref name="gameContext"/>.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The active plug-in, or <c>null</c>.</returns>
    public static MonsterKillCounterPlugIn? Get(IGameContext? gameContext) =>
        gameContext?.PlugInManager.GetActivePlugInsOf<IPlayerStateChangedPlugIn>().OfType<MonsterKillCounterPlugIn>().FirstOrDefault();

    /// <summary>Returns whether the kill counter is enabled on <paramref name="gameContext"/>.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns><see langword="true"/> when enabled; otherwise <see langword="false"/>.</returns>
    public static bool IsEnabledFor(IGameContext? gameContext)
    {
        var plugIn = Get(gameContext);
        if (plugIn is null)
        {
            return false;
        }

        var cfg = plugIn.Configuration ??= new MonsterKillCounterConfiguration();
        return cfg.HostEnabled;
    }

    /// <summary>Gets the kill snapshot for <paramref name="player"/>, or <c>null</c> when disabled or no character is selected.</summary>
    /// <param name="player">The player.</param>
    /// <param name="topCount">Maximum number of top monsters to return.</param>
    /// <returns>The snapshot, or <c>null</c>.</returns>
    public static CharacterKillSnapshot? GetSnapshot(Player? player, int topCount = 5)
    {
        if (player?.SelectedCharacter is not { } character || !IsEnabledFor(player.GameContext))
        {
            return null;
        }

        var store = GetOrCreateStore(player.GameContext);
        var entry = store.GetOrLoad(character.Id);
        lock (entry.Gate)
        {
            var top = entry.ByMonster
                .OrderByDescending(kv => kv.Value)
                .ThenBy(kv => kv.Key)
                .Take(Math.Max(0, topCount))
                .Select(kv => (kv.Key, kv.Value))
                .ToList();
            return new CharacterKillSnapshot(entry.Total, top);
        }
    }

    /// <summary>Flushes dirty kill counts for <paramref name="player"/> during a normal character save.</summary>
    /// <param name="player">The player being saved.</param>
    internal static void FlushCharacter(Player? player)
    {
        if (player?.SelectedCharacter is not { } character || !IsEnabledFor(player.GameContext))
        {
            return;
        }

        var store = GetOrCreateStore(player.GameContext);
        store.FlushIfDirty(character.Id);
    }

    /// <inheritdoc />
    public ValueTask AttackableGotKilledAsync(IAttackable killed, IAttacker? killer)
    {
        if (killed is not Monster { SummonedBy: null } monster
            || killer.GetResponsiblePlayer() is not { SelectedCharacter: { } character } killerPlayer
            || !IsEnabledFor(killerPlayer.GameContext))
        {
            return ValueTask.CompletedTask;
        }

        var monsterNumber = monster.Definition.Number;
        var store = GetOrCreateStore(killerPlayer.GameContext);
        var entry = store.GetOrLoad(character.Id);
        lock (entry.Gate)
        {
            entry.Total++;
            CollectionsMarshal.GetValueRefOrAddDefault(entry.ByMonster, monsterNumber, out _)++;
            entry.Dirty = true;
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (player.SelectedCharacter is not { } character || !IsEnabledFor(player.GameContext))
        {
            return ValueTask.CompletedTask;
        }

        var store = GetOrCreateStore(player.GameContext);
        if (currentState == PlayerState.EnteredWorld)
        {
            _ = store.GetOrLoad(character.Id);
        }
        else if (currentState.IsDisconnectedOrFinished())
        {
            if (store.FlushIfDirty(character.Id))
            {
                store.RemoveEntry(character.Id);
            }
        }

        return ValueTask.CompletedTask;
    }

    private static ServerKillStore GetOrCreateStore(IGameContext gameContext)
    {
        return Stores.GetValue(gameContext, static ctx =>
        {
            var plugIn = Get(ctx);
            var cfg = plugIn?.Configuration ?? new MonsterKillCounterConfiguration();
            var seasonName = string.IsNullOrWhiteSpace(cfg.SeasonName)
                ? ResolveSeasonName()
                : cfg.SeasonName.Trim();
            var backend = HnmoPlayerStateRowStoreRegistry.GetBackend(cfg.StateFilePath);
            return new ServerKillStore(backend, seasonName);
        });
    }

    private sealed class ServerKillStore(IHnmoPlayerStateRowBackend backend, string seasonName)
    {
        private readonly ConcurrentDictionary<Guid, CharacterKillEntry> _entries = new();

        public CharacterKillEntry GetOrLoad(Guid characterId)
        {
            var entry = this._entries.GetOrAdd(characterId, id => this.LoadEntry(id));
            if (!entry.Loaded && !entry.Corrupt)
            {
                this.TryRetryLoad(characterId, entry);
            }

            return entry;
        }

        public bool FlushIfDirty(Guid characterId)
        {
            if (!this._entries.TryGetValue(characterId, out var entry))
            {
                return true;
            }

            if (!entry.Loaded && !entry.Corrupt)
            {
                this.TryRetryLoad(characterId, entry);
            }

            for (var attempt = 0; attempt < 5; attempt++)
            {
                string json;
                long flushedTotal;
                Dictionary<short, long> flushedByMonster;
                long? expectedVersion;
                lock (entry.Gate)
                {
                    if (entry.Corrupt)
                    {
                        return true;
                    }

                    if (!entry.Loaded)
                    {
                        return false;
                    }

                    if (!entry.Dirty)
                    {
                        return true;
                    }

                    flushedTotal = entry.Total;
                    flushedByMonster = new Dictionary<short, long>(entry.ByMonster);
                    expectedVersion = entry.Version;
                    json = JsonSerializer.Serialize(new KillPayload(flushedTotal, flushedByMonster), JsonOptions);
                }

                var scopeId = BuildScopeId(seasonName, characterId);
                if (backend is IHnmoVersionedRowBackend versioned)
                {
                    bool committed;
                    try
                    {
                        committed = versioned.TryCommit(
                            new HnmoVersionedWrite(new HnmoFeatureRow(FeatureKey, scopeId, json, DateTime.UtcNow), expectedVersion),
                            [],
                            []);
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Trace.TraceWarning(
                            $"MonsterKillCounter: failed to save kills for {characterId} ({ex.GetType().Name}: {ex.Message}).");
                        return false;
                    }

                    if (committed)
                    {
                        lock (entry.Gate)
                        {
                            entry.FlushedTotal = flushedTotal;
                            entry.FlushedByMonster = flushedByMonster;
                            entry.Version = (expectedVersion ?? 0) + 1;
                            if (entry.Total == flushedTotal)
                            {
                                entry.Dirty = false;
                            }
                        }

                        return true;
                    }

                    // Version conflict: another server saved meanwhile. Re-read latest and add only kills since our last good save.
                    if (!this.TryLoadFromStore(characterId, out var latestTotal, out var latestByMonster, out var latestVersion, out var corrupt))
                    {
                        return false;
                    }

                    if (corrupt)
                    {
                        lock (entry.Gate)
                        {
                            entry.Corrupt = true;
                        }

                        return true;
                    }

                    lock (entry.Gate)
                    {
                        var deltaTotal = Math.Max(0, entry.Total - entry.FlushedTotal);
                        var deltaByMonster = new Dictionary<short, long>();
                        foreach (var (mob, count) in entry.ByMonster)
                        {
                            var delta = count - entry.FlushedByMonster.GetValueOrDefault(mob);
                            if (delta > 0)
                            {
                                deltaByMonster[mob] = delta;
                            }
                        }

                        entry.ByMonster.Clear();
                        if (latestByMonster is not null)
                        {
                            foreach (var (mob, count) in latestByMonster)
                            {
                                entry.ByMonster[mob] = count;
                            }
                        }

                        foreach (var (mob, delta) in deltaByMonster)
                        {
                            CollectionsMarshal.GetValueRefOrAddDefault(entry.ByMonster, mob, out _) += delta;
                        }

                        entry.Total = latestTotal + deltaTotal;
                        entry.FlushedTotal = latestTotal;
                        entry.FlushedByMonster = latestByMonster is not null ? new Dictionary<short, long>(latestByMonster) : new();
                        entry.Version = latestVersion;
                        entry.Dirty = deltaTotal > 0;
                    }

                    continue;
                }

                try
                {
                    backend.UpsertBatch([new HnmoFeatureRow(FeatureKey, scopeId, json, DateTime.UtcNow, null)], []);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.TraceWarning(
                        $"MonsterKillCounter: failed to save kills for {characterId} ({ex.GetType().Name}: {ex.Message}).");
                    return false;
                }

                lock (entry.Gate)
                {
                    entry.FlushedTotal = flushedTotal;
                    entry.FlushedByMonster = flushedByMonster;
                    if (entry.Total == flushedTotal)
                    {
                        entry.Dirty = false;
                    }
                }

                return true;
            }

            return false;
        }

        public void RemoveEntry(Guid characterId)
        {
            if (this._entries.TryGetValue(characterId, out var entry))
            {
                lock (entry.Gate)
                {
                    if (!entry.Dirty)
                    {
                        this._entries.TryRemove(new KeyValuePair<Guid, CharacterKillEntry>(characterId, entry));
                    }
                }
            }
        }

        private CharacterKillEntry LoadEntry(Guid characterId)
        {
            var entry = new CharacterKillEntry();
            if (!this.TryLoadFromStore(characterId, out var loadedTotal, out var loadedByMonster, out var loadedVersion, out var corrupt))
            {
                return entry;
            }

            if (corrupt)
            {
                entry.Corrupt = true;
                return entry;
            }

            entry.Total = loadedTotal;
            entry.FlushedTotal = loadedTotal;
            entry.Version = loadedVersion;
            if (loadedByMonster is not null)
            {
                foreach (var (mob, count) in loadedByMonster)
                {
                    entry.ByMonster[mob] = count;
                    entry.FlushedByMonster[mob] = count;
                }
            }

            entry.Loaded = true;
            return entry;
        }

        private void TryRetryLoad(Guid characterId, CharacterKillEntry entry)
        {
            if (!this.TryLoadFromStore(characterId, out var loadedTotal, out var loadedByMonster, out var loadedVersion, out var corrupt))
            {
                return;
            }

            lock (entry.Gate)
            {
                if (entry.Loaded || entry.Corrupt)
                {
                    return;
                }

                if (corrupt)
                {
                    entry.Corrupt = true;
                    return;
                }

                entry.Total += loadedTotal;
                entry.FlushedTotal = loadedTotal;
                entry.Version = loadedVersion;
                if (loadedByMonster is not null)
                {
                    foreach (var (mob, count) in loadedByMonster)
                    {
                        CollectionsMarshal.GetValueRefOrAddDefault(entry.ByMonster, mob, out _) += count;
                        entry.FlushedByMonster[mob] = count;
                    }
                }

                entry.Loaded = true;
            }
        }

        private bool TryLoadFromStore(
            Guid characterId,
            out long total,
            out Dictionary<short, long>? byMonster,
            out long? version,
            out bool corrupt)
        {
            total = 0;
            byMonster = null;
            version = null;
            corrupt = false;
            var scopeId = BuildScopeId(seasonName, characterId);
            if (backend is IHnmoVersionedRowBackend versioned)
            {
                HnmoVersionedRow? versionedRow;
                try
                {
                    versionedRow = versioned.FindVersioned(FeatureKey, scopeId);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.TraceWarning(
                        $"MonsterKillCounter: failed to load kills for {characterId} ({ex.GetType().Name}: {ex.Message}).");
                    return false;
                }

                if (versionedRow is null)
                {
                    return true;
                }

                try
                {
                    var payload = JsonSerializer.Deserialize<KillPayload>(versionedRow.Row.PayloadJson, JsonOptions);
                    if (payload is not null)
                    {
                        total = payload.Total;
                        byMonster = payload.ByMonster;
                        version = versionedRow.Version;
                        return true;
                    }

                    corrupt = true;
                    return true;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.TraceWarning(
                        $"MonsterKillCounter: corrupt kills row for {characterId} ({ex.GetType().Name}: {ex.Message}); leaving row untouched.");
                    corrupt = true;
                    return true;
                }
            }

            IReadOnlyList<HnmoFeatureRow> rows;
            try
            {
                rows = backend.LoadAll(FeatureKey);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceWarning(
                    $"MonsterKillCounter: failed to load kills for {characterId} ({ex.GetType().Name}: {ex.Message}).");
                return false;
            }

            foreach (var row in rows)
            {
                if (!string.Equals(row.ScopeId, scopeId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    var payload = JsonSerializer.Deserialize<KillPayload>(row.PayloadJson, JsonOptions);
                    if (payload is not null)
                    {
                        total = payload.Total;
                        byMonster = payload.ByMonster;
                        return true;
                    }

                    corrupt = true;
                    return true;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.TraceWarning(
                        $"MonsterKillCounter: corrupt kills row for {characterId} ({ex.GetType().Name}: {ex.Message}); leaving row untouched.");
                    corrupt = true;
                    return true;
                }
            }

            return true;
        }

        private static string BuildScopeId(string season, Guid characterId) => $"{season}|{characterId:N}";
    }

    private sealed class CharacterKillEntry
    {
        public object Gate { get; } = new();

        public long Total { get; set; }

        public long FlushedTotal { get; set; }

        public long? Version { get; set; }

        public Dictionary<short, long> ByMonster { get; init; } = new();

        public Dictionary<short, long> FlushedByMonster { get; set; } = new();

        public bool Dirty { get; set; }

        public bool Loaded { get; set; }

        public bool Corrupt { get; set; }
    }

    private sealed record KillPayload(long Total, Dictionary<short, long>? ByMonster);
}
