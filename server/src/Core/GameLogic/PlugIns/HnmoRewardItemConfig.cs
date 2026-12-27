// <copyright file="HnmoRewardItemConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Item reward entry used in HNMO reward lists (missions, gift codes, guild ladder, onboarding).</summary>
public class HnmoRewardItemConfig
{
    /// <summary>Gets or sets the item group.</summary>
    public byte Group { get; set; }

    /// <summary>Gets or sets the item number within the group.</summary>
    public short Number { get; set; }

    /// <summary>Gets or sets the item level (0..15).</summary>
    public byte Level { get; set; }

    /// <summary>Gets or sets the stack/quantity to grant.</summary>
    public int Count { get; set; } = 1;

    /// <summary>Gets or sets the durability override (0 for default).</summary>
    public byte Durability { get; set; }

    /// <summary>Gets or sets a value indicating whether the item has a skill option.</summary>
    public bool Skill { get; set; }

    /// <summary>Gets or sets a value indicating whether the item has a luck option.</summary>
    public bool Luck { get; set; }

    /// <summary>Gets or sets the additional option level (0..7).</summary>
    public byte OptionLevel { get; set; }

    /// <summary>Gets or sets the excellent bitmask.</summary>
    public int ExcellentOptions { get; set; }

    /// <summary>Gets or sets the optional character class number filter (<c>-1</c> for any class).</summary>
    public int ClassNumber { get; set; } = -1;

    /// <summary>Gets or sets a value indicating whether character stats are seeded before equipping.</summary>
    public bool StatsFirst { get; set; }
}
