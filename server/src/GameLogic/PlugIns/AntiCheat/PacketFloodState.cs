// <copyright file="PacketFloodState.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AntiCheat;

/// <summary>The packet counter of one player (<see cref="AntiCheatEngine.EvaluatePacketFlood"/>): three numbers, no list.</summary>
public sealed class PacketFloodState
{
    /// <summary>Gets or sets when the current window started, in milliseconds; <c>null</c> before the first packet.</summary>
    public long? WindowStartMs { get; set; }

    /// <summary>Gets or sets the packets of the current window.</summary>
    public int PacketsInWindow { get; set; }

    /// <summary>Gets or sets how many windows in a row went over the limit.</summary>
    public int OverLimitWindows { get; set; }
}
