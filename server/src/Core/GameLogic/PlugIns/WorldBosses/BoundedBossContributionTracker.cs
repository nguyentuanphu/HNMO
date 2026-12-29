// <copyright file="BoundedBossContributionTracker.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.WorldBosses;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.Interfaces;

/// <summary>Thread-safe, bounded (default max 40 attackers) world boss contribution ledger.</summary>
/// <param name="options">Optional configuration overrides (defaults to opt-in disabled, max 40 attackers, 0.5% damage threshold).</param>
public sealed class BoundedBossContributionTracker(BossContributionOptions? options = null) : IBossContributionTracker
{
    private readonly ConcurrentDictionary<Guid, EncounterLedger> _encounters = new();

    /// <inheritdoc />
    public BossContributionOptions Options { get; } = options ?? new BossContributionOptions();

    /// <summary>Returns whether the specified realm supports contribution ledger tracking (Classic is off).</summary>
    /// <param name="season">The realm season key.</param>
    /// <returns><c>false</c> for Classic; <c>true</c> for non-classic realms.</returns>
    public static bool IsSeasonSupported(string? season)
        => !string.Equals(HnmoSeasonInstance.Normalize(season), "classic", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    public bool IsEnabledForSeason(string season)
        => this.Options.Enabled && IsSeasonSupported(season);

    /// <inheritdoc />
    public void BeginEncounter(Guid bossInstanceId, long bossMaxHealth)
    {
        if (bossInstanceId == Guid.Empty)
        {
            return;
        }

        this._encounters[bossInstanceId] = new EncounterLedger(Math.Max(0L, bossMaxHealth));
    }

    /// <inheritdoc />
    public void RecordDamage(Guid bossInstanceId, Guid characterId, Guid partyId, long damage, short mapNumber, byte x, byte y, DateTime hitUtc)
    {
        if (bossInstanceId == Guid.Empty || characterId == Guid.Empty || damage <= 0)
        {
            return;
        }

        if (!this._encounters.TryGetValue(bossInstanceId, out var ledger))
        {
            return;
        }

        var maxAttackers = Math.Max(1, this.Options.MaximumAttackers);
        var normalizedUtc = hitUtc.Kind == DateTimeKind.Utc ? hitUtc : DateTime.SpecifyKind(hitUtc, DateTimeKind.Utc);

        lock (ledger.SyncRoot)
        {
            if (ledger.Entries.TryGetValue(characterId, out var existing))
            {
                existing.TotalDamage = SaturatingAdd(existing.TotalDamage, damage);
                existing.PartyId = partyId;
                existing.LastMapNumber = mapNumber;
                existing.LastX = x;
                existing.LastY = y;
                existing.LastHitUtc = normalizedUtc;
                return;
            }

            if (ledger.Entries.Count < maxAttackers)
            {
                ledger.Entries[characterId] = new MutableEntry(characterId, partyId, damage, mapNumber, x, y, normalizedUtc);
                return;
            }

            var lowest = ledger.Entries.Values
                .OrderBy(e => e.TotalDamage)
                .ThenBy(e => e.LastHitUtc)
                .ThenBy(e => e.CharacterId)
                .First();

            if (damage > lowest.TotalDamage)
            {
                ledger.Entries.Remove(lowest.CharacterId);
                ledger.Entries[characterId] = new MutableEntry(characterId, partyId, damage, mapNumber, x, y, normalizedUtc);
            }

            ledger.EvictedCount++;
        }
    }

    /// <inheritdoc />
    public bool IsWithinPartyProximity(short anchorMapNumber, byte anchorX, byte anchorY, short candidateMapNumber, byte candidateX, byte candidateY, int maxDistance)
    {
        if (maxDistance < 0 || anchorMapNumber != candidateMapNumber)
        {
            return false;
        }

        var dx = Math.Abs(anchorX - candidateX);
        var dy = Math.Abs(anchorY - candidateY);
        return Math.Max(dx, dy) <= maxDistance;
    }

    /// <inheritdoc />
    public BossContributionSnapshot GetSnapshot(Guid bossInstanceId)
    {
        if (!this._encounters.TryGetValue(bossInstanceId, out var ledger))
        {
            return new BossContributionSnapshot(bossInstanceId, 0, 0, 0, [], new Dictionary<Guid, long>());
        }

        lock (ledger.SyncRoot)
        {
            var minShare = Math.Max(0.0, this.Options.MinimumDamageShareFraction);
            var partyTotals = new Dictionary<Guid, long>();
            long totalTracked = 0;

            foreach (var entry in ledger.Entries.Values)
            {
                totalTracked = SaturatingAdd(totalTracked, entry.TotalDamage);
                if (entry.PartyId != Guid.Empty)
                {
                    partyTotals.TryGetValue(entry.PartyId, out var currentPartyTotal);
                    partyTotals[entry.PartyId] = SaturatingAdd(currentPartyTotal, entry.TotalDamage);
                }
            }

            var items = ledger.Entries.Values
                .OrderByDescending(e => e.TotalDamage)
                .ThenBy(e => e.LastHitUtc)
                .ThenBy(e => e.CharacterId)
                .Select(e =>
                {
                    var share = ledger.BossMaxHealth > 0 ? (double)e.TotalDamage / ledger.BossMaxHealth : 0.0;
                    return new BossContributionEntry(
                        e.CharacterId,
                        e.PartyId,
                        e.TotalDamage,
                        share,
                        e.LastMapNumber,
                        e.LastX,
                        e.LastY,
                        e.LastHitUtc,
                        share >= minShare);
                })
                .ToList();

            return new BossContributionSnapshot(bossInstanceId, ledger.BossMaxHealth, totalTracked, ledger.EvictedCount, items, partyTotals);
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<BossContributionEntry> GetEligibleContributors(Guid bossInstanceId, short bossMapNumber, byte bossX, byte bossY)
    {
        var snapshot = this.GetSnapshot(bossInstanceId);
        if (snapshot.Entries.Count == 0)
        {
            return [];
        }

        var minShare = Math.Max(0.0, this.Options.MinimumDamageShareFraction);
        var maxDist = Math.Max(0, this.Options.PartyProximityDistance);
        var eligible = new List<BossContributionEntry>(snapshot.Entries.Count);

        foreach (var entry in snapshot.Entries)
        {
            if (entry.PartyId == Guid.Empty)
            {
                if (entry.IsEligible)
                {
                    eligible.Add(entry);
                }

                continue;
            }

            var nearBoss = this.IsWithinPartyProximity(bossMapNumber, bossX, bossY, entry.LastMapNumber, entry.LastX, entry.LastY, maxDist);
            if (!nearBoss)
            {
                continue;
            }

            var partyDamage = snapshot.PartyDamageTotals.TryGetValue(entry.PartyId, out var total) ? total : 0L;
            var partyShare = snapshot.BossMaxHealth > 0 ? (double)partyDamage / snapshot.BossMaxHealth : 0.0;
            if (entry.IsEligible || partyShare >= minShare)
            {
                eligible.Add(entry);
            }
        }

        return eligible;
    }

    /// <inheritdoc />
    public void EndEncounter(Guid bossInstanceId) => this._encounters.TryRemove(bossInstanceId, out _);

    private static long SaturatingAdd(long current, long delta)
        => current > long.MaxValue - delta ? long.MaxValue : current + delta;

    private sealed class EncounterLedger(long bossMaxHealth)
    {
        public Lock SyncRoot { get; } = new();

        public long BossMaxHealth { get; } = bossMaxHealth;

        public int EvictedCount { get; set; }

        public Dictionary<Guid, MutableEntry> Entries { get; } = [];
    }

    private sealed class MutableEntry(Guid characterId, Guid partyId, long totalDamage, short lastMapNumber, byte lastX, byte lastY, DateTime lastHitUtc)
    {
        public Guid CharacterId { get; } = characterId;

        public Guid PartyId { get; set; } = partyId;

        public long TotalDamage { get; set; } = totalDamage;

        public short LastMapNumber { get; set; } = lastMapNumber;

        public byte LastX { get; set; } = lastX;

        public byte LastY { get; set; } = lastY;

        public DateTime LastHitUtc { get; set; } = lastHitUtc;
    }
}
