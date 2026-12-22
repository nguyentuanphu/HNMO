// <copyright file="TerrainAttributeType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// The attributes of terrain. The values are powers of two, but the type is not marked as flags.
/// </summary>
public enum TerrainAttributeType
{
    /// <summary>A safezone.</summary>
    Safezone = 1,

    /// <summary>A character.</summary>
    Character = 2,

    /// <summary>Blocked.</summary>
    Blocked = 4,

    /// <summary>No ground.</summary>
    NoGround = 8,

    /// <summary>Water.</summary>
    Water = 16,
}
