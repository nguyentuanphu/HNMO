// <copyright file="BotStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using System.Text.Json;
using System.Text.Json.Serialization;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.FunMode;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using HNMO.Persistence;

/// <summary>
/// The personal store of a bot (see <see cref="BotConfiguration.PersonalStores"/>): simple gear which monsters dropped, for
/// zen. After its own shopping in town, the bot opens the store for a while.
/// </summary>
/// <remarks>
/// Nobody may gain from it: the price is at least what a merchant asks, and always clearly more than any merchant pays
/// (<see cref="GetPrice"/>). Only gear of which no mix makes more is sold (<see cref="IsWare"/>), and only what a monster
/// dropped: the bot puts it into its store right after it picked it up, so everything in there is of that kind.
/// </remarks>
internal sealed class BotStore
{
    /// <summary>The number of items in a store.</summary>
    internal const int MaximumWares = 4;

    /// <summary>The highest level of an item.</summary>
    internal const int MaximumItemLevel = 3;

    /// <summary>The number of open stores of bots around a place, until another bot goes on without opening its own.</summary>
    internal const int MaximumStoresAround = 3;

    /// <summary>How long a store stays open.</summary>
    internal static readonly TimeSpan OpenDuration = TimeSpan.FromMinutes(10);

    /// <summary>The time from the end of a sale to the next one.</summary>
    internal static readonly TimeSpan Pause = TimeSpan.FromHours(2);

    internal const string DailyPurchaseFeatureKey = "bot_store_daily_purchases";

    internal const string BotSoldItemsFeatureKey = "bot_store_sold_items";

    internal const int MaximumSpecialPurchasesPerDayPerAccount = 1;

    internal const int MaximumSpecialPurchasesPerDayPerSeason = 3;

    private const int StoresAroundRange = 15;

    private const int MaxCommitRetries = 16;

    private static readonly ItemPriceCalculator PriceCalculator = new();

    private static readonly MoveItemAction MoveAction = new();

    private static readonly OpenStoreAction OpenAction = new();

    private static readonly CloseStoreAction CloseAction = new();

    private static readonly string[] Names =
    [
        "cheap gear",
        "gear for beginners",
        "selling my finds",
        "low prices",
        "Đồ rẻ cho người mới",
        "Bán đồ rẻ",
        "Đồ nhặt được",
        "Thanh lý đồ cũ",
        "Đồ tân thủ giá rẻ",
        "Bán ngọc & đồ nhặt",
    ];

    private readonly OfflinePlayer _bot;

    private readonly TimeProvider _timeProvider;

    private DateTimeOffset _openUntil;

    private DateTimeOffset _nextOpening;

    /// <summary>
    /// Initializes a new instance of the <see cref="BotStore"/> class.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="timeProvider">The time provider.</param>
    public BotStore(OfflinePlayer bot, TimeProvider timeProvider)
    {
        this._bot = bot;
        this._timeProvider = timeProvider;
    }

    /// <summary>
    /// Determines whether an item may be sold by a bot: simple gear (up to +3, at most 1 excellent option) or single
    /// Bless/Soul/Chaos jewels from real drops, allowed in the current realm.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c>, if a bot may sell it.</returns>
    public static bool IsWare(Item item)
    {
        if (item.Definition is not { IsActive: true, IsPersonalStoreSellable: true, IsBoundToCharacter: false } definition
            || GiftItemRegistry.IsBound(item.Serial)
            || FunCloneTag.IsFunClone(item))
        {
            return false;
        }

        if (IsSingleTradableJewel(definition, item))
        {
            return true;
        }

        var excellentCount = item.ItemOptions.Count(o => o.ItemOption?.OptionType == ItemOptionTypes.Excellent);
        return item.Level <= MaximumItemLevel
               && RefineStoneCrafting.IsTooSimple(definition)
               && item.SocketCount == 0
               && item.ItemSetGroups.All(set => set.AncientSetDiscriminator == 0)
               && excellentCount <= 1
               && item.ItemOptions.All(option => option.ItemOption?.OptionType is { } type
                   && (type == ItemOptionTypes.Luck || type == ItemOptionTypes.Option || type == ItemOptionTypes.Excellent));
    }

