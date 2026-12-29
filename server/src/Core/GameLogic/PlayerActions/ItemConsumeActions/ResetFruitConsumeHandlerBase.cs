// <copyright file="ResetFruitConsumeHandlerBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using HNMO.AttributeSystem;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Consumption;
using HNMO.GameLogic.Views.Character;

/// <summary>Shared base handler for Reset Fruits (13:54..13:58) refunding stat points back to free level-up points.</summary>
public abstract class ResetFruitConsumeHandlerBase : BaseConsumeHandlerPlugIn
{
    /// <summary>Gets the maximum points refunded per single Reset Fruit.</summary>
    public const int PointsPerFruit = 10;

    /// <summary>Gets the base stat attribute refunded by this Reset Fruit.</summary>
    protected abstract AttributeDefinition TargetStat { get; }

    /// <inheritdoc />
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        if (!await base.ConsumeItemAsync(player, item, targetItem, fruitUsage).ConfigureAwait(false)
            || player.Attributes is not { } attributes
            || player.SelectedCharacter is not { CharacterClass: { } characterClass } character)
        {
            return false;
        }

        var stat = this.TargetStat;
        void Show(FruitConsumptionResult result, int points = 0)
            => player.Show<IFruitConsumptionResponsePlugIn>(x => x.ShowResponseAsync(result, (ushort)points, stat));

        if (player.Inventory!.EquippedItems.Any() || characterClass.GetStatAttribute(stat) is not { IncreasableByPlayer: true } definition)
        {
            Show(player.Inventory.EquippedItems.Any() ? FruitConsumptionResult.PreventedByEquippedItems : FruitConsumptionResult.MinusPrevented);
            return false;
        }

        var removable = Math.Max(0, (int)attributes[stat] - (int)definition.BaseValue);
        var refund = Math.Min(PointsPerFruit, removable);
        if (refund <= 0)
        {
            Show(FruitConsumptionResult.MinusPreventedByDefault);
            return false;
        }

        attributes[stat] -= refund;
        character.LevelUpPoints = (int)Math.Min((long)character.LevelUpPoints + refund, int.MaxValue);
        Show(FruitConsumptionResult.MinusSuccess, refund);
        return true;
    }
}
