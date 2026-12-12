// <copyright file="OnboardingStarterKitK2Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.Onboarding;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.Web.AdminPanel.Pages;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// K2 tests for <see cref="OnboardingStarterKit"/>: ItemPicker usage, class dropdowns, preview box,
/// and the report of "Add a starter weapon for every class".
/// </summary>
[TestFixture]
public class OnboardingStarterKitK2Tests
{
    /// <summary>
    /// "Add a starter weapon for every class" on the real S6.3 data: the weapons the kit shipped with before (+3, which a
    /// new character can't equip), as an admin may have saved them, are reported as conflicts (in English and
    /// Vietnamese) and kept; the Dark Wizard, for which no weapon fits a new character, is reported as unresolved instead
    /// of "all classes already have a starter weapon", also with today's default kit, which has no conflict. The rules
    /// themselves are tested on S6.3 and S9 in <c>HNMO.Tests.StarterKitWeaponsTests</c>.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task AddStarterWeaponsForAllClasses_ReportsConflictsAndUnresolvedClassesAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new DataInitialization(provider, new NullLoggerFactory())
            .CreateInitialDataAsync(1, createTestAccounts: false)
            .ConfigureAwait(false);

        using var ctx = provider.CreateNewContext();
        var cfg = (await ctx.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        string ClassName(int number) => cfg.CharacterClasses.Single(c => c.Number == number).Name.ValueInNeutralLanguage;

        var kitItems = new List<StarterKitItem>
        {
            new() { Group = 14, Number = 1, Count = 3, Durability = 3 },
            new() { Group = 5, Number = 0, Level = 3, Skill = false, Luck = true, ClassNumber = 0 },
            new() { Group = 0, Number = 1, Level = 3, Skill = true, Luck = true, ClassNumber = 4 },
            new() { Group = 4, Number = 0, Level = 3, Skill = true, Luck = true, ClassNumber = 8 },
        };
        var before = kitItems.Select(i => (i.Group, i.Number, i.Level, i.Skill, i.Luck, i.ClassNumber)).ToList();
        var plan = OnboardingStarterKit.AddStarterWeaponsForAllClasses(cfg, kitItems);
        Assert.That(kitItems.Take(before.Count).Select(i => (i.Group, i.Number, i.Level, i.Skill, i.Luck, i.ClassNumber)), Is.EqualTo(before));
        Assert.That(plan.Conflicts.Select(c => c.ClassNumber), Is.EquivalentTo(new[] { 0, 4, 8 }));

        var previous = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("en");
            var english = OnboardingStarterKit.DescribeWeaponPlan(plan, ClassName, i => $"{i.Group}:{i.Number}");
            Assert.That(english, Has.Some.Contains("a new character can't use \"0:1\"").And.Some.Contains("can't have these options"));
            Assert.That(english, Has.Some.Contains("a new character's stats are too low"));
            Assert.That(english, Has.None.Contains("All classes already have a starter weapon"));

            var unresolved = OnboardingStarterKit.AddStarterWeaponsForAllClasses(cfg, new List<StarterKitItem>());
            Assert.That(unresolved.Unresolved, Does.Contain(0));
            var lines = OnboardingStarterKit.DescribeWeaponPlan(unresolved, ClassName, i => $"{i.Group}:{i.Number}");
            Assert.That(lines, Has.Some.Contains("No weapon of the game data fits a new character of: " + ClassName(0)));
            Assert.That(lines, Has.None.Contains("All classes already have a starter weapon"));

            Assert.That(lines, Has.Some.Contains("Pick one by hand (it will need stat points first)."));

            var defaults = OnboardingStarterKit.AddStarterWeaponsForAllClasses(cfg, StarterKitConfiguration.CreateDefaultItems());
            Assert.That(defaults.Conflicts, Is.Empty, "the default kit has no conflict");
            Assert.That(defaults.Unresolved, Is.Empty, "the Dark Wizard's staff is the owner's exception");
            lines = OnboardingStarterKit.DescribeWeaponPlan(defaults, ClassName, i => $"{i.Group}:{i.Number}");
            Assert.That(lines, Has.Some.Contains(ClassName(0) + ": \"5:0\" +0 needs 9 Strength first"));
            Assert.That(lines, Has.None.Contains("a new character can't use").And.None.Contains("No weapon of the game data fits"));

            System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("vi");
            lines = OnboardingStarterKit.DescribeWeaponPlan(unresolved, ClassName, i => $"{i.Group}:{i.Number}");
            Assert.That(lines, Has.Some.Contains("Không có vũ khí nào trong dữ liệu game phù hợp với nhân vật mới thuộc lớp: " + ClassName(0)));
            var conflictLines = OnboardingStarterKit.DescribeWeaponPlan(plan, ClassName, i => $"{i.Group}:{i.Number}");
            Assert.That(conflictLines, Has.Some.Contains("vật phẩm không thể có các tùy chọn này"));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>
    /// The preview shows what a new character gets: nothing at all while the kit is off, whatever its items, zen,
    /// coins, points and buff are; the rewards which are on when it's on.
    /// </summary>
    [Test]
    public void PreviewOfADisabledKitHasNoRewards()
    {
        var kit = new StarterKitConfiguration
        {
            Enabled = false,
            ItemsEnabled = true,
            Items = StarterKitConfiguration.CreateDefaultItems(),
            ZenEnabled = true,
            Zen = 100000,
            CoinsEnabled = true,
            Coins = 50,
            PointsEnabled = true,
            LevelUpPoints = 20,
        };
        kit.ExperienceBuff.Enabled = true;
        kit.ExperienceBuff.Minutes = 60;

        var off = OnboardingStarterKit.PreviewOf(kit, kit.Items, 0);
        Assert.That(off.IsEmpty, Is.True);
        Assert.That(off.Items, Is.Empty);
        Assert.That((off.Zen, off.Coins, off.Points, off.BuffMinutes), Is.EqualTo((0, 0, 0, 0)));

        kit.Enabled = true;
        var on = OnboardingStarterKit.PreviewOf(kit, kit.Items, 0);
        Assert.That(on.Items, Is.Not.Empty);
        Assert.That((on.Zen, on.Coins, on.Points, on.BuffMinutes), Is.EqualTo((100000, 50, 20, 60)));

        kit.ItemsEnabled = false;
        kit.ZenEnabled = false;
        Assert.That(OnboardingStarterKit.PreviewOf(kit, kit.Items, 0).Items, Is.Empty);
        Assert.That(OnboardingStarterKit.PreviewOf(kit, kit.Items, 0).Zen, Is.Zero);
    }

    /// <summary>
    /// Verifies that <c>OnboardingStarterKit.razor</c> uses <c>ItemPicker</c>, item names, class dropdown,
    /// preview box, starter weapon button, and keeps the existing on/off switches.
    /// </summary>
    [Test]
    public void OnboardingStarterKitPage_HasItemPickerPreviewAndSwitches()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "server/src/Web/AdminPanel/Pages/OnboardingStarterKit.razor")))
        {
            dir = dir.Parent;
        }

        Assert.That(dir, Is.Not.Null, "Could not locate repo root.");
        var razorPath = Path.Combine(dir!.FullName, "server/src/Web/AdminPanel/Pages/OnboardingStarterKit.razor");
        var razor = File.ReadAllText(razorPath);

        Assert.That(razor, Does.Contain("<ItemPicker"));
        Assert.That(razor, Does.Contain("id=\"kit-preview\""));
        Assert.That(razor, Does.Contain("id=\"kit-preview-class\""));
        Assert.That(razor, Does.Contain("id=\"kit-add-class-weapons\""));
        Assert.That(razor, Does.Contain("kit-item-name"));
        Assert.That(razor, Does.Not.Contain("kit-group"));
        Assert.That(razor, Does.Not.Contain("kit-number"));
        Assert.That(razor, Does.Contain("id=\"kit-enabled\""));
        Assert.That(razor, Does.Contain("id=\"kit-account\""));
        Assert.That(razor, Does.Contain("id=\"kit-money-account\""));
    }
}
