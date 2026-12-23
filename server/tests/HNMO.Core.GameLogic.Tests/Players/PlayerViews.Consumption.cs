// <copyright file="PlayerViews.Consumption.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using HNMO.AttributeSystem;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.Inventory;

/// <content>The views of used items.</content>
internal sealed partial class PlayerViews : IItemUpgradedPlugIn, IRequestedItemConsumptionFailedPlugIn, IConsumeSpecialItemPlugIn, IFruitConsumptionResponsePlugIn
{
    /// <inheritdoc />
    public ValueTask ItemUpgradedAsync(Item item) => this.Write($"upgraded {item.ItemSlot} +{item.Level}");

    /// <inheritdoc />
    public ValueTask RequestedItemConsumptionFailedAsync() => this.Write("not used");

    /// <inheritdoc />
    public ValueTask ConsumeSpecialItemAsync(Item item, ushort effectTimeInSeconds) => this.Write($"special {item.ItemSlot} {effectTimeInSeconds}s");

    /// <inheritdoc />
    public ValueTask ShowResponseAsync(FruitConsumptionResult result, ushort statPoints, AttributeDefinition statAttribute)
        => this.Write($"{result} {statPoints} {statAttribute.Designation}");
}
