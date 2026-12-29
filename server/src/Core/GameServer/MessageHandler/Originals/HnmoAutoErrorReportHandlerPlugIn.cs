// <copyright file="HnmoAutoErrorReportHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;
using Microsoft.Extensions.Logging;

/// <summary>Handles F5:60 automated client error reports.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoAutoErrorReportHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoAutoErrorReportHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00002-0000-4000-8000-000000000016")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public class HnmoAutoErrorReportHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private readonly HnmoPacketRateLimiter _limiter = new(10, 4);

    /// <inheritdoc />
    public byte Key => 0x60;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5Dispatch.IsEnteredWorld(player, out var sender)
            || !HnmoF5Dispatch.IsWithinBounds(packet, 5)
            || !this._limiter.TryTake(sender))
        {
            return default;
        }

        var report = (HnmoAutoErrorReportRef)packet.Span;
        if (!HnmoF5HandlerGuards.IsSafeText(report.Json, HnmoF5HandlerGuards.MaxC2JsonLength))
        {
            return default;
        }

        sender.Logger.LogInformation("Received client error report ({Length} bytes).", report.Json.Length);
        return default;
    }
}