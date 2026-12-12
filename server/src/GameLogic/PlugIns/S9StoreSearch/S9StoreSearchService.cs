// <copyright file="S9StoreSearchService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.S9StoreSearch;

using System.Globalization;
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

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi");
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>Searches the open stores and sends the result to the player.</summary>
    /// <param name="player">The player.</param>
    /// <param name="query">The item name (or part of it).</param>
    /// <returns>The hits and the total (for tests).</returns>
    public static async ValueTask<(IReadOnlyList<S9StoreSearchHit> Hits, int Total)> SearchAndSendAsync(Player player, string? query)
    {
        var text = HNMO.GameLogic.PlugIns.S9Matching.S9MatchingBoard.Clean(query, MaximumQueryLength);
        IReadOnlyList<S9StoreSearchHit> hits = [];
        var total = 0;
        string? error = null;
        if (text.Length < MinimumQueryLength)
        {
            error = "query";
        }
        else
        {
            (hits, total) = await SearchAsync(player, text).ConfigureAwait(false);
        }

        var vi = player.Culture.TwoLetterISOLanguageName == "vi";
        var json = JsonSerializer.Serialize(
            new
            {
                query = text,
                ok = error is null,
                error,
                message = error is null ? null : vi ? $"Nhập ít nhất {MinimumQueryLength} ký tự." : $"Type at least {MinimumQueryLength} characters.",
                total,
                truncated = total > hits.Count,
                results = hits,
            },
            JsonOptions);
        await player.InvokeViewPlugInAsync<IHnmoS9ServerFeaturesViewPlugIn>(p => p.ShowStoreSearchResultAsync(json)).ConfigureAwait(false);
        return (hits, total);
    }

    /// <summary>Finds the items whose English or Vietnamese name contains the text.</summary>
    /// <param name="player">The player who searches (names in the player's language).</param>
    /// <param name="text">The text.</param>
    /// <returns>At most <see cref="MaximumResults"/> hits, cheapest first per item, and the number of all hits.</returns>
    public static async ValueTask<(IReadOnlyList<S9StoreSearchHit> Hits, int Total)> SearchAsync(Player player, string text)
    {
        var hits = new List<S9StoreSearchHit>();
        foreach (var seller in await player.GameContext.GetPlayersAsync().ConfigureAwait(false))
        {
            if (seller.ShopStorage is not { StoreOpen: true } shop || seller.SelectedCharacter is not { } character
                || seller.PlayerState.CurrentState == PlayerState.Disconnected || seller.PlayerState.CurrentState == PlayerState.Finished)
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
                if (item.Definition is not { } definition || item.GetStorePrice() is not { } price || GiftItemRegistry.IsBound(item.Serial) || !Matches(definition, text))
                {
                    continue;
                }

                string name;
                string mapName;
                using (CultureHelper.SetTemporaryCulture(player.Culture))
                {
                    name = definition.GetNameForLevel(item.Level);
                    mapName = seller.CurrentMap?.Definition.Name.ToString() ?? string.Empty;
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
                    player.GetCurrencyName(price)));
            }
        }

        var ordered = hits.OrderBy(h => h.Name, StringComparer.OrdinalIgnoreCase).ThenBy(h => h.Currency, StringComparer.Ordinal).ThenBy(h => h.Price).ToList();
        return (ordered.Take(MaximumResults).ToList(), ordered.Count);
    }

    private static bool Matches(DataModel.Configuration.Items.ItemDefinition definition, string text)
        => definition.Name.ValueInNeutralLanguage?.Contains(text, StringComparison.OrdinalIgnoreCase) == true
            || definition.Name.GetTranslation(Vietnamese)?.Contains(text, StringComparison.OrdinalIgnoreCase) == true;
}
