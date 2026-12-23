// <copyright file="PacketHeaderException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Buffers;

/// <summary>
/// Exception raised when a received frame header violates framing rules.
/// </summary>
public sealed class InvalidPacketHeaderException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="InvalidPacketHeaderException"/> class.
    /// </summary>
    /// <param name="header">The offending header bytes (copied).</param>
    /// <param name="bufferContent">Snapshot of the inspected buffer (copied).</param>
    /// <param name="position">Raw segment position from <see cref="SequencePosition.GetInteger"/> (spec Q11).</param>
    public InvalidPacketHeaderException(byte[] header, byte[] bufferContent, int position)
        : base(FormatMessage(header, bufferContent, position))
    {
        this.Header = header is null ? Array.Empty<byte>() : (byte[])header.Clone();
        this.BufferContent = bufferContent is null ? Array.Empty<byte>() : (byte[])bufferContent.Clone();
        this.Position = position;
    }

    /// <summary>Gets a defensive copy of the invalid header bytes.</summary>
    public byte[] Header { get; }

    /// <summary>Gets a defensive copy of the buffered bytes observed when the failure occurred.</summary>
    public byte[] BufferContent { get; }

    /// <summary>Gets the buffer segment position recorded via <see cref="SequencePosition.GetInteger"/>.</summary>
    public int Position { get; }

    private static string FormatMessage(byte[]? header, byte[]? bufferContent, int position)
    {
        var headerHex = header is null ? string.Empty : header.AsString();
        var bufferHex = bufferContent is null ? string.Empty : bufferContent.AsString();
        return $"Invalid packet header [{headerHex}] at buffer position {position}. Buffer: [{bufferHex}]";
    }
}
