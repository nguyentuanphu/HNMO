// <copyright file="PersonalStoreSearchService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.StoreSearch;

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;

/// <summary>Searches read-only snapshots of open personal stores currently online on the same game server.</summary>
public sealed class PersonalStoreSearchService
{
    /// <summary>Minimum trimmed query length.</summary>
    public const int MinQueryLength = 2;

    /// <summary>Maximum trimmed query length.</summary>
    public const int MaxQueryLength = 40;

    /// <summary>Maximum number of entries returned per response.</summary>
    public const int MaxEntries = 50;

    /// <summary>Maximum number of store items inspected per search.</summary>
    public const int MaxInspectedItems = 5_000;

    /// <summary>Default market bulletin board NPC number for Season 6, Arena, and Classic.</summary>
    public const short DefaultBulletinNpcNumber = 547;

    /// <summary>Default market bulletin board NPC number for Season 9.</summary>
    public const short DefaultSeasonNineBulletinNpcNumber = 651;

    /// <summary>Per-player search cooldown duration.</summary>
    public static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(2);

    private static readonly CultureInfo EnglishCulture = CultureInfo.GetCultureInfo("en");
    private static readonly CultureInfo VietnameseCulture = CultureInfo.GetCultureInfo("vi");
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly ConditionalWeakTable<Player, CooldownState> _cooldowns = [];

    /// <summary>Creates an empty successful result used when opening the market bulletin board NPC.</summary>
    /// <param name="query">Optional echoed query text.</param>
    /// <returns>An empty successful <see cref="StoreSearchResult"/>.</returns>
    public static StoreSearchResult Empty(string query = "") => new()
    {
        Ok = true,
        Query = CleanQuery(query),
        Total = 0,
        Partial = false,
        Truncated = false,
        Entries = [],
    };

    /// <summary>Serializes a <see cref="StoreSearchResult"/> as camelCase JSON.</summary>
    /// <param name="result">The search result.</param>
    /// <returns>The serialized JSON string.</returns>
    public static string Serialize(StoreSearchResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return JsonSerializer.Serialize(result, JsonOptions);
    }

    /// <summary>Gets the default market bulletin board NPC number for the specified realm.</summary>
    /// <param name="realm">The realm kind.</param>
    /// <returns><c>651</c> for <see cref="RealmKind.SeasonNine"/>; otherwise <c>547</c>.</returns>
    public static short GetBulletinBoardNpcNumber(RealmKind realm)
        => realm == RealmKind.SeasonNine ? DefaultSeasonNineBulletinNpcNumber : DefaultBulletinNpcNumber;

    /// <summary>Resolves the effective market bulletin board NPC number for <paramref name="gameContext"/> using the cached feature plug-in container.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The configured per-realm NPC number when set; otherwise <see cref="MarketConfiguration.MarketNpcNumber"/> on non-Season-9 realms or the realm default.</returns>
    public static short GetBulletinBoardNpcNumber(IGameContext gameContext)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        if (PlugIns.ItemMarket.MarketPlugIn.Find(gameContext)?.Configuration is { } config)
        {
            if (config.BulletinBoardNpcNumbers is { } perRealm
                && perRealm.TryGetValue(gameContext.Realm, out var configured)
                && configured > 0)
            {
                return configured;
            }

            if (gameContext.Realm != RealmKind.SeasonNine && config.MarketNpcNumber > 0)
            {
                return config.MarketNpcNumber;
            }
        }

