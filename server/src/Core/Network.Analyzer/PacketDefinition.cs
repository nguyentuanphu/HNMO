// <copyright file="PacketDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer;

/// <summary>What is known about a packet.</summary>
/// <param name="Name">The name.</param>
/// <param name="ToServer">Whether clients send it; <c>null</c> if both sides do.</param>
/// <param name="Type">The first byte.</param>
/// <param name="Code">The code.</param>
/// <param name="SubCode">The code below that, if there is one.</param>
/// <param name="Length">The length, if it's always the same.</param>
/// <param name="Version">The version of the client as one number.</param>
/// <param name="Fields">The values.</param>
public sealed record PacketDefinition(string Name, bool? ToServer, byte Type, byte Code, byte? SubCode, int? Length, int Version, IReadOnlyList<PacketField> Fields);
