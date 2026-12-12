// <copyright file="OnboardingStarterKitK2Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.PlugIns.Onboarding;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.Web.AdminPanel.Pages;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// K2 tests for <see cref="OnboardingStarterKit"/>: ItemPicker usage, class dropdowns, preview box,
/// and "Add a starter weapon for every class" across S6.3 and S9 classes.
/// </summary>
[TestFixture]
public class OnboardingStarterKitK2Tests
{
    /// <summary>
    /// Verifies that <see cref="OnboardingStarterKit.AddStarterWeaponsForAllClasses"/> adds a fitting +3 Luck
    /// weapon for every creatable S6.3 class and any S9 class (e.g. Grow Lancer) without duplicating on a second click.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task AddStarterWeaponsForAllClasses_S6AndS9_AddsFittingPlus3LuckWeaponAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new DataInitialization(provider, new NullLoggerFactory())
            .CreateInitialDataAsync(1, createTestAccounts: false)
            .ConfigureAwait(false);

        using var ctx = provider.CreateNewContext();
        var cfg = (await ctx.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        var kitItems = new List<StarterKitItem>();
        var addedS6 = OnboardingStarterKit.AddStarterWeaponsForAllClasses(cfg, kitItems);
        var creatableS6 = cfg.CharacterClasses.Where(c => c.CanGetCreated).ToList();
        Assert.That(addedS6, Is.EqualTo(creatableS6.Count));
        Assert.That(kitItems, Has.Count.EqualTo(creatableS6.Count));
        Assert.That(kitItems.All(i => i.Level == 3 && i.Luck && i.Count == 1 && i.Group is >= 0 and <= 5), Is.True);

        // Idempotent when every class already has a starter weapon.
        var addedAgain = OnboardingStarterKit.AddStarterWeaponsForAllClasses(cfg, kitItems);
        Assert.That(addedAgain, Is.EqualTo(0));

        // Add an S9 class (Grow Lancer) with an active Lance (Group 3).
        var growLancer = ctx.CreateNew<CharacterClass>();
        growLancer.Number = 28;
        growLancer.Name = "Grow Lancer";
        growLancer.CanGetCreated = true;
        cfg.CharacterClasses.Add(growLancer);

        var lance = ctx.CreateNew<ItemDefinition>();
        lance.Group = 3;
        lance.Number = 20;
        lance.Name = "Starter Lance";
        lance.IsActive = true;
        lance.Durability = 60;
        lance.ItemSlot = cfg.ItemSlotTypes.First(s => s.ItemSlots.Contains(0));
        lance.QualifiedCharacters.Add(growLancer);
        cfg.Items.Add(lance);

        var addedS9 = OnboardingStarterKit.AddStarterWeaponsForAllClasses(cfg, kitItems);
        Assert.That(addedS9, Is.EqualTo(1));
        var glWeapon = kitItems.Single(i => i.ClassNumber == 28);
        Assert.That(glWeapon.Group, Is.EqualTo(3));
        Assert.That(glWeapon.Number, Is.EqualTo(20));
        Assert.That(glWeapon.Level, Is.EqualTo(3));
        Assert.That(glWeapon.Luck, Is.True);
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
