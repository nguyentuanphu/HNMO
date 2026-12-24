// <copyright file="ConvertFixedItemOptionsUpdateTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.FixedItemOptions;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Saved fixed option rules keep giving the same excellent options after the update, in the data of every season.
/// </summary>
[TestFixture]
internal class ConvertFixedItemOptionsUpdateTest
{
    private static readonly string[] Seasons = ["s6", "s9", "arena", "classic"];

    /// <summary>For every possible saved number, the new rule gives exactly the options of the old one.</summary>
    [Test]
    public void EveryNumberKeepsItsOptions()
    {
        for (var old = 0; old <= 63; old++)
        {
            var before = Enumerable.Range(1, 6).Where(number => (old & number) != 0);
            var now = Enumerable.Range(1, 6).Where(number => (FixedItemOptionsConversion.ConvertBits(old) & (1 << (number - 1))) != 0);
            Assert.That(now, Is.EqualTo(before), $"saved number {old}");
        }
    }

    /// <summary>The single numbers and sums.</summary>
    /// <param name="old">The saved number.</param>
    /// <param name="expected">The converted number.</param>
    [TestCase(1, 21)]
    [TestCase(2, 38)]
    [TestCase(4, 56)]
    [TestCase(8, 0)]
    [TestCase(16, 0)]
    [TestCase(32, 0)]
    [TestCase(3, 55)]
    [TestCase(33, 21)]
    [TestCase(63, 63)]
    public void NumbersAreConverted(int old, int expected) => Assert.That(FixedItemOptionsConversion.ConvertBits(old), Is.EqualTo(expected));

    /// <summary>Every kind of database has exactly one such update, which isn't left to the host.</summary>
    [Test]
    public void EveryDatabaseHasTheUpdate()
    {
        ConvertFixedItemOptionsUpdatePlugInBase[] updates =
            [new ConvertFixedItemOptionsUpdatePlugIn075(), new ConvertFixedItemOptionsUpdatePlugIn095d(), new ConvertFixedItemOptionsUpdatePlugIn097d(), new ConvertFixedItemOptionsUpdatePlugInSeason6()];
        Assert.That(updates.Select(update => update.DataInitializationKey), Is.EquivalentTo(new[] { "0.75", "0.95d", "0.97d", "season6" }));
        Assert.That(updates.Select(update => update.Key).Distinct().Count(), Is.EqualTo(updates.Length));
        Assert.That(updates.All(update => update.IsMandatory), Is.True);
    }

    /// <summary>The update converts the rules once: a second run changes nothing, and everything else stays.</summary>
    /// <param name="season">The season.</param>
    /// <returns>The task.</returns>
    [TestCaseSource(nameof(Seasons))]
    public async Task RunsOnceInEverySeasonAsync(string season)
    {
        var (context, game) = await CreateAsync(season).ConfigureAwait(false);
        using var _ = context;
        var row = SavedBy108(context, game, """{"Enabled":true,"Rules":[{"Id":"a","Label":"Mine","PinLuck":false,"MinLevel":7,"ForcedExcellentBits":1},{"Id":"b","ForcedExcellentBits":8},{"Id":"c","ForcedExcellentBits":0}]}""");
        ConvertFixedItemOptionsUpdatePlugInBase update = season == "classic" ? new ConvertFixedItemOptionsUpdatePlugIn097d() : new ConvertFixedItemOptionsUpdatePlugInSeason6();

        await update.ApplyUpdateAsync(context, game).ConfigureAwait(false);
        var once = row.CustomConfiguration;
        await update.ApplyUpdateAsync(context, game).ConfigureAwait(false);

        Assert.That(row.CustomConfiguration, Is.EqualTo(once));
        var rules = row.GetConfiguration<FixedItemOptionsConfiguration>(null)!.Rules;
        Assert.Multiple(() =>
        {
            Assert.That(rules.Select(rule => rule.ForcedExcellentBits), Is.EqualTo(new[] { 21, 0, 0 }));
            Assert.That(rules.Select(rule => rule.ExcellentBitsBeforeUpdate), Is.EqualTo(new int?[] { 1, 8, null }));
            Assert.That(rules[0].Label, Is.EqualTo("Mine"));
            Assert.That(rules[0].PinLuck, Is.False);
            Assert.That(rules[0].MinLevel, Is.EqualTo(7));
            Assert.That(row.IsActive, Is.True);
        });
    }

    /// <summary>Settings saved by the admin panel's editor, with reference markers, are converted too; unreadable ones stay.</summary>
    [Test]
    public void OtherFormsOfSavedSettings()
    {
        Assert.That(FixedItemOptionsConversion.Convert("""{"$id":"1","Rules":{"$id":"2","$values":[{"$id":"3","ForcedExcellentBits":4}]}}"""), Does.Contain("\"ForcedExcellentBits\":56"));
        Assert.That(FixedItemOptionsConversion.Convert("{not json"), Is.Null);
        Assert.That(FixedItemOptionsConversion.Convert(null), Is.Null);
        Assert.That(FixedItemOptionsConversion.Convert("""{"AreExcellentBitsConverted":true,"Rules":[{"ForcedExcellentBits":1}]}"""), Is.Null);
    }

