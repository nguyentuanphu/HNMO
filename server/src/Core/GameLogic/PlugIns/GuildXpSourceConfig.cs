// <copyright file="GuildXpSourceConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Defines whether a guild XP source is enabled and how much XP it awards.</summary>
public class GuildXpSourceConfig
{
    /// <summary>Gets or sets a value indicating whether this XP source is enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the XP awarded per occurrence.</summary>
    public int Xp { get; set; }
}
