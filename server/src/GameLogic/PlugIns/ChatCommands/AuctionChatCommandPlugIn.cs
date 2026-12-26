// <copyright file="AuctionChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.InteropServices;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.PlugIns;

/// <summary>
/// Chat command <c>/auction</c> for listing, selling, bidding, cancelling, and claiming item auctions.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.AuctionChatCommandPlugIn_Name), Description = nameof(PlugInResources.AuctionChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("42B5E810-3B7A-4F62-9A91-C1D42C7A2201")]
[ChatCommandHelp(Command, typeof(AuctionChatCommandArgs), CharacterStatus.Normal)]
public sealed class AuctionChatCommandPlugIn : ChatCommandPlugInBase<AuctionChatCommandArgs>, IDisabledByDefault
{
    private const string Command = "/auction";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, AuctionChatCommandArgs arguments)
    {
        var plugIn = player.GameContext.FeaturePlugIns.GetPlugIn<ItemAuctionPlugIn>();
        if (plugIn is null)
        {
            await SendMsgAsync(player, "Item Auction is currently disabled.", "Đấu giá vật phẩm hiện đang tắt.").ConfigureAwait(false);
            return;
        }

        var action = (arguments.Action ?? "list").Trim().ToLowerInvariant();
        switch (action)
        {
            case "list":
            {
                var active = await plugIn.GetStore().ListActiveAuctionsAsync(ItemAuctionPlugIn.IsClosing ? 1000 : 10).ConfigureAwait(false);
                if (ItemAuctionPlugIn.IsClosing)
                {
                    // Auctions are over for everybody else: a player only sees what still runs with an item or a bid of theirs.
                    var login = player.Account?.LoginName;
                    active = active.Where(a => string.Equals(a.SellerLogin, login, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(a.HighestBidderLogin, login, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (active.Count == 0)
                    {
                        await SendMsgAsync(player, "Item Auction is currently disabled.", "Đấu giá vật phẩm hiện đang tắt.").ConfigureAwait(false);
                        return;
                    }
                }

                if (active.Count == 0)
                {
                    await SendMsgAsync(player, "No active auctions right now.", "Hiện chưa có phiên đấu giá nào.").ConfigureAwait(false);
                    return;
                }

                var cfg = plugIn.Configuration ?? new AuctionConfiguration();
                foreach (var a in active)
                {
                    var minNext = AuctionMath.ComputeRequiredMinimumBid(a, cfg.MinBidStepAbsolute, cfg.MinBidStepPercent);
                    var remaining = a.EndsAtUtc - DateTime.UtcNow;
                    var mins = Math.Max(0, (int)remaining.TotalMinutes);
                    var isVi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
                    var name = isVi ? a.Item.NameVi : a.Item.NameEn;
                    await SendMsgAsync(
                        player,
                        $"[{a.Id}] {name} | Bid: {(a.BidCount == 0 ? a.StartPrice : a.CurrentBid):N0} {a.Currency} (next >= {minNext:N0}) | {mins}m left",
                        $"[{a.Id}] {name} | Giá: {(a.BidCount == 0 ? a.StartPrice : a.CurrentBid):N0} {a.Currency} (tiếp >= {minNext:N0}) | còn {mins}p").ConfigureAwait(false);
                }

                break;
            }
            case "sell":
            {
                if (!byte.TryParse(arguments.Arg1, NumberStyles.Integer, CultureInfo.InvariantCulture, out var slot)
                    || !TryParseCurrency(arguments.Arg2, out var currency)
                    || !int.TryParse(arguments.Arg3, NumberStyles.Integer, CultureInfo.InvariantCulture, out var price))
                {
                    await SendMsgAsync(player, "Usage: /auction sell <slot> <zen|wcoinc|wcoinp|goblin> <price> [hours]", "Cú pháp: /auction sell <slot> <zen|wcoinc|wcoinp|goblin> <giá> [giờ]").ConfigureAwait(false);
                    return;
                }

                var hours = int.TryParse(arguments.Arg4, NumberStyles.Integer, CultureInfo.InvariantCulture, out var h) ? h : 0;
                await plugIn.CreateAuctionAsync(player, slot, currency, price, hours).ConfigureAwait(false);
                break;
            }
            case "bid":
            {
                if (string.IsNullOrWhiteSpace(arguments.Arg1)
                    || !int.TryParse(arguments.Arg2, NumberStyles.Integer, CultureInfo.InvariantCulture, out var amount))
                {
                    await SendMsgAsync(player, "Usage: /auction bid <id> <amount>", "Cú pháp: /auction bid <mã> <số tiền>").ConfigureAwait(false);
                    return;
                }

                await plugIn.PlaceBidAsync(player, arguments.Arg1.Trim(), amount).ConfigureAwait(false);
                break;
            }
            case "cancel":
            {
                if (string.IsNullOrWhiteSpace(arguments.Arg1))
                {
                    await SendMsgAsync(player, "Usage: /auction cancel <id>", "Cú pháp: /auction cancel <mã>").ConfigureAwait(false);
                    return;
                }

                await plugIn.CancelAuctionAsync(player, arguments.Arg1.Trim()).ConfigureAwait(false);
                break;
            }
            case "claim":
                await plugIn.ClaimAsync(player, notifyIfEmpty: true).ConfigureAwait(false);
                break;
            default:
                await SendMsgAsync(player, "Usage: /auction list | sell | bid | cancel | claim", "Cú pháp: /auction list | sell | bid | cancel | claim").ConfigureAwait(false);
                break;
        }
    }

    private static bool TryParseCurrency(string? raw, out AuctionCurrency currency)
    {
        switch ((raw ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "zen":
                currency = AuctionCurrency.Zen;
                return true;
            case "wcoinc":
                currency = AuctionCurrency.WCoinC;
                return true;
            case "wcoinp":
                currency = AuctionCurrency.WCoinP;
                return true;
            case "goblin":
            case "gp":
                currency = AuctionCurrency.GoblinPoints;
                return true;
            default:
                currency = AuctionCurrency.Zen;
                return false;
        }
    }

    private static ValueTask SendMsgAsync(Player player, string en, string vi)
    {
        var isVi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
        return player.InvokeViewPlugInAsync<IShowMessagePlugIn>(p => p.ShowMessageAsync(isVi ? vi : en, MessageType.BlueNormal));
    }
}

/// <summary>Arguments for <see cref="AuctionChatCommandPlugIn"/>.</summary>
public sealed class AuctionChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the subcommand (list, sell, bid, cancel, claim).</summary>
    [Argument("action", false)]
    public string? Action { get; set; }

    /// <summary>Gets or sets argument 1.</summary>
    [Argument("arg1", false)]
    public string? Arg1 { get; set; }

    /// <summary>Gets or sets argument 2.</summary>
    [Argument("arg2", false)]
    public string? Arg2 { get; set; }

    /// <summary>Gets or sets argument 3.</summary>
    [Argument("arg3", false)]
    public string? Arg3 { get; set; }

    /// <summary>Gets or sets argument 4.</summary>
    [Argument("arg4", false)]
    public string? Arg4 { get; set; }
}
