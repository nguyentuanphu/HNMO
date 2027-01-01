// <copyright file="CustomInvasionRuntime.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Runtime scheduler for signed custom boss invasions (row 111).
/// Reads exclusively through <see cref="CustomModulesPackStore"/> (shared door with AE)
/// and stays fail-closed when <c>invasions</c> is off or no verified pack is active.
/// </summary>
public sealed class CustomInvasionRuntime
{
    /// <summary>Module switch key on <see cref="SignedCustomPackPayload.Switches"/>.</summary>
    public const string ModuleSwitchKey = "invasions";

    /// <summary>Default cooldown between waves for the same invasion definition.</summary>
    public static readonly TimeSpan DefaultRespawnInterval = TimeSpan.FromMinutes(60);

    /// <summary>Maximum allowed monsters per single wave.</summary>
    public const int MaxSpawnCountPerWave = 30;

    private readonly CustomModulesPackStore _packStore;
    private readonly object _sync = new();
    private readonly Dictionary<string, DateTimeOffset> _lastSpawnByKey = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Initializes a new instance of the <see cref="CustomInvasionRuntime"/> class.</summary>
    /// <param name="packStore">Shared pack store; defaults to <see cref="CustomModulesPackStore.SharedDefault"/>.</param>
    public CustomInvasionRuntime(CustomModulesPackStore? packStore = null)
    {
        this._packStore = packStore ?? CustomModulesPackStore.SharedDefault;
    }

    /// <summary>Scheduled spawn plan for one custom boss invasion wave.</summary>
    public sealed record InvasionWavePlan(
        string InvasionKey,
        int MonsterId,
        int MapId,
        int X,
        int Y,
        int Radius,
        int SpawnCount,
        double Scale,
        double HpMultiplier,
        double DamageMultiplier,
        string AnnouncementEn,
        string AnnouncementVi);

    /// <summary>Drop reward outcome recorded when a custom invasion boss is defeated.</summary>
    public sealed record InvasionDropResult(bool Granted, string Reason, int MonsterId, int MapId);

    /// <summary>Evaluates all invasions due to spawn for <paramref name="realmKey"/> at <paramref name="nowUtc"/>.</summary>
    /// <param name="realmKey">Target realm key (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="respawnInterval">Optional cooldown between spawns; defaults to <see cref="DefaultRespawnInterval"/>.</param>
    /// <returns>Wave plans due right now; empty when disabled or cooling down.</returns>
    public IReadOnlyList<InvasionWavePlan> EvaluateDueInvasions(
        string realmKey,
        DateTimeOffset nowUtc,
        TimeSpan? respawnInterval = null)
    {
        if (string.IsNullOrWhiteSpace(realmKey) || !this._packStore.IsModuleActive(realmKey, ModuleSwitchKey))
        {
            return [];
        }

        var pack = this._packStore.GetActivePack(realmKey);
        if (pack is null || pack.InvasionsConfig.Count == 0)
        {
            return [];
        }

        var cooldown = respawnInterval ?? DefaultRespawnInterval;
        if (cooldown <= TimeSpan.Zero)
        {
            cooldown = DefaultRespawnInterval;
        }

        var due = new List<InvasionWavePlan>();
        lock (this._sync)
        {
            for (var i = 0; i < pack.InvasionsConfig.Count; i++)
            {
                var def = pack.InvasionsConfig[i];
                var key = BuildKey(realmKey, def, i);
                if (this._lastSpawnByKey.TryGetValue(key, out var lastSpawn) && (nowUtc - lastSpawn) < cooldown)
                {
                    continue;
                }

                this._lastSpawnByKey[key] = nowUtc;
                var (en, vi) = BuildAnnouncement(def);
                due.Add(new InvasionWavePlan(
                    key,
                    def.MonsterId,
                    Math.Clamp(def.MapId, 0, 255),
                    Math.Clamp(def.X, 0, 255),
                    Math.Clamp(def.Y, 0, 255),
                    Math.Clamp(def.Radius, 0, 30),
                    Math.Clamp(def.SpawnCount, 1, MaxSpawnCountPerWave),
                    Math.Clamp(def.Scale, 1.0, 2.0),
                    Math.Clamp(def.HpMultiplier, 0.5, 20.0),
                    Math.Clamp(def.DamageMultiplier, 0.5, 10.0),
                    en,
                    vi));
            }
        }

        return due;
    }