    /// <summary>With the real items of a season: weapons and armour get the chosen options, also when they are excellent already; socket items get none.</summary>
    /// <param name="season">The season.</param>
    /// <returns>The task.</returns>
    [TestCaseSource(nameof(Seasons))]
    public async Task RealItemsGetTheChosenOptionsAsync(string season)
    {
        var (context, game) = await CreateAsync(season).ConfigureAwait(false);
        using var _ = context;
        var excellent = game.Items.Where(item => ExcellentOf(item).Any()).ToList();
        var plain = excellent.Where(item => item.MaximumSockets == 0).ToList();
        Assert.That(plain.Any(item => item.Group <= 5), Is.True, "weapons");
        Assert.That(plain.Any(item => item.Group is >= 7 and <= 11), Is.True, "armour");
        foreach (var definition in plain)
        {
            var item = new TemporaryItem { Definition = definition };
            item.ItemOptions.Add(new ItemOptionLink { ItemOption = ExcellentOf(definition).First(option => option.Number == 2) });
            FixedItemOptionsEngine.ApplyRules(item, Rule(bits: 1 | 32, minimum: 0), true, "drop", 0);
            Assert.That(Numbers(item), Is.EquivalentTo(new[] { 1, 2, 6 }), $"{definition.Group}/{definition.Number}");
        }

        var sockets = game.Items.Where(item => item.MaximumSockets > 0).ToList();
        Assert.That(sockets, Is.Not.Empty, "Classic is built on the same items as Season 6.3");
        foreach (var definition in sockets)
        {
            var item = new TemporaryItem { Definition = definition };
            FixedItemOptionsEngine.ApplyRules(item, Rule(bits: 63, minimum: 6), true, "drop", 0);
            Assert.That(Numbers(item), Is.Empty, $"{definition.Group}/{definition.Number}");
        }
    }

    /// <summary>An ancient item keeps its set and gets no excellent options, though the same item without the set could have them.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AncientItemsGetNoExcellentOptionsAsync()
    {
        var (context, game) = await CreateAsync("s6").ConfigureAwait(false);
        using var _ = context;
        var ancient = game.Items.Where(item => item.PossibleItemSetGroups.Any(group => group.Items.Any(set => set.ItemDefinition == item && set.AncientSetDiscriminator != 0))).ToList();
        Assert.That(ancient, Is.Not.Empty);
        foreach (var definition in ancient.Where(item => ExcellentOf(item).Any()))
        {
            var item = new TemporaryItem { Definition = definition };
            var set = definition.PossibleItemSetGroups.SelectMany(group => group.Items).First(entry => entry.ItemDefinition == definition && entry.AncientSetDiscriminator != 0);
            item.ItemSetGroups.Add(set);
            FixedItemOptionsEngine.ApplyRules(item, Rule(bits: 1, minimum: 2), true, "drop", 0);
            Assert.That(item.ItemSetGroups, Is.EqualTo(new[] { set }));
            Assert.That(item.IsAncient(), Is.True);
            Assert.That(Numbers(item), Is.Empty);
        }
    }

    private static FixedItemOptionsConfiguration Rule(int bits, int minimum) =>
        new() { Rules = [new() { Id = "all", PinLuck = false, ForcedExcellentBits = bits, MinExcellentCount = minimum }] };

    private static IEnumerable<IncreasableItemOption> ExcellentOf(ItemDefinition definition) =>
        definition.PossibleItemOptions.SelectMany(group => group.PossibleOptions).Where(option => option.OptionType == ItemOptionTypes.Excellent);

    private static IEnumerable<int> Numbers(Item item) =>
        item.ItemOptions.Where(link => link.ItemOption?.OptionType == ItemOptionTypes.Excellent).Select(link => link.ItemOption!.Number);

    private static PlugInConfiguration SavedBy108(IContext context, GameConfiguration game, string settings)
    {
        var id = typeof(FixedItemOptionsPlugIn).GUID;
        var row = game.PlugInConfigurations.FirstOrDefault(plugIn => plugIn.TypeId == id);
        if (row is null)
        {
            row = context.CreateNew<PlugInConfiguration>();
            row.TypeId = id;
            game.PlugInConfigurations.Add(row);
        }

        row.IsActive = true;
        row.CustomConfiguration = settings;
        return row;
    }

    // Arena runs on Season 6 data, Season 9 on Season 6 data with its own items added.
    private static async Task<(IContext Context, GameConfiguration Game)> CreateAsync(string season)
    {
        var provider = new InMemoryPersistenceContextProvider();
        DataInitializationBase initialization = season == "classic"
            ? new Version097d.DataInitialization(provider, new NullLoggerFactory())
            : new VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory());
        await initialization.CreateInitialDataAsync(1, true).ConfigureAwait(false);
        var context = provider.CreateNewContext();
        var game = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        if (season == "s9")
        {
            await new SeasonNineOnlyItemsUpdatePlugIn(() => true).ApplyUpdateAsync(context, game).ConfigureAwait(false);
        }

        return (context, game);
    }
}
