// <copyright file="MapSpawnExport.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared;

/// <summary>JSON export/import schema for map spawns and gates (§3.3).</summary>
public sealed class MapSpawnExport
{
    /// <summary>Gets or sets the format version (<c>"1.0"</c>).</summary>
    public string FormatVersion { get; set; } = "1.0";

    /// <summary>Gets or sets the exported monster spawns.</summary>
    public List<MapSpawnEntry> Spawns { get; set; } = [];

    /// <summary>Gets or sets the exported exit gates.</summary>
    public List<MapExitGateEntry> ExitGates { get; set; } = [];

    /// <summary>Gets or sets the exported enter gates.</summary>
    public List<MapEnterGateEntry> EnterGates { get; set; } = [];
}
