// <copyright file="IBossContributionTracker.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Tracks bounded attacker damage contribution and party eligibility for world boss encounters.</summary>
public interface IBossContributionTracker
{
    /// <summary>Gets the active configuration options.</summary>
    BossContributionOptions Options { get; }

    /// <summary>Returns whether this tracker is enabled for the specified realm season key.</summary>
    /// <param name="season">The realm season key (for example <c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
    /// <returns><c>true</c> when enabled and supported for <paramref name="season"/>.</returns>
    bool IsEnabledForSeason(string season);

    /// <summary>Initializes or resets tracking state for a boss encounter.</summary>
    /// <param name="bossInstanceId">The encounter instance identifier.</param>
    /// <param name="bossMaxHealth">The boss maximum health.</param>
    void BeginEncounter(Guid bossInstanceId, long bossMaxHealth);

    /// <summary>Records damage from an attacker against a tracked boss encounter.</summary>
    /// <param name="bossInstanceId">The encounter instance identifier.</param>
    /// <param name="characterId">The attacking character identifier.</param>
    /// <param name="partyId">The attacker's party identifier, or <see cref="Guid.Empty"/> if solo.</param>
    /// <param name="damage">Positive damage dealt.</param>
    /// <param name="mapNumber">Map number where the hit occurred.</param>
    /// <param name="x">Attacker X coordinate.</param>
    /// <param name="y">Attacker Y coordinate.</param>
    /// <param name="hitUtc">UTC timestamp of the hit.</param>
    void RecordDamage(Guid bossInstanceId, Guid characterId, Guid partyId, long damage, short mapNumber, byte x, byte y, DateTime hitUtc);

    /// <summary>Checks whether two positions are on the same map and within <paramref name="maxDistance"/> tiles.</summary>
    /// <param name="anchorMapNumber">Anchor map number.</param>
    /// <param name="anchorX">Anchor X coordinate.</param>
    /// <param name="anchorY">Anchor Y coordinate.</param>
    /// <param name="candidateMapNumber">Candidate map number.</param>
    /// <param name="candidateX">Candidate X coordinate.</param>
    /// <param name="candidateY">Candidate Y coordinate.</param>
    /// <param name="maxDistance">Maximum inclusive tile distance.</param>
    /// <returns><c>true</c> if within proximity.</returns>
    bool IsWithinPartyProximity(short anchorMapNumber, byte anchorX, byte anchorY, short candidateMapNumber, byte candidateX, byte candidateY, int maxDistance);

    /// <summary>Returns a point-in-time snapshot for the specified encounter.</summary>
    /// <param name="bossInstanceId">The encounter instance identifier.</param>
    /// <returns>The encounter snapshot.</returns>
    BossContributionSnapshot GetSnapshot(Guid bossInstanceId);

    /// <summary>Returns contributors eligible for rewards considering damage share and party proximity to the boss.</summary>
    /// <param name="bossInstanceId">The encounter instance identifier.</param>
    /// <param name="bossMapNumber">Map number of the boss at completion.</param>
    /// <param name="bossX">X coordinate of the boss at completion.</param>
    /// <param name="bossY">Y coordinate of the boss at completion.</param>
    /// <returns>Eligible entries ordered by descending damage.</returns>
    IReadOnlyList<BossContributionEntry> GetEligibleContributors(Guid bossInstanceId, short bossMapNumber, byte bossX, byte bossY);

    /// <summary>Removes tracking state for the specified encounter.</summary>
    /// <param name="bossInstanceId">The encounter instance identifier.</param>
    void EndEncounter(Guid bossInstanceId);
}
