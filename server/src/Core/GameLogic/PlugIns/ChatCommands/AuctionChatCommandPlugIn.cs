// <copyright file="AuctionChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.GameLogic.Properties;

/// <summary>Handles player <c>/auction</c> chat commands (<c>list</c>, <c>sell</c>, <c>bid</c>, <c>cancel</c>, <c>claim</c>) with localized EN/VI output.</summary>
[Guid("9F4B2C7E-3A18-4D6E-8B52-7C0D1E9A4F31")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AuctionChatCommandPlugIn_Name), Description = nameof(PlugInResources.AuctionChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command)]
public class AuctionChatCommandPlugIn : IChatCommandPlugIn
{
    /// <summary>Chat command prefix.</summary>
    public const string Command = "/auction";

    /// <summary>Maximum number of active listings shown in chat.</summary>
    public const int MaxChatListEntries = 10;

    private const string SupportedActionsEn = "Supported /auction actions: list, sell, bid, cancel, claim.";
    private const string SupportedActionsVi = "Các lệnh /auction hỗ trợ: list, sell, bid, cancel, claim.";
    private const string DisabledEn = "Item auctions are currently disabled.";
    private const string DisabledVi = "Đấu giá vật phẩm hiện đang tắt.";
    private const string NoActiveEn = "There are no active auctions right now.";
    private const string NoActiveVi = "Hiện không có phiên đấu giá nào đang mở.";
    private const string UsageListEn = "Usage: /auction list";
    private const string UsageListVi = "Cú pháp: /auction list";
    private const string UsageSellEn = "Usage: /auction sell <slot> <Zen|WCoinC|WCoinP|GoblinPoints> <startingPrice> [hours]";
    private const string UsageSellVi = "Cú pháp: /auction sell <ô_đồ> <Zen|WCoinC|WCoinP|GoblinPoints> <giá_khởi_điểm> [giờ]";
    private const string UsageBidEn = "Usage: /auction bid <auctionId> <amount>";
    private const string UsageBidVi = "Cú pháp: /auction bid <mã_phiên> <số_tiền>";
    private const string UsageCancelEn = "Usage: /auction cancel <auctionId>";
    private const string UsageCancelVi = "Cú pháp: /auction cancel <mã_phiên>";
    private const string UsageClaimEn = "Usage: /auction claim";
    private const string UsageClaimVi = "Cú pháp: /auction claim";

    /// <inheritdoc />
    public string Key => Command;

    /// <inheritdoc />
    public CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    public async ValueTask HandleCommandAsync(Player player, string command)
    {
        ArgumentNullException.ThrowIfNull(player);
        var service = ItemAuctionService.ForContext(player.GameContext);
        if (service is null || !service.Configuration.Enabled)
        {
            player.ShowMessage(() => player.GetText(DisabledEn, DisabledVi));
            return;
        }

        var tokens = Tokenize(command);
        if (tokens.Length == 0)
        {
            player.ShowMessage(() => player.GetText(SupportedActionsEn, SupportedActionsVi));
            return;
        }

        var action = tokens[0].ToLowerInvariant();
        switch (action)
        {
            case "list":
                if (tokens.Length != 1)
                {
                    player.ShowMessage(() => player.GetText(UsageListEn, UsageListVi));
                    return;
                }

                HandleList(player, service);
                return;

            case "sell":
                await HandleSellAsync(player, service, tokens).ConfigureAwait(false);
                return;

            case "bid":
                await HandleBidAsync(player, service, tokens).ConfigureAwait(false);
                return;

            case "cancel":
                await HandleCancelAsync(player, service, tokens).ConfigureAwait(false);
                return;

            case "claim":
                await HandleClaimAsync(player, service, tokens).ConfigureAwait(false);
                return;

            default:
                player.ShowMessage(() => player.GetText(SupportedActionsEn, SupportedActionsVi));
                return;
        }
    }

    private static string[] Tokenize(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return [];
        }

