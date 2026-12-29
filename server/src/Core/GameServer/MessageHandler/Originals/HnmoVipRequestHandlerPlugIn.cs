// <copyright file="HnmoVipRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles F5:25 VIP requests.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoVipRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoVipRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00002-0000-4000-8000-00000000000A")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public class HnmoVipRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const string UnavailableJson = "{\"enabled\":false,\"status\":\"unavailable\"}";

    private readonly HnmoPacketRateLimiter _limiter = new(10, 4);

    /// <inheritdoc />
    public byte Key => 0x25;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5Dispatch.IsEnteredWorld(player, out var sender)
            || !HnmoF5Dispatch.IsWithinBounds(packet, 8)
            || !this._limiter.TryTake(sender))
        {
            return;
        }

        var requestId = ((HnmoVipRequestRef)packet.Span).RequestId;
        if (HnmoF5HandlerGuards.GetFeature<VipPlugIn>(sender) is { } plugIn)
        {
            await plugIn.SendStateAsync(sender).ConfigureAwait(false);
            return;
        }

        await sender.InvokeViewPlugInAsync<IHnmoVipViewPlugIn>(v => v.ShowVipAsync(requestId, UnavailableJson)).ConfigureAwait(false);
    }
}