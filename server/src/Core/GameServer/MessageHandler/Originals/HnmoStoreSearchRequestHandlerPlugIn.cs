// <copyright file="HnmoStoreSearchRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles F5:6A live personal store search requests.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoStoreSearchRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoStoreSearchRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00002-0000-4000-8000-00000000001A")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public class HnmoStoreSearchRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const int MaxResults = 50;

    private readonly HnmoPacketRateLimiter _limiter = new(10, 4);

    /// <inheritdoc />
    public byte Key => 0x6A;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5Dispatch.IsEnteredWorld(player, out var sender)
            || !HnmoF5Dispatch.IsWithinBounds(packet, 4)
            || !this._limiter.TryTake(sender))
        {
            return;
        }

        var query = packet.Length >= 5 ? ((HnmoStoreSearchRequestRef)packet.Span).Query.Trim() : string.Empty;
        if (!HnmoF5HandlerGuards.IsSafeText(query, HnmoF5HandlerGuards.MaxC1Length))
        {
            return;
        }

        var results = new List<object>();
        var players = await sender.GameContext.GetPlayersAsync().ConfigureAwait(false);
        foreach (var candidate in players)
        {
            if (results.Count >= MaxResults)
            {
                break;
            }

            if (candidate.SelectedCharacter is not { } sellerCharacter
                || candidate.ShopStorage is not { StoreOpen: true } store)
            {
                continue;
            }

            var sellerName = sellerCharacter.Name ?? string.Empty;
            var storeName = sellerCharacter.StoreName ?? string.Empty;
            var mapName = candidate.CurrentMap?.Definition.Name.ToString() ?? string.Empty;
            var mapNumber = candidate.CurrentMap?.Definition.Number ?? 0;

            foreach (var item in store.Items)
            {
                if (results.Count >= MaxResults)
                {
                    break;
                }

                var itemName = item.Definition?.Name.ToString() ?? string.Empty;
                if (query.Length > 0
                    && !itemName.Contains(query, StringComparison.OrdinalIgnoreCase)
                    && !sellerName.Contains(query, StringComparison.OrdinalIgnoreCase)
                    && !storeName.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var price = ShopPrice.Of(item);
                var currency = price?.CoinType?.ToString()
                    ?? price?.Item?.Name.ToString()
                    ?? "Zen";
                results.Add(new
                {
                    seller = sellerName,
                    sellerId = candidate.Id,
                    storeName,
                    mapName,
                    mapNumber,
                    slot = item.ItemSlot,
                    group = item.Definition?.Group ?? 0,
                    number = item.Definition?.Number ?? 0,
                    name = itemName,
                    level = item.Level,
                    excellent = CountExcellentOptions(item),
                    price = price?.Amount ?? 0,
                    currency,
                });
            }
        }

        var json = JsonSerializer.Serialize(new
        {
            ok = true,
            query,
            count = results.Count,
            items = results,
        });
        await sender.InvokeViewPlugInAsync<IHnmoS9ServerFeaturesViewPlugIn>(v => v.ShowStoreSearchResultAsync(json)).ConfigureAwait(false);
    }

    private static int CountExcellentOptions(Item item)
    {
        if (item.ItemOptions is null)
        {
            return 0;
        }

        var count = 0;
        foreach (var link in item.ItemOptions)
        {
            if (link.ItemOption?.OptionType == HNMO.DataModel.Configuration.Items.ItemOptionTypes.Excellent)
            {
                count++;
            }
        }

        return count;
    }
}
