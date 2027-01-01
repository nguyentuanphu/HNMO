// <copyright file="StaffPermissionEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

/// <summary>Per-character delegated staff permission assignment persisted via <see cref="PlugIns.IHnmoStateStore"/>.</summary>
public sealed class StaffPermissionEntry
{
    /// <summary>Gets or sets the staff character name.</summary>
    public string CharacterName { get; set; } = string.Empty;

    /// <summary>Gets or sets the owning account login name.</summary>
    public string Account { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether this character has full access to all permission groups.</summary>
    public bool FullAccess { get; set; }

    /// <summary>Gets or sets the granted permission groups out of the 7 <see cref="GmPermission"/> categories.</summary>
    public HashSet<GmPermission> Groups { get; set; } = [];

    /// <summary>Gets or sets the actor who last changed this entry.</summary>
    public string UpdatedBy { get; set; } = string.Empty;

    /// <summary>Gets or sets the UTC timestamp when this entry was last updated.</summary>
    public DateTime UpdatedAtUtc { get; set; }

    /// <summary>Gets or sets an optional host note explaining the assignment.</summary>
    public string? Note { get; set; }
}
