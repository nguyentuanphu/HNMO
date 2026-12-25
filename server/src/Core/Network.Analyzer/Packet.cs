// <copyright file="Packet.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer;

/// <summary>A packet which was seen on a connection.</summary>
/// <param name="timestamp">The time since the start of the capture.</param>
/// <param name="data">The bytes. They must not change any more.</param>
/// <param name="toServer">Whether the client sent it.</param>
/// <param name="analyzer">Knows the packets.</param>
/// <param name="clientVersion">The version of the client as one number, if it's known.</param>
public class Packet(TimeSpan timestamp, byte[] data, bool toServer, PacketAnalyzer? analyzer = null, int? clientVersion = null)
{
    private (PacketDefinition? Value, bool IsKnown) _definition;

    /// <summary>Gets the time since the start of the capture.</summary>
    public TimeSpan Timestamp => timestamp;

    /// <summary>Gets the first byte, which says how long the length is and whether the packet is encrypted.</summary>
    public byte Type => data[0];

    /// <summary>Gets the code.</summary>
    public byte Code => this.CodeOffset < data.Length ? data[this.CodeOffset] : (byte)0;

    /// <summary>Gets the byte after the code, which can be a code, too.</summary>
    public byte? SubCode => this.CodeOffset + 1 < data.Length ? data[this.CodeOffset + 1] : null;

    /// <summary>Gets the bytes from the code on.</summary>
    public Memory<byte> InnerData => data.AsMemory(Math.Min(this.CodeOffset, data.Length));

    /// <summary>Gets a value indicating whether the client sent it.</summary>
    public bool ToServer => toServer;

    /// <summary>Gets the direction as text.</summary>
    public string Direction => toServer ? "C->S" : "S->C";

    /// <summary>Gets the length in bytes.</summary>
    public int Size => data.Length;

    /// <summary>Gets the bytes as text.</summary>
    public string Data => ToText(data);

    /// <summary>Gets the name.</summary>
    public string Name => this.Definition?.Name ?? "Unknown";

    /// <summary>Gets the code together with the one below it, if the packet has one.</summary>
    public ushort DisplayCode => this is { Definition.SubCode: not null, SubCode: { } subCode } ? (ushort)((this.Code << 8) | subCode) : this.Code;

    /// <summary>Gets all bytes.</summary>
    internal ReadOnlyMemory<byte> Bytes => data;

    private PacketDefinition? Definition
    {
        get
        {
            if (!this._definition.IsKnown)
            {
                this._definition = (analyzer?.ExtractPacketDefinition(this, clientVersion), true);
            }

            return this._definition.Value;
        }
    }

    private int CodeOffset => (this.Type & 1) == 0 ? 3 : 2;

    /// <summary>Writes bytes as text.</summary>
    /// <param name="data">The bytes.</param>
    /// <returns>The text, such as <c>C1 04 00 01</c>.</returns>
    internal static string ToText(ReadOnlySpan<byte> data)
    {
        const string digits = "0123456789ABCDEF";
        var result = new StringBuilder(data.Length * 3);
        foreach (var value in data)
        {
            result.Append(result.Length > 0 ? " " : string.Empty).Append(digits[value >> 4]).Append(digits[value & 0xF]);
        }

        return result.ToString();
    }
}
