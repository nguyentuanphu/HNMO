// <copyright file="RaklionEventDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Raklion;

using System.Text.Json.Serialization;

/// <summary>The settings of the hatchery of Raklion. All names are stored. <see cref="CreateDefault"/> fills the lists.</summary>
public class RaklionEventDefinition
{
    /// <summary>Gets or sets the number of the hatchery.</summary>
    public short HatcheryMapNumber { get; set; } = 58;

    /// <summary>Gets or sets the number of the map to which the players are brought.</summary>
    public short RaklionMapNumber { get; set; } = 57;

    /// <summary>Gets or sets the number of the wave with the eggs.</summary>
    public byte SpiderEggWaveNumber { get; set; } = 1;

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

    /// <summary>Gets or sets until when the hatchery is closed after a fight.</summary>
    /// <remarks>The event itself sets it, so that the hatchery stays closed when the server starts again.</remarks>
    [JsonConverter(typeof(LenientUtcTimeConverter))]
    public DateTime? HatcheryClosedUntilUtc { get; set; }

    /// <summary>Gets or sets when the players have to go after the fight.</summary>
    public TimeSpan PlayerRemovalDelay { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Gets or sets the time between two skills of Selupan.</summary>
    public TimeSpan SelupanSkillDelay { get; set; } = TimeSpan.FromMilliseconds(1500);

    /// <summary>Gets or sets how far from the target of Selupan its area skills hit players.</summary>
    public int AreaSkillRadius { get; set; } = 6;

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

    /// <summary>Gets or sets the shortest way of a teleport, in columns and in rows.</summary>
    public int TeleportMinimumDistance { get; set; } = 3;

    /// <summary>Gets or sets the longest way of a teleport.</summary>
    public int TeleportMaximumDistance { get; set; } = 6;

    /// <summary>Gets or sets how long players are frozen.</summary>
    public TimeSpan FreezeDuration { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Gets or sets how much of its health Selupan heals, in percent.</summary>
    public int HealPercentage { get; set; } = 5;

    /// <summary>Gets or sets how long nobody can hurt Selupan.</summary>
    public TimeSpan InvincibilityDuration { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Gets or sets by how much each level of its rage makes Selupan stronger.</summary>
    public int BerserkDamagePerLevel { get; set; } = 300;

    /// <summary>Gets or sets how much health Selupan has at the most in the patterns from 2 on, in percent.</summary>
    public IList<int> PatternHealthThresholds { get; set; } = [];

    /// <summary>Gets or sets the levels of its rage in the patterns from 1 on.</summary>
    public IList<int> PatternBerserkLevels { get; set; } = [];

    /// <summary>Gets or sets the first pattern in which it freezes a player.</summary>
    public int FreezeStartPattern { get; set; } = 2;

    /// <summary>Gets or sets the first pattern in which it heals itself.</summary>
    public int HealStartPattern { get; set; } = 4;

    /// <summary>Gets or sets the first pattern in which it calls its helpers.</summary>
    public int SummonStartPattern { get; set; } = 5;

    /// <summary>Gets or sets the first pattern in which it makes itself invincible.</summary>
    public int InvincibilityStartPattern { get; set; } = 7;

    /// <summary>Gets or sets how often an Iron Knight stabs instead of its usual attack, in percent.</summary>
    public int IronKnightStabChance { get; set; } = 30;

    /// <summary>Makes the settings of a new server.</summary>
    /// <returns>The settings.</returns>
    public static RaklionEventDefinition CreateDefault() => new()
    {
        PatternHealthThresholds = [80, 60, 50, 40, 20, 10],
        PatternBerserkLevels = [0, 1, 2, 2, 3, 4, 4],
        FullyPushedCharacterClassNumbers = [4, 6, 7, 12, 13, 16, 17],
    };

    /// <summary>Gets how far a skill pushes a player.</summary>
    /// <param name="characterClass">The number of the class.</param>
    /// <param name="distance">The distance of the skill.</param>
    /// <returns>The distance for this player.</returns>
    public int GetPushDistance(byte characterClass, int distance)
        => this.FullyPushedCharacterClassNumbers.Contains(characterClass) ? distance : Math.Min(distance, this.LimitedPushDistance);
}
