// <copyright file="MarketPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemMarket;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.Persistence;

/// <summary>Player-to-player Item Market with fee rules, expiry, and pending deliveries.</summary>
[Guid("A41D9B83-27F6-409C-B1E4-5C83D2F6E790")]
[PlugIn]
[Display(Name = nameof(PlugInResources.MarketPlugIn_Name), Description = nameof(PlugInResources.MarketPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class MarketPlugIn : IFeaturePlugIn, ISupportCustomConfiguration<MarketConfiguration>, ISupportDefaultCustomConfiguration
{
    public const string SectionKey = "itemMarket";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <inheritdoc />
    public MarketConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the backing state store.</summary>
    public IHnmoStateStore StateStore { get; set; } = HnmoStateStore.Shared;

    /// <summary>Gets or sets an optional hook used to persist player state before writing the market file.</summary>
    public Func<Player, bool>? SavePlayer { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new MarketConfiguration();

    /// <summary>Lists an item summary in the market after enforcing safe-zone, banned-item, and listing caps.</summary>
    public bool TryCreateListing(Player player, byte group, short number, byte level, string currency, long price, out string error)
    {
        error = string.Empty;
        var cfg = this.Configuration ?? new MarketConfiguration();
        if (player.Account is not { } account || player.SelectedCharacter is not { } character || price <= 0)
        {
            error = "invalid";
            return false;
        }

        if (cfg.SafeZoneOnly && !player.IsInSafezone)
        {
            error = "safeZoneOnly";
            return false;
        }

        if (player.HasOfferedItems)
        {
            error = "tradeOrChaosOpen";
            return false;
        }

        var itemCode = $"{group}:{number}";
        if (cfg.BannedItems.Contains(itemCode, StringComparer.OrdinalIgnoreCase))
        {
            error = "bannedItem";
            return false;
        }

        if (player.Inventory is not Storage inventory)
        {
            error = "noInventory";
            return false;
        }

        var matching = inventory.Items
            .Where(i => i.Definition?.Group == group && i.Definition?.Number == number && i.Level == level)
            .OrderBy(i => i.ItemSlot)
            .ToList();
        if (matching.Count == 0)
        {
            error = "itemNotFound";
            return false;
        }

        var safety = AccountSafetyPlugIn.Find(player.GameContext);
        var item = matching.FirstOrDefault(i =>
            i.ExpiresAtUtc is null
            && !player.GameContext.Restrictions.IsBound(i)
            && (safety is null || !safety.IsItemLocked(player, i)));
        if (item is null)
        {
            error = matching.Any(i => i.ExpiresAtUtc is not null) ? "timedItem"
                : matching.Any(player.GameContext.Restrictions.IsBound) ? "boundItem"
                : "itemLocked";
            return false;
        }

        var currentState = this.StateStore.Read<MarketState>(cfg.FileName, SectionKey);
        if (currentState is not null
            && currentState.Listings.Count(l => string.Equals(l.SellerLogin, account.LoginName, StringComparison.OrdinalIgnoreCase)) >= Math.Max(1, cfg.MaxListingsPerAccount))
        {
            error = "listingCapReached";
            return false;
        }

        if (cfg.ListingZenFee > 0 && !player.TryRemoveMoney((int)Math.Min(int.MaxValue, cfg.ListingZenFee)))
        {
            error = "notEnoughZen";
            return false;
        }

        var originalSlot = item.ItemSlot;
        if (!inventory.TryRemoveItem(item))
        {
            if (cfg.ListingZenFee > 0)
            {
                player.TryAddMoney((int)Math.Min(int.MaxValue, cfg.ListingZenFee));
            }

            error = "itemNotFound";
            return false;
        }

        // Persist player state BEFORE writing the market file so a mid-crash cannot duplicate the item.
        try
        {
            if (!this.SavePlayerBeforeStateWrite(player))
            {
                RollbackPlayer();
                error = "saveFailed";
                return false;
            }
        }
        catch
        {
            RollbackPlayer();
            throw;
        }

        var now = player.GameContext.Clock.UtcNow;
        var added = false;
        try
        {
            this.StateStore.Update<MarketState>(
                cfg.FileName,
                SectionKey,
                existing =>
                {
                    var state = existing ?? new MarketState();
                    var mine = state.Listings.Count(l => string.Equals(l.SellerLogin, account.LoginName, StringComparison.OrdinalIgnoreCase));
                    if (mine >= Math.Max(1, cfg.MaxListingsPerAccount))
                    {
                        return state;
                    }

                    state.Listings.Add(new MarketListing
                    {
                        SellerLogin = account.LoginName,
                        SellerName = character.Name,
                        Currency = currency,
                        Price = price,
                        ListedAtUtc = now,
                        ExpiresAtUtc = now.AddHours(Math.Max(1, cfg.ExpiryHours)),
                        Group = group,
                        Number = number,
                        Level = level,
                        ItemId = item.GetId(),
                        Serial = item.Serial,
                    });
                    added = true;
                    return state;
                });
        }
        catch
        {
            RollbackPlayer();
            this.TrySaveBestEffort(player);
            throw;
        }

        if (!added)
        {
            RollbackPlayer();
            this.TrySaveBestEffort(player);
            error = "listingCapReached";
        }

        return added;

        void RollbackPlayer()
        {
            inventory.TryAddItem(originalSlot, item);
            if (cfg.ListingZenFee > 0)
            {
                player.TryAddMoney((int)Math.Min(int.MaxValue, cfg.ListingZenFee));
            }
        }
    }

    /// <summary>Purchases an active market listing for <paramref name="buyer"/>.</summary>
    public bool TryBuyListing(Player buyer, string listingId, out string error)
    {
        error = string.Empty;
        var cfg = this.Configuration ?? new MarketConfiguration();
        if (buyer.Account is not { } account || string.IsNullOrWhiteSpace(listingId))
        {
            error = "invalid";
            return false;
        }

        if (cfg.SafeZoneOnly && !buyer.IsInSafezone)
        {
            error = "safeZoneOnly";
            return false;
        }

        if (buyer.HasOfferedItems)
        {
            error = "tradeOrChaosOpen";
            return false;
        }

        if (buyer.Inventory is not Storage inventory)
        {
            error = "noInventory";
            return false;
        }

        var now = buyer.GameContext.Clock.UtcNow;
        var snapshot = this.StateStore.Read<MarketState>(cfg.FileName, SectionKey);
        var target = snapshot?.Listings.FirstOrDefault(l => string.Equals(l.Id, listingId.Trim(), StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            error = "notFound";
            return false;
        }

        if (target.ExpiresAtUtc <= now)
        {
            error = "expired";
            return false;
        }

        if (string.Equals(target.SellerLogin, account.LoginName, StringComparison.OrdinalIgnoreCase))
        {
            error = "ownListing";
            return false;
        }

        var itemDef = buyer.GameContext.Configuration.Items.FirstOrDefault(i => i.Group == target.Group && i.Number == target.Number);
        if (itemDef is null)
        {
            error = "itemNotFound";
            return false;
        }

        var probe = new TemporaryItem { Definition = itemDef, Level = target.Level };
        if (inventory.CheckInvSpace(probe) is not { } freeSlot)
        {
            error = "noSpace";
            return false;
        }

        var isZen = string.Equals(target.Currency, "Zen", StringComparison.OrdinalIgnoreCase);
        CashShopCoinType? coinType = target.Currency switch
        {
            var c when string.Equals(c, nameof(CashShopCoinType.WCoinC), StringComparison.OrdinalIgnoreCase) => CashShopCoinType.WCoinC,
            var c when string.Equals(c, nameof(CashShopCoinType.WCoinP), StringComparison.OrdinalIgnoreCase) => CashShopCoinType.WCoinP,
            var c when string.Equals(c, nameof(CashShopCoinType.GoblinPoints), StringComparison.OrdinalIgnoreCase) => CashShopCoinType.GoblinPoints,
            _ => null,
        };
        if (!isZen && coinType is null)
        {
            error = "unsupportedCurrency";
            return false;
        }

        if (target.Price > int.MaxValue)
        {
            error = "priceOutOfRange";
            return false;
        }

        var price = (int)target.Price;
        if (isZen ? buyer.Money < price : account.GetCoins(coinType!.Value) < price)
        {
            error = isZen ? "notEnoughZen" : "notEnoughCoins";
            return false;
        }

        MarketListing? removed = null;
        var netPayout = Math.Max(0, target.Price - (long)Math.Round(target.Price * (Math.Clamp(cfg.FeePercent, 0, 100) / 100.0), MidpointRounding.AwayFromZero));
        this.StateStore.Update<MarketState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var state = existing ?? new MarketState();
                var match = state.Listings.FirstOrDefault(l => string.Equals(l.Id, target.Id, StringComparison.OrdinalIgnoreCase));
                if (match is null || match.ExpiresAtUtc <= now)
                {
                    return state;
                }

                state.Listings.Remove(match);
                removed = match;
                if (isZen)
                {
                    state.PendingZenByAccount[match.SellerLogin] = state.PendingZenByAccount.GetValueOrDefault(match.SellerLogin) + netPayout;
                }

                return state;
            });

        if (removed is null)
        {
            error = "notFound";
            return false;
        }

        var paid = isZen ? buyer.TryRemoveMoney(price) : account.TryPay(coinType!.Value, price);
        if (!paid)
        {
            RestoreListing();
            error = isZen ? "notEnoughZen" : "notEnoughCoins";
            return false;
        }

        var item = buyer.PersistenceContext.CreateNew<Item>();
        item.Definition = itemDef;
        item.Level = removed.Level;
        item.Durability = item.IsStackable() ? 1 : itemDef.Durability;
        item.ItemSlot = freeSlot;
        if (!inventory.TryAddItem(freeSlot, item))
        {
            RefundBuyer();
            RestoreListing();
            this.DeleteItemBestEffort(buyer, item);
            error = "noSpace";
            return false;
        }

        try
        {
            if (!this.SavePlayerBeforeStateWrite(buyer))
            {
                inventory.TryRemoveItem(item);
                this.DeleteItemBestEffort(buyer, item);
                RefundBuyer();
                RestoreListing();
                error = "saveFailed";
                return false;
            }
        }
        catch
        {
            inventory.TryRemoveItem(item);
            this.DeleteItemBestEffort(buyer, item);
            RefundBuyer();
            RestoreListing();
            throw;
        }

        return true;

        void RefundBuyer()
        {
            if (isZen)
            {
                buyer.TryAddMoney(price);
            }
            else
            {
                account.TryChangeCoins(coinType!.Value, price, out _);
            }
        }

        void RestoreListing()
        {
            this.StateStore.Update<MarketState>(
                cfg.FileName,
                SectionKey,
                existing =>
                {
                    var state = existing ?? new MarketState();
                    if (!state.Listings.Any(l => string.Equals(l.Id, removed.Id, StringComparison.OrdinalIgnoreCase)))
                    {
                        state.Listings.Add(removed);
                    }

                    if (isZen)
                    {
                        var remaining = Math.Max(0, state.PendingZenByAccount.GetValueOrDefault(removed.SellerLogin) - netPayout);
                        if (remaining == 0)
                        {
                            state.PendingZenByAccount.Remove(removed.SellerLogin);
                        }
                        else
                        {
                            state.PendingZenByAccount[removed.SellerLogin] = remaining;
                        }
                    }

                    return state;
                });
        }
    }

    /// <summary>Cancels a listing owned by <paramref name="seller"/> and returns the item to inventory.</summary>
    public bool TryCancelListing(Player seller, string listingId, out string error)
    {
        error = string.Empty;
        var cfg = this.Configuration ?? new MarketConfiguration();
        if (seller.Account is not { } account || string.IsNullOrWhiteSpace(listingId))
        {
            error = "invalid";
            return false;
        }

        if (cfg.SafeZoneOnly && !seller.IsInSafezone)
        {
            error = "safeZoneOnly";
            return false;
        }

        if (seller.HasOfferedItems)
        {
            error = "tradeOrChaosOpen";
            return false;
        }

        if (seller.Inventory is not Storage inventory)
        {
            error = "noInventory";
            return false;
        }

        var snapshot = this.StateStore.Read<MarketState>(cfg.FileName, SectionKey);
        var target = snapshot?.Listings.FirstOrDefault(l => string.Equals(l.Id, listingId.Trim(), StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            error = "notFound";
            return false;
        }

        if (!string.Equals(target.SellerLogin, account.LoginName, StringComparison.OrdinalIgnoreCase))
        {
            error = "notOwner";
            return false;
        }

        var itemDef = seller.GameContext.Configuration.Items.FirstOrDefault(i => i.Group == target.Group && i.Number == target.Number);
        if (itemDef is null)
        {
            error = "itemNotFound";
            return false;
        }

        var probe = new TemporaryItem { Definition = itemDef, Level = target.Level };
        if (inventory.CheckInvSpace(probe) is not { } freeSlot)
        {
            error = "noSpace";
            return false;
        }

        MarketListing? removed = null;
        this.StateStore.Update<MarketState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var state = existing ?? new MarketState();
                var match = state.Listings.FirstOrDefault(l => string.Equals(l.Id, target.Id, StringComparison.OrdinalIgnoreCase) && string.Equals(l.SellerLogin, account.LoginName, StringComparison.OrdinalIgnoreCase));
                if (match is not null)
                {
                    state.Listings.Remove(match);
                    removed = match;
                }

                return state;
            });

        if (removed is null)
        {
            error = "notFound";
            return false;
        }

        var item = seller.PersistenceContext.CreateNew<Item>();
        item.Definition = itemDef;
        item.Level = removed.Level;
        item.Durability = item.IsStackable() ? 1 : itemDef.Durability;
        item.ItemSlot = freeSlot;
        if (!inventory.TryAddItem(freeSlot, item))
        {
            this.DeleteItemBestEffort(seller, item);
            RestoreListing();
            error = "noSpace";
            return false;
        }

        try
        {
            if (!this.SavePlayerBeforeStateWrite(seller))
            {
                inventory.TryRemoveItem(item);
                this.DeleteItemBestEffort(seller, item);
                RestoreListing();
                error = "saveFailed";
                return false;
            }
        }
        catch
        {
            inventory.TryRemoveItem(item);
            this.DeleteItemBestEffort(seller, item);
            RestoreListing();
            throw;
        }

        return true;

        void RestoreListing()
        {
            this.StateStore.Update<MarketState>(
                cfg.FileName,
                SectionKey,
                existing =>
                {
                    var state = existing ?? new MarketState();
                    if (!state.Listings.Any(l => string.Equals(l.Id, removed.Id, StringComparison.OrdinalIgnoreCase)))
                    {
                        state.Listings.Add(removed);
                    }

                    return state;
                });
        }
    }

    /// <summary>Claims pending Zen proceeds into <paramref name="player"/>'s inventory money.</summary>
    public bool TryClaimPending(Player player, out long claimedZen, out string error)
    {
        claimedZen = 0;
        error = string.Empty;
        var cfg = this.Configuration ?? new MarketConfiguration();
        if (player.Account is not { } account)
        {
            error = "invalid";
            return false;
        }

        if (player.HasOfferedItems)
        {
            error = "tradeOrChaosOpen";
            return false;
        }

        long taken = 0;
        this.StateStore.Update<MarketState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var state = existing ?? new MarketState();
                var pending = state.PendingZenByAccount.GetValueOrDefault(account.LoginName);
                if (pending <= 0)
                {
                    return state;
                }

                var headroom = Math.Max(0L, (long)int.MaxValue - player.Money);
                taken = Math.Min(pending, headroom);
                if (taken <= 0)
                {
                    return state;
                }

                var remaining = pending - taken;
                if (remaining == 0)
                {
                    state.PendingZenByAccount.Remove(account.LoginName);
                }
                else
                {
                    state.PendingZenByAccount[account.LoginName] = remaining;
                }

                return state;
            });

        if (taken <= 0)
        {
            error = "nothingToClaim";
            return false;
        }

        if (!player.TryAddMoney((int)taken))
        {
            RefundPending(taken);
            error = "zenCapReached";
            return false;
        }

        try
        {
            if (!this.SavePlayerBeforeStateWrite(player))
            {
                player.TryRemoveMoney((int)taken);
                RefundPending(taken);
                error = "saveFailed";
                return false;
            }
        }
        catch
        {
            player.TryRemoveMoney((int)taken);
            RefundPending(taken);
            throw;
        }

        claimedZen = taken;
        return true;

        void RefundPending(long amount)
        {
            this.StateStore.Update<MarketState>(
                cfg.FileName,
                SectionKey,
                existing =>
                {
                    var state = existing ?? new MarketState();
                    state.PendingZenByAccount[account.LoginName] = state.PendingZenByAccount.GetValueOrDefault(account.LoginName) + amount;
                    return state;
                });
        }
    }

    /// <summary>Sends <c>HnmoMarketState</c> camelCase JSON via <see cref="IHnmoMarketViewPlugIn"/>.</summary>
    public async ValueTask SendStateAsync(Player player, object? eventNotice = null)
    {
        var cfg = this.Configuration ?? new MarketConfiguration();
        var now = player.GameContext.Clock.UtcNow;
        var login = player.Account?.LoginName ?? string.Empty;
        var state = this.StateStore.Read<MarketState>(cfg.FileName, SectionKey) ?? new MarketState();

        var payload = new
        {
            v = 1,
            enabled = true,
            accessPaid = state.SellerAccessPaid.Contains(login),
            buyerAccessPaid = state.BuyerAccessPaid.Contains(login),
            allowWebsite = cfg.AllowWebsite,
            now = new DateTimeOffset(DateTime.SpecifyKind(now.ToUniversalTime(), DateTimeKind.Utc)).ToUnixTimeMilliseconds(),
            rules = new
            {
                allowZen = cfg.AllowZen,
                allowWCoinC = cfg.AllowWCoinC,
                allowWCoinP = cfg.AllowWCoinP,
                allowGoblinPoints = cfg.AllowGoblinPoints,
                feePercent = cfg.FeePercent,
                accessFee = cfg.AccessFee,
                buyerAccessFee = cfg.BuyerAccessFee,
                accessCoin = cfg.AccessFeeCoinType.ToString(),
                listingZenFee = cfg.ListingZenFee,
                maxListings = cfg.MaxListingsPerAccount,
            },
            listings = state.Listings.Select(l => new
            {
                id = l.Id,
                sellerName = l.SellerName,
                isMine = string.Equals(l.SellerLogin, login, StringComparison.OrdinalIgnoreCase),
                currency = l.Currency,
                currencyCode = l.Currency,
                price = l.Price,
                listedAt = new DateTimeOffset(l.ListedAtUtc, TimeSpan.Zero).ToUnixTimeMilliseconds(),
                expiresAt = new DateTimeOffset(l.ExpiresAtUtc, TimeSpan.Zero).ToUnixTimeMilliseconds(),
                item = new { group = l.Group, number = l.Number, level = l.Level },
            }),
            deliveries = Array.Empty<object>(),
            pendingZen = state.PendingZenByAccount.GetValueOrDefault(login),
            history = state.History.Take(50),
            bagItems = Array.Empty<object>(),
            @event = eventNotice,
        };

        var json = JsonSerializer.Serialize(payload, JsonOptions);
        await player.ShowAsync<IHnmoMarketViewPlugIn>(v => v.ShowMarketAsync(json, true)).ConfigureAwait(false);
    }

    private bool SavePlayerBeforeStateWrite(Player player)
    {
        if (this.SavePlayer is { } customSave)
        {
            return customSave(player);
        }

        var context = player.PersistenceContext;
        if (context is null)
        {
            return true;
        }

        var saveTask = context.SaveChangesAsync();
#pragma warning disable VSTHRD002 // Synchronous TryCreateListing must persist player before writing state store; incomplete tasks execute off the sync context.
        if (saveTask.IsCompletedSuccessfully)
        {
            return saveTask.Result;
        }

        return Task.Run(async () => await saveTask.ConfigureAwait(false)).GetAwaiter().GetResult();
#pragma warning restore VSTHRD002
    }

    private void DeleteItemBestEffort(Player player, Item item)
    {
        try
        {
            var deleteTask = player.PersistenceContext.DeleteAsync(item);
#pragma warning disable VSTHRD002 // Best-effort cleanup inside synchronous market rollback.
            if (!deleteTask.IsCompletedSuccessfully)
            {
                Task.Run(async () => await deleteTask.ConfigureAwait(false)).GetAwaiter().GetResult();
            }
#pragma warning restore VSTHRD002
        }
#pragma warning disable CA1031 // Rollback error must not mask the original market result.
        catch
#pragma warning restore CA1031
        {
        }
    }

    private void TrySaveBestEffort(Player player)
    {
        try
        {
            _ = this.SavePlayerBeforeStateWrite(player);
        }
#pragma warning disable CA1031 // Original state store failure or refusal takes precedence.
        catch
#pragma warning restore CA1031
        {
        }
    }

    public sealed class MarketState
    {
        public HashSet<string> SellerAccessPaid { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> BuyerAccessPaid { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public List<MarketListing> Listings { get; set; } = [];

        public Dictionary<string, long> PendingZenByAccount { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public List<string> History { get; set; } = [];
    }

    public sealed class MarketListing
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
        public string SellerLogin { get; set; } = string.Empty;
        public string SellerName { get; set; } = string.Empty;
        public string Currency { get; set; } = "Zen";
        public long Price { get; set; }
        public DateTime ListedAtUtc { get; set; }
        public DateTime ExpiresAtUtc { get; set; }
        public byte Group { get; set; }
        public short Number { get; set; }
        public byte Level { get; set; }
        public Guid? ItemId { get; set; }
        public Guid? Serial { get; set; }
    }
}
