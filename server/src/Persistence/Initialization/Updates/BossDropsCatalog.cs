// <copyright file="BossDropsCatalog.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Properties;

/// <summary>
/// The items which the bosses drop themselves, next to the common drops of their maps.
/// </summary>
internal static class BossDropsCatalog
{
    /// <summary>
    /// Gets the bosses. The chance of Season 9 is another one for Kundun only.
    /// </summary>
    internal static IReadOnlyList<Boss> Bosses { get; } =
    [
        new(275, LocalizedString.FromResource(() => DropGroupDescriptions.ItemsFromKundun), 1, 1, 5,
        [
            new(36 / 42.0, SpecialItemType.None, 0, 4, [
                (0, 17), (0, 18), (0, 31), (0, 20), (0, 21), (0, 22), (0, 23), (2, 14), (2, 12), (4, 19), (4, 20), (4, 21),
                (5, 9), (5, 11), (5, 12), (7, 21), (7, 22), (7, 28), (8, 17), (8, 20), (8, 21), (8, 22), (8, 23), (8, 24),
                (8, 28), (8, 30), (8, 31), (8, 32), (8, 33), (9, 21), (9, 22), (9, 23), (9, 24), (9, 28), (10, 23), (11, 23),
            ]),
            new(6 / 42.0, SpecialItemType.Excellent, 0, 0, [(0, 16), (2, 10), (3, 10), (4, 16), (4, 17), (5, 8)]),
        ]),
        new(295, LocalizedString.FromResource(() => DropGroupDescriptions.ItemsFromErohim), 1, 1, 1,
        [
            new(5 / 32.0, SpecialItemType.None, 0, 4, [(0, 17), (0, 18), (0, 31), (4, 19), (5, 9)]),
            new(5 / 32.0, SpecialItemType.None, 0, 1, [(0, 20), (0, 21), (2, 12), (4, 20), (5, 11)]),
            new(7 / 32.0, SpecialItemType.Excellent, 0, 0, [(0, 16), (2, 10), (3, 10), (4, 16), (4, 17), (5, 9), (5, 8)]),
            new(15 / 32.0, SpecialItemType.None, 0, 3, [
                (7, 21), (7, 22), (7, 28), (7, 24), (9, 21), (9, 22), (9, 23), (9, 24), (9, 28), (10, 21), (10, 24), (10, 23),
                (11, 22), (11, 23), (11, 28),
            ]),
        ]),
        new(340, LocalizedString.FromResource(() => DropGroupDescriptions.ItemsFromDarkElf), 0.1, 0.1, 1,
        [
            new(7 / 31.0, SpecialItemType.None, 3, 5, [(0, 17), (0, 18), (2, 12), (4, 19), (5, 9), (6, 13), (6, 16)]),
            new(20 / 31.0, SpecialItemType.Excellent, 0, 0, [
                (5, 6), (2, 4), (2, 9), (4, 14), (2, 5), (7, 1), (7, 3), (7, 14), (8, 1), (8, 3), (8, 14), (9, 1),
                (9, 3), (9, 14), (10, 1), (10, 3), (10, 14), (11, 1), (11, 3), (11, 14),
            ]),
            new(1 / 31.0, SpecialItemType.None, 0, 0, [(13, 36)]),
            new(2 / 31.0, SpecialItemType.None, 4, 6, [(13, 18), (14, 28)]),
            new(1 / 31.0, SpecialItemType.None, 4, 5, [(14, 19)]),
        ]),
        new(349, LocalizedString.FromResource(() => DropGroupDescriptions.ItemsFromBalgass), 0.1, 0.1, 1,
        [
            new(31 / 55.0, SpecialItemType.Excellent, 0, 0, [
                (0, 16), (2, 10), (3, 10), (4, 16), (4, 17), (5, 8), (5, 9), (7, 16), (7, 18), (7, 19), (7, 27), (8, 16),
                (8, 18), (8, 19), (8, 27), (8, 20), (9, 16), (9, 18), (9, 19), (9, 27), (9, 20), (10, 16), (10, 18), (10, 19),
                (10, 27), (10, 20), (11, 16), (11, 18), (11, 19), (11, 27), (11, 20),
            ]),
            new(24 / 55.0, SpecialItemType.None, 3, 5, [
                (7, 21), (7, 22), (7, 24), (7, 28), (8, 21), (8, 22), (8, 23), (8, 24), (8, 28), (9, 21), (9, 22), (9, 23),
                (9, 24), (9, 28), (10, 21), (10, 22), (10, 23), (10, 24), (10, 28), (11, 21), (11, 22), (11, 23), (11, 24), (11, 28),
            ]),
        ]),
        new(361, LocalizedString.FromResource(() => DropGroupDescriptions.ItemsFromNightmare), 1, 1, 1,
        [
            new(31 / 69.0, SpecialItemType.None, 5, 7, [
                (0, 20), (0, 21), (4, 20), (2, 12), (5, 11), (8, 34), (8, 35), (8, 36), (8, 37), (8, 38), (8, 29), (8, 30),
                (8, 31), (8, 32), (8, 33), (7, 21), (8, 21), (9, 21), (7, 22), (8, 22), (9, 22), (7, 24), (8, 24), (9, 24),
                (8, 23), (9, 23), (10, 23), (11, 23), (7, 27), (8, 27), (9, 27),
            ]),
            new(35 / 69.0, SpecialItemType.Excellent, 0, 0, [
                (0, 16), (3, 10), (5, 6), (5, 9), (2, 10), (0, 31), (0, 20), (2, 12), (4, 20), (6, 13), (6, 16), (8, 16),
                (7, 17), (8, 17), (9, 17), (7, 18), (8, 18), (9, 18), (7, 19), (8, 19), (9, 19), (8, 15), (9, 15), (7, 26),
                (8, 26), (10, 21), (11, 21), (10, 22), (11, 22), (10, 24), (11, 24), (10, 20), (11, 20), (10, 27), (11, 27),
            ]),
            new(1 / 69.0, SpecialItemType.None, 6, 6, [(14, 19)]),
            new(2 / 69.0, SpecialItemType.None, 6, 7, [(13, 18), (14, 28)]),
        ]),
        new(362, LocalizedString.FromResource(() => DropGroupDescriptions.ItemsFromMayaLeftHand), 1, 1, 1,
        [
            new(35 / 66.0, SpecialItemType.None, 4, 6, [
                (0, 17), (0, 18), (2, 11), (4, 19), (5, 9), (6, 15), (7, 34), (9, 34), (10, 34), (11, 34), (7, 35), (9, 35),
                (10, 35), (11, 35), (7, 36), (9, 36), (10, 36), (11, 36), (9, 37), (10, 37), (11, 37), (7, 38), (9, 38), (10, 38),
                (11, 38), (8, 17), (9, 17), (8, 18), (9, 18), (8, 19), (9, 19), (8, 20), (9, 20), (8, 27), (9, 27),
            ]),
            new(28 / 66.0, SpecialItemType.Excellent, 0, 0, [
                (0, 14), (5, 5), (4, 14), (4, 16), (2, 9), (2, 4), (2, 5), (6, 12), (6, 16), (7, 16), (9, 16), (10, 16),
                (11, 16), (10, 17), (11, 17), (9, 3), (8, 3), (10, 18), (11, 18), (8, 14), (9, 14), (10, 19), (11, 19), (10, 15),
                (11, 15), (10, 26), (9, 26), (11, 26),
            ]),
            new(1 / 66.0, SpecialItemType.None, 4, 5, [(14, 19)]),
            new(1 / 66.0, SpecialItemType.None, 5, 6, [(13, 18)]),
            new(1 / 66.0, SpecialItemType.None, 6, 7, [(14, 28)]),
        ]),
        new(363, LocalizedString.FromResource(() => DropGroupDescriptions.ItemsFromMayaRightHand), 1, 1, 1,
        [
            new(35 / 66.0, SpecialItemType.None, 4, 6, [
                (0, 17), (0, 18), (2, 11), (4, 19), (5, 9), (6, 15), (7, 34), (9, 34), (10, 34), (11, 34), (7, 35), (9, 35),
                (10, 35), (11, 35), (7, 36), (9, 36), (10, 36), (11, 36), (9, 37), (10, 37), (11, 37), (7, 38), (9, 38), (10, 38),
                (11, 38), (8, 17), (9, 17), (8, 18), (9, 18), (8, 19), (9, 19), (8, 20), (9, 20), (8, 27), (9, 27),
            ]),
            new(28 / 66.0, SpecialItemType.Excellent, 0, 0, [
                (0, 14), (5, 5), (4, 14), (4, 16), (2, 9), (2, 4), (2, 5), (6, 12), (6, 16), (7, 16), (9, 16), (10, 16),
                (11, 16), (10, 17), (11, 17), (9, 3), (8, 3), (10, 18), (11, 18), (8, 14), (9, 14), (10, 19), (11, 19), (10, 15),
                (11, 15), (10, 26), (9, 26), (11, 26),
            ]),
            new(1 / 66.0, SpecialItemType.None, 4, 5, [(14, 19)]),
            new(1 / 66.0, SpecialItemType.None, 5, 6, [(13, 18)]),
            new(1 / 66.0, SpecialItemType.None, 6, 7, [(14, 28)]),
        ]),
        new(459, LocalizedString.FromResource(() => DropGroupDescriptions.ItemsFromSelupan), 1, 1, 1,
        [
            new(3000 / 10000.0 * 43 / 43, SpecialItemType.Excellent, 0, 0, [
                (5, 8), (5, 9), (0, 14), (0, 16), (0, 31), (2, 7), (2, 9), (2, 10), (2, 11), (3, 10), (4, 16), (4, 17),
                (5, 5), (5, 6), (5, 16), (5, 22), (7, 17), (8, 17), (9, 17), (10, 17), (11, 17), (7, 18), (8, 18), (9, 18),
                (10, 18), (11, 18), (7, 19), (8, 19), (9, 19), (10, 19), (11, 19), (8, 20), (9, 20), (10, 20), (11, 20), (7, 27),
                (8, 27), (9, 27), (10, 27), (11, 27), (6, 13), (6, 14), (6, 16),
            ]),
            new(7000 / 10000.0 * 50 / 50, SpecialItemType.None, 3, 5, [
                (0, 26), (0, 27), (0, 28), (2, 16), (2, 17), (4, 23), (5, 30), (5, 31), (6, 17), (6, 18), (6, 19), (6, 20),
                (7, 45), (7, 46), (7, 49), (7, 50), (7, 51), (7, 52), (8, 45), (8, 46), (8, 47), (8, 48), (8, 49), (8, 50),
                (8, 51), (8, 52), (9, 45), (9, 46), (9, 47), (9, 48), (9, 49), (9, 50), (9, 51), (9, 52), (10, 45), (10, 46),
                (10, 47), (10, 48), (10, 49), (10, 50), (10, 51), (10, 52), (11, 45), (11, 46), (11, 47), (11, 48), (11, 49), (11, 50),
                (11, 51), (11, 52),
            ]),
        ]),
        new(561, LocalizedString.FromResource(() => DropGroupDescriptions.ItemsFromMedusa), 1088000.0 / 1079000.0, 1088000.0 / 1079000.0, 1,
        [
            new(3000 / 13600.0 * 2 / 4, SpecialItemType.None, 0, 0, [(12, 30), (12, 31)]),
            new(3000 / 13600.0 * 2 / 4, SpecialItemType.None, 1, 1, [(12, 30), (12, 31)]),
            new(10000 / 13600.0 * 6 / 6, SpecialItemType.None, 0, 0, [(14, 13), (14, 14), (14, 16), (14, 22), (14, 42), (12, 15)]),
            new(600 / 13600.0 * 15 / 80, SpecialItemType.Excellent, 0, 0, [
                (0, 17), (0, 18), (0, 31), (0, 20), (0, 21), (0, 25), (2, 12), (2, 15), (4, 19), (4, 20), (4, 22), (5, 9),
                (5, 11), (5, 13), (5, 18),
            ]),
            new(600 / 13600.0 * 50 / 80, SpecialItemType.None, 0, 3, [
                (0, 26), (0, 27), (0, 28), (2, 16), (2, 17), (4, 23), (5, 30), (5, 31), (6, 17), (6, 18), (6, 19), (6, 20),
                (7, 45), (7, 46), (7, 49), (7, 50), (7, 51), (7, 52), (8, 45), (8, 46), (8, 47), (8, 48), (8, 49), (8, 50),
                (8, 51), (8, 52), (9, 45), (9, 46), (9, 47), (9, 48), (9, 49), (9, 50), (9, 51), (9, 52), (10, 45), (10, 46),
                (10, 47), (10, 48), (10, 49), (10, 50), (10, 51), (10, 52), (11, 45), (11, 46), (11, 47), (11, 48), (11, 49), (11, 50),
                (11, 51), (11, 52),
            ]),
            new(600 / 13600.0 * 15 / 80, SpecialItemType.Ancient, 0, 0, []),
        ]),
    ];

    /// <summary>The drops of one boss.</summary>
    /// <param name="Monster">The number of the monster.</param>
    /// <param name="Description">The description of the drop groups.</param>
    /// <param name="Chance">The chance that a roll gives one of the items.</param>
    /// <param name="ChanceSeasonNine">The same in Season 9.</param>
    /// <param name="Rolls">The rolls of a kill.</param>
    /// <param name="Parts">The parts; their shares add up to 1.</param>
    internal sealed record Boss(short Monster, LocalizedString Description, double Chance, double ChanceSeasonNine, byte Rolls, Part[] Parts);

    /// <summary>A part of the drops of a boss.</summary>
    /// <param name="Share">The share of the drops.</param>
    /// <param name="ItemType">The kind of the items.</param>
    /// <param name="MinimumLevel">The minimum item level.</param>
    /// <param name="MaximumLevel">The maximum item level.</param>
    /// <param name="Items">The items; empty for any ancient item.</param>
    internal sealed record Part(double Share, SpecialItemType ItemType, byte MinimumLevel, byte MaximumLevel, (byte Group, short Number)[] Items);
}
