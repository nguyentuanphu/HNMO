// <copyright file="FruitConsumptionResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Character;

/// <summary>
/// The results of eating a fruit which changes stat points.
/// </summary>
public enum FruitConsumptionResult
{
    /// <summary>Points were added.</summary>
    PlusSuccess,

    /// <summary>Adding points failed by chance.</summary>
    PlusFailed,

    /// <summary>Adding points wasn't possible.</summary>
    PlusPrevented,

    /// <summary>Points were removed.</summary>
    MinusSuccess,

    /// <summary>Removing points failed by chance.</summary>
    MinusFailed,

    /// <summary>Removing points wasn't possible.</summary>
    MinusPrevented,

    /// <summary>Points were removed by a fruit of the cash shop.</summary>
    MinusSuccessCashShopFruit,

    /// <summary>It wasn't possible, because items are worn.</summary>
    PreventedByEquippedItems,

    /// <summary>Adding points wasn't possible, because the maximum is reached.</summary>
    PlusPreventedByMaximum,

    /// <summary>Removing points wasn't possible, because the maximum is reached.</summary>
    MinusPreventedByMaximum,

    /// <summary>Removing points wasn't possible, because the stat has its starting value.</summary>
    MinusPreventedByDefault,
}
