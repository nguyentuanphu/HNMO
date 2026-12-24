// <copyright file="CashShopPurchaseDetails.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using HNMO.DataModel.Configuration;

/// <summary>What somebody wants to buy.</summary>
/// <param name="Package">The package.</param>
/// <param name="OptionId">The sequence of the price.</param>
/// <param name="CoinType">The type of the coins.</param>
/// <param name="Price">The price.</param>
/// <param name="Products">The products which are put into the storage.</param>
/// <remarks>Unconfirmed: the members. The specification only has those of the receipt.</remarks>
public sealed record CashShopPurchaseDetails(CashShopPackage Package, int OptionId, CashShopCoinType CoinType, int Price, IReadOnlyList<CashShopProduct> Products);
