// <copyright file="HnmoGiftCodesRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;

/// <summary>Handles gift codes state requests (F5:1A) from the client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoGiftCodesRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoGiftCodesRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("440F50DF-DDCE-E746-9765-940D610B8A3C")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoGiftCodesRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public byte Key => 0x1A;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <summary>Gets or sets the per-handler rate limiter.</summary>
    internal HnmoPacketRateLimiter RateLimiter { get; set; } = new(20, 10.0);

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5HandlerGuards.TryEnter(player, packet.Span, 4, 4, this.RateLimiter, out var sender))
        {
            return;
        }

        if (HnmoF5HandlerGuards.GetFeature<GiftCodesPlugIn>(sender) is { } plugIn)
        {
            await plugIn.SendStateAsync(sender, true).ConfigureAwait(false);
        }
    }
}
