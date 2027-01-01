// <copyright file="PendingPlayerStoreSale.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerShopCurrencies;

using HNMO.Persistence;

/// <summary>
/// Lifecycle state of a <see cref="PendingPlayerStoreSale"/> reservation.
/// </summary>
public enum PendingPlayerStoreSaleState
{
    /// <summary>
    /// Payment is in flight or has an uncertain outcome; the seller's store slot and item are locked.
    /// </summary>
    Pending,

    /// <summary>
    /// Buyer coin debit was confirmed in the database and the item has been moved to <see cref="PendingPlayerStoreSale.HeldStorageId"/>
    /// awaiting delivery to the buyer's inventory. The seller's store slot is already freed.
    /// </summary>
    AwaitingDelivery,
}

/// <summary>
/// Durable write-ahead record for a coin-priced personal store purchase persisted in <c>hnmo.player_feature_state</c>
/// before saving the buyer's debit so restarts and reconciliation can settle uncertain commits cleanly.
/// </summary>
public sealed class PendingPlayerStoreSale
{
    /// <summary>Gets or sets the unique purchase operation identifier.</summary>
    public Guid OperationId { get; set; }

    /// <summary>Gets or sets the buyer's deterministic <see cref="CashShopCoinGrant"/> balance receipt reference.</summary>
    public string ReceiptReference { get; set; } = string.Empty;

    /// <summary>Gets or sets the seller's deterministic pending <see cref="CashShopCoinGrant"/> reference.</summary>
    public string SellerGrantReference { get; set; } = string.Empty;

    /// <summary>Gets or sets the buyer account identifier.</summary>
    public Guid BuyerAccountId { get; set; }

    /// <summary>Gets or sets the buyer character identifier.</summary>
    public Guid BuyerCharacterId { get; set; }

    /// <summary>Gets or sets the buyer account login name.</summary>
    public string BuyerLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the buyer character name.</summary>
    public string BuyerCharacterName { get; set; } = string.Empty;

    /// <summary>Gets or sets the seller account identifier.</summary>
    public Guid SellerAccountId { get; set; }

    /// <summary>Gets or sets the seller character identifier.</summary>
    public Guid SellerCharacterId { get; set; }

    /// <summary>Gets or sets the seller account login name.</summary>
    public string SellerLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the seller character name.</summary>
    public string SellerCharacterName { get; set; } = string.Empty;

    /// <summary>Gets or sets the purchased item's database identifier.</summary>
    public Guid ItemId { get; set; }

    /// <summary>Gets or sets the purchased item's trace serial, if any.</summary>
    public Guid? ItemSerial { get; set; }

    /// <summary>Gets or sets the seller's personal store slot holding the item.</summary>
    public byte ItemSlot { get; set; }

    /// <summary>Gets or sets the coin currency used for payment.</summary>
    public CashShopCoinType CoinType { get; set; }

    /// <summary>Gets or sets the purchase price in <see cref="CoinType"/>.</summary>
    public int Price { get; set; }

    /// <summary>Gets or sets the net coin proceeds credited to the seller (price less any off-trade sale fee), or <see langword="null"/> for legacy records.</summary>
    public int? SellerProceeds { get; set; }

    /// <summary>Gets or sets the UTC timestamp when the pending sale was created.</summary>
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>Gets or sets the current lifecycle state.</summary>
    public PendingPlayerStoreSaleState State { get; set; } = PendingPlayerStoreSaleState.Pending;

    /// <summary>Gets or sets the temporary holding <see cref="ItemStorage"/> identifier when <see cref="State"/> is <see cref="PendingPlayerStoreSaleState.AwaitingDelivery"/>.</summary>
    public Guid HeldStorageId { get; set; }
}
