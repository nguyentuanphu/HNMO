// <copyright file="HnmoGiftBoxRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles gift box requests (F5:27) from the client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoGiftBoxRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoGiftBoxRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("41839FDE-7E8F-7A43-AD52-A89021C71EC5")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoGiftBoxRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const string UnavailableJson = "{\"status\":\"unavailable\",\"letters\":[]}";

    /// <inheritdoc />
    public byte Key => 0x27;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <summary>Gets or sets the per-handler rate limiter.</summary>
    internal HnmoPacketRateLimiter RateLimiter { get; set; } = new(20, 10.0);

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5HandlerGuards.TryEnter(player, packet.Span, 8, 255, this.RateLimiter, out var sender))
        {
            return;
        }

        var request = (HnmoGiftBoxRequestRef)packet.Span;
        if (!HnmoF5HandlerGuards.IsSafeText(request.Json, HnmoF5HandlerGuards.MaxC1Length))
        {
            return;
        }

        var requestId = request.RequestId;
        var json = UnavailableJson;
        if (HnmoF5HandlerGuards.GetStateListener<GiftBoxNoticePlugIn>(sender) is { } plugIn)
        {
            json = await plugIn.HandleGiftBoxRequestAsync(sender).ConfigureAwait(false);
        }

        await sender.InvokeViewPlugInAsync<IHnmoGiftBoxViewPlugIn>(v => v.ShowGiftBoxAsync(requestId, json)).ConfigureAwait(false);
    }
}
