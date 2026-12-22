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
/// </remarks>
public sealed class ResolvedItemStatProfile(GameConfiguration configuration) : IItemStatSettings
{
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
        var bonuses = new BonusProfile
        {
            ArmorDefense = FindTerms(profiles, Stats.DefenseBase),
            ShieldDefenseRate = FindTerms(profiles, Stats.DefenseRatePvm),
            ShieldDefense = FindTerms(profiles, Stats.DefenseShield),
            WeaponDamage = FindTerms(profiles, Stats.MinimumPhysBaseDmgByWeapon),
            StaffRise = FindTerms(profiles, Stats.StaffRise),
            ScepterRise = FindTerms(profiles, Stats.ScepterRise),
            BookRise = FindTerms(profiles, Stats.BookRise),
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

    private static BaseBonusTerms FindTerms(ItemStatProfile[] profiles, AttributeDefinition attribute)
    {
        var terms = profiles.SelectMany(x => x.StatTerms).Where(x => x.Attribute == attribute).ToList();
        var excellent = terms.Find(x => x.ExcellentState != ItemStatTermState.NotWritten);
        var ancient = terms.Find(x => x.AncientState != ItemStatTermState.NotWritten);
        return new(
            excellent?.ExcellentState == ItemStatTermState.Values ? new ItemStatTermPart(excellent.ExcellentTimes, excellent.ExcellentAdd, excellent.ExcellentDropLevelDivisor) : null,
            ancient?.AncientState == ItemStatTermState.Values ? new ItemStatTermPart(ancient.AncientTimes, ancient.AncientAdd, ancient.AncientDropLevelDivisor) : null,
            ancient?.AncientAfterLevelBonus is true);
    }
}
