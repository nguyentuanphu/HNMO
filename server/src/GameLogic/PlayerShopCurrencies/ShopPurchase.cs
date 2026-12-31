// <copyright file="ShopPurchase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerShopCurrencies;

using HNMO.Persistence;

/// <summary>
/// The purchase of an item from a player shop, for which the price is paid.
/// </summary>
/// <param name="Buyer">The buyer.</param>
/// <param name="Seller">The seller, which owns the shop.</param>
/// <param name="Price">The price.</param>
/// <param name="TradeContext">
/// The persistence context in which the sold item is moved from the seller to the buyer.
/// Items which are paid with are moved in it, too, so that everything is saved together.
/// </param>
public sealed record ShopPurchase(Player Buyer, Player Seller, ShopPrice Price, IContext TradeContext)
{
    /// <summary>
    /// Gets the deterministic identifier of this purchase operation, used for idempotent ledger references.
    /// </summary>
    public Guid OperationId { get; init; } = Guid.NewGuid();

    /// <summary>
    /// Gets the item being purchased from the seller's personal store, when known (used to lock and reconcile pending coin sales).
    /// </summary>
    public Item? Item { get; init; }

    /// <summary>
    /// Gets the seller's personal store slot holding <see cref="Item"/>, when known.
    /// </summary>
    public byte? ItemSlot { get; init; }

    /// <summary>
    /// Gets or sets the net proceeds credited to the seller (gross price less any off-trade sale fee).
    /// Recorded at payment time so rollback and persistence handovers do not re-read a changed fee configuration.
    /// </summary>
    public int SellerProceeds { get; set; } = Price.Amount;

    /// <summary>
    /// Gets the items which the buyer paid with, together with their previous slots in the inventory of the buyer.
    /// They are already moved into the inventory of the seller and tracked by the <see cref="TradeContext"/>.
    /// </summary>
    public IList<(Item Item, byte BuyerSlot)> PaymentItems { get; } = new List<(Item Item, byte BuyerSlot)>();
}
