// <copyright file="StaffPermissionState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

/// <summary>Persisted staff permission assignments, unlisted-staff policy, and bounded newest-first audit trail.</summary>
public sealed class StaffPermissionState
{
    /// <summary>Gets or sets a value indicating whether staff characters not present in <see cref="StaffByCharacter"/> are refused (default <c>true</c>).</summary>
    public bool RefuseUnlistedStaff { get; set; } = true;

    /// <summary>Gets or sets per-character staff permission entries keyed by character name.</summary>
    public Dictionary<string, StaffPermissionEntry> StaffByCharacter { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets the newest-first audit trail capped to the last 200 entries.</summary>
    public List<StaffCommandAuditEntry> AuditTrail { get; set; } = [];
}
