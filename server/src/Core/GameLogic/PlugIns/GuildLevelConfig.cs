// <copyright file="GuildLevelConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Defines a guild level threshold and passive blessing bonuses.</summary>
public class GuildLevelConfig
{
    /// <summary>Gets or sets the guild level (1..10).</summary>
    public int Level { get; set; } = 1;

    /// <summary>Gets or sets the cumulative guild XP required to reach this level.</summary>
    public int Xp { get; set; }

    /// <summary>Gets or sets the experience percentage bonus granted to online guild members.</summary>
    public int ExperiencePercent { get; set; }

    /// <summary>Gets or sets the Zen drop percentage bonus granted to online guild members.</summary>
    public int ZenPercent { get; set; }

    /// <summary>Gets or sets the flat defense bonus granted to online guild members.</summary>
    public int Defense { get; set; }
}
