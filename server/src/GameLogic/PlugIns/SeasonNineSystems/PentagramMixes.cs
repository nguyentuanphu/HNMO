// <copyright file="PentagramMixes.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SeasonNineSystems;

/// <summary>
/// The tables of the pentagram mixes: what the 18 mixes take and give, the materials of a level-up and a rank-up of an
/// errtel, and the monsters which drop materials. A list of the host replaces the built-in one.
/// </summary>
public static class PentagramMixes
{
    /// <summary>The number of pieces of a full stack of fragments.</summary>
    internal const int FragmentsOfABunch = 5;

    /// <summary>The Element Master Adniel, who does the mixes as long as the host names no other NPC.</summary>
    internal const short DefaultNpcNumber = 582;

    /// <summary>The default of <see cref="SeasonNineSystemsConfiguration.ErrtelRankUpZen"/>; with it, the table of the ranks applies.</summary>
    internal const int DefaultRankUpZen = 1_000_000;

    /// <summary>The default of <see cref="SeasonNineSystemsConfiguration.ErrtelRankUpRatePct"/>; with it, the table of the ranks applies.</summary>
    internal const int DefaultRankUpRatePct = 60;

    private const short MithrilFragment = 144;
    private const short Mithril = 145;
    private const short ElixirFragment = 146;
    private const short Elixir = 147;
    private const short MithrilFragmentBunch = 148;
    private const short ElixirFragmentBunch = 149;
    private const short Frame = 150;
    private const short SpiritPowder = 151;

    private static readonly List<PentagramMixSetting> DefaultMixes = CreateMixes();

    private static readonly List<PentagramMaterial> DefaultLevelUpMaterials = [Material(12, Frame), Material(14, 13)];

    private static readonly List<ErrtelRankUpSetting> DefaultRankUps =
    [
        RankUp(2, 100_000, [7000, 3000, 0, 0]),
        RankUp(3, 100_000, [5000, 5000, 0, 0]),
        RankUp(4, 150_000, [3000, 3000, 2000, 2000]),
        RankUp(5, 200_000, [2000, 2000, 3000, 3000]),
    ];

    private static readonly List<PentagramMaterialDropSetting> DefaultDrops =
    [
        .. Drops([586, 587, 588, 589, 590, 591, 670, 671, 672], (MithrilFragment, 5000), (ElixirFragment, 2500), (Frame, 500)),
        .. Drops([592, 593, 594, 595, 596], (Mithril, 5000), (Elixir, 2500), (SpiritPowder, 300), (MithrilFragment, 10000), (ElixirFragment, 5000)),
    ];

    /// <summary>Gets the fragments and the bunch a full stack of them becomes.</summary>
    internal static IReadOnlyList<(short Fragment, short Bunch)> Bunches { get; } = [(MithrilFragment, MithrilFragmentBunch), (ElixirFragment, ElixirFragmentBunch)];

    /// <summary>Gets the mixes.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The mixes.</returns>
    public static IReadOnlyList<PentagramMixSetting> Mixes(SeasonNineSystemsConfiguration? configuration)
        => configuration?.PentagramMixes is { Count: > 0 } mixes ? mixes : DefaultMixes;

    /// <summary>Gets the monsters which drop materials.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The drops.</returns>
    public static IReadOnlyList<PentagramMaterialDropSetting> MaterialDrops(SeasonNineSystemsConfiguration? configuration)
        => configuration?.PentagramMaterialDrops is { Count: > 0 } drops ? drops : DefaultDrops;

    /// <summary>Gets the materials of a level-up of an errtel; none while the materials are off.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The materials.</returns>
    public static IReadOnlyList<PentagramMaterial> LevelUpMaterials(SeasonNineSystemsConfiguration? configuration)
        => configuration is { PentagramMaterialsEnabled: false } ? []
            : configuration?.ErrtelLevelUpMaterials is { Count: > 0 } materials ? materials
            : DefaultLevelUpMaterials;

