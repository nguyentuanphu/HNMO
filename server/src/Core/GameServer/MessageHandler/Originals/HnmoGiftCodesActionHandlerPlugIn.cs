// <copyright file="HnmoGiftCodesActionHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Handles gift code actions (F5:1C) from the client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoGiftCodesActionHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoGiftCodesActionHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("DE0733AE-2A8D-F94C-BA94-E65983A84502")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoGiftCodesActionHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public byte Key => 0x1C;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <summary>Gets or sets the per-handler rate limiter.</summary>
    internal HnmoPacketRateLimiter RateLimiter { get; set; } = new(20, 10.0);

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5HandlerGuards.TryEnter(player, packet.Span, 5, 255, this.RateLimiter, out var sender))
        {
            return;
        }

        var request = (HnmoGiftCodesActionRef)packet.Span;
        if (!HnmoF5HandlerGuards.IsSafeText(request.Argument, HnmoF5HandlerGuards.MaxC1Length))
        {
            return;
        }

        if (HnmoF5HandlerGuards.GetFeature<GiftCodesPlugIn>(sender) is not { } plugIn)
        {
            return;
        }

        switch (request.Action)
        {
            case HnmoGiftCodesAction.HnmoGiftCodesActionType.Redeem:
                await plugIn.TryRedeemAsync(sender, request.Argument, "ingame").ConfigureAwait(false);
                break;
            case HnmoGiftCodesAction.HnmoGiftCodesActionType.ClaimRewards:
                await plugIn.ClaimOwedAsync(sender, request.Argument).ConfigureAwait(false);
                break;
            default:
                await plugIn.SendStateAsync(sender, true, false, sender.GetText("Unsupported gift code action.", "Thao tác gift code không được hỗ trợ.")).ConfigureAwait(false);
                break;
        }
    }
}
