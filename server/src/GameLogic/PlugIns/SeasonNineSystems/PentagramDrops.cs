// <copyright file="PentagramDrops.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SeasonNineSystems;

using HNMO.DataModel.Configuration.Items;

/// <summary>
/// The pentagram and errtel drops of the Season 9 pentagram system. Without a chance of the host for pentagrams, certain
/// monsters drop certain ones (<see cref="DropTable"/>). Errtels drop only with a chance of the host.
/// </summary>
public static class PentagramDrops
{
    private const int FullChance = 10000;

    private static readonly short[] ErrtelNumbers = [221, 231, 241, 251, 261];

    /// <summary>
    /// The monsters and the pentagrams they drop, with their chances (n/10000). The chances of one monster stay below 100 %
    /// in total, so one roll decides which of them drops.
    /// </summary>
    private static readonly (short[] Monsters, (short Pentagram, int Chance)[] Drops)[] Table =
    [
        ([586, 587, 588, 589, 590, 591, 77, 309], [(200, 1000), (201, 1000)]),
        ([592, 595], [(203, 100)]),
        ([593, 596], [(205, 100)]),
        ([594], [(207, 100)]),
        ([25, 18, 38, 49], [(200, 5000), (201, 1000)]),
        ([608, 609, 610], [(202, 50), (203, 20), (204, 50), (205, 20), (206, 50), (207, 20)]),
        ([611, 612, 613, 614, 615], [(208, 50), (209, 50), (210, 50), (211, 50)]),
        ([670, 671, 672], [(203, 20), (205, 20), (207, 20)]),
    ];

    /// <summary>Gets the pentagrams (number, n/10000) which a monster number drops.</summary>
    internal static IReadOnlyDictionary<short, (short Pentagram, int Chance)[]> DropTable { get; } = Table
        .SelectMany(row => row.Monsters.Select(monster => (monster, row.Drops)))
        .ToDictionary(entry => entry.monster, entry => entry.Drops);

    /// <summary>
    /// Rolls all drops of one killed monster: a pentagram or an errtel, and the materials of the mixes, each with a roll of
    /// its own.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="configuration">The configuration.</param>
    /// <param name="monster">The number of the killed monster.</param>
    /// <param name="nextRandom">The random number source: a value in [0, max).</param>
    /// <returns>The dropped items.</returns>
    public static IReadOnlyList<TemporaryItem> RollAll(IGameContext gameContext, SeasonNineSystemsConfiguration configuration, short monster, Func<int, int> nextRandom)
    {
        var items = new List<TemporaryItem>();
        if (Roll(gameContext, configuration, monster, nextRandom) is { } item)
        {
            items.Add(item);
        }

        if (configuration.PentagramMaterialsEnabled)
        {
            foreach (var drop in PentagramMixes.MaterialDrops(configuration))
            {
                if (drop.MonsterNumber == monster
                    && nextRandom(FullChance) < drop.Chance
                    && gameContext.Configuration.Items.FirstOrDefault(d => d.IsActive && d.Group == 12 && d.Number == drop.ItemNumber) is { } definition)
                {
                    items.Add(new TemporaryItem { Definition = definition, Durability = 1 });
                }
            }
        }

        return items;
    }

    /// <summary>Rolls the pentagram or errtel of one killed monster with a random number source.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="configuration">The configuration.</param>
    /// <param name="monster">The number of the killed monster.</param>
    /// <param name="nextRandom">The random number source: a value in [0, max).</param>
    /// <returns>The dropped item, or <c>null</c>.</returns>
    public static TemporaryItem? Roll(IGameContext gameContext, SeasonNineSystemsConfiguration configuration, short monster, Func<int, int> nextRandom)
    {
        if (configuration.PentagramDropChance > 0 && nextRandom(FullChance) < configuration.PentagramDropChance)
        {
            var pentagrams = gameContext.Configuration.Items.Where(item => item.IsActive && Pentagram.IsPentagram(item)).ToList();
            if (pentagrams.Count > 0)
            {
                return CreatePentagram(pentagrams[nextRandom(pentagrams.Count)], nextRandom);
            }
        }
        else if (configuration is { PentagramDropChance: 0, PentagramDropsOfMonsters: true }
                 && FindInTable(gameContext, monster, nextRandom) is { } definition)
        {
            return CreatePentagram(definition, nextRandom);
        }

        if (configuration.ErrtelDropChance > 0 && nextRandom(FullChance) < configuration.ErrtelDropChance)
        {
            var number = ErrtelNumbers[nextRandom(ErrtelNumbers.Length)];
            var errtel = gameContext.Configuration.Items.FirstOrDefault(d => d.IsActive && d.Group == 12 && d.Number == number);
            if (errtel is not null && FirstOptions(configuration, number).Count > 0)
            {
                var item = new TemporaryItem { Definition = errtel, Durability = 1 };
                WriteNewErrtel(item, configuration, nextRandom);
                return item;
            }
        }

        return null;
    }

    /// <summary>Writes what a new errtel has: a random element and one option of the first rank at level 0.</summary>
    /// <param name="errtel">The errtel.</param>
    /// <param name="configuration">The configuration.</param>
    /// <param name="nextRandom">The random number source: a value in [0, max).</param>
    internal static void WriteNewErrtel(Item errtel, SeasonNineSystemsConfiguration configuration, Func<int, int> nextRandom)
    {
        var element = (PentagramElement)(1 + nextRandom(5));
        var options = FirstOptions(configuration, errtel.Definition!.Number);
        Pentagram.WriteErrtel(errtel, new ErrtelInfo(errtel.Definition.Number, element, options.Count == 0 ? [] : [(options[nextRandom(options.Count)].Index, 0)]));
    }

    private static List<ErrtelOptionSetting> FirstOptions(SeasonNineSystemsConfiguration configuration, short number)
        => PentagramData.Options(configuration).Where(o => o.ErrtelNumber == number && o.Rank == 1).ToList();

    private static TemporaryItem CreatePentagram(ItemDefinition definition, Func<int, int> nextRandom)
        => new() { Definition = definition, Durability = 1, PentagramElement = (byte)(1 + nextRandom(5)) };

    private static ItemDefinition? FindInTable(IGameContext gameContext, short monster, Func<int, int> nextRandom)
    {
        if (!DropTable.TryGetValue(monster, out var drops))
        {
            return null;
        }

        var roll = nextRandom(FullChance);
        foreach (var (pentagram, chance) in drops)
        {
            if (roll < chance)
            {
                return gameContext.Configuration.Items.FirstOrDefault(d => d.IsActive && d.Number == pentagram && Pentagram.IsPentagram(d));
            }

            roll -= chance;
        }

        return null;
    }
}
