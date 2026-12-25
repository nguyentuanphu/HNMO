// <copyright file="PentagramData.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SeasonNineSystems;

/// <summary>
/// The pentagram and errtel tables in use: the admin's (<see cref="SeasonNineSystemsConfiguration"/>) when given,
/// otherwise HNMO's built-in defaults (<see cref="SeasonNineSystemsCatalog"/>), which wait for the Season 9 pack's values.
/// </summary>
public static class PentagramData
{
    private static readonly List<ErrtelOptionSetting> DefaultOptions = SeasonNineSystemsCatalog.ErrtelOptions
        .Select(o => new ErrtelOptionSetting
        {
            Index = o.Index,
            ErrtelNumber = o.ItemNumber,
            Rank = o.Rank,
            Rate = o.OptionRate,
            ValueLv0 = o.ValueLv0,
            ValueLv5 = o.ValueLv5,
            ValueLv10 = o.ValueLv10,
            Name = o.Name,
            Values = o.Values,
            MixRates = o.MixRates,
        })
        .ToList();

    private const int DefaultLevelUpZenPerLevel = 100_000;
    private const int DefaultLevelUpBaseRatePct = 90;
    private const int DefaultLevelUpRateStepPct = 5;
    private const int DefaultLevelUpMinimumRatePct = 40;

    /// <summary>Gets the errtel options in use.</summary>
    /// <param name="configuration">The configuration, or <c>null</c> for the defaults.</param>
    /// <returns>The options.</returns>
    public static IReadOnlyList<ErrtelOptionSetting> Options(SeasonNineSystemsConfiguration? configuration)
        => configuration?.ErrtelOptions is { Count: > 0 } options ? options : DefaultOptions;

    /// <summary>Gets an option by its index.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="index">The option index.</param>
    /// <returns>The option, or <c>null</c>.</returns>
    public static ErrtelOptionSetting? Option(SeasonNineSystemsConfiguration? configuration, int index)
        => Options(configuration).FirstOrDefault(o => o.Index == index);

    /// <summary>Gets the grade of a pentagram (1 for an unknown one).</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="pentagramNumber">The pentagram's item number.</param>
    /// <returns>The grade.</returns>
    public static byte Grade(SeasonNineSystemsConfiguration? configuration, short pentagramNumber)
    {
        if (configuration?.PentagramGrades is { Count: > 0 } grades)
        {
            return grades.FirstOrDefault(g => g.PentagramNumber == pentagramNumber)?.Grade ?? 1;
        }

        return SeasonNineSystemsCatalog.Pentagrams.FirstOrDefault(p => p.ItemNumber == pentagramNumber) is { Name: not null } p ? p.Grade : (byte)1;
    }

    /// <summary>Gets the chance (n/10000) to take an errtel of a rank and level out intact, with the admin bonus.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="rank">The errtel's rank.</param>
    /// <param name="level">The errtel's highest option level.</param>
    /// <returns>The chance out of 10000.</returns>
    public static int ExtractionRate(SeasonNineSystemsConfiguration? configuration, byte rank, byte level)
    {
        var bonus = configuration?.PentagramErrtelExtractBonusPct ?? 0;
        if (configuration?.ErrtelExtractionRates is { Count: > 0 } rates)
        {
            var rate = rates.FirstOrDefault(r => r.Rank == rank && r.Level == level)?.Rate ?? 7000;
            return Math.Clamp(rate + (bonus * 100), 0, 10000);
        }

        return SeasonNineSystemsEngine.CalculateErrtelExtractionRate(rank, level, bonus);
    }

    /// <summary>Gets the elemental configuration entry for a monster (or <c>null</c> if none).</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="monsterNumber">The monster definition number.</param>
    /// <returns>The monster elemental entry, or <c>null</c>.</returns>
    public static PentagramMonsterElement? MonsterElementEntry(SeasonNineSystemsConfiguration? configuration, int monsterNumber)
    {
        var list = configuration?.MonsterElements is { Count: > 0 } configured
            ? (IReadOnlyList<PentagramMonsterElement>)configured
            : SeasonNineSystemsCatalog.MonsterElements;
        return list.FirstOrDefault(m => m.MonsterNumber == monsterNumber);
    }

