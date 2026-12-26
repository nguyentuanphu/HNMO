// <copyright file="SeasonNineCompleteSetsDataTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.Persistence.Initialization.Updates.SeasonNine;

/// <summary>
/// Verifies that every armour set of Season 9 has the bonuses of a complete set.
/// </summary>
[TestFixture]
internal class SeasonNineCompleteSetsDataTest
{
    /// <summary>The nine sets get the same bonuses as the bronze set, once; Season 6.3 stays as it is.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EverySeasonNineSetHasTheBonusesOfACompleteSetAsync()
    {
        var (context, config) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        var before = config.ItemSetGroups.Count;
        await new SeasonNineCompleteSetsUpdatePlugIn(() => false).ApplyUpdateAsync(context, config).ConfigureAwait(false);
        Assert.That(config.ItemSetGroups, Has.Count.EqualTo(before));

        await new SeasonNineOnlyItemsUpdatePlugIn(() => true).ApplyUpdateAsync(context, config).ConfigureAwait(false);
        before = config.ItemSetGroups.Count;
        await new SeasonNineCompleteSetsUpdatePlugIn(() => true).ApplyUpdateAsync(context, config).ConfigureAwait(false);
        await new SeasonNineCompleteSetsUpdatePlugIn(() => true).ApplyUpdateAsync(context, config).ConfigureAwait(false);
        Assert.That(config.ItemSetGroups, Has.Count.EqualTo(before + (9 * 7)));

        Assert.Multiple(() =>
        {
            // The lucky sets have their own set options instead.
            foreach (var set in config.Items.Where(item => item.Group is >= 7 and <= 11 && !HNMO.Persistence.Initialization.VersionSeasonSix.Items.LuckyItems.IsLuckyArmor(item)).GroupBy(item => item.Number))
            {
                var bonuses = config.ItemSetGroups.Where(group => group.AlwaysApplies && group.Items.Any(item => item.ItemDefinition == set.First())).ToList();
                Assert.That(bonuses.Select(group => (int)group.SetLevel), Is.EquivalentTo(new[] { 0, 10, 11, 12, 13, 14, 15 }), $"set {set.Key}");
                Assert.That(bonuses, Has.All.Matches<HNMO.DataModel.Configuration.Items.ItemSetGroup>(group => group.MinimumItemCount == set.Count() && group.Items.Count == set.Count()), $"set {set.Key}");
                Assert.That(set.SelectMany(item => item.PossibleItemSetGroups).Distinct().Count(group => group.AlwaysApplies), Is.EqualTo(7), $"set {set.Key}");
            }
        });
    }
}
