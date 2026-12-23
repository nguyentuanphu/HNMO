// <copyright file="PacketWriter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

/// <summary>Writes a packet.</summary>
/// <param name="packet">The space for the whole packet. All bytes are 0.</param>
internal delegate void PacketWriter(Span<byte> packet);