    /// <summary>Gets the element of a monster (none unless configured or in the Season 9 catalog).</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="monsterNumber">The monster definition number.</param>
    /// <returns>The element.</returns>
    public static PentagramElement MonsterElement(SeasonNineSystemsConfiguration? configuration, int monsterNumber)
        => MonsterElementEntry(configuration, monsterNumber)?.Element ?? PentagramElement.Undefined;

    /// <summary>
    /// Gets the Zen cost to level up an errtel from <paramref name="currentLevel"/> to <paramref name="currentLevel"/> + 1:
    /// uses the exact Season 9 mix recipe table (<see cref="SeasonNineSystemsCatalog.PentagramMixes"/> category 2)
    /// when the admin kept the default per-level setting, otherwise multiplies the configured setting.
    /// </summary>
    public static int LevelUpZen(SeasonNineSystemsConfiguration? configuration, int currentLevel)
    {
        var zenPerLevel = configuration?.ErrtelLevelUpZenPerLevel ?? DefaultLevelUpZenPerLevel;
        if (zenPerLevel != DefaultLevelUpZenPerLevel)
        {
            return Math.Max(0, zenPerLevel) * (currentLevel + 1);
        }

        foreach (var mix in SeasonNineSystemsCatalog.PentagramMixes)
        {
            if (mix.Category == 2 && mix.RequiredLevel == currentLevel)
            {
                return Math.Max(0, mix.Zen);
            }
        }

        return DefaultLevelUpZenPerLevel * (currentLevel + 1);
    }

    /// <summary>
    /// Gets the success rate percentage (0..100) for leveling an errtel option to <paramref name="targetLevel"/>.
    /// Uses the exact Season 9 mix rate curve when the admin kept default rate parameters, otherwise falls back to the formula.
    /// </summary>
    public static int LevelUpRatePct(SeasonNineSystemsConfiguration? configuration, int optionIndex, int targetLevel)
    {
        var basePct = configuration?.ErrtelLevelUpBaseRatePct ?? DefaultLevelUpBaseRatePct;
        var stepPct = configuration?.ErrtelLevelUpRateStepPct ?? DefaultLevelUpRateStepPct;
        var minPct = configuration?.ErrtelLevelUpMinimumRatePct ?? DefaultLevelUpMinimumRatePct;
        var bonusPct = configuration?.PentagramErrtelMixBonusPct ?? 0;

        if (basePct == DefaultLevelUpBaseRatePct
            && stepPct == DefaultLevelUpRateStepPct
            && minPct == DefaultLevelUpMinimumRatePct
            && Option(configuration, optionIndex) is { MixRates: { Length: > 0 } rates })
        {
            var rateOutOf10000 = rates[Math.Clamp(targetLevel, 0, rates.Length - 1)];
            if (rateOutOf10000 > 0)
            {
                return Math.Clamp((rateOutOf10000 / 100) + bonusPct, 0, 100);
            }
        }

        var prevLevel = Math.Max(0, targetLevel - 1);
        var rate = Math.Max(minPct, basePct - (stepPct * prevLevel)) + bonusPct;
        return Math.Clamp(rate, 0, 100);
    }

    /// <summary>Gets the terms to raise an errtel's levels by one, or <c>null</c> when it is at its highest level.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="bagSlot">The errtel's bag slot.</param>
    /// <param name="info">The errtel.</param>
    /// <returns>The terms (Zen, chance out of 10000, token).</returns>
    public static PentagramTerms? LevelUpTerms(SeasonNineSystemsConfiguration? configuration, byte bagSlot, ErrtelInfo info)
    {
        if (info.Options.Count == 0)
        {
            return null;
        }

        var level = info.Options.Min(o => o.Level);
        if (level >= 10)
        {
            return null;
        }

        var zen = LevelUpZen(configuration, level);
        var rate = LevelUpRatePct(configuration, info.Options[0].Index, level + 1) * 100;
        return new PentagramTerms(zen, rate, Token('L', configuration, zen, rate, bagSlot, PentagramMixes.LevelUpMaterials(configuration), info));
    }

