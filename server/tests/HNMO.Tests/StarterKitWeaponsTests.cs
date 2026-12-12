// <copyright file="StarterKitWeaponsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Reflection;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.PlugIns.Onboarding;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Tests for <see cref="StarterKitWeapons"/> on the real game data of S6.3 (the initialization) and of S9 (the
/// initialization with all S9 updates applied): the weapons it adds are the ones a new character of the class can equip
/// by the game's own rules, a class without one is reported, and rows of the admin are never changed.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class StarterKitWeaponsTests
{
    private const int DarkWizard = 0;
    private const int DarkKnight = 4;
    private const int FairyElf = 8;
    private const int MagicGladiator = 12;

    private readonly Dictionary<bool, (IContext Context, GameConfiguration Configuration)> _data = new();

    /// <summary>Disposes the contexts of the game data.</summary>
    [OneTimeTearDown]
    public void DisposeData()
    {
        foreach (var (context, _) in this._data.Values)
        {
            context.Dispose();
        }
    }

    /// <summary>
    /// On a kit without weapons, every class a new character can have gets a weapon with luck which a new character of
    /// the class can equip, at +3 or the highest level below at which one can be equipped; a class without any is
    /// reported as unresolved and gets nothing. The Dark Wizard is one on the real data: a new one can't equip any staff.
    /// </summary>
    /// <param name="seasonNine">Whether it's the S9 data.</param>
    /// <returns>The test task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task AWeaponEachNewCharacterCanEquipIsAddedAsync(bool seasonNine)
    {
        var configuration = await this.GetConfigurationAsync(seasonNine).ConfigureAwait(false);
        var kit = new List<StarterKitItem>();

        var plan = StarterKitWeapons.AddForAllClasses(configuration, kit);

        var classes = configuration.CharacterClasses.Where(c => c.CanGetCreated).Select(c => (int)c.Number).OrderBy(n => n).ToList();
        Assert.That(plan.Added.Select(a => (int)a.ClassNumber).Concat(plan.Unresolved).OrderBy(n => n), Is.EqualTo(classes), "each class is added or unresolved");
        Assert.That(plan.Conflicts, Is.Empty);
        Assert.That(kit, Is.EqualTo(plan.Added));
        Assert.That(plan.Unresolved, Does.Contain(DarkWizard));
        Assert.That(plan.Added.Select(a => (int)a.ClassNumber), Does.Contain(DarkKnight).And.Contain(FairyElf).And.Contain(MagicGladiator));
        foreach (var row in plan.Added)
        {
            var characterClass = configuration.CharacterClasses.Single(c => c.Number == row.ClassNumber);
            Assert.That(StarterKitWeapons.Check(configuration, characterClass, row), Is.EqualTo(StarterWeaponProblem.None), $"{row.Group}:{row.Number} +{row.Level} for {row.ClassNumber}");
            Assert.That(row.Luck && row.Level <= StarterKitWeapons.StarterItemLevel && row.Count == 1, Is.True);
            if (row.Level < StarterKitWeapons.StarterItemLevel)
            {
                Assert.That(
                    configuration.Items.Where(d => d.Group <= 5).Any(d => StarterKitWeapons.Check(configuration, characterClass, d, new ItemSpecification((byte)d.Group, d.Number, (byte)(row.Level + 1), false, true)) == StarterWeaponProblem.None),
                    Is.False,
                    "the highest item level which fits");
            }
        }

        foreach (var number in plan.Unresolved)
        {
            var characterClass = configuration.CharacterClasses.Single(c => c.Number == number);
            Assert.That(
                configuration.Items.Where(d => d.Group <= 5).Any(d => StarterKitWeapons.Check(configuration, characterClass, d, new ItemSpecification((byte)d.Group, d.Number, 0, false, true)) == StarterWeaponProblem.None),
                Is.False,
                $"no weapon at all for {number}");
        }

        var again = StarterKitWeapons.AddForAllClasses(configuration, kit);
        Assert.That(again.Added, Is.Empty, "a second click adds nothing");
        Assert.That(again.AlreadyValid, Is.EquivalentTo(plan.Added.Select(a => (int)a.ClassNumber)));
        Assert.That(again.Unresolved, Is.EqualTo(plan.Unresolved), "and still reports the classes without one");
    }

    /// <summary>
    /// The default kit's weapons are +3, which a new character can't equip on the real data (or, for the short sword, has
    /// a skill it can't have): they're reported as conflicts, kept as they are, and their classes get no second weapon.
    /// The arrows of the elf aren't a weapon row.
    /// </summary>
    /// <param name="seasonNine">Whether it's the S9 data.</param>
    /// <returns>The test task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task InvalidRowsOfTheAdminAreReportedAndKeptAsync(bool seasonNine)
    {
        var configuration = await this.GetConfigurationAsync(seasonNine).ConfigureAwait(false);
        var kit = StarterKitConfiguration.CreateDefaultItems();
        var before = kit.Select(Describe).ToList();

        var plan = StarterKitWeapons.AddForAllClasses(configuration, kit);

        Assert.That(
            plan.Conflicts.Select(c => $"{c.ClassNumber}:{c.Row.Group}:{c.Row.Number}:{c.Problem}"),
            Is.EquivalentTo(new[] { "0:5:0:Stats", "4:0:1:InvalidOptions", "8:4:0:Stats" }));
        Assert.That(kit.Take(before.Count).Select(Describe), Is.EqualTo(before), "no row of the admin is changed");
        Assert.That(plan.Added.Select(a => (int)a.ClassNumber), Does.Not.Contain(DarkWizard).And.Not.Contain(DarkKnight).And.Not.Contain(FairyElf));
        Assert.That(plan.AlreadyValid, Is.Empty, "an invalid weapon doesn't count as a weapon");
    }

    /// <summary>
    /// A weapon row of the admin which a new character can equip counts and is kept; a row for all classes counts for
    /// each class, and is a conflict of each class which can't equip it.
    /// </summary>
    /// <param name="seasonNine">Whether it's the S9 data.</param>
    /// <returns>The test task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ValidRowsCountAndRowsForAllClassesCountForEachAsync(bool seasonNine)
    {
        var configuration = await this.GetConfigurationAsync(seasonNine).ConfigureAwait(false);
        var smallAxe = new StarterKitItem { Group = 1, Number = 0, Level = 0, Luck = true, Count = 1, ClassNumber = DarkKnight };
        var kit = new List<StarterKitItem> { smallAxe };
        var plan = StarterKitWeapons.AddForAllClasses(configuration, kit);
        Assert.That(plan.AlreadyValid, Is.EqualTo(new[] { DarkKnight }));
        Assert.That(kit.Count(r => r.ClassNumber == DarkKnight), Is.EqualTo(1));

        var forAll = new StarterKitItem { Group = 1, Number = 0, Level = 0, Count = 1, ClassNumber = -1 };
        plan = StarterKitWeapons.AddForAllClasses(configuration, new List<StarterKitItem> { forAll });
        Assert.That(plan.Added, Is.Empty);
        Assert.That(plan.AlreadyValid, Does.Contain(DarkKnight));
        Assert.That(plan.Conflicts.Single(c => c.ClassNumber == DarkWizard).Problem, Is.EqualTo(StarterWeaponProblem.Stats), "a new wizard is too weak for an axe");
        Assert.That(plan.Conflicts.All(c => ReferenceEquals(c.Row, forAll)), Is.True);
    }

    /// <summary>
    /// One rejection of each kind on the real data, next to a row which only differs in what's rejected and fits.
    /// </summary>
    /// <param name="seasonNine">Whether it's the S9 data.</param>
    /// <returns>The test task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task EachRejectionHasANegativeControlAsync(bool seasonNine)
    {
        var configuration = await this.GetConfigurationAsync(seasonNine).ConfigureAwait(false);
        var knight = configuration.CharacterClasses.Single(c => c.Number == DarkKnight);
        var gladiator = configuration.CharacterClasses.Single(c => c.Number == MagicGladiator);
        StarterWeaponProblem Check(CharacterClass characterClass, short group, short number, byte level = 0, bool luck = false, bool skill = false) =>
            StarterKitWeapons.Check(configuration, characterClass, new StarterKitItem { Group = group, Number = number, Level = level, Luck = luck, Skill = skill, Count = 1 });

        // The control: a Small Axe +0 with luck fits a new Dark Knight.
        Assert.That(Check(knight, 1, 0, luck: true), Is.EqualTo(StarterWeaponProblem.None));

        Assert.That(Check(knight, 1, 999), Is.EqualTo(StarterWeaponProblem.UnknownItem), "no such item");
        Assert.That(Check(knight, 6, 0), Is.EqualTo(StarterWeaponProblem.NotAWeapon), "a shield");
        Assert.That(Check(configuration.CharacterClasses.Single(c => c.Number == FairyElf), 4, 15), Is.EqualTo(StarterWeaponProblem.NotAWeapon), "arrows");
        Assert.That(Check(knight, 4, 0), Is.EqualTo(StarterWeaponProblem.WrongClass), "a knight and a bow");
        Assert.That(Check(knight, 1, 0, level: 3), Is.EqualTo(StarterWeaponProblem.Stats), "+3 needs more strength than a new knight has");
        Assert.That(Check(knight, 0, 1, skill: true), Is.EqualTo(StarterWeaponProblem.InvalidOptions), "the short sword has no skill");
        Assert.That(Check(knight, 0, 1), Is.EqualTo(StarterWeaponProblem.None), "without the skill it fits");

        var levelLocked = configuration.Items
            .Where(d => d.IsActive && d.Group <= 5 && d.QualifiedCharacters.Contains(gladiator) && d.Requirements.Any(r => r.Attribute == HNMO.GameLogic.Attributes.Stats.Level && r.MinimumValue > 1))
            .OrderBy(d => d.Group).ThenBy(d => d.Number)
            .First();
        Assert.That(Check(gladiator, levelLocked.Group, levelLocked.Number), Is.EqualTo(StarterWeaponProblem.CharacterLevel), $"{levelLocked.Name.ValueInNeutralLanguage} needs a higher level");

        var noSlot = configuration.Items.First(d => d.IsActive && d.Group <= 5 && !d.IsAmmunition && d.ItemSlot is null);
        Assert.That(Check(knight, noSlot.Group, noSlot.Number), Is.EqualTo(StarterWeaponProblem.WrongSlot), $"{noSlot.Name.ValueInNeutralLanguage} can't be held");

        var smallAxe = configuration.Items.Single(d => d.Group == 1 && d.Number == 0);
        Assert.That(Check(knight, 1, 0, level: (byte)(smallAxe.MaximumItemLevel + 1)), Is.EqualTo(StarterWeaponProblem.ItemLevel), "above the maximum item level");

        // A turned off weapon and one without luck: the small axe of the real data is changed for a moment.
        var options = smallAxe.PossibleItemOptions.ToList();
        try
        {
            smallAxe.IsActive = false;
            Assert.That(Check(knight, 1, 0, luck: true), Is.EqualTo(StarterWeaponProblem.Inactive), "turned off");
            smallAxe.IsActive = true;

            smallAxe.PossibleItemOptions.Clear();
            Assert.That(Check(knight, 1, 0, luck: true), Is.EqualTo(StarterWeaponProblem.NoLuck), "without a luck option");
            Assert.That(Check(knight, 1, 0), Is.EqualTo(StarterWeaponProblem.None), "and fits without luck");
        }
        finally
        {
            smallAxe.IsActive = true;
            foreach (var option in options.Where(o => !smallAxe.PossibleItemOptions.Contains(o)))
            {
                smallAxe.PossibleItemOptions.Add(option);
            }
        }
    }

    private static string Describe(StarterKitItem row) =>
        $"{row.ClassNumber}:{row.Group}:{row.Number}+{row.Level} s{row.Skill} l{row.Luck} o{row.OptionLevel} e{row.ExcellentOptions} c{row.Count} d{row.Durability}";

    private async Task<GameConfiguration> GetConfigurationAsync(bool seasonNine)
    {
        if (this._data.TryGetValue(seasonNine, out var data))
        {
            return data.Configuration;
        }

        var provider = new InMemoryPersistenceContextProvider();
        await new DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, createTestAccounts: false).ConfigureAwait(false);
        var context = provider.CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        if (seasonNine)
        {
            // All S9 updates, as the update service applies them to an S6.3 database turned into S9.
            var updates = typeof(SeasonNineUpdatePlugInBase).Assembly.GetTypes()
                .Where(t => !t.IsAbstract && typeof(SeasonNineUpdatePlugInBase).IsAssignableFrom(t))
                .Select(t => (IConfigurationUpdatePlugIn)Activator.CreateInstance(t, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, new object[] { (Func<bool>)(() => true) }, null)!)
                .ToList();
            Assert.That(updates, Is.Not.Empty);
            var installed = updates.SelectMany(u => u.DependsOn).Select(d => d.Key).Distinct().Where(k => updates.All(u => u.Key != k)).ToDictionary(k => k, _ => int.MaxValue);
            foreach (var update in DataUpdateService.OrderByDependencies(updates, installed))
            {
                await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
            }
        }

        this._data[seasonNine] = (context, configuration);
        return configuration;
    }
}