    /// <summary>
    /// Gets the price for which a bot sells an item: at least what a merchant asks, at least a tenth more than a
    /// merchant pays, and at least the per-jewel host price when applicable.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="configuration">Optional bot configuration for per-jewel prices.</param>
    /// <returns>The price in zen.</returns>
    public static long GetPrice(Item item, BotConfiguration? configuration = null)
    {
        var basePrice = Math.Max(PriceCalculator.CalculateFinalBuyingPrice(item), GetMinimumPrice(item));
        var jewelFloor = GetHostJewelFloor(item.Definition, configuration);
        return Math.Max(basePrice, jewelFloor);
    }

    /// <summary>
    /// Gets the lowest price for which a bot gives an item away: a tenth more than the merchants pay for it.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns>The price in zen.</returns>
    public static long GetMinimumPrice(Item item)
    {
        var merchantPays = Math.Max(PriceCalculator.CalculateSellingPrice(item), PriceCalculator.CalculateSellingPrice(item, item.Durability()));
        return merchantPays + (merchantPays / 10) + 1;
    }

    /// <summary>
    /// Determines whether the bot picks up an item to sell it.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="drop">The item on the ground.</param>
    /// <returns><c>true</c>, if it does.</returns>
    public static bool Wants(OfflinePlayer player, DroppedItem drop)
        => drop.IsMonsterDrop
           && player.Account?.IsBot == true
           && player.ShopStorage is { StoreOpen: false } store
           && IsWare(drop.Item)
           && GetConfiguration(player) is not null
           && store.Items.Count() < MaximumWares
           && store.CheckInvSpace(drop.Item) is not null;

    /// <summary>
    /// Puts an item which the bot just picked up into its store.
    /// </summary>
    /// <param name="player">The bot.</param>
    /// <param name="drop">The item which was on the ground.</param>
    /// <returns>The task.</returns>
    public static async ValueTask KeepAsync(OfflinePlayer player, DroppedItem drop)
    {
        // The pickup sets the slot of the item, and the item in the bag keeps the serial of the drop.
        if (player.Inventory?.GetItem(drop.Item.ItemSlot) is { } item
            && item.Serial == drop.Item.Serial
            && item.Serial != Guid.Empty
            && player.ShopStorage?.CheckInvSpace(item) is { } slot)
        {
            await MoveAction.MoveItemAsync(player, item.ItemSlot, Storages.Inventory, (byte)slot, Storages.PersonalStore).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Determines whether an item is a special ware (Jewel of Bless/Soul/Chaos or Excellent item) subject to stricter
    /// daily caps (1/day per account, 3/day per season).
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c> if special.</returns>
    public static bool IsSpecialWare(Item? item)
        => item?.Definition is { } def
           && (IsSingleTradableJewel(def, item)
               || item.ItemOptions.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.Excellent));

    /// <summary>
    /// Begins the purchase of an item from the store of a bot, backed by a versioned state row so the daily limit is
    /// shared across processes and restarts.
    /// </summary>
    /// <param name="seller">The seller.</param>
    /// <param name="buyer">The buyer.</param>
    /// <param name="timeProvider">The time provider, for tests.</param>
    /// <param name="backendOverride">Optional state backend override, for tests.</param>
    /// <param name="item">Optional item being bought (used to enforce 1/day account and 3/day season caps on jewels and Excellent items).</param>
    /// <returns>The purchase; <c>null</c>, if the seller is no bot.</returns>
    public static Purchase? BeginPurchase(
        Player seller,
        Player buyer,
        TimeProvider? timeProvider = null,
        IHnmoPlayerStateRowBackend? backendOverride = null,
        Item? item = null)
    {
        if (seller.Account?.IsBot != true)
        {
            return null;
        }

        if (GetConfiguration(seller) is not { } configuration || buyer.Account is not { } account)
        {
            return new Purchase(seller, null, [], default, 0, false, null);
        }

        var utcNow = (timeProvider ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utcNow, buyer.GameContext.ServerTimeZone));
        var maximum = Math.Max(0, configuration.MaximumPurchasesPerDay);
        var id = account.GetId();
        var reservedScopes = new List<string>();
        IHnmoVersionedRowBackend? usedBackend = null;

        try
        {
            HnmoStateOwnership.EnsureFeatureWritableHere(DailyPurchaseFeatureKey);
            var backend = backendOverride ?? HnmoPlayerStateRowStoreRegistry.GetBackend(
                HnmoStateStore.ResolveStateFilePath(HnmoStateStore.StateFileName) ?? System.IO.Path.GetFullPath(HnmoStateStore.StateFileName));
            if (backend is not IHnmoVersionedRowBackend versioned)
            {
                return new Purchase(seller, null, [], today, maximum, false, null);
            }

            usedBackend = versioned;
            var accountScope = BuildScopeId(id);
            if (!TryIncrementQuota(versioned, accountScope, today, maximum, utcNow))
            {
                return new Purchase(seller, null, [], today, maximum, false, null);
            }

            reservedScopes.Add(accountScope);

            if (IsSpecialWare(item))
            {
                var specialAccountScope = BuildSpecialAccountScopeId(id);
                if (!TryIncrementQuota(versioned, specialAccountScope, today, MaximumSpecialPurchasesPerDayPerAccount, utcNow))
                {
                    ReleaseScopes(versioned, reservedScopes, today);
                    return new Purchase(seller, null, [], today, MaximumSpecialPurchasesPerDayPerAccount, false, null);
                }

                reservedScopes.Add(specialAccountScope);

                var specialSeasonScope = BuildSpecialSeasonScopeId();
                if (!TryIncrementQuota(versioned, specialSeasonScope, today, MaximumSpecialPurchasesPerDayPerSeason, utcNow))
                {
                    ReleaseScopes(versioned, reservedScopes, today);
                    return new Purchase(seller, null, [], today, MaximumSpecialPurchasesPerDayPerSeason, false, null, isSeasonSoldOut: true);
                }

                reservedScopes.Add(specialSeasonScope);
            }

            return new Purchase(seller, id, reservedScopes, today, maximum, true, versioned);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning($"BotStore: failed to reserve daily purchase ({ex.GetType().Name}: {ex.Message}).");
            if (reservedScopes.Count > 0 && usedBackend is not null)
            {
                ReleaseScopes(usedBackend, reservedScopes, today);
            }
        }

        return new Purchase(seller, null, [], today, maximum, false, null);
    }

