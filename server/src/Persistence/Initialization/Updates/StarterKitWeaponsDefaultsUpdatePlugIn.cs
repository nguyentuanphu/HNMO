// <copyright file="StarterKitWeaponsDefaultsUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.Onboarding;
using HNMO.PlugIns;

/// <summary>
/// This update gives a saved starter kit the owner's weapon defaults of 12 Dec 2026: a weapon with Luck which a new
/// character of the class can equip right away (the Dark Wizard's Skull Staff +0 as an approved exception), for every
/// class. Only the weapon rows which still are exactly the earlier defaults (Skull Staff +3, Short Sword +3 with a skill
/// it can't have, Short Bow +3, which a new character can't equip) are replaced; a row the host changed stays as it is.
/// The weapons of the four other classes are added only when the whole kit was still the earlier default kit.
/// </summary>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("112F0391-BF33-40F1-B2EC-D6037400EFC1")]
public class StarterKitWeaponsDefaultsUpdatePlugIn : UpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "Starter kit: weapons a new character can use";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Replaces the starter kit's earlier +3 default weapons, which a new character can't equip, with +0 weapons with Luck for every class, unless the host changed them.";

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 12, 0, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    /// <remarks>Version 2: the first one couldn't read the settings as the server saves them, and changed nothing.</remarks>
    public override int Version => 2;

    /// <inheritdoc />
    public override DateTime UpdatedAt => new(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Gets the default items of the kit before the owner's decision of 12 Dec 2026, as a saved configuration has them.
    /// </summary>
    /// <returns>The items.</returns>
    internal static List<StarterKitItem> EarlierDefaultItems() =>
    [
        new() { Group = 14, Number = 1, Count = 3, Durability = 3 },
        new() { Group = 14, Number = 4, Count = 2, Durability = 3 },
        new() { Group = 14, Number = 10, Count = 1 },
        new() { Group = 5, Number = 0, Level = 3, Skill = false, Luck = true, ClassNumber = 0 },
        new() { Group = 0, Number = 1, Level = 3, Skill = true, Luck = true, ClassNumber = 4 },
        new() { Group = 4, Number = 0, Level = 3, Skill = true, Luck = true, ClassNumber = 8 },
        new() { Group = 4, Number = 15, Count = 1, Durability = 255, ClassNumber = 8 },
    ];

    /// <summary>
    /// Replaces the earlier default weapon rows of a kit with today's, as described for the update.
    /// </summary>
    /// <param name="items">The items of the saved kit; changed in place.</param>
    /// <returns><c>true</c>, if something changed.</returns>
    internal static bool Apply(IList<StarterKitItem> items)
    {
        var earlier = EarlierDefaultItems();
        var wholeKitWasDefault = items.Count == earlier.Count && items.Zip(earlier).All(pair => SameRow(pair.First, pair.Second));
        if (wholeKitWasDefault)
        {
            items.Clear();
            foreach (var row in StarterKitConfiguration.CreateDefaultItems())
            {
                items.Add(row);
            }

            return true;
        }

        var defaults = StarterKitConfiguration.CreateDefaultItems();
        var changed = false;
        foreach (var earlierWeapon in earlier.Where(row => row.Group <= 5 && row.Level == 3))
        {
            var index = IndexOf(items, earlierWeapon);
            var replacement = defaults.FirstOrDefault(row => row.ClassNumber == earlierWeapon.ClassNumber && row.Group <= 5 && !(row.Group == 4 && row.Number == 15));
            if (index < 0 || replacement is null)
            {
                continue;
            }

            items[index] = replacement;
            changed = true;
        }

        return changed;
    }

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        if (gameConfiguration.PlugInConfigurations.FirstOrDefault(c => c.TypeId == typeof(OnboardingPlugIn).GUID) is not { } plugInConfiguration)
        {
            // No saved settings: the plug-in's defaults apply.
            return ValueTask.CompletedTask;
        }

        OnboardingConfiguration? configuration;
        try
        {
            configuration = SavedPlugInSettings.Read<OnboardingConfiguration>(plugInConfiguration);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            return ValueTask.CompletedTask;
        }

        if (configuration?.StarterKit?.Items is not { } items)
        {
            return ValueTask.CompletedTask;
        }

        var list = items as IList<StarterKitItem> ?? items.ToList();
        if (Apply(list))
        {
            configuration.StarterKit.Items = list;
            plugInConfiguration.SetConfiguration(configuration, null);
        }

        return ValueTask.CompletedTask;
    }

    private static int IndexOf(IList<StarterKitItem> items, StarterKitItem row)
    {
        for (var i = 0; i < items.Count; i++)
        {
            if (SameRow(items[i], row))
            {
                return i;
            }
        }

        return -1;
    }

    private static bool SameRow(StarterKitItem a, StarterKitItem b) =>
        a.Group == b.Group && a.Number == b.Number && a.Level == b.Level && a.Count == b.Count && a.Durability == b.Durability
        && a.Skill == b.Skill && a.Luck == b.Luck && a.OptionLevel == b.OptionLevel && a.ExcellentOptions == b.ExcellentOptions
        && a.ClassNumber == b.ClassNumber && a.StatsFirst == b.StatsFirst;
}