        return GetBulletinBoardNpcNumber(gameContext.Realm);
    }

    /// <summary>Sends an empty successful search result to open the store search window when talking to the market bulletin board NPC.</summary>
    /// <param name="player">The player opening the bulletin board.</param>
    /// <returns>The task.</returns>
    public static ValueTask OpenBulletinBoardAsync(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var json = Serialize(Empty());
        return player.InvokeViewPlugInAsync<IHnmoS9ServerFeaturesViewPlugIn>(v => v.ShowStoreSearchResultAsync(json));
    }

    /// <summary>Cleans control characters, trims surrounding whitespace, and truncates to <see cref="MaxQueryLength"/> characters.</summary>
    /// <param name="rawQuery">The raw input text.</param>
    /// <returns>The cleaned query, at most <see cref="MaxQueryLength"/> characters long.</returns>
    public static string CleanQuery(string? rawQuery)
    {
        if (string.IsNullOrWhiteSpace(rawQuery))
        {
            return string.Empty;
        }

        var trimmed = rawQuery.Trim();
        var sb = new StringBuilder(trimmed.Length);
        var prevSpace = false;
        foreach (var ch in trimmed)
        {
            if (ch < 0x20 || ch == 0x7F)
            {
                if (!prevSpace && sb.Length > 0)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }

                continue;
            }

            if (char.IsWhiteSpace(ch))
            {
                if (!prevSpace && sb.Length > 0)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }

                continue;
            }

            sb.Append(ch);
            prevSpace = false;
        }

        var cleaned = sb.ToString().Trim();
        if (cleaned.Length > MaxQueryLength)
        {
            var cut = MaxQueryLength;
            if (char.IsHighSurrogate(cleaned[cut - 1]))
            {
                cut--;
            }

            cleaned = cleaned[..cut].TrimEnd();
        }

        return cleaned;
    }

    /// <summary>Determines whether <paramref name="map"/> is restricted from store search (battle zones and mini-game entrance maps).</summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="map">The candidate seller's map.</param>
    /// <returns><c>true</c> if restricted; otherwise <c>false</c>.</returns>
    public static bool IsRestrictedMap(IGameContext gameContext, GameMap? map)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        if (map is null)
        {
            return true;
        }

        if (map.Definition.BattleZone is not null)
        {
            return true;
        }

        var mapNumber = map.Definition.Number;
        return gameContext.Configuration.MiniGameDefinitions.Any(mg => mg.Entrance?.Map?.Number == mapNumber);
    }

    /// <summary>Searches online personal stores on the requester's game server with length, cooldown, scan-cap, exclusion, and ordering rules.</summary>
    /// <param name="requester">The searching player.</param>
    /// <param name="rawQuery">The raw query text.</param>
    /// <param name="isBoundCheck">Optional bound-item check override; invoked only after an item's name matches.</param>
    /// <returns>The structured search result.</returns>
    public async ValueTask<StoreSearchResult> SearchAsync(
        Player requester,
        string? rawQuery,
        Func<Item, bool>? isBoundCheck = null)
    {
        ArgumentNullException.ThrowIfNull(requester);

        var query = CleanQuery(rawQuery);
        if (query.Length < MinQueryLength)
        {
            return new StoreSearchResult
            {
                Ok = false,
                Query = query,
                Error = "queryLength",
                Message = requester.GetText(
                    $"Please enter at least {MinQueryLength} characters to search.",
                    $"Vui lòng nhập ít nhất {MinQueryLength} ký tự để tìm kiếm."),
            };
        }

        var now = requester.GameContext.Clock.UtcNow;
        var cooldown = this._cooldowns.GetValue(requester, static _ => new CooldownState());
        if (!cooldown.TryAcquire(now, Cooldown, out var remaining))
        {
            var waitSeconds = Math.Max(0.1, Math.Ceiling(remaining.TotalSeconds * 10.0) / 10.0);
            return new StoreSearchResult
            {
                Ok = false,
                Query = query,
                Error = "cooldown",
                Message = requester.GetText(
                    $"Please wait {waitSeconds:0.#}s before searching again.",
                    $"Vui lòng chờ {waitSeconds:0.#} giây trước khi tìm kiếm lại."),
            };
        }

        var boundPredicate = isBoundCheck ?? requester.GameContext.Restrictions.IsBound;
        var requesterCulture = requester.Culture;
        var players = await requester.GameContext.GetPlayersAsync().ConfigureAwait(false);
        var matches = new List<StoreSearchEntry>();
        var inspected = 0;
        var partial = false;

        foreach (var candidate in players)
        {
            if (candidate.IsDisconnected
                || candidate.IsLeaving
                || candidate.SelectedCharacter is not { } sellerCharacter
                || candidate.ShopStorage is not { StoreOpen: true } store
                || IsRestrictedMap(requester.GameContext, candidate.CurrentMap))
            {
                continue;
            }

            var sellerName = sellerCharacter.Name ?? string.Empty;
            var storeName = sellerCharacter.StoreName ?? string.Empty;
            var map = candidate.CurrentMap!;
            var mapNumber = map.Definition.Number;
            var mapName = map.Definition.Name.GetTranslation(requesterCulture) ?? map.Definition.Name.ValueInNeutralLanguage;
            var sellerPos = candidate.Position;

            List<Item> snapshotItems;
            try
            {
                snapshotItems = [.. store.Items];
            }
            catch (InvalidOperationException)
            {
                continue;
            }

            foreach (var item in snapshotItems)
            {
                if (inspected >= MaxInspectedItems)
                {
                    partial = true;
                    break;
                }

                inspected++;

                if (item.Definition is not { } def)
                {
                    continue;
                }

                if (ShopPrice.Of(item) is not { Amount: > 0 } price)
                {
                    continue;
                }

                if (!MatchesItemName(def.Name, query))
                {
                    continue;
                }

                // Bound-item check runs strictly AFTER the item name matches to keep scans light.
                if (boundPredicate(item))
                {
                    continue;
                }

                var displayBase = def.Name.GetTranslation(requesterCulture) ?? def.Name.ValueInNeutralLanguage;
                var displayName = item.Level > 0 ? $"{displayBase} +{item.Level}" : displayBase;
                var currency = FormatCurrency(price, requesterCulture);

                matches.Add(new StoreSearchEntry(
                    sellerName,
                    candidate.Id,
                    storeName,
                    mapNumber,
                    mapName,
                    sellerPos.X,
                    sellerPos.Y,
                    displayName,
                    def.Group,
                    def.Number,
                    item.Level,
                    (int)Math.Round(item.Durability),
                    IsExcellent(item),
                    price.Amount,
                    currency));
            }

            if (partial)
            {
                break;
            }
        }

        matches.Sort(static (a, b) =>
        {
            var cmp = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            if (cmp != 0)
            {
                return cmp;
            }

            cmp = string.Compare(a.Currency, b.Currency, StringComparison.OrdinalIgnoreCase);
            if (cmp != 0)
            {
                return cmp;
            }

            return a.Price.CompareTo(b.Price);
        });

        var total = matches.Count;
        var truncated = total > MaxEntries;
        IReadOnlyList<StoreSearchEntry> entries = truncated ? [.. matches.Take(MaxEntries)] : matches;

        return new StoreSearchResult
        {
            Ok = true,
            Query = query,
            Message = partial
                ? requester.GetText(
                    "Search stopped after checking 5,000 items. Please enter a more specific item name.",
                    "Tìm kiếm đã dừng sau khi kiểm tra 5.000 vật phẩm. Vui lòng nhập tên vật phẩm cụ thể hơn.")
                : null,
            Total = total,
            Partial = partial,
            Truncated = truncated,
            Entries = entries,
        };
    }

    private static bool MatchesItemName(LocalizedString name, string query)
    {
        var en = name.GetTranslation(EnglishCulture, fallbackToNeutral: true);
        if (!string.IsNullOrEmpty(en) && en.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var vi = name.GetTranslation(VietnameseCulture, fallbackToNeutral: false);
        return !string.IsNullOrEmpty(vi) && vi.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatCurrency(ShopPrice price, CultureInfo culture)
    {
        if (price.CoinType is { } coinType)
        {
            return coinType.ToString();
        }

        if (price.Item is { } itemDef)
        {
            return itemDef.Name.GetTranslation(culture) ?? itemDef.Name.ValueInNeutralLanguage;
        }

        return "Zen";
    }

    private static bool IsExcellent(Item item)
    {
        if (item.ItemOptions is null)
        {
            return false;
        }

        foreach (var link in item.ItemOptions)
        {
            if (link.ItemOption?.OptionType == ItemOptionTypes.Excellent)
            {
                return true;
            }
        }

        return false;
    }

    private sealed class CooldownState
    {
        private readonly Lock _gate = new();
        private DateTime _lastSearchUtc = DateTime.MinValue;

        public bool TryAcquire(DateTime nowUtc, TimeSpan cooldown, out TimeSpan remaining)
        {
            lock (this._gate)
            {
                if (this._lastSearchUtc != DateTime.MinValue)
                {
                    var elapsed = nowUtc - this._lastSearchUtc;
                    if (elapsed < cooldown)
                    {
                        remaining = cooldown - elapsed;
                        return false;
                    }
                }

                this._lastSearchUtc = nowUtc;
                remaining = TimeSpan.Zero;
                return true;
            }
        }
    }
}
