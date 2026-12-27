// <copyright file="MapObject.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Map.Map;

/// <summary>Live map entity payload sent to JS interop (§3.5).</summary>
public sealed class MapObject
{
    /// <summary>Gets or sets the entity ID.</summary>
    public int Id { get; set; }

    /// <summary>Gets or sets the display name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the map ID.</summary>
    public int MapId { get; set; }

    /// <summary>Gets or sets the X coordinate.</summary>
    public byte X { get; set; }

    /// <summary>Gets or sets the Y coordinate.</summary>
    public byte Y { get; set; }

    /// <summary>Gets or sets the facing direction (0..8).</summary>
    public int Direction { get; set; }

    /// <summary>Gets or sets the NPC object kind (0..7), if applicable.</summary>
    public int? NpcObjectKind { get; set; }

    /// <summary>Gets or sets the character or monster level.</summary>
    public int Level { get; set; }

    /// <summary>Gets or sets the master level.</summary>
    public int MasterLevel { get; set; }
}
