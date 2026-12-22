// <copyright file="GameMapTerrainVariant.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// A variant of the terrain of a map.
/// </summary>
[Cloneable]
public partial class GameMapTerrainVariant
{
    /// <summary>Gets or sets the number.</summary>
    public short Number { get; set; }

    /// <summary>Gets or sets the description.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>Gets or sets the terrain data.</summary>
    public byte[]? TerrainData { get; set; }

    /// <inheritdoc />
    public override string ToString() => $"{this.Number}: {this.Description}";
}
