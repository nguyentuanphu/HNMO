// <copyright file="DoppelgangerDefaults.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using HNMO.DataModel.Configuration;

/// <summary>Makes the default settings of the Doppelganger event.</summary>
/// <remarks>Missing: the ways of the four maps, which come with the default data.</remarks>
public static class DoppelgangerDefaults
{
    private const int MaximumPlayers = 5;
    private const int LevelStep = 50;
    private const int HighestLevel = 800;

    /// <summary>Makes the settings. A kind of monster which isn't there is left out.</summary>
    /// <param name="monsters">All kinds of monsters of the game.</param>
    /// <returns>The settings.</returns>
    public static DoppelgangerEventDefinition Create(IEnumerable<MonsterDefinition> monsters)
    {
        var kinds = new Dictionary<short, MonsterDefinition>();
        foreach (var monster in monsters)
        {
            kinds.TryAdd(monster.Number, monster);
        }

        return new()
        {
            HerdMonsters = Find(533, 534, 535, 536, 537, 539),
            HerdSizes = [new() { BaseCount = 1 }, new() { StartsAfter = TimeSpan.FromMinutes(3), BaseCount = 2 }, new() { StartsAfter = TimeSpan.FromMinutes(6), BaseCount = 3 }],
            AlwaysAttackingMonsters = Find(533),
            AdditionalSpawns =
            [
                new() { SpawnTime = TimeSpan.FromMinutes(1), Monsters = Find(530, 538) },
                new() { SpawnTime = TimeSpan.FromMinutes(4), Monsters = Find(530, 538) },
                new() { SpawnTime = TimeSpan.FromMinutes(7), Monsters = Find(529, 538) },
            ],
            IceWalker = kinds.GetValueOrDefault((short)531),
            MonsterScalings = [.. Enumerable.Range(1, HighestLevel / LevelStep).Select(x => CreateScaling(x * LevelStep))],
            InterimChestMonsters = Find(529, 530),
            InterimRewardChest = kinds.GetValueOrDefault((short)541),
            Larva = kinds.GetValueOrDefault((short)532),
            FinalRewardChest = kinds.GetValueOrDefault((short)542),
        };

        List<MonsterDefinition> Find(params short[] numbers) => [.. numbers.Select(x => kinds.GetValueOrDefault(x)).OfType<MonsterDefinition>()];
    }

    private static DoppelgangerMonsterScaling CreateScaling(int level) => new()
    {
        MaximumPlayerLevel = level,
        LevelMultipliers = Multiply(1 + (level / 100m), 0),
        HealthMultipliers = Multiply(Math.Max(1, level / 10m), 0.5m),
        DamageMultipliers = Multiply(Math.Max(1, level / 50m), 0.2m),
        DefenseMultipliers = Multiply(Math.Max(1, level / 40m), 0.2m),
    };

    /// <summary>Makes the factors for one to five players.</summary>
    /// <param name="first">The factor for one player.</param>
    /// <param name="growth">The part of it which each further player adds.</param>
    private static List<float> Multiply(decimal first, decimal growth)
        => [.. Enumerable.Range(0, MaximumPlayers).Select(x => (float)Math.Round(first * (1 + (growth * x)), 2))];
}
