// <copyright file="PlayerKillCounterService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.GameplayQoL;

using System.IO;
using System.Text.Json;
using HNMO.GameLogic.PlugIns;
using HNMO.Persistence;

/// <summary>
/// Tracks lifetime PvP kills, current PvP kill streak, and best PvP kill streak per character
/// across all four realms (Season 6.3, Season 9, Arena, and Classic 0.97d), including Arena/Duel/GuildWar kills.
/// </summary>
public sealed class PlayerKillCounterService
{
    private const string FeatureName = "pvp_kill_counter";
    private static readonly TimeSpan SameVictimCooldown = TimeSpan.FromMinutes(3);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IHnmoPlayerStateRowBackend? _backendOverride;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly Dictionary<Guid, PlayerKillStats> _statsCache = new();
    private readonly Dictionary<(Guid KillerAccountId, Guid VictimCharacterId), DateTimeOffset> _recentVictimKills = new();
    private bool _loaded;
    private readonly object _gate = new();

    /// <summary>Initializes a new instance of the <see cref="PlayerKillCounterService"/> class.</summary>
    /// <param name="backend">Persistence backend.</param>
    /// <param name="utcNow">Optional clock delegate.</param>
    public PlayerKillCounterService(IHnmoPlayerStateRowBackend backend, Func<DateTimeOffset>? utcNow = null)
    {
        this._backendOverride = backend ?? throw new ArgumentNullException(nameof(backend));
        this._utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    private PlayerKillCounterService()
    {
        this._utcNow = () => DateTimeOffset.UtcNow;
    }

    /// <summary>Gets the shared default instance backed by the save folder.</summary>
    public static PlayerKillCounterService Shared { get; } = new();

    private IHnmoPlayerStateRowBackend Backend => this._backendOverride
        ?? HnmoPlayerStateRowStoreRegistry.GetBackend(Path.Combine(AppContext.BaseDirectory, "save", HnmoStateStore.StateFileName));

    /// <summary>Records a PvP kill from <paramref name="killer"/> against <paramref name="victim"/>.</summary>
    /// <param name="killer">Killing player.</param>
    /// <param name="victim">Killed player.</param>
    /// <returns>Updated stats for the killer, or <see langword="null"/> if invalid/self-kill/bot.</returns>
    public PlayerKillStats? RecordPvpKill(Player killer, Player victim)
    {
        if (killer == victim
            || killer.Account is not { IsBot: false } killerAcc
            || victim.Account is not { IsBot: false } victimAcc
            || killerAcc.GetId() == victimAcc.GetId()
            || killer.SelectedCharacter is not { } killerChar
            || victim.SelectedCharacter is not { } victimChar)
        {
            return null;
        }

        var now = this._utcNow();
        lock (this._gate)
        {
            var pairKey = (killerAcc.GetId(), victimChar.Id);
            if (this._recentVictimKills.TryGetValue(pairKey, out var lastKill) && now - lastKill < SameVictimCooldown)
            {
                return null;
            }

            this._recentVictimKills[pairKey] = now;
            if (this._recentVictimKills.Count > 4096)
            {
                var cutoff = now - SameVictimCooldown;
                foreach (var stale in this._recentVictimKills.Where(kv => kv.Value < cutoff).Select(kv => kv.Key).ToList())
                {
                    this._recentVictimKills.Remove(stale);
                }
            }

            var killerStats = this.LoadOrNew(killerChar.Id, killerChar.Name, now);
            var nextStreak = killerStats.CurrentStreak + 1;
            var updatedKiller = killerStats with
            {
                CharacterName = killerChar.Name,
                TotalKills = killerStats.TotalKills + 1,
                CurrentStreak = nextStreak,
                BestStreak = Math.Max(killerStats.BestStreak, nextStreak),
                UpdatedAtUtc = now,
            };

            this._statsCache[killerChar.Id] = updatedKiller;
            var victimStats = this.LoadOrNew(victimChar.Id, victimChar.Name, now);
            var rows = new List<HnmoFeatureRow>
            {
                new(FeatureName, killerChar.Id.ToString("N"), JsonSerializer.Serialize(updatedKiller, JsonOptions), now.UtcDateTime),
            };
            if (victimStats.CurrentStreak > 0)
            {
                var updatedVictim = victimStats with
                {
                    CharacterName = victimChar.Name,
                    CurrentStreak = 0,
                    UpdatedAtUtc = now,
                };
                this._statsCache[victimChar.Id] = updatedVictim;
                rows.Add(new(FeatureName, victimChar.Id.ToString("N"), JsonSerializer.Serialize(updatedVictim, JsonOptions), now.UtcDateTime));
            }

            this.Backend.UpsertBatch(rows, []);
            return updatedKiller;
        }
    }

    /// <summary>Gets the PvP kill stats for <paramref name="characterId"/>.</summary>
    /// <param name="characterId">Character ID.</param>
    /// <returns>Current stats (zeros if none recorded yet).</returns>
    public PlayerKillStats GetStats(Guid characterId)
    {
        lock (this._gate)
        {
            return this.LoadOrNew(characterId, string.Empty, this._utcNow());
        }
    }

    private PlayerKillStats LoadOrNew(Guid characterId, string name, DateTimeOffset now)
    {
        if (!this._loaded)
        {
            foreach (var row in this.Backend.LoadAll(FeatureName))
            {
                try
                {
                    var parsed = JsonSerializer.Deserialize<PlayerKillStats>(row.PayloadJson, JsonOptions);
                    if (parsed is not null)
                    {
                        this._statsCache[parsed.CharacterId] = parsed;
                    }
                }
                catch
                {
                }
            }

            this._loaded = true;
        }

        return this._statsCache.TryGetValue(characterId, out var cached)
            ? cached
            : new PlayerKillStats(characterId, name, 0, 0, 0, now);
    }
}

/// <summary>Persisted PvP kill statistics for a character.</summary>
/// <param name="CharacterId">Character ID.</param>
/// <param name="CharacterName">Last known character name.</param>
/// <param name="TotalKills">Lifetime PvP kills.</param>
/// <param name="CurrentStreak">Current PvP kill streak without dying.</param>
/// <param name="BestStreak">Highest PvP kill streak achieved.</param>
/// <param name="UpdatedAtUtc">Last update timestamp.</param>
public sealed record PlayerKillStats(
    Guid CharacterId,
    string CharacterName,
    int TotalKills,
    int CurrentStreak,
    int BestStreak,
    DateTimeOffset UpdatedAtUtc);
