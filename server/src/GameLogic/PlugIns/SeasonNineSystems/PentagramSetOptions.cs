// <copyright file="PentagramSetOptions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SeasonNineSystems;

using HNMO.DataModel.Entities;

/// <summary>
/// The set options of a pentagram: up to two for each kind (<see cref="SeasonNineSystemsCatalog.Pentagrams"/>), which
/// count while its errtels meet all their conditions (<see cref="SeasonNineSystemsCatalog.PentagramComboOptions"/>).
/// </summary>
public static class PentagramSetOptions
{
    /// <summary>More elemental attack (10 %).</summary>
    internal const int Attack = 1;

    /// <summary>More elemental defense (10 %).</summary>
    internal const int Defense = 2;

    /// <summary>A chance of a critical elemental hit (10 %).</summary>
    internal const int Critical = 3;

    /// <summary>A part of the character's defense counts as elemental defense (5 %).</summary>
    internal const int DefenseToElemental = 4;

    /// <summary>A part of the hit's damage counts as elemental attack (1 %).</summary>
    internal const int DamageToElemental = 5;

    /// <summary>Less elemental damage from the element which is strong against the own one (5 %).</summary>
    internal const int ResistStronger = 6;

    /// <summary>Less elemental damage from every element (5 %).</summary>
    internal const int ResistAll = 7;

    /// <summary>The set options which a pentagram has, met or not.</summary>
    /// <param name="pentagram">The pentagram.</param>
    /// <returns>The options.</returns>
    public static IEnumerable<SeasonNineSystemsCatalog.PentagramComboOptionSpec> Of(Item pentagram)
    {
        var spec = SeasonNineSystemsCatalog.Pentagrams.FirstOrDefault(p => p.ItemNumber == pentagram.Definition?.Number);
        return new[] { spec.OptionNum1, spec.OptionNum2, spec.OptionNum3 }
            .Where(number => number > 0)
            .Select(number => SeasonNineSystemsCatalog.PentagramComboOptions.First(option => option.OptionNum == number));
    }

    /// <summary>Whether the errtels in the usable slots of a pentagram meet all conditions of an option.</summary>
    /// <param name="configuration">The configuration (the grades in use).</param>
    /// <param name="pentagram">The pentagram.</param>
    /// <param name="option">The option.</param>
    /// <returns><c>true</c> when the option counts.</returns>
    public static bool IsMet(SeasonNineSystemsConfiguration? configuration, Item pentagram, SeasonNineSystemsCatalog.PentagramComboOptionSpec option)
    {
        var errtels = Pentagram.ReadSlots(pentagram).Take(Pentagram.UsableSlots(configuration, pentagram.Definition!)).ToList();
        return option.Requirements.All(need => errtels.Any(errtel => errtel is not null
            && errtel.Number == need.ErrtelNumber
            && errtel.Options.Count >= need.Rank
            && errtel.Options[need.Rank - 1].Level >= need.Level));
    }

    /// <summary>The numbers of the options which count for a pentagram now.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="pentagram">The pentagram, or <c>null</c>.</param>
    /// <returns>The option numbers.</returns>
    internal static HashSet<int> Active(SeasonNineSystemsConfiguration? configuration, Item? pentagram)
        => pentagram?.Definition is null
            ? []
            : Of(pentagram).Where(option => IsMet(configuration, pentagram, option)).Select(option => option.OptionNum).ToHashSet();
}
