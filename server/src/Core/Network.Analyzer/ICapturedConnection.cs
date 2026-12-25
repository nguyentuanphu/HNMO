// <copyright file="ICapturedConnection.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer;

using System.ComponentModel;

/// <summary>The packets of a connection.</summary>
public interface ICapturedConnection
{
    /// <summary>Gets the name to show.</summary>
    string Name { get; }

    /// <summary>Gets the packets, the oldest first.</summary>
    BindingList<Packet> PacketList { get; }

    /// <summary>Gets the time at which the capture started, in UTC.</summary>
    DateTime StartTimestamp { get; }
}
