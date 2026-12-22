// <copyright file="Gate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// An area of a map.
/// </summary>
[Cloneable]
public partial class Gate : IMapArea
{
    /// <summary>Gets or sets the first x-coordinate.</summary>
    public byte X1 { get; set; }

    /// <summary>Gets or sets the first y-coordinate.</summary>
    public byte Y1 { get; set; }

    /// <summary>Gets or sets the second x-coordinate.</summary>
    public byte X2 { get; set; }

    /// <summary>Gets or sets the second y-coordinate.</summary>
    public byte Y2 { get; set; }

    /// <inheritdoc />
    public override string ToString()
    {
        var start = $"({this.X1}, {this.Y1})";
        return this.X1 == this.X2 && this.Y1 == this.Y2 ? start : $"{start} - ({this.X2}, {this.Y2})";
    }
}
