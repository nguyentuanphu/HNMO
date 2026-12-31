// <copyright file="MarketListingStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemMarket;

/// <summary>Lifecycle status of an item market listing.</summary>
public enum MarketListingStatus : byte
{
    /// <summary>Listing is visible and available for purchase.</summary>
    Active = 0,

    /// <summary>Listing is reserved by an in-flight purchase and hidden from other buyers.</summary>
    PendingPurchase = 1,

    /// <summary>Listing is awaiting durable confirmation of the seller's bag removal and fee save.</summary>
    PendingSave = 2,
}
