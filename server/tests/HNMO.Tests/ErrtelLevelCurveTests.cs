// <copyright file="ErrtelLevelCurveTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic.PlugIns.SeasonNineSystems;

/// <summary>
/// Errtel option values at every level 0..10 equal the Season 9 client table (all 60 options), including the 23 whose
/// curve is not a straight line between levels 0, 5 and 10.
/// </summary>
[TestFixture]
public class ErrtelLevelCurveTests
{
    /// <summary>The client table: option index to its values at levels 0..10.</summary>
    private static readonly Dictionary<int, int[]> ClientTable = new()
    {
        [0] = [30, 33, 38, 45, 54, 65, 78, 93, 113, 138, 168],
        [10] = [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20],
        [11] = [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20],
        [12] = [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20],
        [13] = [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20],
        [14] = [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20],
        [20] = [30, 35, 43, 54, 66, 80, 97, 117, 142, 172, 207],
        [21] = [30, 35, 43, 54, 66, 80, 97, 117, 142, 172, 207],
        [30] = [30, 35, 43, 54, 66, 80, 97, 117, 142, 172, 207],
        [31] = [30, 35, 43, 54, 66, 80, 97, 117, 142, 172, 207],
        [40] = [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20],
        [41] = [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20],
        [50] = [10, 13, 17, 22, 28, 35, 43, 52, 62, 73, 85],
        [60] = [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20],
        [61] = [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20],
        [62] = [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20],
        [63] = [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20],
        [64] = [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20],
        [70] = [10, 13, 17, 22, 28, 35, 43, 52, 62, 73, 85],
        [71] = [10, 13, 17, 22, 28, 35, 43, 52, 62, 73, 85],
        [80] = [10, 13, 17, 22, 28, 35, 43, 52, 62, 73, 85],
        [81] = [10, 13, 17, 22, 28, 35, 43, 52, 62, 73, 85],
        [90] = [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20],
        [91] = [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20],
        [100] = [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20],
        [110] = [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20],
        [111] = [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20],
        [112] = [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20],
        [113] = [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20],
        [114] = [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20],
        [120] = [30, 35, 43, 54, 66, 80, 97, 117, 142, 172, 207],
        [121] = [30, 35, 43, 54, 66, 80, 97, 117, 142, 172, 207],
        [130] = [30, 35, 43, 54, 66, 80, 97, 117, 142, 172, 207],
        [131] = [30, 35, 43, 54, 66, 80, 97, 117, 142, 172, 207],
        [140] = [5, 7, 9, 11, 13, 15, 18, 21, 24, 27, 30],
        [141] = [5, 7, 9, 11, 13, 15, 18, 21, 24, 27, 30],
        [150] = [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20],
        [160] = [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20],
        [161] = [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20],
        [162] = [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20],
        [163] = [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20],
        [164] = [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20],
        [170] = [10, 13, 17, 22, 28, 35, 43, 52, 62, 73, 85],
        [171] = [10, 13, 17, 22, 28, 35, 43, 52, 62, 73, 85],
        [180] = [10, 13, 17, 22, 28, 35, 43, 52, 62, 73, 85],
        [181] = [10, 13, 17, 22, 28, 35, 43, 52, 62, 73, 85],
        [190] = [5, 7, 9, 11, 13, 15, 18, 21, 24, 27, 30],
        [191] = [5, 7, 9, 11, 13, 15, 18, 21, 24, 27, 30],
        [200] = [1, 2, 3, 4, 5, 6, 7, 8, 10, 12, 15],
        [210] = [10, 15, 20, 25, 30, 35, 40, 45, 50, 55, 60],
        [211] = [10, 15, 20, 25, 30, 35, 40, 45, 50, 55, 60],
        [212] = [10, 15, 20, 25, 30, 35, 40, 45, 50, 55, 60],
        [213] = [10, 15, 20, 25, 30, 35, 40, 45, 50, 55, 60],
        [220] = [20, 25, 30, 35, 40, 50, 60, 70, 80, 90, 100],
        [221] = [20, 25, 30, 35, 40, 50, 60, 70, 80, 90, 100],
        [222] = [20, 25, 30, 35, 40, 50, 60, 70, 80, 90, 100],
        [223] = [500, 550, 600, 650, 700, 750, 800, 850, 900, 950, 1000],
        [230] = [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20],
        [231] = [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20],
        [240] = [1, 2, 3, 4, 5, 6, 7, 8, 10, 12, 15],
    };

