// <copyright file="StarterKitPresetsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.Onboarding;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Tests for <see cref="StarterKitPresets"/> on the real game data of S6.3.</summary>
[TestFixture]
[NonParallelizable]
public sealed class StarterKitPresetsTests
{
    private IContext _context = null!;
    private GameConfiguration _configuration = null!;

    /// <summary>Creates the game data.</summary>
    /// <returns>The task.</returns>
    [OneTimeSetUp]
    public async Task SetUpAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new DataInitialization(provider, NullLoggerFactory.Instance).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        this._context = provider.CreateNewContext();
        this._configuration = (await this._context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
    }

    /// <summary>Disposes the context.</summary>
    [OneTimeTearDown]
    public void TearDown() => this._context.Dispose();

    /// <summary>The medium kit is the one HNMO comes with: on it nothing changes.</summary>
    [Test]
    public void MediumIsTheKitHnmoComesWith()
    {
        var plan = this.Plan(StarterKitConfiguration.CreateDefaultItems(), StarterKitPreset.Medium);
        Assert.That(plan.Zen, Is.EqualTo(new StarterKitConfiguration().Zen));
        Assert.That(plan.Added.Concat(plan.Removed), Is.Empty);
        Assert.That(plan.Levels, Is.Empty);
        Assert.That(plan.Items.Select(Describe), Is.EqualTo(StarterKitConfiguration.CreateDefaultItems().Select(Describe)));
    }

    /// <summary>Every class gets one set of ordinary armor in the easy kit, which it can wear after a few stat points.</summary>
    [Test]
    public void EasyGivesEachClassArmorItCanWearSoon()
    {
        var plan = this.Plan(StarterKitConfiguration.CreateDefaultItems(), StarterKitPreset.Easy);
        foreach (var characterClass in this._configuration.CharacterClasses.Where(c => c.CanGetCreated))
        {
            var armor = plan.Added.Where(i => i.ClassNumber == characterClass.Number && i.Group is >= 7 and <= 11).ToList();
            Assert.That(armor, Has.Count.GreaterThanOrEqualTo(4), $"class {characterClass.Number}");
            Assert.That(armor.Select(i => i.Number).Distinct().Count(), Is.EqualTo(1), "one set");
            Assert.That(plan.ArmorPoints[characterClass.Number], Is.InRange(1, 40));
            foreach (var row in armor)
            {
                var definition = this._configuration.Items.Single(d => d.Group == row.Group && d.Number == row.Number);
                Assert.That(definition.QualifiedCharacters, Does.Contain(characterClass));
                Assert.That(definition.MaximumItemLevel, Is.GreaterThan(0), "no lucky set");
            }
        }
    }

    /// <summary>A weapon is never raised to a level at which a new character can't use it any more.</summary>
    /// <param name="preset">The preset.</param>
    [Test]
    public void WeaponsStayUsable([Values] StarterKitPreset preset)
    {
        var plan = this.Plan(StarterKitConfiguration.CreateDefaultItems(), preset);
        var check = StarterKitWeapons.AddForAllClasses(this._configuration, plan.Items.ToList());
        Assert.That(check.Added.Concat(check.Conflicts.Select(c => c.Row)), Is.Empty);
        Assert.That(plan.WithoutWeapon, Is.Empty);
    }

    /// <summary>Going from one preset to the other leaves nothing behind: each one gives the same kit from every other.</summary>
    /// <param name="from">The first preset.</param>
    /// <param name="to">The second preset.</param>
    [Test]
    public void APresetDoesNotDependOnTheOneBefore([Values] StarterKitPreset from, [Values] StarterKitPreset to)
    {
        var direct = this.Plan(StarterKitConfiguration.CreateDefaultItems(), to);
        var second = this.Plan(this.Plan(StarterKitConfiguration.CreateDefaultItems(), from).Items, to);
        Assert.That(second.Items.Select(Describe), Is.EquivalentTo(direct.Items.Select(Describe)));
    }

    /// <summary>What the host put in the kit stays: other items, class potions, chosen armor. The given rows aren't changed.</summary>
    [Test]
    public void RowsOfTheHostStay()
    {
        var jewel = new StarterKitItem { Group = 14, Number = 13, Count = 2 };
        var elfPotion = new StarterKitItem { Group = 14, Number = 3, Count = 5, Durability = 3, ClassNumber = 8 };
        var shield = new StarterKitItem { Group = 6, Number = 0, Level = 2, Luck = true, ClassNumber = 4 };
        var armor = new StarterKitItem { Group = 8, Number = 5, Level = 6, Luck = true, ClassNumber = 4 };
        StarterKitItem[] mine = [jewel, elfPotion, shield, armor];
        var before = mine.Select(Describe).ToList();
        foreach (var preset in Enum.GetValues<StarterKitPreset>())
        {
            var plan = this.Plan([.. StarterKitConfiguration.CreateDefaultItems(), .. mine], preset);
            Assert.That(plan.Items.Select(Describe), Is.SupersetOf(before), preset.ToString());
            Assert.That(plan.Added.Any(i => i.ClassNumber == 4 && i.Group is >= 7 and <= 11), Is.False, "the knight has the armor the host chose");
        }

        Assert.That(mine.Select(Describe), Is.EqualTo(before));
    }

    private static string Describe(StarterKitItem i) =>
        $"{i.ClassNumber}:{i.Group}:{i.Number}+{i.Level}x{i.Count}/{i.Durability} {i.Skill} {i.Luck} {i.OptionLevel} {i.ExcellentOptions} {i.StatsFirst}";

    private StarterKitPresetPlan Plan(IEnumerable<StarterKitItem> items, StarterKitPreset preset) => StarterKitPresets.Plan(this._configuration, items, preset);
}
