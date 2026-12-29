// <copyright file="HarmonyJewelConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.Consumption;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Uses a Jewel of Harmony. It adds a harmony option which fits to the level and the requirements of the item.</summary>
[Guid("DAC3E5C2-FF0F-4773-AFBF-EBDC0C35336D")]
[PlugIn]
[Display(Name = nameof(PlugInResources.HarmonyJewelConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.HarmonyJewelConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class HarmonyJewelConsumeHandlerPlugIn : ItemUpgradeConsumeHandlerPlugIn
{
    /// <summary>Initializes a new instance of the <see cref="HarmonyJewelConsumeHandlerPlugIn"/> class.</summary>
    public HarmonyJewelConsumeHandlerPlugIn()
        : base(new(ItemOptionTypes.HarmonyOption, true, false, 0.6, ItemFailResult.None))
    {
    }

    /// <inheritdoc />
    public override ItemIdentifier Key => new(42, 14);

    /// <inheritdoc />
    protected override async ValueTask<bool> ModifyAsync(Player player, Item targetItem)
    {
        if (LuckyArmorRules.IsLuckyArmor(targetItem))
        {
            return false;
        }

        return await base.ModifyAsync(player, targetItem).ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override (ConsumeOutcome Outcome, IncreasableItemOption? Option) SelectOption(Player player, Item targetItem, IReadOnlyList<IncreasableItemOption> options, double chance)
    {
        var facts = new ItemFacts(targetItem, player.GameContext.ItemStatSettings);
        int GetRequired(ItemRequirementKind kind) => facts.Requirements.Where(x => x.Kind == kind).Select(x => x.Value).DefaultIfEmpty().Max();
        var candidates = options.Select(x => new HarmonyCandidate<IncreasableItemOption>(x, x.Weight, GetBaseLevel(x), GetReduced(x)));
        var (outcome, added) = HarmonyJewel.Apply(
            !facts.IsAncient,
            targetItem.Level,
            GetRequired(ItemRequirementKind.Strength),
            GetRequired(ItemRequirementKind.Agility),
            candidates,
            player.Random,
            chance);
        return (outcome, added?.Option);
    }

    private static int GetBaseLevel(IncreasableItemOption option) => option.LevelDependentOptions.Select(x => x.RequiredItemLevel).DefaultIfEmpty().Min();

    private static ReducedRequirement GetReduced(IncreasableItemOption option)
    {
        var kinds = option.LevelDependentOptions.Select(x => x.PowerUpDefinition).Append(option.PowerUpDefinition).Select(x => ItemKinds.GetReducedRequirement(x?.TargetAttribute)).ToList();
        return kinds.Contains(ItemRequirementKind.Strength) ? ReducedRequirement.Strength
            : kinds.Contains(ItemRequirementKind.Agility) ? ReducedRequirement.Agility
            : ReducedRequirement.None;
    }
}