    /// <summary>Builds safe localized EN/VI announcement text for an invasion definition.</summary>
    /// <param name="def">Invasion definition.</param>
    /// <returns>English and Vietnamese notice text.</returns>
    public static (string En, string Vi) BuildAnnouncement(SignedInvasionDefinition def)
    {
        ArgumentNullException.ThrowIfNull(def);
        var en = !string.IsNullOrWhiteSpace(def.AnnounceNotice?.En)
            ? TrimNotice(def.AnnounceNotice!.En)
            : $"Custom boss invasion (monster #{def.MonsterId}) has appeared on map {def.MapId}!";
        var vi = !string.IsNullOrWhiteSpace(def.AnnounceNotice?.Vi)
            ? TrimNotice(def.AnnounceNotice!.Vi)
            : $"Boss xâm lăng tùy chỉnh (quái #{def.MonsterId}) đã xuất hiện tại bản đồ {def.MapId}!";
        return (en, vi);
    }

    /// <summary>Evaluates whether a boss kill triggers a reward drop (fail-closed when module is off).</summary>
    /// <param name="realmKey">Target realm key.</param>
    /// <param name="monsterId">Defeated monster ID.</param>
    /// <param name="mapId">Map ID where defeated.</param>
    /// <param name="grantDrop">Optional callback executed when eligible.</param>
    /// <returns>Drop evaluation result.</returns>
    public InvasionDropResult TryHandleBossDefeated(
        string realmKey,
        int monsterId,
        int mapId,
        Action<SignedInvasionDefinition>? grantDrop = null)
    {
        if (string.IsNullOrWhiteSpace(realmKey) || !this._packStore.IsModuleActive(realmKey, ModuleSwitchKey))
        {
            return new InvasionDropResult(false, "module_disabled", monsterId, mapId);
        }

        var match = this._packStore.GetActivePack(realmKey)?.InvasionsConfig
            .FirstOrDefault(d => d.MonsterId == monsterId && d.MapId == mapId);
        if (match is null)
        {
            return new InvasionDropResult(false, "not_active_invasion", monsterId, mapId);
        }

        grantDrop?.Invoke(match);
        return new InvasionDropResult(true, "dropped", monsterId, mapId);
    }

    /// <summary>Seeds a persisted last-spawn timestamp for <paramref name="invasionKey"/> (used across restarts).</summary>
    /// <param name="invasionKey">The invasion key.</param>
    /// <param name="lastSpawnUtc">The last spawn timestamp in UTC.</param>
    public void SeedLastSpawn(string invasionKey, DateTimeOffset lastSpawnUtc)
    {
        if (string.IsNullOrWhiteSpace(invasionKey))
        {
            return;
        }

        lock (this._sync)
        {
            this._lastSpawnByKey[invasionKey] = lastSpawnUtc;
        }
    }

    /// <summary>Returns a snapshot of tracked last-spawn timestamps for persistence.</summary>
    /// <returns>Dictionary mapping invasion keys to UTC last-spawn timestamps.</returns>
    public IReadOnlyDictionary<string, DateTimeOffset> GetLastSpawnsSnapshot()
    {
        lock (this._sync)
        {
            return new Dictionary<string, DateTimeOffset>(this._lastSpawnByKey, StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>Clears tracked respawn timers (primarily for tests).</summary>
    public void ResetCooldowns()
    {
        lock (this._sync)
        {
            this._lastSpawnByKey.Clear();
        }
    }

    private static string BuildKey(string realmKey, SignedInvasionDefinition def, int index)
        => $"{realmKey.Trim().ToLowerInvariant()}:{index}:{def.MonsterId}:{def.MapId}:{def.X}:{def.Y}";

    private static string TrimNotice(string text)
    {
        var clean = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return clean.Length > 160 ? clean[..160] : clean;
    }
}
