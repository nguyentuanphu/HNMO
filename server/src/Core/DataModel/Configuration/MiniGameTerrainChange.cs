// <copyright file="MiniGameTerrainChange.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

using HNMO.DataModel.Properties;

/// <summary>
/// A change of the terrain during a mini game.
/// </summary>
[Cloneable]
public partial class MiniGameTerrainChange
{
    /// <summary>Gets or sets the attribute of the terrain.</summary>
    public TerrainAttributeType TerrainAttribute { get; set; }

    /// <summary>Gets or sets a value indicating whether the attribute is set.</summary>
    public bool SetTerrainAttribute { get; set; }

    /// <summary>Gets or sets a value indicating whether the client has to be updated.</summary>
    public bool IsClientUpdateRequired { get; set; }

    /// <summary>Gets or sets the x-coordinate of the start.</summary>
    public byte StartX { get; set; }

    /// <summary>Gets or sets the y-coordinate of the start.</summary>
    public byte StartY { get; set; }

    /// <summary>Gets or sets the x-coordinate of the end.</summary>
    public byte EndX { get; set; }

    /// <summary>Gets or sets the y-coordinate of the end.</summary>
    public byte EndY { get; set; }

    /// <inheritdoc />
    public override string ToString()
    {
        return string.Format(
            Resources.TerrainChangeSummary,
            this.SetTerrainAttribute ? Resources.TerrainSet : Resources.TerrainRemove,
            this.TerrainAttribute.GetEnumCaption(),
            this.StartX,
            this.StartY,
            this.EndX,
            this.EndY,
            this.IsClientUpdateRequired ? Resources.TerrainWithClientUpdate : Resources.TerrainWithoutClientUpdate);
    }
}
