// <copyright file="ConfigurationUpdate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// An update of the configuration.
/// </summary>
public class ConfigurationUpdate
{
    /// <summary>Gets or sets the key.</summary>
    public Guid Key { get; set; }

    /// <summary>Gets or sets the version.</summary>
    public int Version { get; set; } = 1;

    /// <summary>Gets or sets the name.</summary>
    public LocalizedString Name { get; set; }

    /// <summary>Gets or sets the description.</summary>
    public LocalizedString Description { get; set; }

    /// <summary>Gets or sets the time of the creation.</summary>
    public DateTime? CreatedAt { get; set; }

    /// <summary>Gets or sets the time of the update.</summary>
    public DateTime? UpdatedAt { get; set; }

    /// <summary>Gets or sets the time of the installation.</summary>
    public DateTime? InstalledAt { get; set; }

    /// <inheritdoc />
    public override string ToString() => $"{this.Name} ({this.Key})";
}