    /// <summary>
    /// Gets the options an errtel can get with its next rank (empty when it is at its highest rank): the ones of each place
    /// which it can open. An option belongs to the place of its <see cref="ErrtelOptionSetting.Rank"/>.
    /// </summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="info">The errtel.</param>
    /// <returns>The candidates by place, with the chance of the place.</returns>
    public static IReadOnlyList<(int Chance, IReadOnlyList<ErrtelOptionSetting> Options)> RankUpCandidates(SeasonNineSystemsConfiguration? configuration, ErrtelInfo info)
    {
        var nextRank = info.Options.Count + 1;
        if (nextRank > 5)
        {
            return [];
        }

        var taken = info.Options.Select(o => Option(configuration, o.Index)?.Rank ?? 0).ToHashSet();
        var free = Enumerable.Range(2, 4)
            .Where(place => !taken.Contains((byte)place))
            .Select(place => (Place: place, Options: (IReadOnlyList<ErrtelOptionSetting>)Options(configuration).Where(o => o.ErrtelNumber == info.Number && o.Rank == place && o.Rate > 0).ToList()))
            .Where(p => p.Options.Count > 0)
            .ToList();

        // Without the materials (or without a chance for any free place), the places open one after the other.
        var chances = PentagramMixes.RankUpTo(configuration, nextRank)?.PlaceChances ?? [];
        var byChance = free.Select(p => (Chance: Math.Max(0, chances.ElementAtOrDefault(p.Place - 2)), p.Options)).Where(p => p.Chance > 0).ToList();
        return byChance.Count > 0 ? byChance : free.Take(1).Select(p => (1, p.Options)).ToList();
    }

    /// <summary>Picks the option an errtel gets with its next rank.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="info">The errtel.</param>
    /// <param name="nextRandom">The random number source: a value in [0, max).</param>
    /// <returns>The option; <c>null</c> at the highest rank.</returns>
    public static ErrtelOptionSetting? PickRankUpOption(SeasonNineSystemsConfiguration? configuration, ErrtelInfo info, Func<int, int> nextRandom)
    {
        var places = RankUpCandidates(configuration, info);
        var index = places.Count < 2 ? 0 : PentagramMixes.PickIndex(places.Select(p => p.Chance).ToList(), nextRandom);
        return index < places.Count ? places[index].Options[PentagramMixes.PickIndex(places[index].Options.Select(o => o.Rate).ToList(), nextRandom)] : null;
    }

    /// <summary>Gets the terms to raise an errtel's rank with materials, or <c>null</c> when it is at its highest rank.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="bagSlot">The bag slot of the errtel to raise.</param>
    /// <param name="info">The errtel to raise.</param>
    /// <returns>The terms (Zen, chance out of 10000, token).</returns>
    public static PentagramTerms? RankUpTerms(SeasonNineSystemsConfiguration? configuration, byte bagSlot, ErrtelInfo info)
    {
        if (RankUpCandidates(configuration, info).Count == 0 || PentagramMixes.RankUpTo(configuration, info.Options.Count + 1) is not { } step)
        {
            return null;
        }

        var zen = Math.Max(0, step.Zen);
        var rate = Math.Clamp(step.SuccessRatePct + (configuration?.PentagramErrtelMixBonusPct ?? 0), 0, 100) * 100;
        return new PentagramTerms(zen, rate, Token('R', configuration, zen, rate, bagSlot, step.Materials, info));
    }

