// <copyright file="ItemAuctionPublicResponse.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemAuction;

/// <summary>Versioned, non-cached public auction listing response.</summary>
/// <param name="V">Schema version (currently <c>1</c>).</param>
/// <param name="Enabled">Whether public auction listings are currently active and readable.</param>
/// <param name="Shown">Whether the public auction page is shown (false when community pages are off).</param>
/// <param name="ServerTimeUnixMs">Current server UTC timestamp in Unix milliseconds.</param>
/// <param name="ShowSellerName">Whether seller character names are included on listing entries.</param>
/// <param name="Auctions">Up to 100 active, unexpired auctions ordered soonest-ending first.</param>
public sealed record ItemAuctionPublicResponse(
    int V,
    bool Enabled,
    bool Shown,
    long ServerTimeUnixMs,
    bool ShowSellerName,
    IReadOnlyList<ItemAuctionPublicEntry> Auctions);
