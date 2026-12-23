// <copyright file="FruitConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Consumption;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.Character;

/// <summary>Uses a fruit. It adds points to a stat, or takes them away so that the player can spend them again.</summary>
/// <remarks>
/// Unconfirmed: which level of the fruit belongs to which stat; which result the client gets for which refusal; that nothing happens if
/// the player hasn't chosen what the fruit has to do.
/// </remarks>
[Guid("151E4292-96FE-4FF5-A51B-060B510D3DF8")]
[PlugIn]
public class FruitConsumeHandlerPlugIn : BaseConsumeHandlerPlugIn
{
    private static readonly AttributeDefinition[] StatsOfLevels = [Stats.BaseEnergy, Stats.BaseVitality, Stats.BaseAgility, Stats.BaseStrength, Stats.BaseLeadership];

    /// <inheritdoc />
    public override ItemIdentifier Key => new(13, 15);

    /// <inheritdoc />
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        if (!await base.ConsumeItemAsync(player, item, targetItem, fruitUsage).ConfigureAwait(false)
            || fruitUsage is not (FruitUsage.AddPoints or FruitUsage.RemovePoints)
            || player.Attributes is not { } attributes
            || player.SelectedCharacter is not { CharacterClass: { } characterClass } character)
        {
            return false;
        }

        var isAdding = fruitUsage == FruitUsage.AddPoints;
        var stat = StatsOfLevels[Math.Min(item.Level, StatsOfLevels.Length - 1)];
        void Show(FruitConsumptionResult result, int points = 0)
            => player.Show<IFruitConsumptionResponsePlugIn>(x => x.ShowResponseAsync(result, (ushort)points, stat));

        var level = (int)attributes[Stats.Level];
        var wornItems = player.Inventory!.EquippedItems.Count();
        if (!StatFruit.IsUsable(level, item.Level, wornItems) || characterClass.GetStatAttribute(stat) is not { } definition)
        {
            Show(wornItems > 0 ? FruitConsumptionResult.PreventedByEquippedItems : isAdding ? FruitConsumptionResult.PlusPrevented : FruitConsumptionResult.MinusPrevented);
            return false;
        }

        var maximum = FruitPoints.GetMaximum(GetFamily(characterClass), level);
        var (outcome, points) = isAdding
            ? StatFruit.Add(character.UsedFruitPoints, maximum, player.Random)
            : StatFruit.Remove(character.UsedNegFruitPoints, maximum, (int)attributes[stat], (int)definition.BaseValue, player.Random);
        if (outcome == ConsumeOutcome.Rejected)
        {
            Show(isAdding ? FruitConsumptionResult.PlusPreventedByMaximum
                : character.UsedNegFruitPoints >= maximum ? FruitConsumptionResult.MinusPreventedByMaximum
                : FruitConsumptionResult.MinusPreventedByDefault);
            return false;
        }

        if (outcome == ConsumeOutcome.Failed)
        {
            Show(isAdding ? FruitConsumptionResult.PlusFailed : FruitConsumptionResult.MinusFailed);
            return true;
        }

        if (isAdding)
        {
            character.UsedFruitPoints += points;
            attributes[stat] += points;
        }
        else
        {
            attributes[stat] -= points;
            character.UsedNegFruitPoints += points;
            character.LevelUpPoints += points;
        }

        Show(isAdding ? FruitConsumptionResult.PlusSuccess : FruitConsumptionResult.MinusSuccess, points);
        return true;
    }

    private static CharacterFamily GetFamily(CharacterClass characterClass) => characterClass.FruitCalculation switch
    {
        FruitCalculationStrategy.MagicGladiator => CharacterFamily.MagicGladiator,
        FruitCalculationStrategy.DarkLord => CharacterFamily.DarkLord,
        _ => CharacterFamily.DarkWizard,
    };
}
