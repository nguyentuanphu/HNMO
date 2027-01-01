// <copyright file="HnmoStoreSearchRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.StoreSearch;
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
    private readonly HnmoPacketRateLimiter _limiter = new(10, 4);
    private readonly PersonalStoreSearchService _searchService = new();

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

        var query = packet.Length >= 5 ? ((HnmoStoreSearchRequestRef)packet.Span).Query : string.Empty;
        if (!HnmoF5HandlerGuards.IsSafeText(query, HnmoF5HandlerGuards.MaxC1Length))
        {
            return;
        }

        var result = await this._searchService.SearchAsync(sender, query).ConfigureAwait(false);
        var json = PersonalStoreSearchService.Serialize(result);
        await sender.InvokeViewPlugInAsync<IHnmoS9ServerFeaturesViewPlugIn>(v => v.ShowStoreSearchResultAsync(json)).ConfigureAwait(false);
    }
}
