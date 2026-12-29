// <copyright file="HnmoAutoErrorReportHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns.BugReports;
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

        if (packet.Length > 6 && packet.Span[5..^1].Contains((byte)0))
        {
            return default;
        }

        var report = (HnmoAutoErrorReportRef)packet.Span;
        var json = packet.Length >= 6 ? report.Json : string.Empty;
        if (!HnmoF5HandlerGuards.IsSafeText(json, HnmoF5HandlerGuards.MaxC2JsonLength))
        {
            return default;
        }

        if (BugReportsPlugIn.Find(sender.GameContext) is { } plugIn)
        {
            var (ok, error, entry) = plugIn.Submit(sender, "auto_error", "Client error report", json, sender.GameContext.Clock.UtcNow);
            if (ok && entry is not null)
            {
                sender.Logger.LogInformation("Stored client error report {ReportId} ({Length} bytes).", entry.Id, json.Length);
            }
            else
            {
                sender.Logger.LogDebug("Dropped client error report ({Error}, {Length} bytes).", error, json.Length);
            }

            return default;
        }

        sender.Logger.LogInformation("Received client error report ({Length} bytes).", json.Length);
        return default;
    }
}