    /// <summary>
    /// Opens the store, if the bot has something to sell and nothing better to do. It has to stand in the safezone.
    /// </summary>
    /// <returns><c>true</c>, if the store is open now.</returns>
    public async ValueTask<bool> TryOpenAsync()
    {
        if (this._timeProvider.GetUtcNow() < this._nextOpening
            || GetConfiguration(this._bot) is not { } configuration
            || this._bot.Party is not null
            || this._bot.CurrentMap is not { } map
            || !this._bot.IsAtSafezone()
            || this._bot.ShopStorage is not { StoreOpen: false } store
            || !store.Items.Any())
        {
            return false;
        }

        var nearbyOpenBots = map.GetAttackablesInRange(this._bot.Position, StoresAroundRange)
            .OfType<OfflinePlayer>()
            .Where(player => player.Account?.IsBot == true && player.ShopStorage is { StoreOpen: true })
            .ToList();
        if (nearbyOpenBots.Count >= MaximumStoresAround)
        {
            return false;
        }

        // Move off gates or NPC/player cells to a nearby free walkable safezone cell before opening.
        if (IsCellBlockedForStore(map, this._bot, this._bot.Position))
        {
            if (FindFreeSafezoneCell(map, this._bot) is { } freeCell)
            {
                await this._bot.MoveAsync(freeCell).ConfigureAwait(false);
            }
            else
            {
                return false;
            }
        }

        var maxWares = GetNatureMaxWares(this._bot);
        var hasWares = false;
        var keptCount = 0;
        foreach (var item in store.Items.ToList())
        {
            // The prices are set anew each time: the host may have changed those of the merchants or jewels.
            var price = GetPrice(item, configuration);
            if (!IsWare(item) || price > int.MaxValue || keptCount >= maxWares)
            {
                // It goes back into the bag, so that it doesn't keep the store closed for ever. A full bag gets empty at
                // the next merchant, so the bot tries again later.
                if (this._bot.Inventory?.CheckInvSpace(item) is { } slot)
                {
                    await MoveAction.MoveItemAsync(this._bot, item.ItemSlot, Storages.PersonalStore, (byte)slot, Storages.Inventory).ConfigureAwait(false);
                }

                if (store.Items.Contains(item))
                {
                    return false;
                }

                continue;
            }

            item.SetStorePrice(new ShopPrice((int)price));
            hasWares = true;
            keptCount++;
        }

        if (!hasWares)
        {
            return false;
        }

        var usedNames = nearbyOpenBots
            .Select(b => b.SelectedCharacter?.StoreName)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var availableNames = Names.Where(n => !usedNames.Contains(n)).ToArray();
        var pool = availableNames.Length > 0 ? availableNames : Names;
        var storeName = pool[Rand.NextInt(0, pool.Length)];

        await OpenAction.OpenStoreAsync(this._bot, storeName).ConfigureAwait(false);
        this._openUntil = this._timeProvider.GetUtcNow() + GetNatureOpenDuration(this._bot);
        return store.StoreOpen;
    }

