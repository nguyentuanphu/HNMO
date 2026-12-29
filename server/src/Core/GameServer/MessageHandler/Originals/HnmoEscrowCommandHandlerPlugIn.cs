// <copyright file="HnmoEscrowCommandHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles escrow contract commands (F5:4C) from the client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoEscrowCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoEscrowCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C9F34FB9-1D57-C84F-AF3C-41123D8C465C")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoEscrowCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public byte Key => 0x4C;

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

        var request = (HnmoEscrowCommandRef)packet.Span;
        if (!HnmoF5HandlerGuards.IsSafeText(request.Payload, HnmoF5HandlerGuards.MaxC1Length))
        {
            return;
        }

        if (HnmoF5HandlerGuards.GetFeature<EscrowContractsPlugIn>(sender) is { } plugIn)
        {
            await plugIn.SendStateAsync(sender).ConfigureAwait(false);
        }
    }
}
