// <copyright file="HnmoTimetableCommandHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameServer.Properties;

/// <summary>Handles F5:32 event timetable commands.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoTimetableCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoTimetableCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00002-0000-4000-8000-00000000000D")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public class HnmoTimetableCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private readonly HnmoPacketRateLimiter _limiter = new(10, 4);

    /// <inheritdoc />
    public byte Key => 0x32;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5Dispatch.IsEnteredWorld(player, out var sender)
            || !HnmoF5Dispatch.IsWithinBounds(packet, 4)
            || !this._limiter.TryTake(sender))
        {
            return default;
        }

        return default;
    }
}