// <copyright file="HostSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>What the host has set for the database. Stands in for the HNMO original until it moves here.</summary>
public class HostSettings
{
    /// <summary>Gets or sets the address of the server.</summary>
    public string? DatabaseHost { get; set; }

    /// <summary>Gets or sets the port of the server.</summary>
    public int? DatabasePort { get; set; }

    /// <summary>Gets or sets the name of the database.</summary>
    public string? DatabaseName { get; set; }

    /// <summary>Gets or sets the name of the owner of the database.</summary>
    public string? DatabaseUser { get; set; }

    /// <summary>Gets or sets the password of the owner.</summary>
    public string? DatabasePassword { get; set; }
}
