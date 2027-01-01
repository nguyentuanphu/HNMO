// <copyright file="ItemAuctionPublicEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemAuction;

/// <summary>
/// Redacted public auction listing entry containing strictly item descriptors, names, icon link, pricing, timing,
/// and optional seller character name (never account logins, account IDs, item serials, storage IDs, or bidder identity).
/// </summary>
/// <param name="Group">Item group number.</param>
/// <param name="Number">Item number within the group.</param>
/// <param name="Level">Item upgrade level.</param>
/// <param name="HasSkill">Whether the item has a skill option.</param>
/// <param name="HasLuck">Whether the item has a luck option.</param>
/// <param name="OptionLevel">Extra option level.</param>
/// <param name="ExcellentMask">Bitmask of excellent options (bit <c>0</c> = option number <c>1</c>).</param>
/// <param name="NameEn">English item name.</param>
/// <param name="NameVi">Vietnamese item name.</param>
/// <param name="IconUrl">Relative item icon URL served by the item icon endpoint.</param>
/// <param name="Currency">Canonical currency label.</param>
/// <param name="StartingPrice">Starting auction price.</param>
/// <param name="CurrentBid">Current leading bid amount (<c>0</c> if no bids yet).</param>
/// <param name="BidCount">Number of accepted bids.</param>
/// <param name="EndsAtUnixMs">Auction end timestamp in Unix milliseconds (UTC).</param>
/// <param name="SellerCharacterName">Seller character name when host display is enabled; otherwise empty string.</param>
public sealed record ItemAuctionPublicEntry(
    byte Group,
    short Number,
    byte Level,
    bool HasSkill,
    bool HasLuck,
    int OptionLevel,
    int ExcellentMask,
    string NameEn,
    string NameVi,
    string IconUrl,
    string Currency,
    long StartingPrice,
    long CurrentBid,
    int BidCount,
    long EndsAtUnixMs,
    string SellerCharacterName);
