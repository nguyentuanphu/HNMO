// <copyright file="S9StoreSearchService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.S9StoreSearch;

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;

/// <summary>One item for sale found by the search.</summary>
/// <param name="Seller">The seller's character name.</param>
/// <param name="SellerId">The seller's id in this game server (the client opens the store with it when it sees the seller).</param>
/// <param name="Store">The store's name.</param>
/// <param name="Map">The map number.</param>
/// <param name="MapName">The map's name.</param>
/// <param name="X">The seller's X.</param>
/// <param name="Y">The seller's Y.</param>
/// <param name="Name">The item's name (with its level).</param>
/// <param name="Group">The item group.</param>
/// <param name="Number">The item number.</param>
/// <param name="Level">The item level.</param>
/// <param name="Durability">The durability.</param>
/// <param name="Excellent">Whether it is excellent.</param>
/// <param name="Price">The price.</param>
/// <param name="Currency">The currency's name.</param>
public sealed record S9StoreSearchHit(string Seller, ushort SellerId, string Store, int Map, string MapName, int X, int Y, string Name, int Group, int Number, int Level, int Durability, bool Excellent, int Price, string Currency);

/// <summary>
/// Season 9 server-wide Personal Store search (<c>F5 6A</c> → <c>F5 6B</c>): finds items by name in the open personal
/// stores of the players on this game server, in memory, at the time of the search. Buying still means walking to the
/// store. Bound items (K3) and items without a price never appear.
/// </summary>
public static class S9StoreSearchService
{
    /// <summary>The most results in one answer.</summary>
    public const int MaximumResults = 50;

    /// <summary>The shortest search text.</summary>
    public const int MinimumQueryLength = 2;

    /// <summary>The longest search text.</summary>
    public const int MaximumQueryLength = 40;

    /// <summary>The most store items one search looks at (the rest of the server is not searched).</summary>
    public const int MaximumItemsScanned = 5000;

    /// <summary>The time between two searches of one player.</summary>
    public static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(2);

    private static readonly ConditionalWeakTable<Player, StrongBox<DateTime>> LastSearch = new();
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi");
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>Gets or sets the clock (tests).</summary>
    public static Func<DateTime> UtcNow { get; set; } = () => DateTime.UtcNow;

    /// <summary>Searches the open stores and sends the result to the player.</summary>
    /// <param name="player">The player.</param>
    /// <param name="query">The item name (or part of it).</param>
    /// <returns>The hits and the total (for tests).</returns>
    public static async ValueTask<(IReadOnlyList<S9StoreSearchHit> Hits, int Total)> SearchAndSendAsync(Player player, string? query)
    {
        var text = HNMO.GameLogic.PlugIns.S9Matching.S9MatchingBoard.Clean(query, MaximumQueryLength);
        IReadOnlyList<S9StoreSearchHit> hits = [];
        var total = 0;
        var partial = false;
        string? error = null;
        var vi = player.Culture.TwoLetterISOLanguageName == "vi";
        string? message = null;
        if (text.Length < MinimumQueryLength)
        {
            error = "query";
            message = vi ? $"Nhập ít nhất {MinimumQueryLength} ký tự." : $"Type at least {MinimumQueryLength} characters.";
        }
        else if (!TryStart(player))
        {
            error = "cooldown";
            message = vi ? "Bạn tìm quá nhanh. Hãy đợi 2 giây rồi tìm lại." : "You are searching too fast. Wait 2 seconds and search again.";
        }
        else
        {
            (hits, total, partial) = await SearchWithScanAsync(player, text).ConfigureAwait(false);
            if (partial)
            {
                message = vi ? "Có quá nhiều cửa hàng; chỉ một phần đã được tìm. Hãy nhập tên cụ thể hơn." : "There are too many stores; only a part was searched. Try a more exact name.";
            }
        }

        var json = JsonSerializer.Serialize(
            new
            {
                query = text,
                ok = error is null,
                error,
                message,
                total,
                partial,
                truncated = total > hits.Count,
                results = hits,
            },
            JsonOptions);
        await player.InvokeViewPlugInAsync<IHnmoS9ServerFeaturesViewPlugIn>(p => p.ShowStoreSearchResultAsync(json)).ConfigureAwait(false);
        return (hits, total);
    }

    /// <summary>Opens the Private Store Bulletin Board search window for the player (NPC 651).</summary>
    /// <param name="player">The player.</param>
    public static ValueTask OpenBoardAsync(Player player)
    {
        var json = JsonSerializer.Serialize(
            new
            {
                query = string.Empty,
                ok = true,
                error = (string?)null,
                message = (string?)null,
                total = 0,
                partial = false,
                truncated = false,
                results = Array.Empty<S9StoreSearchHit>(),
            },
            JsonOptions);
        return player.InvokeViewPlugInAsync<IHnmoS9ServerFeaturesViewPlugIn>(p => p.ShowStoreSearchResultAsync(json));
    }