    /// <summary>Gets the number of an option's value at level, as straight lines between levels 0, 5 and 10 would give it (the old way).</summary>
    private static int Linear(int[] v, int l) => l <= 5 ? v[0] + ((v[5] - v[0]) * l / 5) : v[5] + ((v[10] - v[5]) * (l - 5) / 5);

    /// <summary>The table has 60 options and the catalog has the same ones.</summary>
    [Test]
    public void TheCatalogHasTheSixtyClientOptions()
    {
        Assert.That(ClientTable, Has.Count.EqualTo(60));
        Assert.That(SeasonNineSystemsCatalog.ErrtelOptions.Select(o => o.Index), Is.EquivalentTo(ClientTable.Keys));
    }

    /// <summary>The server value equals the client value for every option at every level.</summary>
    [Test]
    public void EveryOptionAtEveryLevelEqualsTheClientTable()
    {
        foreach (var (index, expected) in ClientTable)
        {
            for (byte level = 0; level <= 10; level++)
            {
                Assert.That(Pentagram.OptionValue(index, level), Is.EqualTo(expected[level]), $"option {index} level {level}");
            }
        }
    }

    /// <summary>An older saved setting (only levels 0, 5 and 10) still gives the client's curve.</summary>
    [Test]
    public void AnOlderSettingWithoutLevelValuesGivesTheClientCurve()
    {
        foreach (var (index, expected) in ClientTable)
        {
            var old = new ErrtelOptionSetting { Index = index, ValueLv0 = expected[0], ValueLv5 = expected[5], ValueLv10 = expected[10] };
            var configuration = new SeasonNineSystemsConfiguration { ErrtelOptions = [old] };
            for (byte level = 0; level <= 10; level++)
            {
                Assert.That(Pentagram.OptionValue(configuration, index, level), Is.EqualTo(expected[level]), $"option {index} level {level}");
            }
        }
    }

    /// <summary>An admin's own 0/5/10 values (not the built-in ones) still use straight lines.</summary>
    [Test]
    public void AnAdminsOwnValuesStillUseStraightLines()
    {
        var own = new ErrtelOptionSetting { Index = 0, ValueLv0 = 10, ValueLv5 = 20, ValueLv10 = 40 };
        var configuration = new SeasonNineSystemsConfiguration { ErrtelOptions = [own] };
        Assert.That(Pentagram.OptionValue(configuration, 0, 3), Is.EqualTo(16));
        Assert.That(Pentagram.OptionValue(configuration, 0, 8), Is.EqualTo(32));
    }

    /// <summary>Exactly 23 options are not straight lines, and the old way was wrong for each of them.</summary>
    [Test]
    public void TwentyThreeOptionsAreNotStraightLinesAndTheOldWayWasWrong()
    {
        var curved = ClientTable.Where(kv => Enumerable.Range(0, 11).Any(l => Linear(kv.Value, l) != kv.Value[l])).Select(kv => kv.Key).ToList();
        Assert.That(curved, Has.Count.EqualTo(23));
        Assert.That(curved, Is.SupersetOf(new[] { 0, 20, 21, 30, 31, 50, 70, 71, 80, 81, 200, 220, 221, 222, 240 }));
        foreach (var index in curved)
        {
            Assert.That(Enumerable.Range(0, 11).Select(l => Linear(ClientTable[index], l)), Is.Not.EqualTo(ClientTable[index]), $"option {index}");
        }

        Assert.That(Linear(ClientTable[0], 8), Is.EqualTo(126), "the old value of option 0 at level 8");
        Assert.That(Pentagram.OptionValue(0, 8), Is.EqualTo(113));
    }
}
