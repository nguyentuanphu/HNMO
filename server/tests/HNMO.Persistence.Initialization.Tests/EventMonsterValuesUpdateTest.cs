// <copyright file="EventMonsterValuesUpdateTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence.Initialization.Updates;

/// <summary>Tests that every value of a monster says what it is, in a new and in an updated database.</summary>
[TestFixture]
internal class EventMonsterValuesUpdateTest
{
    private static readonly short[] Numbers = [300, 301, 302, 303, 466];

    private static readonly short[] GoldenMonstersOfSeasonSix = [493, 494, 495, 496, 497, 498, 499, 500, 501, 502];

    /// <summary>
    /// Each value belongs to an attribute of the configuration itself. A value with any other definition is saved without one.
    /// </summary>
    /// <param name="isClassic">If set to <c>true</c>, the Classic data is checked.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ValuesBelongToTheConfigurationAsync(bool isClassic)
    {
        var (context, configuration) = await CreateAsync(isClassic).ConfigureAwait(false);
        using var _ = context;

        var foreign = configuration.Monsters
            .Where(m => m.Attributes.Any(a => !configuration.Attributes.Any(known => ReferenceEquals(known, a.AttributeDefinition))))
            .Select(m => m.Number);

        Assert.That(foreign, Is.Empty);
    }

    /// <summary>The update names the empty values, and leaves a monster alone which the host changed.</summary>
    /// <param name="isClassic">If set to <c>true</c>, the Classic data is checked.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task UpdateNamesEmptyValuesAsync(bool isClassic)
    {
        var (context, configuration) = await CreateAsync(isClassic).ConfigureAwait(false);
        using var _ = context;
        var monsters = Numbers.Concat(isClassic ? [] : GoldenMonstersOfSeasonSix).Select(n => configuration.Monsters.Single(m => m.Number == n)).ToList();
        var before = monsters.Select(Values).ToList();
        foreach (var attribute in monsters.SelectMany(m => m.Attributes))
        {
            attribute.AttributeDefinition = null;
        }

        var count = configuration.Monsters.Count;
        UpdatePlugInBase update = isClassic ? new EventMonsterValuesUpdatePlugIn097d() : new EventMonsterValuesUpdatePlugInSeason6();
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);

        Assert.That(monsters.Select(Values), Is.EqualTo(before));
        Assert.That(configuration.Monsters, Has.Count.EqualTo(count));

        var health = monsters[4].Attributes.Single(a => a.AttributeDefinition == Stats.MaximumHealth);
        health.Value = 5000;
        monsters[0].Attributes.First().AttributeDefinition = null;
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        Assert.That(health.Value, Is.EqualTo(5000));
        Assert.That(Values(monsters[0]), Is.EqualTo(before[0]));
    }

    /// <summary>A number which the host changed stays, also when that very value lost its name.</summary>
    /// <param name="isClassic">If set to <c>true</c>, the Classic data is checked.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task AChangedValueWithoutNameIsKeptAsync(bool isClassic)
    {
        var (context, configuration) = await CreateAsync(isClassic).ConfigureAwait(false);
        using var _ = context;
        UpdatePlugInBase update = isClassic ? new EventMonsterValuesUpdatePlugIn097d() : new EventMonsterValuesUpdatePlugInSeason6();
        foreach (var monster in Numbers.Select(n => configuration.Monsters.Single(m => m.Number == n)))
        {
            foreach (var changed in monster.Attributes.ToList())
            {
                var (stat, original) = (changed.AttributeDefinition, changed.Value);
                changed.Value = 23456;
                var expected = Values(monster);

                changed.AttributeDefinition = null;
                await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
                Assert.That(Values(monster), Is.EqualTo(expected), $"{monster.Number}: only {stat} without a name");

                monster.Attributes.ToList().ForEach(a => a.AttributeDefinition = null);
                await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
                Assert.That(Values(monster), Is.EqualTo(expected), $"{monster.Number}: all values without a name, {stat} changed");
                changed.Value = original;
            }
        }
    }

    private static string Values(MonsterDefinition monster)
        => string.Join(";", monster.Attributes.Select(a => $"{a.AttributeDefinition?.Id}={a.Value}").Order(StringComparer.Ordinal));

    private static async Task<(IContext Context, GameConfiguration Configuration)> CreateAsync(bool isClassic)
        => isClassic
            ? await TestGameConfiguration.CreateClassicAsync().ConfigureAwait(false)
            : await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
}
