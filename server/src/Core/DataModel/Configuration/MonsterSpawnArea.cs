// <copyright file="MonsterSpawnArea.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

using HNMO.DataModel.Properties;
using HNMO.DataModel.Validation;

/// <summary>
/// An area in which monsters appear.
/// </summary>
[Cloneable]
public partial class MonsterSpawnArea : IMapArea
{
    /// <summary>Gets or sets the monster.</summary>
    public virtual MonsterDefinition? MonsterDefinition { get; set; }

    /// <summary>Gets or sets the map.</summary>
    public virtual GameMapDefinition? GameMap { get; set; }

    /// <summary>Gets or sets the first x-coordinate.</summary>
    [LessThanOrEqualTo(nameof(X2))]
    public byte X1 { get; set; }

    /// <summary>Gets or sets the first y-coordinate.</summary>
    [LessThanOrEqualTo(nameof(Y2))]
    public byte Y1 { get; set; }

    /// <summary>Gets or sets the second x-coordinate.</summary>
    public byte X2 { get; set; }

    /// <summary>Gets or sets the second y-coordinate.</summary>
    public byte Y2 { get; set; }

    /// <summary>Gets or sets the direction.</summary>
    public Direction Direction { get; set; }

    /// <summary>Gets or sets the quantity.</summary>
    public short Quantity { get; set; }

    /// <summary>Gets or sets the trigger.</summary>
    public SpawnTrigger SpawnTrigger { get; set; }

    /// <summary>Gets or sets the number of the wave.</summary>
    public byte WaveNumber { get; set; }

    /// <summary>Gets or sets the maximum health which replaces the usual one, if there is one.</summary>
    public int? MaximumHealthOverride { get; set; }

    /// <summary>Determines whether the area is a single point.</summary>
    /// <returns><c>true</c> if it is.</returns>
    public bool IsPoint() => this.X1 == this.X2 && this.Y1 == this.Y2;

    /// <inheritdoc />
    public override string ToString() => this.DescribeArea() + this.DescribeWave();

    private string DescribeArea()
    {
        return string.Format(
            this.IsPoint() ? Resources.SpawnPointSummary : Resources.SpawnAreaSummary,
            this.MonsterDefinition?.Designation,
            this.Quantity,
            this.X1,
            this.Y1,
            this.X2,
            this.Y2);
    }

    private string? DescribeWave()
    {
        return this.SpawnTrigger is SpawnTrigger.AutomaticDuringWave or SpawnTrigger.OnceAtWaveStart
            ? string.Format(Resources.SpawnWaveSummary, this.WaveNumber)
            : null;
    }
}
