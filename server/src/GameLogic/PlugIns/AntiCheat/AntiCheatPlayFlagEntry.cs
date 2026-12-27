// <copyright file="AntiCheatPlayFlagEntry.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AntiCheat;

using System;

/// <summary>
/// A player flagged for the host's review because of a bot-like play signal, saved in <see cref="HnmoStateStore"/>
/// (<c>antiCheatPlayFlags</c>). A flag never does anything to the player.
/// </summary>
public sealed class AntiCheatPlayFlagEntry
{
    /// <summary>Gets or sets the record's id.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the account.</summary>
    public string Account { get; set; } = string.Empty;

    /// <summary>Gets or sets the character; empty when the flag was raised at the login.</summary>
    public string Character { get; set; } = string.Empty;

    /// <summary>Gets or sets the player's address. Only context: players are never flagged for sharing one.</summary>
    public string IpAddress { get; set; } = string.Empty;

    /// <summary>Gets or sets the computer's id, when the client sent one.</summary>
    public string ClientMachineId { get; set; } = string.Empty;

    /// <summary>Gets or sets the game windows of that computer when the flag was raised; 0 when unknown.</summary>
    public int PcWindows { get; set; }

    /// <summary>Gets or sets the windows the host allowed per computer then; 0 is no limit.</summary>
    public int PcMaxWindows { get; set; }

    /// <summary>Gets or sets how many other windows of that computer were flagged for bot-like play too.</summary>
    public int PcFlaggedPeers { get; set; }

    /// <summary>Gets or sets the signal (<see cref="AntiCheatSignal"/>).</summary>
    public string Signal { get; set; } = string.Empty;

    /// <summary>Gets or sets the reason in English.</summary>
    public string Details { get; set; } = string.Empty;

    /// <summary>Gets or sets the reason in Vietnamese.</summary>
    public string DetailsVi { get; set; } = string.Empty;

    /// <summary>Gets or sets how often the player was flagged for this signal.</summary>
    public int HitCount { get; set; }

    /// <summary>Gets or sets when the player was flagged first (UTC).</summary>
    public DateTime FirstFlaggedAtUtc { get; set; }

    /// <summary>Gets or sets when the player was flagged last (UTC).</summary>
    public DateTime LastFlaggedAtUtc { get; set; }
}
