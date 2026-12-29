// <copyright file="HnmoLeftoversCommandHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Handles leftovers commands (F5:40) from the client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoLeftoversCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoLeftoversCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("71CD340F-2E22-7144-949B-08013EB9ECE4")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoLeftoversCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const string UnavailableJson = "{\"enabled\":false,\"items\":[]}";

    /// <inheritdoc />
    public byte Key => 0x40;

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

        var request = (HnmoLeftoversCommandRef)packet.Span;
        if (!HnmoF5HandlerGuards.IsSafeText(request.Id, HnmoF5HandlerGuards.MaxC1Length))
        {
            return;
        }

        await sender.InvokeViewPlugInAsync<IHnmoLeftoversViewPlugIn>(v => v.ShowLeftoversAsync(UnavailableJson, true)).ConfigureAwait(false);
    }
}
