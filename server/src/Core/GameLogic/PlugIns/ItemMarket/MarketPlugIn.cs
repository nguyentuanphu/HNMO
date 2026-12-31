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
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Interfaces;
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

    /// <summary>Gets or sets an optional opt-in price-band evaluator.</summary>
    public IPriceBandEvaluator? PriceBandEvaluator { get; set; }

    /// <summary>Gets or sets optional opt-in price-band options (default-OFF, Classic-off).</summary>
    public PriceBandOptions? PriceBandOptions { get; set; }

    /// <summary>Gets or sets an optional chronological recent-price provider used when <see cref="PriceBandOptions"/> is enabled.</summary>
    public Func<MarketListing, IReadOnlyList<long>>? RecentPricesProvider { get; set; }

    /// <summary>Computes the seller net payout, applying <see cref="PriceBandEvaluator"/> only when enabled for the realm and configured with price history.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="cfg">The market configuration.</param>
    /// <param name="listing">The listing being purchased.</param>
    /// <returns>The net payout owed to the seller.</returns>
    public long ComputeNetPayout(IGameContext gameContext, MarketConfiguration cfg, MarketListing listing)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        ArgumentNullException.ThrowIfNull(cfg);
        ArgumentNullException.ThrowIfNull(listing);

        if (this.PriceBandEvaluator is { } evaluator
            && this.PriceBandOptions is { } options
            && options.IsEnabledForSeason(SeasonRegistry.ToFeatureSeasonKey(gameContext.Realm))
            && this.RecentPricesProvider is { } provider)
        {
            var history = provider(listing) ?? [];
            return Math.Max(0, evaluator.Evaluate(listing.Price, history, options).NetAmount);
        }

        return Math.Max(0, listing.Price - (long)Math.Round(listing.Price * (Math.Clamp(cfg.FeePercent, 0, 100) / 100.0), MidpointRounding.AwayFromZero));
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new MarketConfiguration();

    /// <summary>Lists the exact item located at <paramref name="slot"/> in <paramref name="player"/>'s inventory asynchronously.</summary>
    public async ValueTask<(bool Success, string Error)> CreateListingAtSlotAsync(Player player, byte slot, string currency, long price)
    {
        var result = new MarketOpResult();
        await this.CreateListingAtSlotCoreAsync(player, slot, currency, price, result, requireSync: false).ConfigureAwait(false);
        var ok = result.Success;
        return (ok, result.Error);
    }

    /// <summary>Lists the exact item located at <paramref name="slot"/> in <paramref name="player"/>'s inventory (rejecting worn slots &lt; 12).</summary>
    public bool TryCreateListingAtSlot(Player player, byte slot, string currency, long price, out string error)
    {
        var result = new MarketOpResult();
        var task = this.CreateListingAtSlotCoreAsync(player, slot, currency, price, result, requireSync: true);
        if (!task.IsCompletedSuccessfully)
        {
            ThrowIfFaulted(task);
            error = "asyncOperationRequired";
            return false;
        }

        error = result.Error;
        return result.Success;
    }

    /// <summary>Lists an item summary in the market asynchronously.</summary>
    public async ValueTask<(bool Success, string Error)> CreateListingAsync(Player player, byte group, short number, byte level, string currency, long price)
    {
        var result = new MarketOpResult();
        await this.CreateListingCoreAsync(player, group, number, level, currency, price, result, requireSync: false).ConfigureAwait(false);
        var ok = result.Success;
        return (ok, result.Error);
    }

    /// <summary>Lists an item summary in the market after enforcing safe-zone, banned-item, and listing caps.</summary>
    public bool TryCreateListing(Player player, byte group, short number, byte level, string currency, long price, out string error)
    {
        var result = new MarketOpResult();
        var task = this.CreateListingCoreAsync(player, group, number, level, currency, price, result, requireSync: true);
        if (!task.IsCompletedSuccessfully)
        {
            ThrowIfFaulted(task);
            error = "asyncOperationRequired";
            return false;
        }

        error = result.Error;
        return result.Success;
    }

    /// <summary>Pays the one-time seller or buyer market access fee asynchronously.</summary>
    public async ValueTask<(bool Success, string Error)> PayAccessAsync(Player player, bool isBuyer)
    {
        var result = new MarketOpResult();
        await this.PayAccessCoreAsync(player, isBuyer, result, requireSync: false).ConfigureAwait(false);
        var ok = result.Success;
        return (ok, result.Error);
    }

    /// <summary>Pays the one-time seller or buyer market access fee atomically.</summary>
    public bool TryPayAccess(Player player, bool isBuyer, out string error)
    {
        var result = new MarketOpResult();
        var task = this.PayAccessCoreAsync(player, isBuyer, result, requireSync: true);
        if (!task.IsCompletedSuccessfully)
        {
            ThrowIfFaulted(task);
            error = "asyncOperationRequired";
            return false;
        }

        error = result.Error;
        return result.Success;
    }

    /// <summary>Purchases an active market listing for <paramref name="buyer"/> asynchronously.</summary>
    public async ValueTask<(bool Success, string Error)> BuyListingAsync(Player buyer, string listingId)
    {
        var result = new MarketOpResult();
        await this.BuyListingCoreAsync(buyer, listingId, result, requireSync: false).ConfigureAwait(false);
        var ok = result.Success;
        return (ok, result.Error);
    }

    /// <summary>Purchases an active market listing for <paramref name="buyer"/>.</summary>
    public bool TryBuyListing(Player buyer, string listingId, out string error)
    {
        var result = new MarketOpResult();
        var task = this.BuyListingCoreAsync(buyer, listingId, result, requireSync: true);
        if (!task.IsCompletedSuccessfully)
        {
            ThrowIfFaulted(task);
            error = "asyncOperationRequired";
            return false;
        }

        error = result.Error;
        return result.Success;
    }

    /// <summary>Cancels a listing owned by <paramref name="seller"/> and returns the item to inventory asynchronously.</summary>
    public async ValueTask<(bool Success, string Error)> CancelListingAsync(Player seller, string listingId)
    {
        var result = new MarketOpResult();
        await this.CancelListingCoreAsync(seller, listingId, result, requireSync: false).ConfigureAwait(false);
        var ok = result.Success;
        return (ok, result.Error);
    }

    /// <summary>Cancels a listing owned by <paramref name="seller"/> and returns the item to inventory.</summary>
    public bool TryCancelListing(Player seller, string listingId, out string error)
    {
        var result = new MarketOpResult();
        var task = this.CancelListingCoreAsync(seller, listingId, result, requireSync: true);
        if (!task.IsCompletedSuccessfully)
        {
            ThrowIfFaulted(task);
            error = "asyncOperationRequired";
            return false;
        }

        error = result.Error;
        return result.Success;
    }

    /// <summary>Claims pending Zen and coin proceeds into <paramref name="player"/>'s balances.</summary>
    public bool TryClaimPending(Player player, out long claimedZen, out string error)
        => this.TryClaimPending(player, out claimedZen, out _, out error);

    /// <summary>Claims pending Zen and coin proceeds into <paramref name="player"/>'s balances asynchronously.</summary>
    public async ValueTask<(bool Success, long ClaimedZen, PendingCoinBalance ClaimedCoins, string Error)> ClaimPendingAsync(Player player)
    {
        var result = new MarketOpResult();
        await this.ClaimPendingCoreAsync(player, result, requireSync: false).ConfigureAwait(false);
        var ok = result.Success;
        return (ok, result.ClaimedZen, result.ClaimedCoins, result.Error);
    }

    /// <summary>Claims pending Zen and coin proceeds into <paramref name="player"/>'s balances.</summary>
    public bool TryClaimPending(Player player, out long claimedZen, out PendingCoinBalance claimedCoins, out string error)
    {
        var result = new MarketOpResult();
        var task = this.ClaimPendingCoreAsync(player, result, requireSync: true);
        if (!task.IsCompletedSuccessfully)
        {
            ThrowIfFaulted(task);
            claimedZen = 0;
            claimedCoins = new PendingCoinBalance();
            error = "asyncOperationRequired";
            return false;
        }

        claimedZen = result.ClaimedZen;
        claimedCoins = result.ClaimedCoins;
        error = result.Error;
        return result.Success;
    }

    /// <summary>Sends <c>HnmoMarketState</c> camelCase JSON via <see cref="IHnmoMarketViewPlugIn"/>.</summary>
    public async ValueTask SendStateAsync(Player player, object? eventNotice = null)
    {
        var cfg = this.Configuration ?? new MarketConfiguration();
        var now = player.GameContext.Clock.UtcNow;
        var login = player.Account?.LoginName ?? string.Empty;
        var state = this.StateStore.Read<MarketState>(cfg.FileName, SectionKey) ?? new MarketState();
        var safety = AccountSafetyPlugIn.Find(player.GameContext);
        var bagItems = player.Inventory is { } inv
            ? inv.Items
                .Where(i =>
                    i.ItemSlot >= StorageLayout.Inventory.SingleSlotCount
                    && i.Definition is { } def
                    && i.ExpiresAtUtc is null
                    && !player.GameContext.Restrictions.IsBound(i)
                    && (safety is null || !safety.IsItemLocked(player, i))
                    && !cfg.BannedItems.Contains($"{def.Group}:{def.Number}", StringComparer.OrdinalIgnoreCase))
                .OrderBy(i => i.ItemSlot)
                .Select(BuildBagItemDto)
                .ToList()
            : [];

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
                item = BuildListingItemDto(player.GameContext, l),
            }),
            deliveries = Array.Empty<object>(),
            pendingZen = state.PendingZenByAccount.GetValueOrDefault(login),
            pendingCoins = state.PendingCoinsByAccount.GetValueOrDefault(login) ?? new PendingCoinBalance(),
            history = state.History.Take(50),
            bagItems,
            @event = eventNotice,
        };

        var json = JsonSerializer.Serialize(payload, JsonOptions);
        await player.ShowAsync<IHnmoMarketViewPlugIn>(v => v.ShowMarketAsync(json, true)).ConfigureAwait(false);
    }

    private static object BuildBagItemDto(Item item)
    {
        var def = item.Definition!;
        var options = item.ItemOptions
            .Select(l => new
            {
                optionTypeId = l.ItemOption?.OptionType?.Id,
                number = l.ItemOption?.Number ?? 0,
                level = l.Level,
                index = l.Index,
            })
            .ToList();
        var typeIds = item.ItemOptions.Select(l => l.ItemOption?.OptionType?.Id).Where(id => id is not null).ToHashSet();
        var hasAncient = typeIds.Contains(ItemOptionTypes.AncientOption.Id)
            || typeIds.Contains(ItemOptionTypes.AncientBonus.Id)
            || item.ItemSetGroups.Any(s => s.AncientSetDiscriminator != 0);

        return new
        {
            slot = item.ItemSlot,
            group = def.Group,
            number = def.Number,
            name = def.Name.ToString(),
            level = item.Level,
            durability = item.Durability,
            hasSkill = item.HasSkill,
            hasLuck = typeIds.Contains(ItemOptionTypes.Luck.Id),
            excellent = typeIds.Contains(ItemOptionTypes.Excellent.Id),
            harmony = typeIds.Contains(ItemOptionTypes.HarmonyOption.Id),
            guardian = typeIds.Contains(ItemOptionTypes.GuardianOption.Id),
            ancient = hasAncient,
            socketCount = item.SocketCount,
            options,
        };
    }

    private static object BuildListingItemDto(IGameContext context, MarketListing listing)
    {
        var snap = listing.ItemSnapshot;
        var def = snap?.FindDefinition(context)
            ?? context.Configuration.Items.FirstOrDefault(i => i.Group == listing.Group && i.Number == listing.Number);
        var options = snap?.Options
            .Select(o => new
            {
                optionTypeId = o.OptionTypeId,
                number = o.Number,
                level = o.Level,
                index = o.Index,
            })
            .ToList() ?? [];
        var typeIds = snap?.Options.Select(o => o.OptionTypeId).Where(id => id is not null).ToHashSet() ?? [];
        var hasAncient = typeIds.Contains(ItemOptionTypes.AncientOption.Id)
            || typeIds.Contains(ItemOptionTypes.AncientBonus.Id)
            || (snap?.ItemSets.Any(s => s.AncientSetDiscriminator != 0) ?? false);

        return new
        {
            group = listing.Group,
            number = listing.Number,
            name = def?.Name.ToString() ?? string.Empty,
            level = listing.Level,
            durability = snap?.Durability ?? (def?.Durability ?? 0),
            hasSkill = snap?.HasSkill ?? false,
            hasLuck = typeIds.Contains(ItemOptionTypes.Luck.Id),
            excellent = typeIds.Contains(ItemOptionTypes.Excellent.Id),
            harmony = typeIds.Contains(ItemOptionTypes.HarmonyOption.Id),
            guardian = typeIds.Contains(ItemOptionTypes.GuardianOption.Id),
            ancient = hasAncient,
            socketCount = snap?.SocketCount ?? 0,
            options,
        };
    }

    private static void ThrowIfFaulted(ValueTask task)
    {
        if (task.IsFaulted && task.AsTask().Exception is { } ex)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(ex.InnerException ?? ex);
        }
    }

    private static bool IsCurrencyAllowed(MarketConfiguration cfg, string? currency, out string canonical)
    {
        canonical = string.Empty;
        if (string.Equals(currency, "Zen", StringComparison.OrdinalIgnoreCase))
        {
            canonical = "Zen";
            return cfg.AllowZen;
        }

        if (TryParseCoinType(currency) is { } coinType)
        {
            canonical = coinType.ToString();
            return coinType switch
            {
                CashShopCoinType.WCoinC => cfg.AllowWCoinC,
                CashShopCoinType.WCoinP => cfg.AllowWCoinP,
                CashShopCoinType.GoblinPoints => cfg.AllowGoblinPoints,
                _ => false,
            };
        }

        return false;
    }

    private static CashShopCoinType? TryParseCoinType(string? currency) => currency switch
    {
        var c when string.Equals(c, nameof(CashShopCoinType.WCoinC), StringComparison.OrdinalIgnoreCase) => CashShopCoinType.WCoinC,
        var c when string.Equals(c, nameof(CashShopCoinType.WCoinP), StringComparison.OrdinalIgnoreCase) => CashShopCoinType.WCoinP,
        var c when string.Equals(c, nameof(CashShopCoinType.GoblinPoints), StringComparison.OrdinalIgnoreCase) => CashShopCoinType.GoblinPoints,
        _ => null,
    };

    private static void AddPendingCoin(MarketState state, string login, CashShopCoinType coinType, long amount)
    {
        if (amount <= 0)
        {
            return;
        }

        if (!state.PendingCoinsByAccount.TryGetValue(login, out var balance))
        {
            balance = new PendingCoinBalance();
            state.PendingCoinsByAccount[login] = balance;
        }

        switch (coinType)
        {
            case CashShopCoinType.WCoinC:
                balance.WCoinC += amount;
                break;
            case CashShopCoinType.WCoinP:
                balance.WCoinP += amount;
                break;
            case CashShopCoinType.GoblinPoints:
                balance.GoblinPoints += amount;
                break;
        }
    }

    private static void SubtractPendingCoin(MarketState state, string login, CashShopCoinType coinType, long amount)
    {
        if (amount <= 0 || !state.PendingCoinsByAccount.TryGetValue(login, out var balance))
        {
            return;
        }

        switch (coinType)
        {
            case CashShopCoinType.WCoinC:
                balance.WCoinC = Math.Max(0, balance.WCoinC - amount);
                break;
            case CashShopCoinType.WCoinP:
                balance.WCoinP = Math.Max(0, balance.WCoinP - amount);
                break;
            case CashShopCoinType.GoblinPoints:
                balance.GoblinPoints = Math.Max(0, balance.GoblinPoints - amount);
                break;
        }

        if (balance.WCoinC == 0 && balance.WCoinP == 0 && balance.GoblinPoints == 0)
        {
            state.PendingCoinsByAccount.Remove(login);
        }
    }

    private async ValueTask CreateListingForItemCoreAsync(Player player, Storage inventory, Item item, byte group, short number, byte level, string currency, long price, MarketOpResult result, bool requireSync)
    {
        result.Error = string.Empty;
        var cfg = this.Configuration ?? new MarketConfiguration();
        if (player.Account is not { } account || player.SelectedCharacter is not { } character || price <= 0)
        {
            result.Error = "invalid";
            result.Success = false;
            return;
        }

        if (!IsCurrencyAllowed(cfg, currency, out var canonicalCurrency))
        {
            result.Error = "currencyDisabled";
            result.Success = false;
            return;
        }

        if (cfg.SafeZoneOnly && !player.IsInSafezone)
        {
            result.Error = "safeZoneOnly";
            result.Success = false;
            return;
        }

        if (player.HasOfferedItems)
        {
            result.Error = "tradeOrChaosOpen";
            result.Success = false;
            return;
        }

        if (player.SavesDisabled)
        {
            result.Error = "savesDisabled";
            result.Success = false;
            return;
        }

        var currentState = this.StateStore.Read<MarketState>(cfg.FileName, SectionKey);
        if (cfg.AccessFee > 0 && (currentState is null || !currentState.SellerAccessPaid.Contains(account.LoginName)))
        {
            result.Error = "sellerAccessRequired";
            result.Success = false;
            return;
        }

        var itemCode = $"{group}:{number}";
        if (cfg.BannedItems.Contains(itemCode, StringComparer.OrdinalIgnoreCase))
        {
            result.Error = "bannedItem";
            result.Success = false;
            return;
        }

        if (item.ExpiresAtUtc is not null)
        {
            result.Error = "timedItem";
            result.Success = false;
            return;
        }

        if (player.GameContext.Restrictions.IsBound(item))
        {
            result.Error = "boundItem";
            result.Success = false;
            return;
        }

        var safety = AccountSafetyPlugIn.Find(player.GameContext);
        if (safety is not null && safety.IsItemLocked(player, item))
        {
            result.Error = "itemLocked";
            result.Success = false;
            return;
        }

        if (currentState is not null
            && currentState.Listings.Count(l => string.Equals(l.SellerLogin, account.LoginName, StringComparison.OrdinalIgnoreCase)) >= Math.Max(1, cfg.MaxListingsPerAccount))
        {
            result.Error = "listingCapReached";
            result.Success = false;
            return;
        }

        if (cfg.ListingZenFee > 0 && !player.TryRemoveMoney((int)Math.Min(int.MaxValue, cfg.ListingZenFee)))
        {
            result.Error = "notEnoughZen";
            result.Success = false;
            return;
        }

        var snapshot = MarketItemSnapshot.Capture(item);
        var originalSlot = item.ItemSlot;
        if (!inventory.TryRemoveItem(item))
        {
            if (cfg.ListingZenFee > 0)
            {
                player.TryAddMoney((int)Math.Min(int.MaxValue, cfg.ListingZenFee));
            }

            result.Error = "itemNotFound";
            result.Success = false;
            return;
        }

        // Persist player state BEFORE writing the market file so a mid-crash cannot duplicate the item.
        try
        {
            if (!await this.SavePlayerBeforeStateWriteAsync(player, requireSync).ConfigureAwait(false))
            {
                RollbackPlayer();
                result.Error = "saveFailed";
                result.Success = false;
                return;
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
                        Currency = canonicalCurrency,
                        Price = price,
                        ListedAtUtc = now,
                        ExpiresAtUtc = now.AddHours(Math.Max(1, cfg.ExpiryHours)),
                        Group = group,
                        Number = number,
                        Level = level,
                        ItemId = item.GetId(),
                        Serial = item.Serial,
                        ItemSnapshot = snapshot,
                    });
                    added = true;
                    return state;
                });
        }
        catch
        {
            RollbackPlayer();
            await this.TrySaveBestEffortAsync(player, requireSync).ConfigureAwait(false);
            throw;
        }

        if (!added)
        {
            RollbackPlayer();
            await this.TrySaveBestEffortAsync(player, requireSync).ConfigureAwait(false);
            result.Error = "listingCapReached";
            result.Success = false;
            return;
        }

        player.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(originalSlot));
        if (cfg.ListingZenFee > 0)
        {
            player.Show<IUpdateMoneyPlugIn>(x => x.UpdateMoneyAsync());
        }

        result.Success = true;
        return;

        void RollbackPlayer()
        {
            inventory.TryAddItem(originalSlot, item);
            if (cfg.ListingZenFee > 0)
            {
                player.TryAddMoney((int)Math.Min(int.MaxValue, cfg.ListingZenFee));
            }
        }
    }

    private ValueTask CreateListingAtSlotCoreAsync(Player player, byte slot, string currency, long price, MarketOpResult result, bool requireSync)
    {
        result.Error = string.Empty;
        if (slot < StorageLayout.Inventory.SingleSlotCount)
        {
            result.Error = "equipmentSlot";
            result.Success = false;
            return default;
        }

        if (player.Inventory is not Storage inventory)
        {
            result.Error = "noInventory";
            result.Success = false;
            return default;
        }

        if (inventory.GetItem(slot) is not { Definition: { } def } item)
        {
            result.Error = "itemNotFound";
            result.Success = false;
            return default;
        }

        return this.CreateListingForItemCoreAsync(player, inventory, item, def.Group, def.Number, item.Level, currency, price, result, requireSync);
    }

    private ValueTask CreateListingCoreAsync(Player player, byte group, short number, byte level, string currency, long price, MarketOpResult result, bool requireSync)
    {
        result.Error = string.Empty;
        var cfg = this.Configuration ?? new MarketConfiguration();
        if (player.Account is null || player.SelectedCharacter is null || price <= 0)
        {
            result.Error = "invalid";
            result.Success = false;
            return default;
        }

        if (cfg.SafeZoneOnly && !player.IsInSafezone)
        {
            result.Error = "safeZoneOnly";
            result.Success = false;
            return default;
        }

        if (player.HasOfferedItems)
        {
            result.Error = "tradeOrChaosOpen";
            result.Success = false;
            return default;
        }

        if (player.SavesDisabled)
        {
            result.Error = "savesDisabled";
            result.Success = false;
            return default;
        }

        var itemCode = $"{group}:{number}";
        if (cfg.BannedItems.Contains(itemCode, StringComparer.OrdinalIgnoreCase))
        {
            result.Error = "bannedItem";
            result.Success = false;
            return default;
        }

        if (player.Inventory is not Storage inventory)
        {
            result.Error = "noInventory";
            result.Success = false;
            return default;
        }

        var matching = inventory.Items
            .Where(i => i.ItemSlot >= StorageLayout.Inventory.SingleSlotCount && i.Definition?.Group == group && i.Definition?.Number == number && i.Level == level)
            .OrderBy(i => i.ItemSlot)
            .ToList();
        if (matching.Count == 0)
        {
            result.Error = "itemNotFound";
            result.Success = false;
            return default;
        }

        var safety = AccountSafetyPlugIn.Find(player.GameContext);
        var item = matching.FirstOrDefault(i =>
            i.ExpiresAtUtc is null
            && !player.GameContext.Restrictions.IsBound(i)
            && (safety is null || !safety.IsItemLocked(player, i)));
        if (item is null)
        {
            result.Error = matching.Any(i => i.ExpiresAtUtc is not null) ? "timedItem"
                : matching.Any(player.GameContext.Restrictions.IsBound) ? "boundItem"
                : "itemLocked";
            result.Success = false;
            return default;
        }

        return this.CreateListingForItemCoreAsync(player, inventory, item, group, number, level, currency, price, result, requireSync);
    }

    private async ValueTask PayAccessCoreAsync(Player player, bool isBuyer, MarketOpResult result, bool requireSync)
    {
        result.Error = string.Empty;
        var cfg = this.Configuration ?? new MarketConfiguration();
        if (player.Account is not { } account)
        {
            result.Error = "invalid";
            result.Success = false;
            return;
        }

        if (player.SavesDisabled)
        {
            result.Error = "savesDisabled";
            result.Success = false;
            return;
        }

        if (player.HasOfferedItems)
        {
            result.Error = "tradeOrChaosOpen";
            result.Success = false;
            return;
        }

        var fee = Math.Max(0, isBuyer ? cfg.BuyerAccessFee : cfg.AccessFee);
        var current = this.StateStore.Read<MarketState>(cfg.FileName, SectionKey);
        if (current is not null && (isBuyer
                ? (current.BuyerAccessPaid.Contains(account.LoginName) || current.SellerAccessPaid.Contains(account.LoginName))
                : current.SellerAccessPaid.Contains(account.LoginName)))
        {
            result.Success = true;
            return;
        }

        if (fee > 0 && !account.TryPay(cfg.AccessFeeCoinType, fee))
        {
            result.Error = "notEnoughCoins";
            result.Success = false;
            return;
        }

        try
        {
            if (fee > 0 && !await this.SavePlayerBeforeStateWriteAsync(player, requireSync).ConfigureAwait(false))
            {
                account.TryChangeCoins(cfg.AccessFeeCoinType, fee, out _);
                result.Error = "saveFailed";
                result.Success = false;
                return;
            }
        }
        catch
        {
            if (fee > 0)
            {
                account.TryChangeCoins(cfg.AccessFeeCoinType, fee, out _);
            }

            throw;
        }

        this.StateStore.Update<MarketState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var state = existing ?? new MarketState();
                if (isBuyer)
                {
                    state.BuyerAccessPaid.Add(account.LoginName);
                }
                else
                {
                    state.SellerAccessPaid.Add(account.LoginName);
                    state.BuyerAccessPaid.Add(account.LoginName);
                }

                return state;
            });
        result.Success = true;
        return;
    }

    private async ValueTask BuyListingCoreAsync(Player buyer, string listingId, MarketOpResult result, bool requireSync)
    {
        result.Error = string.Empty;
        var cfg = this.Configuration ?? new MarketConfiguration();
        if (buyer.Account is not { } account || string.IsNullOrWhiteSpace(listingId))
        {
            result.Error = "invalid";
            result.Success = false;
            return;
        }

        if (cfg.SafeZoneOnly && !buyer.IsInSafezone)
        {
            result.Error = "safeZoneOnly";
            result.Success = false;
            return;
        }

        if (buyer.HasOfferedItems)
        {
            result.Error = "tradeOrChaosOpen";
            result.Success = false;
            return;
        }

        if (buyer.SavesDisabled)
        {
            result.Error = "savesDisabled";
            result.Success = false;
            return;
        }

        if (buyer.Inventory is not Storage inventory)
        {
            result.Error = "noInventory";
            result.Success = false;
            return;
        }

        var now = buyer.GameContext.Clock.UtcNow;
        var snapshot = this.StateStore.Read<MarketState>(cfg.FileName, SectionKey);
        var target = snapshot?.Listings.FirstOrDefault(l => string.Equals(l.Id, listingId.Trim(), StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            result.Error = "notFound";
            result.Success = false;
            return;
        }

        if (target.ExpiresAtUtc <= now)
        {
            result.Error = "expired";
            result.Success = false;
            return;
        }

        if (string.Equals(target.SellerLogin, account.LoginName, StringComparison.OrdinalIgnoreCase))
        {
            result.Error = "ownListing";
            result.Success = false;
            return;
        }

        if (cfg.BuyerAccessFee > 0 && (snapshot is null || (!snapshot.BuyerAccessPaid.Contains(account.LoginName) && !snapshot.SellerAccessPaid.Contains(account.LoginName))))
        {
            result.Error = "buyerAccessRequired";
            result.Success = false;
            return;
        }

        if (!IsCurrencyAllowed(cfg, target.Currency, out _))
        {
            result.Error = "currencyDisabled";
            result.Success = false;
            return;
        }

        var itemDef = target.ItemSnapshot?.FindDefinition(buyer.GameContext)
            ?? buyer.GameContext.Configuration.Items.FirstOrDefault(i => i.Group == target.Group && i.Number == target.Number);
        if (itemDef is null)
        {
            result.Error = "itemNotFound";
            result.Success = false;
            return;
        }

        var probe = new TemporaryItem { Definition = itemDef, Level = target.Level };
        if (inventory.CheckInvSpace(probe) is not { } freeSlot)
        {
            result.Error = "noSpace";
            result.Success = false;
            return;
        }

        var isZen = string.Equals(target.Currency, "Zen", StringComparison.OrdinalIgnoreCase);
        CashShopCoinType? coinType = TryParseCoinType(target.Currency);
        if (!isZen && coinType is null)
        {
            result.Error = "unsupportedCurrency";
            result.Success = false;
            return;
        }

        if (target.Price > int.MaxValue)
        {
            result.Error = "priceOutOfRange";
            result.Success = false;
            return;
        }

        var price = (int)target.Price;
        if (isZen ? buyer.Money < price : account.GetCoins(coinType!.Value) < price)
        {
            result.Error = isZen ? "notEnoughZen" : "notEnoughCoins";
            result.Success = false;
            return;
        }

        MarketListing? removed = null;
        var netPayout = this.ComputeNetPayout(buyer.GameContext, cfg, target);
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
                else
                {
                    AddPendingCoin(state, match.SellerLogin, coinType!.Value, netPayout);
                }

                return state;
            });

        if (removed is null)
        {
            result.Error = "notFound";
            result.Success = false;
            return;
        }

        var paid = isZen ? buyer.TryRemoveMoney(price) : account.TryPay(coinType!.Value, price);
        if (!paid)
        {
            RestoreListing();
            result.Error = isZen ? "notEnoughZen" : "notEnoughCoins";
            result.Success = false;
            return;
        }

        var item = buyer.PersistenceContext.CreateNew<Item>();
        if (removed.ItemSnapshot is { } itemSnap)
        {
            itemSnap.Restore(item, itemDef, buyer.PersistenceContext);
        }
        else
        {
            item.Definition = itemDef;
            item.Level = removed.Level;
            item.Durability = item.IsStackable() ? 1 : itemDef.Durability;
        }

        item.ItemSlot = freeSlot;
        if (!inventory.TryAddItem(freeSlot, item))
        {
            RefundBuyer();
            RestoreListing();
            await this.DeleteItemBestEffortAsync(buyer, item, requireSync).ConfigureAwait(false);
            result.Error = "noSpace";
            result.Success = false;
            return;
        }

        try
        {
            if (!await this.SavePlayerBeforeStateWriteAsync(buyer, requireSync).ConfigureAwait(false))
            {
                inventory.TryRemoveItem(item);
                await this.DeleteItemBestEffortAsync(buyer, item, requireSync).ConfigureAwait(false);
                RefundBuyer();
                RestoreListing();
                result.Error = "saveFailed";
                result.Success = false;
                return;
            }
        }
        catch
        {
            inventory.TryRemoveItem(item);
            await this.DeleteItemBestEffortAsync(buyer, item, requireSync).ConfigureAwait(false);
            RefundBuyer();
            RestoreListing();
            throw;
        }

        buyer.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(item));
        if (isZen)
        {
            buyer.Show<IUpdateMoneyPlugIn>(x => x.UpdateMoneyAsync());
        }

        result.Success = true;
        return;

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
                    else
                    {
                        SubtractPendingCoin(state, removed.SellerLogin, coinType!.Value, netPayout);
                    }

                    return state;
                });
        }
    }

    private async ValueTask CancelListingCoreAsync(Player seller, string listingId, MarketOpResult result, bool requireSync)
    {
        result.Error = string.Empty;
        var cfg = this.Configuration ?? new MarketConfiguration();
        if (seller.Account is not { } account || string.IsNullOrWhiteSpace(listingId))
        {
            result.Error = "invalid";
            result.Success = false;
            return;
        }

        if (cfg.SafeZoneOnly && !seller.IsInSafezone)
        {
            result.Error = "safeZoneOnly";
            result.Success = false;
            return;
        }

        if (seller.HasOfferedItems)
        {
            result.Error = "tradeOrChaosOpen";
            result.Success = false;
            return;
        }

        if (seller.SavesDisabled)
        {
            result.Error = "savesDisabled";
            result.Success = false;
            return;
        }

        if (seller.Inventory is not Storage inventory)
        {
            result.Error = "noInventory";
            result.Success = false;
            return;
        }

        var snapshot = this.StateStore.Read<MarketState>(cfg.FileName, SectionKey);
        var target = snapshot?.Listings.FirstOrDefault(l => string.Equals(l.Id, listingId.Trim(), StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            result.Error = "notFound";
            result.Success = false;
            return;
        }

        if (!string.Equals(target.SellerLogin, account.LoginName, StringComparison.OrdinalIgnoreCase))
        {
            result.Error = "notOwner";
            result.Success = false;
            return;
        }

        var itemDef = target.ItemSnapshot?.FindDefinition(seller.GameContext)
            ?? seller.GameContext.Configuration.Items.FirstOrDefault(i => i.Group == target.Group && i.Number == target.Number);
        if (itemDef is null)
        {
            result.Error = "itemNotFound";
            result.Success = false;
            return;
        }

        var probe = new TemporaryItem { Definition = itemDef, Level = target.Level };
        if (inventory.CheckInvSpace(probe) is not { } freeSlot)
        {
            result.Error = "noSpace";
            result.Success = false;
            return;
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
            result.Error = "notFound";
            result.Success = false;
            return;
        }

        var item = seller.PersistenceContext.CreateNew<Item>();
        if (removed.ItemSnapshot is { } itemSnap)
        {
            itemSnap.Restore(item, itemDef, seller.PersistenceContext);
        }
        else
        {
            item.Definition = itemDef;
            item.Level = removed.Level;
            item.Durability = item.IsStackable() ? 1 : itemDef.Durability;
        }

        item.ItemSlot = freeSlot;
        if (!inventory.TryAddItem(freeSlot, item))
        {
            await this.DeleteItemBestEffortAsync(seller, item, requireSync).ConfigureAwait(false);
            RestoreListing();
            result.Error = "noSpace";
            result.Success = false;
            return;
        }

        try
        {
            if (!await this.SavePlayerBeforeStateWriteAsync(seller, requireSync).ConfigureAwait(false))
            {
                inventory.TryRemoveItem(item);
                await this.DeleteItemBestEffortAsync(seller, item, requireSync).ConfigureAwait(false);
                RestoreListing();
                result.Error = "saveFailed";
                result.Success = false;
                return;
            }
        }
        catch
        {
            inventory.TryRemoveItem(item);
            await this.DeleteItemBestEffortAsync(seller, item, requireSync).ConfigureAwait(false);
            RestoreListing();
            throw;
        }

        seller.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(item));
        result.Success = true;
        return;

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

    private async ValueTask ClaimPendingCoreAsync(Player player, MarketOpResult result, bool requireSync)
    {
        result.ClaimedZen = 0;
        result.ClaimedCoins = new PendingCoinBalance();
        result.Error = string.Empty;
        var cfg = this.Configuration ?? new MarketConfiguration();
        if (player.Account is not { } account)
        {
            result.Error = "invalid";
            result.Success = false;
            return;
        }

        if (player.HasOfferedItems)
        {
            result.Error = "tradeOrChaosOpen";
            result.Success = false;
            return;
        }

        if (player.SavesDisabled)
        {
            result.Error = "savesDisabled";
            result.Success = false;
            return;
        }

        long takenZen = 0;
        var takenCoins = new PendingCoinBalance();
        this.StateStore.Update<MarketState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var state = existing ?? new MarketState();
                var pendingZen = state.PendingZenByAccount.GetValueOrDefault(account.LoginName);
                if (pendingZen > 0)
                {
                    var zenHeadroom = Math.Max(0L, (long)int.MaxValue - player.Money);
                    takenZen = Math.Min(pendingZen, zenHeadroom);
                    if (takenZen > 0)
                    {
                        var remainingZen = pendingZen - takenZen;
                        if (remainingZen == 0)
                        {
                            state.PendingZenByAccount.Remove(account.LoginName);
                        }
                        else
                        {
                            state.PendingZenByAccount[account.LoginName] = remainingZen;
                        }
                    }
                }

                if (state.PendingCoinsByAccount.TryGetValue(account.LoginName, out var coins))
                {
                    takenCoins = new PendingCoinBalance
                    {
                        WCoinC = TakeCoin(coins.WCoinC, account.WCoinC, v => coins.WCoinC = v),
                        WCoinP = TakeCoin(coins.WCoinP, account.WCoinP, v => coins.WCoinP = v),
                        GoblinPoints = TakeCoin(coins.GoblinPoints, account.GoblinPoints, v => coins.GoblinPoints = v),
                    };
                    if (coins.WCoinC == 0 && coins.WCoinP == 0 && coins.GoblinPoints == 0)
                    {
                        state.PendingCoinsByAccount.Remove(account.LoginName);
                    }
                }

                return state;
            });

        if (takenZen <= 0 && takenCoins.WCoinC <= 0 && takenCoins.WCoinP <= 0 && takenCoins.GoblinPoints <= 0)
        {
            result.Error = "nothingToClaim";
            result.Success = false;
            return;
        }

        if (takenZen > 0 && !player.TryAddMoney((int)takenZen))
        {
            RefundPending(takenZen, takenCoins);
            result.Error = "zenCapReached";
            result.Success = false;
            return;
        }

        var addedWc = 0;
        var addedWp = 0;
        var addedGp = 0;
        if (takenCoins.WCoinC > 0)
        {
            account.TryChangeCoins(CashShopCoinType.WCoinC, (int)takenCoins.WCoinC, out addedWc);
        }

        if (takenCoins.WCoinP > 0)
        {
            account.TryChangeCoins(CashShopCoinType.WCoinP, (int)takenCoins.WCoinP, out addedWp);
        }

        if (takenCoins.GoblinPoints > 0)
        {
            account.TryChangeCoins(CashShopCoinType.GoblinPoints, (int)takenCoins.GoblinPoints, out addedGp);
        }

        try
        {
            if (!await this.SavePlayerBeforeStateWriteAsync(player, requireSync).ConfigureAwait(false))
            {
                RollbackBalances();
                RefundPending(takenZen, takenCoins);
                result.Error = "saveFailed";
                result.Success = false;
                return;
            }
        }
        catch
        {
            RollbackBalances();
            RefundPending(takenZen, takenCoins);
            throw;
        }

        result.ClaimedZen = takenZen;
        result.ClaimedCoins = new PendingCoinBalance { WCoinC = addedWc, WCoinP = addedWp, GoblinPoints = addedGp };
        if (takenZen > 0)
        {
            player.Show<IUpdateMoneyPlugIn>(x => x.UpdateMoneyAsync());
        }

        result.Success = true;
        return;

        static long TakeCoin(long pending, int current, Action<long> setRemaining)
        {
            if (pending <= 0)
            {
                return 0;
            }

            var headroom = Math.Max(0L, (long)int.MaxValue - current);
            var take = Math.Min(pending, headroom);
            setRemaining(pending - take);
            return take;
        }

        void RollbackBalances()
        {
            if (takenZen > 0)
            {
                player.TryRemoveMoney((int)takenZen);
            }

            if (addedWc > 0)
            {
                account.TryChangeCoins(CashShopCoinType.WCoinC, -addedWc, out _);
            }

            if (addedWp > 0)
            {
                account.TryChangeCoins(CashShopCoinType.WCoinP, -addedWp, out _);
            }

            if (addedGp > 0)
            {
                account.TryChangeCoins(CashShopCoinType.GoblinPoints, -addedGp, out _);
            }
        }

        void RefundPending(long zenAmount, PendingCoinBalance coinAmounts)
        {
            this.StateStore.Update<MarketState>(
                cfg.FileName,
                SectionKey,
                existing =>
                {
                    var state = existing ?? new MarketState();
                    if (zenAmount > 0)
                    {
                        state.PendingZenByAccount[account.LoginName] = state.PendingZenByAccount.GetValueOrDefault(account.LoginName) + zenAmount;
                    }

                    if (coinAmounts.WCoinC > 0)
                    {
                        AddPendingCoin(state, account.LoginName, CashShopCoinType.WCoinC, coinAmounts.WCoinC);
                    }

                    if (coinAmounts.WCoinP > 0)
                    {
                        AddPendingCoin(state, account.LoginName, CashShopCoinType.WCoinP, coinAmounts.WCoinP);
                    }

                    if (coinAmounts.GoblinPoints > 0)
                    {
                        AddPendingCoin(state, account.LoginName, CashShopCoinType.GoblinPoints, coinAmounts.GoblinPoints);
                    }

                    return state;
                });
        }
    }

    private async ValueTask<bool> SavePlayerBeforeStateWriteAsync(Player player, bool requireSync = false)
    {
        if (player.SavesDisabled)
        {
            return false;
        }

        if (this.SavePlayer is { } customSave)
        {
            return customSave(player);
        }

        var saveTask = player.SaveProgressAsync();
        if (requireSync && !saveTask.IsCompletedSuccessfully)
        {
            throw new InvalidOperationException("Asynchronous persistence requires using the *Async method overload.");
        }

        return await saveTask.ConfigureAwait(false);
    }

    private async ValueTask DeleteItemBestEffortAsync(Player player, Item item, bool requireSync = false)
    {
        try
        {
            var deleteTask = player.PersistenceContext.DeleteAsync(item);
            if (!deleteTask.IsCompletedSuccessfully && !requireSync)
            {
                await deleteTask.ConfigureAwait(false);
            }
        }
#pragma warning disable CA1031 // Rollback error must not mask the original market result.
        catch
#pragma warning restore CA1031
        {
        }
    }

    private async ValueTask TrySaveBestEffortAsync(Player player, bool requireSync = false)
    {
        try
        {
            _ = await this.SavePlayerBeforeStateWriteAsync(player, requireSync).ConfigureAwait(false);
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

        public Dictionary<string, PendingCoinBalance> PendingCoinsByAccount { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public List<string> History { get; set; } = [];
    }

    public sealed class PendingCoinBalance
    {
        public long WCoinC { get; set; }

        public long WCoinP { get; set; }

        public long GoblinPoints { get; set; }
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
        public MarketItemSnapshot? ItemSnapshot { get; set; }
    }

    private sealed class MarketOpResult
    {
        public bool Success { get; set; }

        public string Error { get; set; } = string.Empty;

        public long ClaimedZen { get; set; }

        public PendingCoinBalance ClaimedCoins { get; set; } = new();
    }
}