    /// <summary>
    /// Gets the terms to raise an errtel's rank with a second errtel (while the materials are off), or <c>null</c> when it is
    /// at its highest rank.
    /// </summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="bagSlot">The bag slot of the errtel to raise.</param>
    /// <param name="info">The errtel to raise.</param>
    /// <param name="secondBagSlot">The bag slot of the second errtel (used up either way).</param>
    /// <param name="second">The second errtel.</param>
    /// <returns>The terms (Zen, chance out of 10000, token).</returns>
    public static PentagramTerms? RankUpTerms(SeasonNineSystemsConfiguration? configuration, byte bagSlot, ErrtelInfo info, byte secondBagSlot, ErrtelInfo second)
    {
        if (RankUpCandidates(configuration, info).Count == 0)
        {
            return null;
        }

        var zen = Math.Max(0, configuration?.ErrtelRankUpZen ?? PentagramMixes.DefaultRankUpZen);
        var rate = Math.Clamp((configuration?.ErrtelRankUpRatePct ?? PentagramMixes.DefaultRankUpRatePct) + (configuration?.PentagramErrtelMixBonusPct ?? 0), 0, 100) * 100;
        return new PentagramTerms(zen, rate, Token('R', configuration, zen, rate, ((long)bagSlot << 8) | secondBagSlot, [], info, second));
    }

    /// <summary>Gets the terms of a pentagram mix.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="mix">The mix.</param>
    /// <param name="bagSlot">The bag slot of the pentagram which is used up; 0 for a mix without one.</param>
    /// <returns>The terms (Zen, chance out of 10000, token).</returns>
    public static PentagramTerms MixTerms(SeasonNineSystemsConfiguration? configuration, PentagramMixSetting mix, byte bagSlot)
    {
        var zen = Math.Max(0, mix.Zen);
        var rate = Math.Clamp(mix.SuccessRate, 0, 10000);
        var results = mix.Results.Select(r => new PentagramMaterial { Group = 0xFF, Number = r.Number, Count = r.Chance });
        return new PentagramTerms(zen, rate, Token('M', configuration, zen, rate, ((long)mix.PentagramNumber << 16) | ((long)mix.Number << 8) | bagSlot, [.. mix.Materials, .. results]));
    }

    /// <summary>Gets the terms to take an errtel out of a slot of the worn pentagram (the chance is to get it out intact).</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="slotIndex">The pentagram's errtel slot.</param>
    /// <param name="info">The errtel in the slot.</param>
    /// <returns>The terms (Zen, chance out of 10000, token).</returns>
    public static PentagramTerms ExtractTerms(SeasonNineSystemsConfiguration? configuration, int slotIndex, ErrtelInfo info)
    {
        var rank = (byte)Math.Clamp(info.Options.Count, 1, 5);
        var level = info.Options.Count == 0 ? (byte)0 : info.Options.Max(o => o.Level);
        var zen = Math.Max(0, configuration?.ErrtelExtractZen ?? 100_000);
        var rate = ExtractionRate(configuration, rank, level);
        return new PentagramTerms(zen, rate, Token('X', configuration, zen, rate, slotIndex, [], info));
    }

    // A stable hash (FNV-1a) of everything a confirmation depends on: what is acted on, the Zen, the chance, the
    // materials and the place.
    // The window sends it back with its request, so a changed setting or a moved item can't be confirmed unseen.
    private static uint Token(char kind, SeasonNineSystemsConfiguration? configuration, int zen, int rate, long where, IEnumerable<PentagramMaterial> materials, params ErrtelInfo[] items)
    {
        var text = new System.Text.StringBuilder().Append(kind).Append('|').Append(zen).Append('|').Append(rate).Append('|')
            .Append(configuration?.PentagramMixNpcNumber ?? 0).Append('|').Append(where);
        foreach (var material in materials)
        {
            text.Append('+').Append(material.Group).Append('.').Append(material.Number).Append('x').Append(material.Count);
        }

        foreach (var item in items)
        {
            text.Append('|').Append(item.Number).Append(':').Append((byte)item.Element);
            foreach (var (index, level) in item.Options)
            {
                text.Append(',').Append(index).Append('.').Append(level);
            }
        }

        var hash = 2166136261u;
        foreach (var b in System.Text.Encoding.UTF8.GetBytes(text.ToString()))
        {
            hash = unchecked((hash ^ b) * 16777619u);
        }

        return hash;
    }
}
