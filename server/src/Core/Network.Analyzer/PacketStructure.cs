// <copyright file="PacketStructure.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer;

/// <summary>An element of a list in a packet.</summary>
/// <param name="Name">The name.</param>
/// <param name="Length">The length in bytes; <c>null</c> if it depends on the content.</param>
/// <param name="Fields">The values.</param>
public sealed record PacketStructure(string Name, int? Length, IReadOnlyList<PacketField> Fields);
