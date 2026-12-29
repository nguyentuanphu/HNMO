// <copyright file="HnmoGiftCodeRedeemExtendedHandlerPlugIn.cs" company="HNMO">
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
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles extended gift code redemption requests (F5:23) from the client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoGiftCodeRedeemExtendedHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoGiftCodeRedeemExtendedHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("7564A017-C817-1F40-8D5F-8B031820D4B0")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoGiftCodeRedeemExtendedHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public byte Key => 0x23;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <summary>Gets or sets the per-handler rate limiter.</summary>
    internal HnmoPacketRateLimiter RateLimiter { get; set; } = new(20, 10.0);

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5HandlerGuards.TryEnter(player, packet.Span, 72, 72, this.RateLimiter, out var sender))
        {
            return;
        }

        var request = (HnmoGiftCodeRedeemExtendedRef)packet.Span;
        if (!HnmoF5HandlerGuards.IsSafeText(request.GiftCode, 32)
            || !HnmoF5HandlerGuards.IsSafeText(request.DeviceId, 40))
        {
            return;
        }

        if (HnmoF5HandlerGuards.GetFeature<GiftCodesPlugIn>(sender) is { } plugIn)
        {
            await plugIn.TryRedeemAsync(sender, request.GiftCode, "ingame").ConfigureAwait(false);
        }
    }
}
