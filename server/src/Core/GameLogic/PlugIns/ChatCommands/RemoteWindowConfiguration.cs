// <copyright file="RemoteWindowConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using HNMO.Interfaces;

/// <summary>The settings of a command which opens the window of an NPC from afar.</summary>
/// <remarks>Unconfirmed: what counts as the VIP level.</remarks>
public abstract class RemoteWindowConfiguration
{
    /// <summary>Gets or sets the level which is needed.</summary>
    public int MinimumLevel { get; set; } = 1;

    /// <summary>Gets or sets a value indicating whether it also works where it isn't safe.</summary>
    public bool AllowOutsideSafezone { get; set; }

    /// <summary>Gets or sets the VIP level which is needed; 0 for everybody.</summary>
    public int MinimumVipLevel { get; set; }

    /// <summary>Gets or sets what a player is told whose VIP level is too low.</summary>
    public LocalizedString InsufficientVipLevelMessage { get; set; } = "Your VIP level is too low for this command.||vi=Cấp VIP của bạn chưa đủ để dùng lệnh này.";
}
