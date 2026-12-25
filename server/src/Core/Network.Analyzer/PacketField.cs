// <copyright file="PacketField.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer;

/// <summary>A value in a packet, or in a part of it.</summary>
/// <param name="Name">The name.</param>
/// <param name="Offset">Where it starts, in bytes.</param>
/// <param name="Type">The type, as the definitions write it.</param>
/// <param name="IsBigEndian">Whether the highest byte is the first.</param>
/// <param name="Length">The length in bytes; <c>null</c> if it goes to the end.</param>
/// <param name="BitOffset">The first bit, if it shares its byte.</param>
/// <param name="BitCount">The number of bits, if it shares its byte.</param>
/// <param name="IsHidden">Whether it's sent obfuscated, such as a password. Then only its bytes are shown.</param>
/// <param name="DefaultValue">The value which it always has.</param>
/// <param name="Names">The names of its values, if it has some.</param>
/// <param name="Elements">What it consists of, if it's a list.</param>
/// <param name="CountField">The field before it with the number of elements.</param>
/// <param name="FixedCount">The number of elements, if it's always the same.</param>
public sealed record PacketField(
    string Name,
    int Offset,
    string Type,
    bool IsBigEndian,
    int? Length,
    int? BitOffset,
    int? BitCount,
    bool IsHidden,
    ulong? DefaultValue,
    IReadOnlyDictionary<ulong, string>? Names,
    PacketStructure? Elements,
    string? CountField,
    int? FixedCount);
