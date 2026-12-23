// <copyright file="ShownOffer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerShopCurrencies;

using HNMO.DataModel.Entities;

/// <summary>An offer as a player has seen it.</summary>
/// <param name="Item">The item, if there was one.</param>
/// <param name="Price">Its price, if it had one.</param>
internal readonly record struct ShownOffer(Item? Item, ShopPrice? Price);
