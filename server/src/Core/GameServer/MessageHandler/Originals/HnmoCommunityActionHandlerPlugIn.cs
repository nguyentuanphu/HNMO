// <copyright file="HnmoCommunityActionHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles community reward actions (F5:16) from the client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoCommunityActionHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoCommunityActionHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("33831C02-86E8-874A-8083-E80F81393A51")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoCommunityActionHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const string UnavailableJson = "{\"enabled\":false,\"ok\":false,\"message\":\"unavailable\",\"items\":[]}";

    /// <inheritdoc />
    public byte Key => 0x16;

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

        var request = (HnmoCommunityActionRef)packet.Span;
        if (!HnmoF5HandlerGuards.IsSafeText(request.Argument, HnmoF5HandlerGuards.MaxC1Length))
        {
            return;
        }

        await sender.InvokeViewPlugInAsync<IHnmoCommunityViewPlugIn>(v => v.ShowCommunityAsync(UnavailableJson, true)).ConfigureAwait(false);
    }
}