    /// <summary>Finds the items whose English or Vietnamese name contains the text.</summary>
    /// <param name="player">The player who searches (names in the player's language).</param>
    /// <param name="text">The text.</param>
    /// <returns>At most <see cref="MaximumResults"/> hits, cheapest first per item, and the number of all hits.</returns>
    public static async ValueTask<(IReadOnlyList<S9StoreSearchHit> Hits, int Total)> SearchAsync(Player player, string text)
    {
        var (hits, total, _) = await SearchWithScanAsync(player, text).ConfigureAwait(false);
        return (hits, total);
    }

    /// <summary>Starts a search of the player unless the last one was less than <see cref="Cooldown"/> ago.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> when the player may search now.</returns>
    internal static bool TryStart(Player player)
    {
        var now = UtcNow();
        var last = LastSearch.GetValue(player, _ => new StrongBox<DateTime>(DateTime.MinValue));
        lock (last)
        {
            if (now - last.Value < Cooldown)
            {
                return false;
            }

            last.Value = now;
            return true;
        }
    }

    /// <summary>The search; <c>Partial</c> when <see cref="MaximumItemsScanned"/> items were looked at before the end.</summary>
    /// <param name="player">The player who searches.</param>
    /// <param name="text">The text.</param>
    /// <returns>The hits, the number of all hits, and whether only a part of the stores was searched.</returns>
    internal static async ValueTask<(IReadOnlyList<S9StoreSearchHit> Hits, int Total, bool Partial)> SearchWithScanAsync(Player player, string text)
    {
        var hits = new List<S9StoreSearchHit>();
        var scanned = 0;
        var partial = false;
        foreach (var seller in await player.GameContext.GetPlayersAsync().ConfigureAwait(false))
        {
            if (partial)
            {
                break;
            }

            if (seller.ShopStorage is not { StoreOpen: true } shop || seller.SelectedCharacter is not { } character
                || seller.PlayerState.CurrentState == PlayerState.Disconnected || seller.PlayerState.CurrentState == PlayerState.Finished
                || IsRestrictedMap(player.GameContext, seller.CurrentMap))
            {
                continue;
            }

            Item[] items;
            using (await shop.StoreLock.LockAsync().ConfigureAwait(false))
            {
                items = shop.Items.ToArray();
            }

            foreach (var item in items)
            {
                if (++scanned > MaximumItemsScanned)
                {
                    partial = true;
                    break;
                }

                // The cheap name check first; the bound check (K3, may ask the database) only for a matching item.
                if (item.Definition is not { } definition || !Matches(definition, text) || item.GetStorePrice() is not { } price || item.IsBoundToOwner())
                {
                    continue;
                }

                string name;
                string mapName;
                string currencyName;
                using (CultureHelper.SetTemporaryCulture(player.Culture))
                {
                    name = definition.GetNameForLevel(item.Level);
                    mapName = seller.CurrentMap?.Definition.Name.ToString() ?? string.Empty;
                    currencyName = player.GetCurrencyName(price);
                }

                hits.Add(new S9StoreSearchHit(
                    seller.Name,
                    seller.Id,
                    character.StoreName ?? string.Empty,
                    seller.CurrentMap?.MapId ?? 0,
                    mapName,
                    seller.Position.X,
                    seller.Position.Y,
                    item.Level > 0 ? $"{name} +{item.Level}" : name,
                    definition.Group,
                    definition.Number,
                    item.Level,
                    (int)item.Durability,
                    item.IsExcellent(),
                    price.Amount,
                    currencyName));
            }
        }

        var ordered = hits.OrderBy(h => h.Name, StringComparer.OrdinalIgnoreCase).ThenBy(h => h.Currency, StringComparer.Ordinal).ThenBy(h => h.Price).ToList();
        return (ordered.Take(MaximumResults).ToList(), ordered.Count, partial);
    }

    private static bool IsRestrictedMap(IGameContext gameContext, GameMap? map)
    {
        if (map is null)
        {
            return true;
        }

        if (map.Definition.BattleZone is not null)
        {
            return true;
        }

        if (gameContext.Configuration.MiniGameDefinitions?.Any(m => Equals(m.Entrance?.Map, map.Definition)) == true)
        {
            return true;
        }

        // The server's WarpList defines the public maps reachable from afar; maps outside it
        // (such as Land of Trials, Kalima, and gated/event maps) are excluded when WarpList is configured.
        if (gameContext.Configuration.WarpList is { Count: > 0 } warpList
            && !warpList.Any(w => Equals(w.Gate?.Map, map.Definition)))
        {
            return true;
        }

        return false;
    }

    private static bool Matches(DataModel.Configuration.Items.ItemDefinition definition, string text)
        => definition.Name.ValueInNeutralLanguage?.Contains(text, StringComparison.OrdinalIgnoreCase) == true
            || definition.Name.GetTranslation(Vietnamese)?.Contains(text, StringComparison.OrdinalIgnoreCase) == true;
}
