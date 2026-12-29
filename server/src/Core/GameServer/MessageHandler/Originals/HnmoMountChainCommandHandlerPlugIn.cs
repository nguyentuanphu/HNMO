// <copyright file="HnmoMountChainCommandHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Handles mount chain commands (F5:42) from the client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoMountChainCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoMountChainCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("2CE7890B-8431-9841-B473-E8DD22EC07D4")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoMountChainCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const string UnavailableJson = "{\"enabled\":false,\"stages\":[]}";

    /// <inheritdoc />
    public byte Key => 0x42;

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

        var request = (HnmoMountChainCommandRef)packet.Span;
        if (!HnmoF5HandlerGuards.IsSafeText(request.Id, HnmoF5HandlerGuards.MaxC1Length))
        {
            return;
        }

        await sender.InvokeViewPlugInAsync<IHnmoMountChainViewPlugIn>(v => v.ShowMountChainAsync(UnavailableJson, true)).ConfigureAwait(false);
    }
}
