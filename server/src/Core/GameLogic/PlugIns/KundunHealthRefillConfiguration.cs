// <copyright file="KundunHealthRefillConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>How Kundun recovers.</summary>
public class KundunHealthRefillConfiguration
{
    /// <summary>Gets or sets the number of the monster.</summary>
    public short MonsterNumber { get; set; } = 275;

    /// <summary>Gets or sets the health which it gets each second.</summary>
    public int HealthPerSecond { get; set; } = 400;

    /// <summary>Gets or sets the health which it gets in addition after each interval.</summary>
    public int HealthPerInterval { get; set; } = 15_000;

    /// <summary>Gets or sets the interval.</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(10);
}
