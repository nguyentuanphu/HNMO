// <copyright file="HnmoArenaTravelRequestHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Handles Arena travel requests (F5:52) from the client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoArenaTravelRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoArenaTravelRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("34D38DD4-C1D1-1448-88C5-059511BF56C7")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoArenaTravelRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const string UnavailableJson = "{\"enabled\":false,\"ok\":false,\"message\":\"unavailable\"}";

    /// <inheritdoc />
    public byte Key => 0x52;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <summary>Gets or sets the per-handler rate limiter.</summary>
    internal HnmoPacketRateLimiter RateLimiter { get; set; } = new(20, 10.0);

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5HandlerGuards.TryEnter(player, packet.Span, 6, 6, this.RateLimiter, out var sender))
        {
            return;
        }

        _ = (HnmoArenaTravelRequestRef)packet.Span;
        await sender.InvokeViewPlugInAsync<IHnmoArenaTravelViewPlugIn>(v => v.ShowArenaTravelAsync(UnavailableJson)).ConfigureAwait(false);
    }
}
