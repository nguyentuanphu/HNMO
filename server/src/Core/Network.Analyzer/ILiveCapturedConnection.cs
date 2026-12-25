// <copyright file="ILiveCapturedConnection.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer;

using System.ComponentModel;

/// <summary>A connection whose packets are captured now.</summary>
public interface ILiveCapturedConnection : ICapturedConnection, IPacketCaptureSink, INotifyPropertyChanged
{
    /// <summary>Gets the identifier of the connection.</summary>
    Guid Id { get; }

    /// <summary>Gets the number of packets which are kept. Then the oldest go.</summary>
    int MaximumPacketCount { get; }

    /// <summary>Gets the number of packets in the list.</summary>
    int PacketCount { get; }

    /// <summary>Gets the number of all packets, also of those which are gone. It shows that a full list has new ones.</summary>
    long TotalPacketsCaptured { get; }

    /// <summary>Gets the time of the last change, in UTC.</summary>
    DateTime Timestamp { get; }

    /// <summary>Gets a copy of the packets, which is safe while others are captured.</summary>
    /// <returns>The packets.</returns>
    IReadOnlyList<Packet> GetPackets();
}
