// <copyright file="HnmoTeleportNpcCommandHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles F5:4A teleport NPC commands.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoTeleportNpcCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoTeleportNpcCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00002-0000-4000-8000-000000000011")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public class HnmoTeleportNpcCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const string UnavailableJson = "{\"enabled\":false,\"destinations\":[]}";

    private readonly HnmoPacketRateLimiter _limiter = new(10, 4);

    /// <inheritdoc />
    public byte Key => 0x4A;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5Dispatch.IsEnteredWorld(player, out var sender)
            || !HnmoF5Dispatch.IsWithinBounds(packet, 5)
            || !this._limiter.TryTake(sender))
        {
            return;
        }

        var request = (HnmoTeleportNpcCommandRef)packet.Span;
        if (!HnmoF5HandlerGuards.IsSafeText(request.DestinationId, HnmoF5HandlerGuards.MaxC1Length))
        {
            return;
        }

        if (HnmoF5HandlerGuards.GetFeature<TeleportNpcPlugIn>(sender) is { } plugIn)
        {
            await plugIn.HandleCommandAsync(sender, request.Action, request.DestinationId).ConfigureAwait(false);
            return;
        }

        await sender.InvokeViewPlugInAsync<IHnmoTeleportNpcViewPlugIn>(v => v.ShowTeleportNpcStateAsync(UnavailableJson, true)).ConfigureAwait(false);
    }
}