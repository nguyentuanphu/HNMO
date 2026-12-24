// <copyright file="ResolvedItemStatProfile.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bridge;

/// <summary>
/// Lays the profile of a kind of item over the default profile.
/// </summary>
/// <param name="configuration">The configuration with the profiles.</param>
/// <remarks>
/// This is a small stand-in for the original file, which replaces it.
/// Unconfirmed: that each part of the terms is overlaid by itself, and that <see cref="ItemStatTerms.Table"/> and
/// <see cref="ItemStatTerms.PerLevelAfterHalving"/> aren't used here.
/// Also unconfirmed: that a stored default profile stands in place of all built-in formulas and terms, even if it has
/// none, while a number which it leaves out is still the built-in one.
/// </remarks>
public sealed class ResolvedItemStatProfile(GameConfiguration configuration) : IItemStatSettings
{
    private static readonly ItemStatTermPart BuiltInExcellent = new(25, 5, 0);

    private static readonly BaseBonusTerms BuiltInRise = new(BuiltInExcellent, new ItemStatTermPart(0, 2, 60));

    private static readonly BonusProfile BuiltIn = new()
    {
        ArmorDefense = new(new ItemStatTermPart(12, 4, 5), new ItemStatTermPart(3, 2, 30)),
        ShieldDefenseRate = new(BuiltInExcellent, null),
        ShieldDefense = new(null, new ItemStatTermPart(20, 2, 0), true),
        WeaponDamage = new(BuiltInExcellent, new ItemStatTermPart(0, 5, 40)),
        StaffRise = BuiltInRise,
        ScepterRise = BuiltInRise,
        BookRise = BuiltInRise,
    };

    /// <summary>Determines whether the configuration has the profile which counts for items without an own one.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns><c>true</c> if so.</returns>
    public static bool HasDefaultProfile(GameConfiguration configuration) => configuration.ItemStatProfiles.Any(x => x.Name == ItemStatProfile.DefaultName);

    /// <summary>Gets the items which can be worn, but have no own profile.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The items.</returns>
    public static IReadOnlyList<ItemDefinition> GetWearableItemsWithoutProfile(GameConfiguration configuration)
        => [.. configuration.Items.Where(x => x.ItemSlot is not null && x.StatProfile is null)];

    /// <inheritdoc />
    public ItemStatSettings Get(ItemDefinition definition)
    {
        var defaultProfile = configuration.ItemStatProfiles.FirstOrDefault(x => x.Name == ItemStatProfile.DefaultName);
        ItemStatProfile[] profiles = [.. new[] { definition.StatProfile, defaultProfile }.OfType<ItemStatProfile>()];
        var requirements = ItemRequirementProfile.Default with
        {
            LevelPerItemLevel = Find(x => x.LevelPerItemLevel) ?? ItemRequirementProfile.Default.LevelPerItemLevel,
            ExcellentRaisesLevel = definition.ExcellentRaisesLevel,
            ExcellentLevelAdd = Find(x => x.ExcellentLevelAdd) ?? ItemRequirementProfile.Default.ExcellentLevelAdd,
            StrengthPerOptionLevel = Find(x => x.StrengthPerOptionLevel) ?? ItemRequirementProfile.Default.StrengthPerOptionLevel,
            AncientDropLevelBonus = configuration.AncientDropLevelBonus,
            ExcellentDropLevelBonus = configuration.ExcellentDropLevelBonus,
            Strength = FindFormula(ItemRequirementKind.Strength, ItemRequirementProfile.Default.Strength),
            Agility = FindFormula(ItemRequirementKind.Agility, ItemRequirementProfile.Default.Agility),
            Vitality = FindFormula(ItemRequirementKind.Vitality, ItemRequirementProfile.Default.Vitality),
            Energy = FindFormula(ItemRequirementKind.Energy, ItemRequirementProfile.Default.Energy),
            Leadership = FindFormula(ItemRequirementKind.Leadership, ItemRequirementProfile.Default.Leadership),
        };
        var builtInTerms = defaultProfile is null ? BuiltIn : new BonusProfile();
        var bonuses = new BonusProfile
        {
            ArmorDefense = FindTerms(profiles, Stats.DefenseBase, builtInTerms.ArmorDefense),
            ShieldDefenseRate = FindTerms(profiles, Stats.DefenseRatePvm, builtInTerms.ShieldDefenseRate),
            ShieldDefense = FindTerms(profiles, Stats.DefenseShield, builtInTerms.ShieldDefense),
            WeaponDamage = FindTerms(profiles, Stats.MinimumPhysBaseDmgByWeapon, builtInTerms.WeaponDamage),
            StaffRise = FindTerms(profiles, Stats.StaffRise, builtInTerms.StaffRise),
            ScepterRise = FindTerms(profiles, Stats.ScepterRise, builtInTerms.ScepterRise),
            BookRise = FindTerms(profiles, Stats.BookRise, builtInTerms.BookRise),
            AncientDropLevelBonus = configuration.AncientDropLevelBonus,
        };
        return new(requirements, bonuses);

        int? Find(Func<ItemStatProfile, int?> select) => profiles.Select(select).FirstOrDefault(x => x is not null);

        RequirementFormula? FindFormula(ItemRequirementKind kind, RequirementFormula? builtIn)
        {
            var formula = profiles.SelectMany(x => x.RequirementFormulas).FirstOrDefault(x => ItemKinds.GetRequirementKind(x.Attribute) == kind);
            return formula switch
            {
                null => defaultProfile is null ? builtIn : null,
                { KeepBase: true } => null,
                _ => new(formula.Add, formula.LevelWeight, formula.Percent) { UsesLevelRequirement = formula.LevelRequirementBasis },
            };
        }
    }

    private static BaseBonusTerms FindTerms(ItemStatProfile[] profiles, AttributeDefinition attribute, BaseBonusTerms builtIn)
    {
        var terms = profiles.SelectMany(x => x.StatTerms).Where(x => x.Attribute == attribute).ToList();
        var excellent = terms.Find(x => x.ExcellentState != ItemStatTermState.NotWritten);
        var ancient = terms.Find(x => x.AncientState != ItemStatTermState.NotWritten);
        return new(
            excellent is null ? builtIn.Excellent : ToPart(excellent.ExcellentState, excellent.ExcellentTimes, excellent.ExcellentAdd, excellent.ExcellentDropLevelDivisor),
            ancient is null ? builtIn.Ancient : ToPart(ancient.AncientState, ancient.AncientTimes, ancient.AncientAdd, ancient.AncientDropLevelDivisor),
            ancient?.AncientAfterLevelBonus ?? builtIn.AncientCountsLevelBonus);

        static ItemStatTermPart? ToPart(ItemStatTermState state, int times, int add, int divisor) => state == ItemStatTermState.Values ? new(times, add, divisor) : null;
    }
}
