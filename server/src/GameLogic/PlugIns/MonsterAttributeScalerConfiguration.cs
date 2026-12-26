// <copyright file="MonsterAttributeScalerConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.DataModel.Configuration;

/// <summary>
/// Configuration for the <see cref="MonsterAttributeScaler"/>.
/// </summary>
public class MonsterAttributeScalerConfiguration
{
    /// <summary>The smallest percentage: the base value.</summary>
    public const float Minimum = 0;

    /// <summary>The largest percentage, far above everything a player can fight.</summary>
    public const float Maximum = 1_000_000;

    /// <summary>
    /// Gets or sets the percentage applied to all stats at once.
    /// Above 0, it counts instead of the individual values, which are kept for the time after it.
    /// </summary>
    [System.ComponentModel.DataAnnotations.Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.MonsterAttributeScalerConfiguration_ScaleAllPercentage_Caption), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    [System.ComponentModel.DataAnnotations.Range(Minimum, Maximum)]
    public float ScaleAllPercentage { get; set; }

    /// <summary>
    /// Gets or sets the percentage by which monster damage (MinPhysBaseDmg, MaxPhysBaseDmg) is increased.
    /// </summary>
    [System.ComponentModel.DataAnnotations.Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.MonsterAttributeScalerConfiguration_DamagePercentage_Caption), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    [System.ComponentModel.DataAnnotations.Range(Minimum, Maximum)]
    public float DamagePercentage { get; set; } = 25.0f;

    /// <summary>
    /// Gets or sets the percentage by which the monster attack rate is increased.
    /// </summary>
    [System.ComponentModel.DataAnnotations.Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.MonsterAttributeScalerConfiguration_AttackRatePercentage_Caption), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    [System.ComponentModel.DataAnnotations.Range(Minimum, Maximum)]
    public float AttackRatePercentage { get; set; } = 25.0f;

    /// <summary>
    /// Gets or sets the percentage by which monster defense rate is increased.
    /// </summary>
    [System.ComponentModel.DataAnnotations.Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.MonsterAttributeScalerConfiguration_DefenseRatePercentage_Caption), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    [System.ComponentModel.DataAnnotations.Range(Minimum, Maximum)]
    public float DefenseRatePercentage { get; set; } = 25.0f;

    /// <summary>
    /// Gets or sets the percentage by which monster defense is increased.
    /// </summary>
    [System.ComponentModel.DataAnnotations.Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.MonsterAttributeScalerConfiguration_DefensePercentage_Caption), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    [System.ComponentModel.DataAnnotations.Range(Minimum, Maximum)]
    public float DefensePercentage { get; set; } = 25.0f;

    /// <summary>
    /// Gets or sets the percentage by which monster maximum health is increased.
    /// </summary>
    [System.ComponentModel.DataAnnotations.Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.MonsterAttributeScalerConfiguration_HealthPercentage_Caption), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    [System.ComponentModel.DataAnnotations.Range(Minimum, Maximum)]
    public float HealthPercentage { get; set; } = 25.0f;

    /// <summary>
    /// Gets or sets the maps with their own strength. On a map of this list, all five stats of the monsters are
    /// increased by the map's percentage instead of the values above.
    /// </summary>
    [HNMO.DataModel.Composition.MemberOfAggregate]
    [System.ComponentModel.DataAnnotations.ScaffoldColumn(true)]
    public ICollection<MonsterMapStrength> PerMap { get; set; } = new List<MonsterMapStrength>();

    /// <summary>The percentage which counts for a stat on the maps without their own strength.</summary>
    /// <param name="individualPercentage">The individual value of the stat.</param>
    /// <returns>The percentage for all stats, if it is above 0; otherwise the individual one.</returns>
    public float Effective(float individualPercentage) => this.ScaleAllPercentage > 0 ? this.ScaleAllPercentage : individualPercentage;

    /// <summary>The percentage of a map from <see cref="PerMap"/>, or <c>null</c> if the map uses the values for all maps.</summary>
    /// <param name="mapNumber">The number of the map.</param>
    /// <returns>The percentage, or <c>null</c>.</returns>
    public float? PercentageForMap(short mapNumber) =>
        this.PerMap?.LastOrDefault(entry => entry.Map?.Number == mapNumber)?.Percentage;

    /// <summary>
    /// The strength of the monsters on one map.
    /// </summary>
    public class MonsterMapStrength
    {
        /// <summary>
        /// Gets or sets the map.
        /// </summary>
        public GameMapDefinition? Map { get; set; }

        /// <summary>
        /// Gets or sets the percentage by which all five stats of the monsters on the map are increased.
        /// </summary>
        [System.ComponentModel.DataAnnotations.Range(Minimum, Maximum)]
        public float Percentage { get; set; } = 25.0f;

        /// <inheritdoc />
        public override string ToString() => $"{this.Map?.Name ?? "?"}: +{this.Percentage}%";
    }
}
