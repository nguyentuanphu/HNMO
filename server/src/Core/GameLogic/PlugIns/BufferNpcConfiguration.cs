// <copyright file="BufferNpcConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Configuration for <see cref="BufferNpcPlugIn"/>.</summary>
public class BufferNpcConfiguration
{
    /// <summary>Gets or sets the maximum character level allowed to receive buffs (0 or negative for no limit).</summary>
    public int MaxLevel { get; set; } = 220;

    /// <summary>Gets or sets the maximum character resets allowed to receive buffs (negative for no limit).</summary>
    public int MaxResets { get; set; } = -1;

    /// <summary>Gets or sets the buff duration in seconds.</summary>
    public int DurationSeconds { get; set; } = 1800;

    /// <summary>Gets or sets the Zen fee charged per buff interaction.</summary>
    public int ZenCost { get; set; }

    /// <summary>Gets or sets the NPC definition numbers handled by the buffer NPC.</summary>
    public IList<int> NpcNumbers { get; set; } = [257];

    /// <summary>Gets or sets the magic effect numbers applied to the player.</summary>
    public IList<int> BuffEffectNumbers { get; set; } = [3, 1, 2];
}