    /// <summary>
    /// Keeps the bot at its open store, and closes it when the time is over.
    /// </summary>
    /// <returns><c>true</c>, if the bot stays at its store.</returns>
    public async ValueTask<bool> StayAsync()
    {
        if (this._bot.ShopStorage is not { StoreOpen: true })
        {
            if (this._openUntil != default)
            {
                // Sold out.
                this._openUntil = default;
                this._nextOpening = this._timeProvider.GetUtcNow() + Pause;
            }

            return false;
        }

        if (this._timeProvider.GetUtcNow() < this._openUntil
            && this._bot.Party is null
            && this._bot.IsAtSafezone()
            && GetConfiguration(this._bot) is not null)
        {
            return true;
        }

        await CloseAction.CloseStoreAsync(this._bot).ConfigureAwait(false);
        this._openUntil = default;
        this._nextOpening = this._timeProvider.GetUtcNow() + GetNaturePause(this._bot);
        return false;
    }

    private static bool IsSingleTradableJewel(ItemDefinition definition, Item item)
        => item.Durability <= 1
           && ((definition.Group == 14 && (definition.Number == 13 || definition.Number == 14))
               || (definition.Group == 12 && definition.Number == 15));

    private static long GetHostJewelFloor(ItemDefinition? definition, BotConfiguration? configuration)
    {
        if (definition is null || configuration is null)
        {
            return 0;
        }

        if (definition.Group == 14 && definition.Number == 13)
        {
            return Math.Max(0, configuration.BlessStorePrice);
        }

        if (definition.Group == 14 && definition.Number == 14)
        {
            return Math.Max(0, configuration.SoulStorePrice);
        }

        if (definition.Group == 12 && definition.Number == 15)
        {
            return Math.Max(0, configuration.ChaosStorePrice);
        }

        return 0;
    }

    internal static TimeSpan GetNatureOpenDuration(Player bot, Random? random = null)
    {
        var rng = random ?? Random.Shared;
        return BotNature.Of(bot)?.Leaning switch
        {
            BotNature.Leanings.Talking => TimeSpan.FromMinutes(rng.Next(11, 16)),
            BotNature.Leanings.Fighting => TimeSpan.FromMinutes(rng.Next(7, 12)),
            BotNature.Leanings.Training => TimeSpan.FromMinutes(rng.Next(6, 10)),
            _ => TimeSpan.FromMinutes(rng.Next(6, 16)),
        };
    }

    private static TimeSpan GetNaturePause(Player bot)
        => BotNature.Of(bot)?.Leaning switch
        {
            BotNature.Leanings.Talking => TimeSpan.FromMinutes(90),
            BotNature.Leanings.Fighting => TimeSpan.FromMinutes(150),
            BotNature.Leanings.Training => TimeSpan.FromHours(3),
            _ => Pause,
        };

    private static int GetNatureMaxWares(Player bot)
        => BotNature.Of(bot)?.Leaning switch
        {
            BotNature.Leanings.Training => 2,
            BotNature.Leanings.Fighting => 3,
            _ => MaximumWares,
        };

    private static bool IsCellBlockedForStore(GameMap map, OfflinePlayer self, Point point)
    {
        if (!map.Terrain.WalkMap[point.X, point.Y] || !map.Terrain.SafezoneMap[point.X, point.Y])
        {
            return true;
        }

        if (map.Definition.EnterGates.Any(g => point.X >= g.X1 && point.X <= g.X2 && point.Y >= g.Y1 && point.Y <= g.Y2)
            || map.Definition.ExitGates.Any(g => point.X >= g.X1 && point.X <= g.X2 && point.Y >= g.Y1 && point.Y <= g.Y2))
        {
            return true;
        }

        return map.GetAttackablesInRange(point, 0).Any(obj => !ReferenceEquals(obj, self));
    }

