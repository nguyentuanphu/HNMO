// <copyright file="CashShopSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

/// <summary>The settings of the cash shop.</summary>
public class CashShopSettings
{
    /// <summary>Gets or sets a value indicating whether something can be bought.</summary>
    public bool ItemSalesEnabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether gifts can be sent.</summary>
    public bool GiftEnabled { get; set; } = true;

    /// <summary>Gets or sets the number of items on a page of the storage.</summary>
    /// <remarks>Missing: any other number. The view always shows 9, as its own specification says.</remarks>
    public int StoragePageSize { get; set; } = 9;
}
