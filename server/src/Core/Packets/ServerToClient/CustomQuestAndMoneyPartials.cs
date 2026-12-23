// <copyright file="CustomQuestAndMoneyPartials.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma warning disable SA1402 // File may only contain a single type
#pragma warning disable SA1649 // File name should match first type name

namespace HNMO.Network.Packets.ServerToClient;

using System;
using HNMO.Network.Packets;

/// <summary>
/// Packed 2-bit quest state indexing and size calculation for <see cref="LegacyQuestStateList"/>.
/// </summary>
public readonly partial struct LegacyQuestStateList
{
    private const int PackedStatesOffset = 4;

    /// <summary>Gets or sets the 2-bit <see cref="LegacyQuestState"/> at <paramref name="questIndex"/> (4 states per byte, LSB-first).</summary>
    /// <param name="questIndex">Zero-based quest index.</param>
    public LegacyQuestState this[int questIndex]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(questIndex);
            int bytePos = PackedStatesOffset + (questIndex / 4);
            int bitShift = (questIndex % 4) * 2;
            return (LegacyQuestState)this._buffer.Span[bytePos..].GetByteValue(2, bitShift);
        }

        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(questIndex);
            int bytePos = PackedStatesOffset + (questIndex / 4);
            int bitShift = (questIndex % 4) * 2;
            this._buffer.Span[bytePos..].SetByteValue((byte)value, 2, bitShift);
        }
    }

    /// <summary>Calculates the required wire byte count for <paramref name="stateCount"/> packed 2-bit quest states.</summary>
    /// <param name="stateCount">Number of quest state entries.</param>
    /// <returns>Required packet length in bytes.</returns>
    public static int GetRequiredSize(int stateCount)
        => PackedStatesOffset + (stateCount / 4) + ((stateCount % 4) > 0 ? 1 : 0);
}

/// <summary>
/// Packed 2-bit quest state indexing and size calculation for <see cref="LegacyQuestStateListRef"/>.
/// </summary>
public readonly ref partial struct LegacyQuestStateListRef
{
    private const int PackedStatesOffset = 4;

    /// <summary>Gets or sets the 2-bit <see cref="LegacyQuestState"/> at <paramref name="questIndex"/> (4 states per byte, LSB-first).</summary>
    /// <param name="questIndex">Zero-based quest index.</param>
    public LegacyQuestState this[int questIndex]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(questIndex);
            int bytePos = PackedStatesOffset + (questIndex / 4);
            int bitShift = (questIndex % 4) * 2;
            return (LegacyQuestState)this._buffer[bytePos..].GetByteValue(2, bitShift);
        }

        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(questIndex);
            int bytePos = PackedStatesOffset + (questIndex / 4);
            int bitShift = (questIndex % 4) * 2;
            this._buffer[bytePos..].SetByteValue((byte)value, 2, bitShift);
        }
    }

    /// <summary>Calculates the required wire byte count for <paramref name="stateCount"/> packed 2-bit quest states.</summary>
    /// <param name="stateCount">Number of quest state entries.</param>
    /// <returns>Required packet length in bytes.</returns>
    public static int GetRequiredSize(int stateCount)
        => PackedStatesOffset + (stateCount / 4) + ((stateCount % 4) > 0 ? 1 : 0);
}

/// <summary>
/// Non-contiguous 24-bit big-endian <see cref="Amount"/> accessor across bytes 10, 11, and 13 (skipping byte 12).
/// </summary>
public readonly partial struct MoneyDropped
{
    /// <summary>Gets or sets the 24-bit dropped Zen amount.</summary>
    public uint Amount
    {
        get
        {
            var span = this._buffer.Span;
            return ((uint)span[10] << 16) | ((uint)span[11] << 8) | span[13];
        }

        set
        {
            var span = this._buffer.Span;
            span[10] = (byte)((value >> 16) & 0xFF);
            span[11] = (byte)((value >> 8) & 0xFF);
            span[13] = (byte)(value & 0xFF);
        }
    }
}

/// <summary>
/// Non-contiguous 24-bit big-endian <see cref="Amount"/> accessor across bytes 10, 11, and 13 (skipping byte 12).
/// </summary>
public readonly ref partial struct MoneyDroppedRef
{
    /// <summary>Gets or sets the 24-bit dropped Zen amount.</summary>
    public uint Amount
    {
        get => ((uint)this._buffer[10] << 16) | ((uint)this._buffer[11] << 8) | this._buffer[13];
        set
        {
            this._buffer[10] = (byte)((value >> 16) & 0xFF);
            this._buffer[11] = (byte)((value >> 8) & 0xFF);
            this._buffer[13] = (byte)(value & 0xFF);
        }
    }
}

/// <summary>
/// Contiguous 24-bit big-endian <see cref="Amount"/> accessor across bytes 10, 11, and 12.
/// </summary>
public readonly partial struct MoneyDropped075
{
    /// <summary>Gets or sets the 24-bit dropped Zen amount.</summary>
    public uint Amount
    {
        get
        {
            var span = this._buffer.Span;
            return ((uint)span[10] << 16) | ((uint)span[11] << 8) | span[12];
        }

        set
        {
            var span = this._buffer.Span;
            span[10] = (byte)((value >> 16) & 0xFF);
            span[11] = (byte)((value >> 8) & 0xFF);
            span[12] = (byte)(value & 0xFF);
        }
    }
}

/// <summary>
/// Contiguous 24-bit big-endian <see cref="Amount"/> accessor across bytes 10, 11, and 12.
/// </summary>
public readonly ref partial struct MoneyDropped075Ref
{
    /// <summary>Gets or sets the 24-bit dropped Zen amount.</summary>
    public uint Amount
    {
        get => ((uint)this._buffer[10] << 16) | ((uint)this._buffer[11] << 8) | this._buffer[12];
        set
        {
            this._buffer[10] = (byte)((value >> 16) & 0xFF);
            this._buffer[11] = (byte)((value >> 8) & 0xFF);
            this._buffer[12] = (byte)(value & 0xFF);
        }
    }
}