        var parts = command.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length > 0 && string.Equals(parts[0], Command, StringComparison.OrdinalIgnoreCase))
        {
            return parts[1..];
        }

        return parts;
    }

    private static void HandleList(Player player, ItemAuctionService service)
    {
        var cfg = service.Configuration;
        var nowUtc = player.GameContext.Clock.UtcNow.ToUniversalTime();
        var login = player.Account?.LoginName ?? string.Empty;

        IReadOnlyList<ItemAuctionRecord> items;
        if (cfg.IsClosing)
        {
            items = service.GetParticipantActiveAuctions(login, nowUtc).Take(MaxChatListEntries).ToList();
            if (items.Count == 0)
            {
                player.ShowMessage(() => player.GetText(DisabledEn, DisabledVi));
                return;
            }
        }
        else
        {
            items = service.GetPublicListings(includeClosed: false)
                .Where(a => a.EndsAtUtc > nowUtc)
                .OrderBy(a => a.EndsAtUtc)
                .Take(MaxChatListEntries)
                .ToList();
            if (items.Count == 0)
            {
                player.ShowMessage(() => player.GetText(NoActiveEn, NoActiveVi));
                return;
            }
        }

        var rawItems = player.GameContext.Configuration.Items;
        var definitions = rawItems as IReadOnlyCollection<HNMO.DataModel.Configuration.Items.ItemDefinition> ?? [.. rawItems];
        foreach (var auction in items)
        {
            var (nameEn, nameVi) = ItemAuctionService.ResolveItemNames(auction.ItemSnapshot, auction.Group, auction.Number, definitions);
            var itemName = player.GetText(nameEn, nameVi);
            var currentPrice = auction.BidCount > 0 ? auction.CurrentBid : auction.StartingPrice;
            var minNext = cfg.ComputeMinimumNextBid(auction.CurrentBid, auction.StartingPrice, auction.BidCount) ?? currentPrice;
            var minutesLeft = Math.Max(0, (int)Math.Ceiling((auction.EndsAtUtc - nowUtc).TotalMinutes));

            player.ShowMessage(() => player.GetText(
                $"[{auction.Id}] {itemName} +{auction.Level} | {currentPrice.ToString(CultureInfo.InvariantCulture)} {auction.Currency} | min {minNext.ToString(CultureInfo.InvariantCulture)} | {minutesLeft.ToString(CultureInfo.InvariantCulture)}m left",
                $"[{auction.Id}] {itemName} +{auction.Level} | {currentPrice.ToString(CultureInfo.InvariantCulture)} {auction.Currency} | tối thiểu {minNext.ToString(CultureInfo.InvariantCulture)} | còn {minutesLeft.ToString(CultureInfo.InvariantCulture)}p"));
        }
    }

    private static async ValueTask HandleSellAsync(Player player, ItemAuctionService service, string[] tokens)
    {
        if (tokens.Length is < 4 or > 5
            || !byte.TryParse(tokens[1], NumberStyles.None, CultureInfo.InvariantCulture, out var slot)
            || !IsKnownCurrencyToken(tokens[2])
            || !long.TryParse(tokens[3], NumberStyles.None, CultureInfo.InvariantCulture, out var startingPrice)
            || startingPrice <= 0)
        {
            player.ShowMessage(() => player.GetText(UsageSellEn, UsageSellVi));
            return;
        }

        int? durationHours = null;
        if (tokens.Length == 5)
        {
            if (!int.TryParse(tokens[4], NumberStyles.None, CultureInfo.InvariantCulture, out var parsedHours) || parsedHours <= 0)
            {
                player.ShowMessage(() => player.GetText(UsageSellEn, UsageSellVi));
                return;
            }

            durationHours = parsedHours;
        }

        _ = await service.CreateAuctionAsync(player, slot, tokens[2], startingPrice, durationHours).ConfigureAwait(false);
    }

    private static async ValueTask HandleBidAsync(Player player, ItemAuctionService service, string[] tokens)
    {
        if (tokens.Length != 3
            || string.IsNullOrWhiteSpace(tokens[1])
            || !long.TryParse(tokens[2], NumberStyles.None, CultureInfo.InvariantCulture, out var amount)
            || amount <= 0)
        {
            player.ShowMessage(() => player.GetText(UsageBidEn, UsageBidVi));
            return;
        }

        _ = await service.PlaceBidAsync(player, tokens[1], amount).ConfigureAwait(false);
    }

    private static async ValueTask HandleCancelAsync(Player player, ItemAuctionService service, string[] tokens)
    {
        if (tokens.Length != 2 || string.IsNullOrWhiteSpace(tokens[1]))
        {
            player.ShowMessage(() => player.GetText(UsageCancelEn, UsageCancelVi));
            return;
        }

        _ = await service.CancelAuctionAsync(player, tokens[1]).ConfigureAwait(false);
    }

    private static async ValueTask HandleClaimAsync(Player player, ItemAuctionService service, string[] tokens)
    {
        if (tokens.Length != 1)
        {
            player.ShowMessage(() => player.GetText(UsageClaimEn, UsageClaimVi));
            return;
        }

        var result = await service.ClaimPendingAsync(player).ConfigureAwait(false);
        if (!result.Success)
        {
            return;
        }

        var coinTotal = result.ClaimedCoins.Values.Sum();
        if (result.ClaimedItems == 0 && result.ClaimedZen == 0 && coinTotal == 0)
        {
            player.ShowMessage(() => player.GetText("No auction items or payouts are ready to claim.", "Không có vật phẩm hoặc tiền đấu giá nào chờ nhận."));
            return;
        }

        player.ShowMessage(() => player.GetText(
            $"Claimed {result.ClaimedItems.ToString(CultureInfo.InvariantCulture)} item(s), {result.ClaimedZen.ToString(CultureInfo.InvariantCulture)} Zen, {coinTotal.ToString(CultureInfo.InvariantCulture)} coin(s).",
            $"Đã nhận {result.ClaimedItems.ToString(CultureInfo.InvariantCulture)} vật phẩm, {result.ClaimedZen.ToString(CultureInfo.InvariantCulture)} Zen, {coinTotal.ToString(CultureInfo.InvariantCulture)} coin."));
    }

    private static bool IsKnownCurrencyToken(string value)
        => string.Equals(value, "Zen", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "WCoinC", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "WCoinP", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "GoblinPoints", StringComparison.OrdinalIgnoreCase);
}
