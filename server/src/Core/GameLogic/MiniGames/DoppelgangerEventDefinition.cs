// <copyright file="DoppelgangerEventDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using HNMO.DataModel.Configuration;

/// <summary>The settings of the Doppelganger event.</summary>
/// <remarks>
/// Two kinds of monsters are the same if they have the same number. One which is missing or switched off just doesn't appear.
/// The lists and the references are empty until <see cref="DoppelgangerDefaults"/> or the stored data fill them.
/// </remarks>
public class DoppelgangerEventDefinition
{
    /// <summary>Gets or sets the ways to the magic circle, one for each map.</summary>
    public IList<DoppelgangerPath> Paths { get; set; } = [];

    /// <summary>Gets or sets how strong the monsters are, by the highest level of the players.</summary>
    public IList<DoppelgangerMonsterScaling> MonsterScalings { get; set; } = [];

    /// <summary>Gets or sets the time after which the players are told again how it stands.</summary>
    public TimeSpan PlayInfoInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Gets or sets the number of monsters at the magic circle with which the game is lost.</summary>
    public int MaximumGoalCount { get; set; } = 3;

    /// <summary>Gets or sets the time between two herds.</summary>
    public TimeSpan HerdInterval { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>Gets or sets the sizes of the herds.</summary>
    public IList<DoppelgangerHerdSize> HerdSizes { get; set; } = [];

    /// <summary>Gets or sets the kinds of monsters in the herds.</summary>
    public IList<MonsterDefinition> HerdMonsters { get; set; } = [];

    /// <summary>Gets or sets those of the herds which always attack first.</summary>
    public IList<MonsterDefinition> AlwaysAttackingMonsters { get; set; } = [];

    /// <summary>Gets or sets the chance that one of the other monsters attacks first.</summary>
    public double AttackFirstChance { get; set; } = 0.7;

    /// <summary>Gets or sets the monsters which come besides the herds.</summary>
    public IList<DoppelgangerMonsterSpawn> AdditionalSpawns { get; set; } = [];

    /// <summary>Gets or sets the ice walker.</summary>
    public MonsterDefinition? IceWalker { get; set; }

    /// <summary>Gets or sets the time after which the ice walkers come.</summary>
    public TimeSpan IceWalkerSpawnTime { get; set; } = new(0, 5, 55);

    /// <summary>Gets or sets the time in which they have to be killed.</summary>
    public TimeSpan IceWalkerMissionDuration { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Gets or sets the first area of the path in which they can be.</summary>
    public int IceWalkerMinimumPosition { get; set; } = 3;

    /// <summary>Gets or sets the last area of the path in which they can be.</summary>
    public int IceWalkerMaximumPosition { get; set; } = 18;

    /// <summary>Gets or sets how much stronger the next monsters are if an ice walker is left.</summary>
    public float IceWalkerMissionFailedMultiplier { get; set; } = 2;

    /// <summary>Gets or sets the monsters which leave chests.</summary>
    public IList<MonsterDefinition> InterimChestMonsters { get; set; } = [];

    /// <summary>Gets or sets the chest which these monsters leave. Its groups of items say what is in it.</summary>
    public MonsterDefinition? InterimRewardChest { get; set; }

    /// <summary>Gets or sets the number of these chests.</summary>
    public int InterimChestCount { get; set; } = 3;

    /// <summary>Gets or sets the time after which they disappear.</summary>
    public TimeSpan InterimChestDuration { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Gets or sets the larva, which can be in such a chest.</summary>
    public MonsterDefinition? Larva { get; set; }

    /// <summary>Gets or sets the chance of larvae instead of items.</summary>
    public double LarvaChance { get; set; } = 0.6;

    /// <summary>Gets or sets the chest at the end.</summary>
    public MonsterDefinition? FinalRewardChest { get; set; }
}
