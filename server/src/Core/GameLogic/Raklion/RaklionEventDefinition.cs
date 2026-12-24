// <copyright file="RaklionEventDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Raklion;

/// <summary>The settings of the hatchery of Raklion. Unconfirmed: the names which the specification doesn't have.</summary>
public class RaklionEventDefinition
{
    /// <summary>Gets or sets the number of the hatchery.</summary>
    public short HatcheryMapNumber { get; set; } = 58;

    /// <summary>Gets or sets the number of the map to which the players are brought.</summary>
    public short RaklionMapNumber { get; set; } = 57;

    /// <summary>Gets or sets the number of the wave with the eggs.</summary>
    public byte EggWaveNumber { get; set; } = 1;

    /// <summary>Gets or sets the number of the wave with Selupan.</summary>
    public byte SelupanWaveNumber { get; set; } = 2;

    /// <summary>Gets or sets the number of the wave with the monsters which Selupan calls.</summary>
    public byte SummonWaveNumber { get; set; } = 3;

    /// <summary>Gets or sets with how many eggs left the players are told.</summary>
    public int SpiderEggNotifyCount { get; set; } = 5;

    /// <summary>Gets or sets the time between the last egg and Selupan.</summary>
    public TimeSpan SelupanAppearanceDelay { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Gets or sets how long the hatchery stays open after Selupan has come.</summary>
    public TimeSpan HatcheryCloseDelay { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Gets or sets how long the hatchery stays closed after the fight.</summary>
    public TimeSpan HatcheryOpenDelay { get; set; } = TimeSpan.FromHours(12);

    /// <summary>Gets or sets when the players have to go after the fight.</summary>
    public TimeSpan PlayerRemovalDelay { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Gets or sets the time between two skills of Selupan.</summary>
    public TimeSpan SkillInterval { get; set; } = TimeSpan.FromMilliseconds(1500);

    /// <summary>Gets or sets how far the skills of Selupan reach.</summary>
    public int SkillRadius { get; set; } = 6;

    /// <summary>Gets or sets how far players can be from Selupan at the most when it falls onto the ground. At this distance they aren't hit any more.</summary>
    public int FallRadius { get; set; } = 4;

    /// <summary>Gets or sets how far it pushes them.</summary>
    public int FallPushDistance { get; set; } = 4;

    /// <summary>Gets or sets how far the strike of ice pushes the players.</summary>
    public int IceStrikePushDistance { get; set; } = 10;

    /// <summary>Gets or sets how far players of the other classes are pushed at the most.</summary>
    public int LimitedPushDistance { get; set; } = 2;

    /// <summary>Gets or sets the numbers of the classes which are pushed the whole distance.</summary>
    public IList<byte> FullyPushedCharacterClassNumbers { get; set; } = [];

    /// <summary>Gets or sets the shortest way of a teleport.</summary>
    public int MinimumTeleportDistance { get; set; } = 3;

    /// <summary>Gets or sets the longest way of a teleport.</summary>
    public int MaximumTeleportDistance { get; set; } = 6;

    /// <summary>Gets or sets how long players are frozen.</summary>
    public TimeSpan FreezeDuration { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Gets or sets how much of its health Selupan heals, in percent.</summary>
    public int HealPercentage { get; set; } = 5;

    /// <summary>Gets or sets how long nobody can hurt Selupan.</summary>
    public TimeSpan InvincibilityDuration { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Gets or sets by how much each level of its rage makes Selupan stronger.</summary>
    public int DamagePerBerserkLevel { get; set; } = 300;

    /// <summary>Gets how far a skill pushes a player.</summary>
    /// <param name="characterClass">The number of the class.</param>
    /// <param name="distance">The distance of the skill.</param>
    /// <returns>The distance for this player.</returns>
    public int GetPushDistance(byte characterClass, int distance)
        => this.FullyPushedCharacterClassNumbers.Contains(characterClass) ? distance : Math.Min(distance, this.LimitedPushDistance);
}
