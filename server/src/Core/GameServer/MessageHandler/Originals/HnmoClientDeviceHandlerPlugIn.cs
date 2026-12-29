// <copyright file="HnmoClientDeviceHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.Buffers.Binary;
using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameServer.Properties;
using Microsoft.Extensions.Logging;

/// <summary>Handles <c>C1 F5:70</c> client device, viewport, and platform metadata reports with strict bounds and rate limits.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoClientDeviceHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoClientDeviceHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00003-0000-4000-8000-000000000004")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public sealed class HnmoClientDeviceHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <summary>Sub-code for client device metadata reporting.</summary>
    public const byte SubCode = 0x70;

    private const int MaxPlatformLength = 32;
    private const int MaxViewportDimension = 16384;

    private static readonly ConditionalWeakTable<Player, ClientDeviceMetadata> Devices = new();

    private readonly HnmoPacketRateLimiter _limiter = new(5, 0.5);

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public byte Key => SubCode;

    /// <summary>Gets the last validated device metadata recorded for <paramref name="player"/>, if any.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The recorded metadata, or <c>null</c>.</returns>
    public static ClientDeviceMetadata? GetRecordedDevice(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return Devices.TryGetValue(player, out var value) ? value : null;
    }

    /// <inheritdoc />
    public ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5HandlerGuards.TryEnter(player, packet.Span, 9, 64, this._limiter, out var sender))
        {
            return default;
        }

        var span = packet.Span;
        var width = Math.Clamp((int)BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(4, 2)), 1, MaxViewportDimension);
        var height = Math.Clamp((int)BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(6, 2)), 1, MaxViewportDimension);
        var rawPlatform = Encoding.UTF8.GetString(span[8..]).TrimEnd('\0').Trim();
        if (rawPlatform.Length == 0 || !HnmoF5HandlerGuards.IsSafeText(rawPlatform, MaxPlatformLength))
        {
            return default;
        }

        var sanitized = new string([.. rawPlatform.Where(c => c is >= ' ' and <= '~')]);
        if (sanitized.Length == 0)
        {
            return default;
        }

        Devices.AddOrUpdate(sender, new ClientDeviceMetadata(sanitized, width, height));
        sender.Logger.LogDebug("Recorded client device metadata {Platform} ({Width}x{Height}).", sanitized, width, height);
        return default;
    }

    /// <summary>Immutable validated client device metadata snapshot.</summary>
    /// <param name="Platform">Sanitized platform label.</param>
    /// <param name="ViewportWidth">Clamped viewport width.</param>
    /// <param name="ViewportHeight">Clamped viewport height.</param>
    public sealed record ClientDeviceMetadata(string Platform, int ViewportWidth, int ViewportHeight);
}