    private static Point? FindFreeSafezoneCell(GameMap map, OfflinePlayer self)
    {
        var origin = self.Position;
        for (var radius = 1; radius <= 3; radius++)
        {
            for (var dx = -radius; dx <= radius; dx++)
            {
                for (var dy = -radius; dy <= radius; dy++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius)
                    {
                        continue;
                    }

                    var nx = origin.X + dx;
                    var ny = origin.Y + dy;
                    if (nx is < 0 or > byte.MaxValue || ny is < 0 or > byte.MaxValue)
                    {
                        continue;
                    }

                    var candidate = new Point((byte)nx, (byte)ny);
                    if (!IsCellBlockedForStore(map, self, candidate))
                    {
                        return candidate;
                    }
                }
            }
        }

        return null;
    }

    private static string BuildScopeId(Guid accountId)
    {
        var season = string.IsNullOrWhiteSpace(HnmoSeasonInstance.Current) ? "default" : HnmoSeasonInstance.Current.Trim();
        return $"{season}|{accountId:N}";
    }

    private static string BuildSpecialAccountScopeId(Guid accountId)
    {
        var season = string.IsNullOrWhiteSpace(HnmoSeasonInstance.Current) ? "default" : HnmoSeasonInstance.Current.Trim();
        return $"{season}|special|acc|{accountId:N}";
    }

    private static string BuildSpecialSeasonScopeId()
    {
        var season = string.IsNullOrWhiteSpace(HnmoSeasonInstance.Current) ? "default" : HnmoSeasonInstance.Current.Trim();
        return $"{season}|special|season";
    }

    private static bool TryIncrementQuota(
        IHnmoVersionedRowBackend versioned,
        string scopeId,
        DateOnly today,
        int maximum,
        DateTime utcNow)
    {
        for (var attempt = 0; attempt < MaxCommitRetries; attempt++)
        {
            var existing = versioned.FindVersioned(DailyPurchaseFeatureKey, scopeId);
            int currentCount;
            long? expectedVersion;
            if (existing is null)
            {
                currentCount = 0;
                expectedVersion = null;
            }
            else
            {
                if (!TryParsePayload(existing.Row.PayloadJson, out var payload))
                {
                    return false;
                }

                currentCount = payload.Day == today ? payload.Count : 0;
                expectedVersion = existing.Version;
            }

            if (currentCount >= maximum)
            {
                return false;
            }

            var nextJson = SerializePayload(today, currentCount + 1);
            if (versioned.TryCommit(
                    new HnmoVersionedWrite(new HnmoFeatureRow(DailyPurchaseFeatureKey, scopeId, nextJson, utcNow), expectedVersion),
                    [],
                    []))
            {
                return true;
            }
        }

        return false;
    }

    private static void ReleaseScopes(IHnmoVersionedRowBackend backend, IReadOnlyList<string> scopeIds, DateOnly day)
    {
        foreach (var scopeId in scopeIds)
        {
            try
            {
                for (var attempt = 0; attempt < MaxCommitRetries; attempt++)
                {
                    var existing = backend.FindVersioned(DailyPurchaseFeatureKey, scopeId);
                    if (existing is null || !TryParsePayload(existing.Row.PayloadJson, out var current))
                    {
                        break;
                    }

                    if (current.Day != day || current.Count <= 0)
                    {
                        break;
                    }

                    var nextJson = SerializePayload(current.Day, current.Count - 1);
                    if (backend.TryCommit(
                            new HnmoVersionedWrite(new HnmoFeatureRow(DailyPurchaseFeatureKey, scopeId, nextJson, DateTime.UtcNow), existing.Version),
                            [],
                            []))
                    {
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceWarning($"BotStore: failed to release daily purchase ({ex.GetType().Name}: {ex.Message}).");
            }
        }
    }

    internal static bool TryParsePayload(string json, out PurchaseQuotaPayload payload)
    {
        try
        {
            var parsed = JsonSerializer.Deserialize<PurchaseQuotaPayload>(json);
            if (parsed is not null && parsed.Count >= 0 && parsed.Day != default)
            {
                payload = parsed;
                return true;
            }
        }
        catch (JsonException)
        {
            // Handled by fail-closed caller.
        }

        payload = null!;
        return false;
    }

    internal static string SerializePayload(DateOnly day, int count)
        => JsonSerializer.Serialize(new PurchaseQuotaPayload { Day = day, Count = count });

    internal sealed class PurchaseQuotaPayload
    {
        [JsonPropertyName("day")]
        public DateOnly Day { get; set; }

        [JsonPropertyName("count")]
        public int Count { get; set; }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, byte> BotSoldItemIds = new();
    private static readonly object BotSoldLoadLock = new();
    private static volatile bool _botSoldItemsLoaded;

    private static IHnmoPlayerStateRowBackend GetRowBackend(IHnmoPlayerStateRowBackend? backendOverride = null)
        => backendOverride ?? HnmoPlayerStateRowStoreRegistry.GetBackend(
            HnmoStateStore.ResolveStateFilePath(HnmoStateStore.StateFileName) ?? System.IO.Path.GetFullPath(HnmoStateStore.StateFileName));

    private static bool EnsureBotSoldItemsLoaded(IHnmoPlayerStateRowBackend? backendOverride = null)
    {
        if (_botSoldItemsLoaded && backendOverride is null)
        {
            return true;
        }

        lock (BotSoldLoadLock)
        {
            if (_botSoldItemsLoaded && backendOverride is null)
            {
                return true;
            }

            try
            {
                var backend = GetRowBackend(backendOverride);
                foreach (var row in backend.LoadAll(BotSoldItemsFeatureKey))
                {
                    if (Guid.TryParse(row.ScopeId, out var serial) && serial != Guid.Empty)
                    {
                        BotSoldItemIds[serial] = 0;
                    }
                }

                if (backendOverride is null)
                {
                    _botSoldItemsLoaded = true;
                }

                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceWarning($"BotStore: failed to load bot-sold items ({ex.GetType().Name}: {ex.Message}).");
                return false;
            }
        }
    }

    /// <summary>Marks an item as sold by a bot store so it cannot be dismantled for jewels.</summary>
    /// <param name="item">The sold item.</param>
    /// <param name="backendOverride">Optional state backend override, for tests.</param>
    public static void MarkBotSoldItem(Item? item, IHnmoPlayerStateRowBackend? backendOverride = null)
    {
        if (item is null)
        {
            return;
        }

        var id = item.EnsureSerial();
        if (id == Guid.Empty)
        {
            return;
        }

        BotSoldItemIds[id] = 0;
        try
        {
            HnmoStateOwnership.EnsureFeatureWritableHere(BotSoldItemsFeatureKey);
            GetRowBackend(backendOverride).UpsertBatch(
                [new HnmoFeatureRow(BotSoldItemsFeatureKey, id.ToString("D"), "{}", DateTime.UtcNow)],
                []);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning($"BotStore: failed to persist bot-sold item ({ex.GetType().Name}: {ex.Message}).");
        }
    }

    /// <summary>Returns whether <paramref name="item"/> was bought from a bot store.</summary>
    /// <param name="item">The item.</param>
    /// <param name="backendOverride">Optional state backend override, for tests.</param>
    /// <returns><see langword="true"/> if bought from a bot store.</returns>
    public static bool IsBotSoldItem(Item? item, IHnmoPlayerStateRowBackend? backendOverride = null)
    {
        if (item is null)
        {
            return false;
        }

        var id = item.Serial ?? Guid.Empty;
        if (id == Guid.Empty)
        {
            return false;
        }

        if (!EnsureBotSoldItemsLoaded(backendOverride))
        {
            return true;
        }

        return BotSoldItemIds.ContainsKey(id);
    }

    /// <summary>Removes the bot-sold mark for <paramref name="item"/> once the item is gone.</summary>
    /// <param name="item">The item.</param>
    /// <param name="backendOverride">Optional state backend override, for tests.</param>
    public static void ClearBotSoldItem(Item? item, IHnmoPlayerStateRowBackend? backendOverride = null)
    {
        if (item?.Serial is not { } id || id == Guid.Empty)
        {
            return;
        }

        BotSoldItemIds.TryRemove(id, out _);
        try
        {
            HnmoStateOwnership.EnsureFeatureWritableHere(BotSoldItemsFeatureKey);
            GetRowBackend(backendOverride).UpsertBatch([], [(BotSoldItemsFeatureKey, id.ToString("D"))]);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning($"BotStore: failed to clear bot-sold item ({ex.GetType().Name}: {ex.Message}).");
        }
    }

    /// <summary>Clears the in-memory bot-sold cache (for tests simulating a restart).</summary>
    internal static void ResetBotSoldItemsCacheForTests()
    {
        lock (BotSoldLoadLock)
        {
            BotSoldItemIds.Clear();
            _botSoldItemsLoaded = false;
        }

        lock (StaleCleanupCursorLock)
        {
            _staleCleanupCursor = null;
        }
    }

    private static readonly TimeSpan StaleCleanupInterval = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan StaleMinAge = TimeSpan.FromMinutes(10);
    private const int StaleCleanupBatchSize = 100;
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IGameContext, System.Runtime.CompilerServices.StrongBox<long>> NextStaleCleanupTicksByContext = new();
    private static readonly object StaleCleanupCursorLock = new();
    private static (DateTime UpdatedAtUtc, string ScopeId)? _staleCleanupCursor;

    /// <summary>Periodically removes a bounded batch of <c>bot_store_sold_items</c> rows whose items no longer exist.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The number of deleted rows.</returns>
    public static async ValueTask<int> CleanupStaleBotSoldItemsIfDueAsync(IGameContext gameContext)
    {
        var box = NextStaleCleanupTicksByContext.GetOrCreateValue(gameContext);
        var nowTicks = DateTime.UtcNow.Ticks;
        var nextTicks = System.Threading.Interlocked.Read(ref box.Value);
        if (nowTicks < nextTicks
            || System.Threading.Interlocked.CompareExchange(ref box.Value, nowTicks + StaleCleanupInterval.Ticks, nextTicks) != nextTicks)
        {
            return 0;
        }

        using var context = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration);
        return await CleanupStaleBotSoldItemsAsync(
            (serials, ct) => context.GetExistingItemSerialsAsync(serials, ct),
            utcNow: DateTime.UtcNow).ConfigureAwait(false);
    }

    /// <summary>Removes at most <paramref name="maxBatch"/> stale <c>bot_store_sold_items</c> rows whose items no longer exist.</summary>
    /// <param name="getExistingSerials">Lookup returning existing item serials (or <see langword="null"/> if unsupported).</param>
    /// <param name="backendOverride">Optional state backend override, for tests.</param>
    /// <param name="maxBatch">Maximum rows to inspect per batch.</param>
    /// <param name="minAge">Minimum row age before pruning.</param>
    /// <param name="utcNow">Optional UTC timestamp.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of deleted rows.</returns>
    internal static async ValueTask<int> CleanupStaleBotSoldItemsAsync(
        Func<IReadOnlyCollection<Guid>, System.Threading.CancellationToken, ValueTask<IReadOnlySet<Guid>?>> getExistingSerials,
        IHnmoPlayerStateRowBackend? backendOverride = null,
        int maxBatch = StaleCleanupBatchSize,
        TimeSpan? minAge = null,
        DateTime? utcNow = null,
        System.Threading.CancellationToken cancellationToken = default)
    {
        if (maxBatch <= 0)
        {
            return 0;
        }

        try
        {
            HnmoStateOwnership.EnsureFeatureWritableHere(BotSoldItemsFeatureKey);
            var backend = GetRowBackend(backendOverride);
            var cutoff = (utcNow ?? DateTime.UtcNow) - (minAge ?? StaleMinAge);
            var ordered = backend.LoadAll(BotSoldItemsFeatureKey)
                .Where(r => r.UpdatedAtUtc <= cutoff && Guid.TryParse(r.ScopeId, out var s) && s != Guid.Empty)
                .OrderBy(r => r.UpdatedAtUtc)
                .ThenBy(r => r.ScopeId, StringComparer.Ordinal)
                .ToList();

            (DateTime UpdatedAtUtc, string ScopeId)? cursor;
            lock (StaleCleanupCursorLock)
            {
                cursor = _staleCleanupCursor;
            }

            var window = cursor is { } c
                ? ordered.Where(r => r.UpdatedAtUtc > c.UpdatedAtUtc
                    || (r.UpdatedAtUtc == c.UpdatedAtUtc && string.CompareOrdinal(r.ScopeId, c.ScopeId) > 0)).ToList()
                : ordered;

            if (window.Count == 0 && cursor is not null)
            {
                window = ordered;
            }

            var candidates = window
                .Take(maxBatch)
                .Select(r => (Row: r, Serial: Guid.Parse(r.ScopeId)))
                .ToList();

            if (candidates.Count == 0)
            {
                lock (StaleCleanupCursorLock)
                {
                    _staleCleanupCursor = null;
                }

                return 0;
            }

            var existing = await getExistingSerials(candidates.Select(c => c.Serial).ToArray(), cancellationToken).ConfigureAwait(false);
            if (existing is null)
            {
                return 0;
            }

            lock (StaleCleanupCursorLock)
            {
                _staleCleanupCursor = window.Count > maxBatch
                    ? (candidates[^1].Row.UpdatedAtUtc, candidates[^1].Row.ScopeId)
                    : null;
            }

            var deletes = new List<(string Feature, string ScopeId)>();
            foreach (var (row, serial) in candidates)
            {
                if (!existing.Contains(serial))
                {
                    deletes.Add((BotSoldItemsFeatureKey, row.ScopeId));
                    BotSoldItemIds.TryRemove(serial, out _);
                }
            }

            if (deletes.Count > 0)
            {
                backend.UpsertBatch([], deletes);
            }

            return deletes.Count;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning($"BotStore: failed to clean up stale bot-sold items ({ex.GetType().Name}: {ex.Message}).");
            return 0;
        }
    }

    private static BotConfiguration? GetConfiguration(Player player)
        => BotFeaturePlugIn.GetConfiguration(player.GameContext) is { PersonalStores: true } configuration ? configuration : null;

    /// <summary>
    /// The purchase of an item from the store of a bot.
    /// </summary>
    internal sealed class Purchase : IDisposable
    {
        private readonly Player _seller;

        private readonly Guid? _buyerAccount;

        private readonly IReadOnlyList<string> _scopeIds;

        private readonly DateOnly _day;

        private readonly IHnmoVersionedRowBackend? _backend;

        private bool _isCompleted;

        /// <summary>
        /// Initializes a new instance of the <see cref="Purchase"/> class.
        /// </summary>
        /// <param name="seller">The bot.</param>
        /// <param name="buyerAccount">The account of the buyer for which the purchase counts.</param>
        /// <param name="scopeIds">The versioned-row scope keys reserved for this purchase.</param>
        /// <param name="day">The day for which it counts.</param>
        /// <param name="maximumPerDay">The number of purchases which an account may make in a day.</param>
        /// <param name="isAllowed">Whether the purchase is allowed.</param>
        /// <param name="backend">The versioned-row backend.</param>
        public Purchase(
            Player seller,
            Guid? buyerAccount,
            IReadOnlyList<string> scopeIds,
            DateOnly day,
            int maximumPerDay,
            bool isAllowed,
            IHnmoVersionedRowBackend? backend,
            bool isSeasonSoldOut = false)
        {
            this._seller = seller;
            this._buyerAccount = buyerAccount;
            this._scopeIds = scopeIds;
            this._day = day;
            this.MaximumPerDay = maximumPerDay;
            this.IsAllowed = isAllowed;
            this._backend = backend;
            this.IsSeasonSoldOut = isSeasonSoldOut;
        }

        /// <summary>Gets a value indicating whether the purchase is allowed.</summary>
        public bool IsAllowed { get; }

        /// <summary>Gets the number of purchases which an account may make in a day.</summary>
        public int MaximumPerDay { get; }

        /// <summary>Gets a value indicating whether the season-wide daily cap for special wares was reached.</summary>
        public bool IsSeasonSoldOut { get; }

        /// <summary>
        /// Determines whether the bot gives the item away for the price. The merchants may pay more by now than at the
        /// opening of the store.
        /// </summary>
        /// <param name="item">The item.</param>
        /// <param name="price">The price.</param>
        /// <returns><c>true</c>, if it does.</returns>
        public bool IsPriceAllowed(Item item, ShopPrice price) => price.Kind == ShopPriceKind.Zen && IsWare(item) && price.Amount >= GetMinimumPrice(item);

        /// <summary>
        /// Completes the purchase. The zen leaves the game, except for what the bot needs itself.
        /// </summary>
        /// <param name="price">The price.</param>
        public void Complete(ShopPrice price)
        {
            this._isCompleted = true;
            if (this._seller is OfflinePlayer bot)
            {
                bot.PendingBotActions.Enqueue(() =>
                {
                    var surplus = Math.Min(price.Amount, bot.Money - BotShoppingHandler.GetTravelReserve(bot));
                    if (surplus > 0)
                    {
                        bot.TryRemoveMoney(surplus);
                    }

                    return ValueTask.CompletedTask;
                });
            }
        }

        /// <summary>
        /// Marks the daily slot as kept consumed (used when the save outcome is unknown so the slot is not refunded).
        /// </summary>
        public void KeepConsumed() => this._isCompleted = true;

        /// <inheritdoc />
        public void Dispose()
        {
            if (this._isCompleted || this._buyerAccount is null || this._scopeIds.Count == 0 || this._backend is null)
            {
                return;
            }

            ReleaseScopes(this._backend, this._scopeIds, this._day);
        }
    }
}
