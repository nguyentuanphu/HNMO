// <copyright file="HnmoMarketCommandHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles item market commands (F5:38) from the client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoMarketCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoMarketCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("418B3C24-F2E0-724A-B69C-79ABFD466677")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoMarketCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public byte Key => 0x38;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <summary>Gets or sets the per-handler rate limiter.</summary>
    internal HnmoPacketRateLimiter RateLimiter { get; set; } = new(20, 10.0);

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5HandlerGuards.TryEnter(player, packet.Span, 59, 59, this.RateLimiter, out var sender))
        {
            return;
        }

        var request = (HnmoMarketCommandRef)packet.Span;
        if (!HnmoF5HandlerGuards.IsSafeText(request.ListingId, 48))
        {
            return;
        }

        if (HnmoF5HandlerGuards.GetFeature<MarketPlugIn>(sender) is { } plugIn)
        {
            await plugIn.SendStateAsync(sender).ConfigureAwait(false);
        }
    }
}
