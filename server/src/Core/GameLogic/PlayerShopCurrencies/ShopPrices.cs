// <copyright file="ShopPrices.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerShopCurrencies;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Knows which prices are possible in personal stores.</summary>
/// <remarks>
/// The most common jewels have a short name and an abbreviation, all other items their group and number.
/// </remarks>
public static class ShopPrices
{
    private const string Money = "zen";

    private static readonly IReadOnlyDictionary<(byte Group, short Number), string[]> Jewels = new Dictionary<(byte Group, short Number), string[]>
    {
        [(14, 13)] = ["bless", "job"],
        [(14, 14)] = ["soul", "jos"],
        [(12, 15)] = ["chaos", "joc"],
        [(14, 22)] = ["creation", "jocr"],
        [(14, 16)] = ["life", "jol"],
    };

    /// <summary>Gets or sets an optional host fee calculator returning net Zen seller proceeds for a gross personal-store price.</summary>
    public static Func<int, int>? ZenSellerProceedsCalculator { get; set; }

    /// <summary>Gets a value indicating whether a price is in a currency which the server allows.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <param name="price">The price.</param>
    /// <returns><c>true</c> if it's allowed. Money always is.</returns>
    public static bool IsAllowed(IGameContext gameContext, ShopPrice price)
        => price.IsMoney || (GetSettings(gameContext) is { } settings
            && (price.CoinType is { } coin ? GetCoins(settings).Contains(coin) : settings.PriceItems.Any(x => IsSame(x, price.Item!))));

    /// <summary>Gets the settings.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns>The settings; <c>null</c> if only money is allowed.</returns>
    internal static PlayerShopCurrenciesConfiguration? GetSettings(IGameContext gameContext)
        => new FeaturePlugInContainer(gameContext.PlugInManager).GetPlugIn<PlayerShopCurrenciesFeaturePlugIn>()?.Configuration;

    /// <summary>Gets the allowed coins.</summary>
    /// <param name="settings">The settings.</param>
    /// <returns>The types of the coins.</returns>
    internal static IReadOnlyCollection<CashShopCoinType> GetCoins(PlayerShopCurrenciesConfiguration settings) =>
    [
        .. settings.IsWCoinCAllowed ? [CashShopCoinType.WCoinC] : Array.Empty<CashShopCoinType>(),
        .. settings.IsWCoinPAllowed ? [CashShopCoinType.WCoinP] : Array.Empty<CashShopCoinType>(),
        .. settings.IsGoblinPointsAllowed ? [CashShopCoinType.GoblinPoints] : Array.Empty<CashShopCoinType>(),
    ];

    /// <summary>Gets the highest possible price.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <param name="price">A price in this currency.</param>
    /// <returns>The highest amount.</returns>
    internal static int GetMaximum(IGameContext gameContext, ShopPrice price)
        => price.IsMoney || GetSettings(gameContext) is not { } settings ? int.MaxValue
            : price.Item is null ? settings.MaximumCoinAmount
            : Math.Min(settings.MaximumItemAmount, ushort.MaxValue);

    /// <summary>Gets all possible currencies with their short names.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns>The names of each currency, the usual one first, with a price of 0 in it.</returns>
    internal static IReadOnlyList<(IReadOnlyList<string> Aliases, ShopPrice Price)> GetCurrencies(IGameContext gameContext)
    {
        var settings = GetSettings(gameContext) ?? new();
        return
        [
            ([Money], default),
            .. settings.PriceItems.Select(x => (GetAliases(x), new ShopPrice(0, x))),
            .. GetCoins(settings).Select(x => (GetAliases(x), new ShopPrice(0, CoinType: x))),
        ];
    }

    /// <summary>Gets the name of the currency of a price.</summary>
    /// <param name="price">The price.</param>
    /// <returns>The name in the language of the reader.</returns>
    internal static string GetCurrencyName(ShopPrice price) => price.Item?.Name.ToString() ?? price.CoinType switch
    {
        CashShopCoinType.WCoinC => PlayerMessage.ShopCurrencyWCoinC,
        CashShopCoinType.WCoinP => PlayerMessage.ShopCurrencyWCoinP,
        CashShopCoinType.GoblinPoints => PlayerMessage.ShopCurrencyGoblinPoints,
        _ => PlayerMessage.ShopCurrencyZen,
    };

    /// <summary>Gets the text for a price in a currency which isn't possible.</summary>
    /// <param name="price">The price.</param>
    /// <returns>The text.</returns>
    internal static string GetRefusal(ShopPrice price) => string.Format(CultureInfo.InvariantCulture, PlayerMessage.PlayerShopCurrencyNotAllowed, GetCurrencyName(price));

    /// <summary>Gets the text for a player who can't pay a price.</summary>
    /// <param name="price">The price.</param>
    /// <returns>The text.</returns>
    internal static string GetLack(ShopPrice price) => string.Format(CultureInfo.InvariantCulture, PlayerMessage.PlayerShopNotEnoughCurrency, GetCurrencyName(price), price.Amount);

    /// <summary>Gets what pays a price.</summary>
    /// <param name="buyer">The buyer.</param>
    /// <param name="seller">The seller.</param>
    /// <param name="price">The price.</param>
    /// <returns>The way to pay it.</returns>
    internal static IShopCurrencyExchange CreateExchange(Player buyer, Player seller, ShopPrice price)
    {
        if (price.CoinType is not null)
        {
            return new AccountCoinShopCurrencyExchange(buyer, seller, price);
        }

        return price.Item is null ? new ZenShopCurrencyExchange(buyer, seller, price.Amount, ZenSellerProceedsCalculator) : new ItemShopCurrencyExchange(buyer, seller, price);
    }

    private static bool IsSame(ItemDefinition one, ItemDefinition other) => (one.Group, one.Number) == (other.Group, other.Number);

    private static IReadOnlyList<string> GetAliases(CashShopCoinType coin) => coin switch
    {
        CashShopCoinType.WCoinC => ["wcoinc", "wcc"],
        CashShopCoinType.WCoinP => ["wcoinp", "wcp"],
        _ => ["goblin", "gp"],
    };

    private static IReadOnlyList<string> GetAliases(ItemDefinition item)
        => Jewels.GetValueOrDefault((item.Group, item.Number)) ?? [string.Create(CultureInfo.InvariantCulture, $"{item.Group}/{item.Number}")];
}
