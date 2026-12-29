// <copyright file="HnmoMatchingCommandHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.S9Matching;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles F5:67 matching commands.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoMatchingCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoMatchingCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00002-0000-4000-8000-000000000019")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public class HnmoMatchingCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private readonly HnmoPacketRateLimiter _limiter = new(10, 4);

    /// <inheritdoc />
    public byte Key => 0x67;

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

        var json = packet.Length >= 5 ? ((HnmoMatchingCommandRef)packet.Span).Json : string.Empty;
        if (!HnmoF5HandlerGuards.IsSafeText(json, HnmoF5HandlerGuards.MaxC2JsonLength))
        {
            return;
        }

        await S9MatchingService.HandleAsync(sender, json).ConfigureAwait(false);
    }
}