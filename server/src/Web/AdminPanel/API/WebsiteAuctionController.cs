// <copyright file="WebsiteAuctionController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Threading;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// Read-only public item auctions for the website (<c>GET /api/website/auction</c>):
/// returns running auctions with item details, highest bid, end time, and seller character
/// name only when enabled by the host. Never exposes account names or internal ids.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/website/auction")]
public sealed class WebsiteAuctionController(
    IPersistenceContextProvider persistence,
    IAuctionStore? storeOverride = null,
    Func<DateTime>? utcNow = null) : ControllerBase
{
    private const int MaxListedAuctions = 100;

    /// <summary>Gets the currently running public item auctions.</summary>
    /// <returns>JSON payload; <c>shown: false</c> when community pages are gated or <c>enabled: false</c> when disabled.</returns>
    [HttpGet]
    public async Task<IActionResult> GetAsync()
    {
        this.Response.Headers.CacheControl = "no-store";
        if (!CommunityPages.AreShown)
        {
            return this.Content(CommunityPages.NotShownJson, "application/json");
        }

        var cancellationToken = this.HttpContext?.RequestAborted ?? CancellationToken.None;
        var siteConfig = await PlugInSettings.ReadActiveAsync(
            persistence,
            typeof(WebsitePlugIn),
            () => new WebsiteConfiguration(),
            cancellationToken).ConfigureAwait(false);
        if (siteConfig is not { AuctionEnabled: true })
        {
            return this.Ok(new { v = 1, enabled = false, shown = true });
        }

        var auctionConfig = await PlugInSettings.ReadActiveAsync<AuctionConfiguration>(
            persistence,
            typeof(ItemAuctionPlugIn),
            cancellationToken).ConfigureAwait(false);
        if (auctionConfig is null)
        {
            return this.Ok(new { v = 1, enabled = false, shown = true });
        }

        var nowUtc = utcNow?.Invoke() ?? DateTime.UtcNow;
        var store = storeOverride ?? AuctionStoreRegistry.Current;
        var records = store is not null
            ? await store.ListActiveAuctionsAsync(MaxListedAuctions, cancellationToken).ConfigureAwait(false)
            : [];

        var showSeller = auctionConfig.ShowSellerOnWebsite;
        var auctions = records
            .Where(a => a.Status == AuctionStatus.Active && a.EndsAtUtc > nowUtc)
            .OrderBy(a => a.EndsAtUtc)
            .Select(a => ProjectAuction(a, showSeller))
            .ToArray();

        return this.Ok(new
        {
            v = 1,
            enabled = true,
            shown = true,
            now = new DateTimeOffset(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc)).ToUnixTimeMilliseconds(),
            showSeller,
            auctions,
        });
    }

    internal static object ProjectAuction(AuctionRecord auction, bool showSeller)
    {
        var item = auction.Item;
        var endsAtUtc = DateTime.SpecifyKind(auction.EndsAtUtc, DateTimeKind.Utc);
        return new
        {
            item = new
            {
                group = item.Group,
                number = item.Number,
                level = item.Level,
                skill = item.Skill,
                luck = item.Luck,
                optionLevel = item.OptionLevel,
                excellentOptions = item.ExcellentOptions,
                nameEn = item.NameEn,
                nameVi = item.NameVi,
                icon = $"/item-icons/item_{item.Group}_{item.Number}_{item.Level}.png",
            },
            currency = auction.Currency.ToString(),
            startPrice = auction.StartPrice,
            currentBid = auction.CurrentBid,
            bidCount = auction.BidCount,
            endsAt = new DateTimeOffset(endsAtUtc).ToUnixTimeMilliseconds(),
            seller = showSeller && !string.IsNullOrWhiteSpace(auction.SellerCharacter) ? auction.SellerCharacter : null,
        };
    }
}
