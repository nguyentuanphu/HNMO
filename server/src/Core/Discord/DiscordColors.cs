// <copyright file="DiscordColors.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

/// <summary>Canonical 24-bit RGB embed colors (§3.3).</summary>
public static class DiscordColors
{
    /// <summary>Events, command answers, test messages, direct messages (<c>0x3498DB</c>).</summary>
    public const int Event = 0x3498DB;

    /// <summary>Castle Siege &amp; Staff alerts (<c>0xE67E22</c>).</summary>
    public const int CastleSiegeAndStaff = 0xE67E22;

    /// <summary>Rare item drops, Community RareDrop, status online (<c>0x2ECC71</c>).</summary>
    public const int SuccessGreen = 0x2ECC71;

    /// <summary>Boss kills, WorldBoss kill, status offline (<c>0xE74C3C</c>).</summary>
    public const int DangerRed = 0xE74C3C;

    /// <summary>Level/master-level milestones and other Community highlights (<c>0xF1C40F</c>).</summary>
    public const int MilestoneGold = 0xF1C40F;

    /// <summary>Global notices &amp; GM <c>/announce</c> (<c>0x9B59B6</c>).</summary>
    public const int NoticePurple = 0x9B59B6;
}
