// <copyright file="IMapArea.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// An area of a map.
/// </summary>
public interface IMapArea
{
    /// <summary>Gets or sets the first x-coordinate.</summary>
    byte X1 { get; set; }

    /// <summary>Gets or sets the first y-coordinate.</summary>
    byte Y1 { get; set; }

    /// <summary>Gets or sets the second x-coordinate.</summary>
    byte X2 { get; set; }

    /// <summary>Gets or sets the second y-coordinate.</summary>
    byte Y2 { get; set; }
}
