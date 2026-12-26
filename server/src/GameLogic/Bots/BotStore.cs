// <copyright file="BotStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using System.Collections.Concurrent;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerShopCurrencies;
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

    private const int StoresAroundRange = 15;

    private static readonly ItemPriceCalculator PriceCalculator = new();

    private static readonly MoveItemAction MoveAction = new();

    private static readonly OpenStoreAction OpenAction = new();

    private static readonly CloseStoreAction CloseAction = new();

    private static readonly string[] Names = ["cheap gear", "gear for beginners", "selling my finds", "low prices", "do re cho nguoi moi", "ban do re"];

    /// <summary>
    /// The purchases of an account today. For the whole process, because the game servers of a season share their accounts.
    /// </summary>
    private static readonly ConcurrentDictionary<Guid, (DateOnly Day, int Count)> Purchases = new();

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
    /// Determines whether an item may be sold by a bot: simple gear which even the refinery refuses, without any option
    /// which makes it special.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c>, if a bot may sell it.</returns>
    public static bool IsWare(Item item)
        => item.Definition is { IsActive: true, IsPersonalStoreSellable: true, IsBoundToCharacter: false } definition
           && item.Level <= MaximumItemLevel
           && RefineStoneCrafting.IsTooSimple(definition)
           && item.SocketCount == 0
           && item.ItemSetGroups.All(set => set.AncientSetDiscriminator == 0)
           && item.ItemOptions.All(option => option.ItemOption?.OptionType is { } type && (type == ItemOptionTypes.Luck || type == ItemOptionTypes.Option))
           && !HNMO.Interfaces.GiftItemRegistry.IsBound(item.Serial);

    /// <summary>
    /// Gets the price for which a bot sells an item: what a merchant asks for it, but at least a tenth more than a
    /// merchant pays, for the item as it is and for the repaired one.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns>The price in zen.</returns>
    public static long GetPrice(Item item) => Math.Max(PriceCalculator.CalculateFinalBuyingPrice(item), GetMinimumPrice(item));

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
    /// Begins the purchase of an item from the store of a bot. It counts for the buyer until it is disposed without
    /// <see cref="Purchase.Complete"/>, so that purchases at the same time can't exceed the limit either.
    /// </summary>
    /// <param name="seller">The seller.</param>
    /// <param name="buyer">The buyer.</param>
    /// <param name="timeProvider">The time provider, for tests.</param>
    /// <returns>The purchase; <c>null</c>, if the seller is no bot.</returns>
    public static Purchase? BeginPurchase(Player seller, Player buyer, TimeProvider? timeProvider = null)
    {
        if (seller.Account?.IsBot != true)
        {
            return null;
        }

        if (GetConfiguration(seller) is not { } configuration || buyer.Account is not { } account)
        {
            return new Purchase(seller, null, default, 0, false);
        }

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc((timeProvider ?? TimeProvider.System).GetUtcNow().UtcDateTime, buyer.GameContext.ServerTimeZone));
        var maximum = Math.Max(0, configuration.MaximumPurchasesPerDay);
        var id = account.GetId();
        while (true)
        {
            var isKnown = Purchases.TryGetValue(id, out var current);
            var count = isKnown && current.Day == today ? current.Count : 0;
            if (count >= maximum)
            {
                return new Purchase(seller, null, today, maximum, false);
            }

            var next = (today, count + 1);
            if (isKnown ? Purchases.TryUpdate(id, next, current) : Purchases.TryAdd(id, next))
            {
                return new Purchase(seller, id, today, maximum, true);
            }
        }
    }

    /// <summary>
    /// Opens the store, if the bot has something to sell and nothing better to do. It has to stand in the safezone.
    /// </summary>
    /// <returns><c>true</c>, if the store is open now.</returns>
    public async ValueTask<bool> TryOpenAsync()
    {
        if (this._timeProvider.GetUtcNow() < this._nextOpening
            || GetConfiguration(this._bot) is null
            || this._bot.Party is not null
            || this._bot.CurrentMap is not { } map
            || !this._bot.IsAtSafezone()
            || this._bot.ShopStorage is not { StoreOpen: false } store
            || !store.Items.Any())
        {
            return false;
        }

        if (map.GetAttackablesInRange(this._bot.Position, StoresAroundRange)
                .OfType<OfflinePlayer>()
                .Count(player => player.Account?.IsBot == true && player.ShopStorage is { StoreOpen: true }) >= MaximumStoresAround)
        {
            return false;
        }

        var hasWares = false;
        foreach (var item in store.Items.ToList())
        {
            // The prices are set anew each time: the host may have changed those of the merchants.
            var price = GetPrice(item);
            if (!IsWare(item) || price > int.MaxValue)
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
        }

        if (!hasWares)
        {
            return false;
        }

        await OpenAction.OpenStoreAsync(this._bot, Names[Rand.NextInt(0, Names.Length)]).ConfigureAwait(false);
        this._openUntil = this._timeProvider.GetUtcNow() + OpenDuration;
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
        this._nextOpening = this._timeProvider.GetUtcNow() + Pause;
        return false;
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

        private readonly DateOnly _day;

        private bool _isCompleted;

        /// <summary>
        /// Initializes a new instance of the <see cref="Purchase"/> class.
        /// </summary>
        /// <param name="seller">The bot.</param>
        /// <param name="buyerAccount">The account of the buyer for which the purchase counts.</param>
        /// <param name="day">The day for which it counts.</param>
        /// <param name="maximumPerDay">The number of purchases which an account may make in a day.</param>
        /// <param name="isAllowed">Whether the purchase is allowed.</param>
        public Purchase(Player seller, Guid? buyerAccount, DateOnly day, int maximumPerDay, bool isAllowed)
        {
            this._seller = seller;
            this._buyerAccount = buyerAccount;
            this._day = day;
            this.MaximumPerDay = maximumPerDay;
            this.IsAllowed = isAllowed;
        }

        /// <summary>Gets a value indicating whether the purchase is allowed.</summary>
        public bool IsAllowed { get; }

        /// <summary>Gets the number of purchases which an account may make in a day.</summary>
        public int MaximumPerDay { get; }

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

        /// <inheritdoc />
        public void Dispose()
        {
            if (this._isCompleted || this._buyerAccount is not { } id)
            {
                return;
            }

            while (Purchases.TryGetValue(id, out var current)
                   && current.Day == this._day
                   && current.Count > 0
                   && !Purchases.TryUpdate(id, (current.Day, current.Count - 1), current))
            {
                // Another purchase of the same account changed it meanwhile.
            }
        }
    }
}
