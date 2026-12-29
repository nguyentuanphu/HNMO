// <copyright file="ChaosCardSection.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

/// <summary>Defines a weighted reward section for <see cref="ChaosCardCrafting"/>.</summary>
/// <param name="Index">The section index.</param>
/// <param name="Name">The logical section name.</param>
/// <param name="Weight">The selection weight out of <see cref="ChaosCardCrafting.TotalSectionWeight"/>.</param>
/// <param name="MinLevel">The minimum rolled item level.</param>
/// <param name="MaxLevel">The maximum rolled item level.</param>
/// <param name="SkillRate">The probability of rolling skill (0..1).</param>
/// <param name="LuckRate">The probability of rolling luck (0..1).</param>
/// <param name="OptionRate">The probability of rolling a normal option (0..1).</param>
/// <param name="ExcellentRate">The probability of rolling excellent options (0..1).</param>
/// <param name="MaxExcellentOptions">The maximum number of distinct excellent options when rolled.</param>
/// <param name="Entries">The candidate items in this section (populated by realm assets when used directly).</param>
public sealed record ChaosCardSection(
    int Index,
    string Name,
    int Weight,
    int MinLevel,
    int MaxLevel,
    double SkillRate,
    double LuckRate,
    double OptionRate,
    double ExcellentRate,
    int MaxExcellentOptions,
    IReadOnlyList<ChaosCardEntry> Entries);