    /// <summary>
    /// Gets the step of an errtel to a rank; <c>null</c> while the materials are off: then a second errtel is used up.
    /// The Zen and the chance which the host set for all ranks count before the ones of the table.
    /// </summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="rank">The rank the errtel gets.</param>
    /// <returns>The step.</returns>
    public static ErrtelRankUpSetting? RankUpTo(SeasonNineSystemsConfiguration? configuration, int rank)
    {
        if (configuration is { PentagramMaterialsEnabled: false })
        {
            return null;
        }

        var steps = configuration?.ErrtelRankUps is { Count: > 0 } custom ? custom : DefaultRankUps;
        if (steps.FirstOrDefault(s => s.Rank == rank) is not { } step)
        {
            return null;
        }

        return new ErrtelRankUpSetting
        {
            Rank = step.Rank,
            Zen = configuration is { ErrtelRankUpZen: not DefaultRankUpZen } ? configuration.ErrtelRankUpZen : step.Zen,
            SuccessRatePct = configuration is { ErrtelRankUpRatePct: not DefaultRankUpRatePct } ? configuration.ErrtelRankUpRatePct : step.SuccessRatePct,
            Materials = step.Materials,
            PlaceChances = step.PlaceChances,
        };
    }

    /// <summary>Picks one of several entries by their shares.</summary>
    /// <param name="shares">The shares.</param>
    /// <param name="nextRandom">The random number source: a value in [0, max).</param>
    /// <returns>The index of the entry; the first one, if none has a share.</returns>
    internal static int PickIndex(IReadOnlyList<int> shares, Func<int, int> nextRandom)
    {
        var total = shares.Sum(share => Math.Max(0, share));
        var roll = total > 0 ? nextRandom(total) : 0;
        for (var i = 0; i < shares.Count; i++)
        {
            var share = Math.Max(0, shares[i]);
            if (roll < share)
            {
                return i;
            }

            roll -= share;
        }

        return 0;
    }

    private static PentagramMaterial Material(byte group, short number, int count = 1) => new() { Group = group, Number = number, Count = count };

    private static ErrtelRankUpSetting RankUp(byte rank, int zen, List<int> placeChances) => new()
    {
        Rank = rank,
        Zen = zen,
        SuccessRatePct = 50,
        Materials = [Material(12, SpiritPowder, rank - 1), Material(14, 13, rank - 1), Material(14, 14, rank - 1)],
        PlaceChances = placeChances,
    };

    private static IEnumerable<PentagramMaterialDropSetting> Drops(short[] monsters, params (short Item, int Chance)[] items)
        => monsters.SelectMany(monster => items.Select(item => new PentagramMaterialDropSetting { MonsterNumber = monster, ItemNumber = item.Item, Chance = item.Chance }));

    // The Zen and the chance come from the recipes of the catalog; its needs are texts, so they are repeated here.
    private static List<PentagramMixSetting> CreateMixes()
    {
        var mixes = new List<PentagramMixSetting>();
        foreach (var recipe in SeasonNineSystemsCatalog.PentagramMixes.Where(m => m.Category == 0))
        {
            var (materials, results) = recipe.RecipeId switch
            {
                1 => (Materials: new List<PentagramMaterial> { Material(12, MithrilFragmentBunch), Material(12, 15) }, Results: new (short Number, int Chance)[] { (Mithril, 10000) }),
                2 => ([Material(12, ElixirFragmentBunch), Material(12, 15)], [(Elixir, 10000)]),
                3 => ([Material(12, Mithril), Material(12, Elixir), Material(14, 13)], [(221, 4000), (231, 3000), (241, 2000), (251, 1000)]),
                _ => ([Material(14, 42)], [(MithrilFragment, 5000), (Mithril, 1500), (ElixirFragment, 2500), (Elixir, 500), (Frame, 500)]),
            };
            mixes.Add(new PentagramMixSetting
            {
                Number = (byte)recipe.RecipeId,
                SuccessRate = recipe.RateOutOf10000,
                Zen = recipe.Zen,
                PentagramNumber = (short)(recipe.RecipeId > 3 ? 196 + recipe.RecipeId : 0),
                Materials = materials,
                Results = results.Select(r => new PentagramMixResult { Number = r.Number, Chance = r.Chance }).ToList(),
            });
        }

        return mixes;
    }
}
