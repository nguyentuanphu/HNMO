// <copyright file="PcUsage.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AntiCheat;

/// <summary>The game windows which are online from one computer.</summary>
/// <param name="Windows">The windows, the player's own included; 0 when the computer is unknown.</param>
/// <param name="MaxWindows">The windows the host allows per computer; 0 is no limit.</param>
/// <param name="FlaggedPeers">How many of the other windows were flagged for bot-like play a short time ago.</param>
/// <param name="IsOverLimit">Whether there are more windows than allowed (never for the host's own computer or an address exception).</param>
public readonly record struct PcUsage(int Windows, int MaxWindows, int FlaggedPeers, bool IsOverLimit);
