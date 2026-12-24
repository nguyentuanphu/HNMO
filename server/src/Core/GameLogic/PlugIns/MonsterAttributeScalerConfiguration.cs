// <copyright file="MonsterAttributeScalerConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>How much stronger the monsters are.</summary>
public class MonsterAttributeScalerConfiguration
{
    /// <summary>Gets or sets the percentage for all values; 0 if each one has its own.</summary>
    public float ScaleAllPercentage { get; set; }

    /// <summary>Gets or sets the percentage which is added to the damage.</summary>
    public float DamagePercentage { get; set; } = 25;

    /// <summary>Gets or sets the percentage which is added to the attack rate.</summary>
    public float AttackRatePercentage { get; set; } = 25;

    /// <summary>Gets or sets the percentage which is added to the defense rate.</summary>
    public float DefenseRatePercentage { get; set; } = 25;

    /// <summary>Gets or sets the percentage which is added to the defense.</summary>
    public float DefensePercentage { get; set; } = 25;

    /// <summary>Gets or sets the percentage which is added to the health.</summary>
    public float HealthPercentage { get; set; } = 25;

    /// <summary>Gets or sets the maps with their own percentage, which counts for all values there.</summary>
    public ICollection<MapPercentage> PerMap { get; set; } = [];

    /// <summary>The percentage of one map.</summary>
    public class MapPercentage
    {
        /// <summary>Gets or sets the number of the map.</summary>
        public short Map { get; set; }

        /// <summary>Gets or sets the percentage.</summary>
        public float Percentage { get; set; } = 25;
    }
}
