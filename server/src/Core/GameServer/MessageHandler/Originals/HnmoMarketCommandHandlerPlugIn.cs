// <copyright file="HnmoMarketCommandHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles item market commands (F5:38) from the client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoMarketCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoMarketCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("418B3C24-F2E0-724A-B69C-79ABFD466677")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoMarketCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public byte Key => 0x38;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <summary>Gets or sets the per-handler rate limiter.</summary>
    internal HnmoPacketRateLimiter RateLimiter { get; set; } = new(20, 10.0);

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5HandlerGuards.TryEnter(player, packet.Span, 59, 59, this.RateLimiter, out var sender))
        {
            return;
        }

        var request = (HnmoMarketCommandRef)packet.Span;
        if (!HnmoF5HandlerGuards.IsSafeText(request.ListingId, 48))
        {
            return;
        }

        if (HnmoF5HandlerGuards.GetFeature<MarketPlugIn>(sender) is not { } plugIn)
        {
            return;
        }

        if ((byte)request.Action == 0 || request.Action == HnmoMarketCommand.HnmoMarketActionType.Request)
        {
            await plugIn.SendStateAsync(sender).ConfigureAwait(false);
            return;
        }

        var action = request.Action;
        var currencyCode = request.Currency;
        var slot = request.Slot;
        var price = request.Price;
        var listingId = request.ListingId.Trim();

        await sender.RunPersistenceExclusiveAsync(async () =>
        {
            bool ok;
            string error;
            long claimedZen = 0;
            MarketPlugIn.PendingCoinBalance? claimedCoins = null;
            switch (action)
            {
                case HnmoMarketCommand.HnmoMarketActionType.List:
                    var currency = currencyCode switch
                    {
                        0 => "Zen",
                        1 => "WCoinC",
                        2 => "WCoinP",
                        3 => "GoblinPoints",
                        _ => string.Empty,
                    };
                    if (string.IsNullOrEmpty(currency))
                    {
                        ok = false;
                        error = "unsupportedCurrency";
                        break;
                    }

                    (ok, error) = await plugIn.CreateListingAtSlotAsync(sender, slot, currency, price).ConfigureAwait(false);
                    break;
                case HnmoMarketCommand.HnmoMarketActionType.Buy:
                    (ok, error) = await plugIn.BuyListingAsync(sender, listingId).ConfigureAwait(false);
                    break;
                case HnmoMarketCommand.HnmoMarketActionType.Cancel:
                    (ok, error) = await plugIn.CancelListingAsync(sender, listingId).ConfigureAwait(false);
                    break;
                case HnmoMarketCommand.HnmoMarketActionType.Claim:
                    (ok, claimedZen, var coins, error) = await plugIn.ClaimPendingAsync(sender).ConfigureAwait(false);
                    claimedCoins = coins;
                    break;
                case HnmoMarketCommand.HnmoMarketActionType.PayAccess:
                    (ok, error) = await plugIn.PayAccessAsync(sender, isBuyer: false).ConfigureAwait(false);
                    break;
                case HnmoMarketCommand.HnmoMarketActionType.PayBuyerAccess:
                    (ok, error) = await plugIn.PayAccessAsync(sender, isBuyer: true).ConfigureAwait(false);
                    break;
                default:
                    ok = false;
                    error = "unsupportedAction";
                    break;
            }

            await plugIn.SendStateAsync(
                sender,
                new
                {
                    ok,
                    error,
                    claimedZen,
                    claimedCoins,
                    textEn = ok ? "Market action completed." : $"Market refused: {error}.",
                    textVi = ok ? "Đã hoàn tất thao tác Chợ." : $"Từ chối thao tác Chợ: {error}.",
                }).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }
}
