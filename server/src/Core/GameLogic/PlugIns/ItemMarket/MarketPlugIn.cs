// <copyright file="MarketPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemMarket;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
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

        if (player.BackupInventory is not null)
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
