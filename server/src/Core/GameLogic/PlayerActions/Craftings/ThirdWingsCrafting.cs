// <copyright file="ThirdWingsCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Crafting;
using HNMO.GameLogic.PlayerActions.Items;

/// <summary>Makes the Feather of Condor or third wings.</summary>
/// <param name="settings">The settings.</param>
public class ThirdWingsCrafting(SimpleCraftingSettings settings) : SimpleItemCraftingHandler(settings)
{
    private static readonly Dictionary<ThirdWingOption, AttributeDefinition> SpecialTargets = new()
    {
        [ThirdWingOption.IgnoreDefense] = Stats.DefenseIgnoreChance,
        [ThirdWingOption.ReflectDamage] = Stats.FullyReflectDamageAfterHitChance,
        [ThirdWingOption.RestoreHealth] = Stats.FullyRecoverHealthAfterHitChance,
        [ThirdWingOption.RestoreMana] = Stats.FullyRecoverManaAfterHitChance,
    };

    /// <inheritdoc />
    /// <remarks>
    /// Unconfirmed: the types are the first and the second option which don't recover health, as they are listed. If there is only one of
    /// them, both types mean it.
    /// </remarks>
    protected override void AddRandomItemOption(Player player, Item item, byte successRate)
    {
        if (GetPossibleOptions(item, ItemOptionTypes.Option) is not { Count: > 0 } options || WingRolls.RollThirdWingOption(player.Random) is not { } roll)
        {
            return;
        }

        var additional = options.FindAll(x => !HasTarget(x, Stats.HealthRecoveryMultiplier));
        var selected = roll.IsAdditional
            ? additional.ElementAtOrDefault(roll.IsFirstType ? 0 : 1) ?? additional.FirstOrDefault()
            : options.Find(x => HasTarget(x, Stats.HealthRecoveryMultiplier));
        if (selected is not null)
        {
            AddOption(player, item, selected, roll.Level);
        }
    }

    /// <inheritdoc />
    /// <remarks>Third wings always grant their skill when the item definition supports a skill.</remarks>
    protected override void AddRandomSkill(Player player, Item item, byte successRate)
        => item.HasSkill = item.Definition?.Skill is not null;

    /// <inheritdoc />
    /// <remarks>
    /// Honors an explicit per-result <see cref="ItemCraftingResultItem.ExcellentOptionChance"/> or <see cref="SimpleCraftingSettings.ResultItemExcellentOptionChance"/>
    /// when configured; otherwise rolls the default third-wing special option table.
    /// Unconfirmed: if the special option has levels, it's the highest one, because the vector calls it the maximum.
    /// </remarks>
    protected override void AddRandomExcellentOptions(Player player, Item item)
    {
        var explicitChance = this.ResolveExcellentOptionChance(item);
        if (explicitChance is { } chance && (chance <= 0 || !player.Random.NextRandomBool(Math.Clamp(chance, 0, 100))))
        {
            return;
        }

        if (GetPossibleOptions(item, ItemOptionTypes.Wing) is { Count: > 0 } options
            && SpecialTargets.TryGetValue(WingRolls.RollThirdWingSpecialOption(player.Random), out var target)
            && options.Find(x => HasTarget(x, target)) is { } option)
        {
            AddOption(player, item, option, option.LevelDependentOptions.Select(x => x.Level).DefaultIfEmpty().Max());
        }
    }

    private static bool HasTarget(IncreasableItemOption option, AttributeDefinition target)
        => option.LevelDependentOptions.Select(x => x.PowerUpDefinition).Prepend(option.PowerUpDefinition).Any(x => x?.TargetAttribute == target);

    private int? ResolveExcellentOptionChance(Item item)
    {
        var resultEntry = this.Settings.ResultItems.FirstOrDefault(x => x.ItemDefinition == item.Definition);
        if (resultEntry?.ExcellentOptionChance is { } perResult)
        {
            return perResult;
        }

        return this.Settings.ResultItemExcellentOptionChance > 0
            ? this.Settings.ResultItemExcellentOptionChance
            : null;
    }
}
