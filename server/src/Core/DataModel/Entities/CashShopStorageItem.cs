// <copyright file="CashShopStorageItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

/// <summary>
/// An item in the storage of the cash shop.
/// </summary>
[AggregateRoot]
public class CashShopStorageItem
{
    /// <summary>Gets or sets the id.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the id of the account.</summary>
    public Guid AccountId { get; set; }

    /// <summary>Gets or sets the sequence of the product.</summary>
    public int ProductSequence { get; set; }

    /// <summary>Gets or sets the sequence of the price.</summary>
    public int PriceSequence { get; set; }

    /// <summary>Gets or sets a value indicating whether the item is a gift.</summary>
    public bool IsGift { get; set; }

    /// <summary>Gets or sets the name of the sender of the gift, if there is one.</summary>
    public string? GiftSenderName { get; set; }

    /// <summary>Gets or sets the message of the gift, if there is one.</summary>
    public string? GiftMessage { get; set; }

    /// <summary>Gets or sets the time at which the item was added.</summary>
    public DateTime AddedAt { get; set; }

    /// <summary>Gets or sets the snapshotted item group captured at purchase time, if recorded.</summary>
    public byte? ItemGroup { get; set; }

    /// <summary>Gets or sets the snapshotted item number captured at purchase time, if recorded.</summary>
    public short? ItemNumber { get; set; }

    /// <summary>Gets or sets the snapshotted item level captured at purchase time, if recorded.</summary>
    public byte? ItemLevel { get; set; }

    /// <summary>Gets or sets the snapshotted quantity captured at purchase time, if recorded.</summary>
    public int? Quantity { get; set; }

    /// <summary>Gets or sets the snapshotted duration captured at purchase time, if recorded.</summary>
    public TimeSpan? Duration { get; set; }
}
