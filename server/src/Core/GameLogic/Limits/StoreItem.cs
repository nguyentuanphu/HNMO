// <copyright file="StoreItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

/// <summary>What matters of an item in a personal store when the store is opened.</summary>
/// <param name="HasPrice">Whether the player set a price.</param>
/// <param name="HasHarmonyOption">Whether it has a harmony option.</param>
/// <param name="HasAllowedCurrency">Whether the price is in a currency which the server allows.</param>
public readonly record struct StoreItem(bool HasPrice, bool HasHarmonyOption, bool HasAllowedCurrency);
