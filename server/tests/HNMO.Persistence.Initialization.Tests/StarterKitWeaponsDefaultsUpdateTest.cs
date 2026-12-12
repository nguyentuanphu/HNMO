// <copyright file="StarterKitWeaponsDefaultsUpdateTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.Onboarding;
using HNMO.Persistence.Initialization.Updates;
using HNMO.PlugIns;

/// <summary>
/// The update which gives a saved starter kit the weapon defaults of 12 Dec 2026 replaces only what still is exactly the
/// earlier default; what the host changed stays as it is.
/// </summary>
[TestFixture]
internal class StarterKitWeaponsDefaultsUpdateTest
{
    /// <summary>A kit which is still the earlier default kit becomes today's default kit, with a weapon for every class.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheEarlierDefaultKitBecomesTodaysAsync()
    {
        var (configuration, plugIn) = CreateWith(StarterKitWeaponsDefaultsUpdatePlugIn.EarlierDefaultItems());
        await ApplyAsync(configuration).ConfigureAwait(false);

        var items = plugIn.GetConfiguration<OnboardingConfiguration>(null)!.StarterKit.Items;
        Assert.That(items.Select(Describe), Is.EqualTo(StarterKitConfiguration.CreateDefaultItems().Select(Describe)));
        Assert.That(items.Single(i => i.ClassNumber == 0).StatsFirst, Is.True, "the Dark Wizard's staff is the approved exception");
    }

    /// <summary>
    /// In a kit the host changed (here: more potions, a +2 short sword), only the weapon rows which still are exactly the
    /// earlier +3 defaults are replaced by today's rows of their class; the other rows stay, and no weapons are added.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OnlyTheUnchangedEarlierWeaponRowsAreReplacedAsync()
    {
        var items = StarterKitWeaponsDefaultsUpdatePlugIn.EarlierDefaultItems();
        items[0].Count = 10;
        items[4].Level = 2; // the knight's short sword: changed by the host
        var expected = items.Select(Describe).ToList();
        var (configuration, plugIn) = CreateWith(items);
        await ApplyAsync(configuration).ConfigureAwait(false);

        var result = plugIn.GetConfiguration<OnboardingConfiguration>(null)!.StarterKit.Items.ToList();
        Assert.That(result, Has.Count.EqualTo(expected.Count), "nothing added");
        Assert.That(Describe(result[3]), Is.EqualTo("5:0+0 L 1x0 class 0 S"), "the wizard's staff is today's");
        Assert.That(Describe(result[5]), Is.EqualTo("4:0+0 skill L 1x0 class 8"), "the elf's bow is today's");
        Assert.That(Describe(result[4]), Is.EqualTo(expected[4]), "the host's short sword stays");
        Assert.That(Describe(result[0]), Is.EqualTo(expected[0]), "the host's potions stay");
        Assert.That(result.Skip(6).Select(Describe), Is.EqualTo(expected.Skip(6)), "the arrows stay");
    }

    /// <summary>A kit without any of the earlier rows doesn't change at all; and a configuration without the plug-in isn't touched.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AKitOfTheHostStaysAsync()
    {
        var own = new List<StarterKitItem>
        {
            new() { Group = 14, Number = 3, Count = 5, Durability = 3 },
            new() { Group = 5, Number = 0, Level = 3, Luck = true, Skill = false, OptionLevel = 1, ClassNumber = 0 },
        };
        var expected = own.Select(Describe).ToList();
        var (configuration, plugIn) = CreateWith(own);
        await ApplyAsync(configuration).ConfigureAwait(false);
        Assert.That(plugIn.GetConfiguration<OnboardingConfiguration>(null)!.StarterKit.Items.Select(Describe), Is.EqualTo(expected));

        var empty = new HNMO.Persistence.BasicModel.GameConfiguration();
        await ApplyAsync(empty).ConfigureAwait(false);
        Assert.That(empty.PlugInConfigurations, Is.Empty);
    }

    private static ValueTask ApplyAsync(GameConfiguration configuration) =>
        new StarterKitWeaponsDefaultsUpdatePlugIn().ApplyUpdateAsync(new HNMO.Persistence.InMemory.InMemoryPersistenceContextProvider().CreateNewContext(), configuration);

    private static string Describe(StarterKitItem i) =>
        $"{i.Group}:{i.Number}+{i.Level}{(i.Skill ? " skill" : string.Empty)}{(i.Luck ? " L" : string.Empty)}{(i.OptionLevel > 0 ? $" o{i.OptionLevel}" : string.Empty)} {i.Count}x{i.Durability} class {i.ClassNumber}{(i.StatsFirst ? " S" : string.Empty)}";

    private static (GameConfiguration Configuration, PlugInConfiguration PlugIn) CreateWith(List<StarterKitItem> items)
    {
        var configuration = new HNMO.Persistence.BasicModel.GameConfiguration();
        var settings = new OnboardingConfiguration();
        settings.StarterKit.Items = items;
        var plugIn = new HNMO.Persistence.BasicModel.PlugInConfiguration { TypeId = typeof(OnboardingPlugIn).GUID, IsActive = true };
        plugIn.SetConfiguration(settings, null);
        configuration.PlugInConfigurations.Add(plugIn);
        return (configuration, plugIn);
    }
}
