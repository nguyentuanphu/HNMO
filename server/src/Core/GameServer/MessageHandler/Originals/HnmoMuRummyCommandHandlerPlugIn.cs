// <copyright file="HnmoMuRummyCommandHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles F5:6C Mu Rummy commands.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoMuRummyCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoMuRummyCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00002-0000-4000-8000-00000000001B")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public class HnmoMuRummyCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const string UnavailableJson = "{\"ok\":false,\"enabled\":false,\"active\":false,\"error\":\"disabled\",\"message\":\"Mu Rummy is disabled.\"}";

    private readonly HnmoPacketRateLimiter _limiter = new(10, 4);

    /// <inheritdoc />
    public byte Key => 0x6C;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5Dispatch.IsEnteredWorld(player, out var sender)
            || !HnmoF5Dispatch.IsWithinBounds(packet, 4)
            || !this._limiter.TryTake(sender))
        {
            return;
        }

        var json = packet.Length >= 5 ? ((HnmoMuRummyCommandRef)packet.Span).Json : string.Empty;
        if (!HnmoF5HandlerGuards.IsSafeText(json, HnmoF5HandlerGuards.MaxC2JsonLength))
        {
            return;
        }

        if (S6EventsPlugIn.Find(sender.GameContext) is { } plugIn)
        {
            await plugIn.HandleMuRummyAsync(sender, json).ConfigureAwait(false);
            return;
        }

        await sender.InvokeViewPlugInAsync<IHnmoS9ServerFeaturesViewPlugIn>(v => v.ShowMuRummyStateAsync(UnavailableJson)).ConfigureAwait(false);
    }
}
