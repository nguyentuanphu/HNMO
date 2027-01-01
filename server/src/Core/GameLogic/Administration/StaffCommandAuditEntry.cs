// <copyright file="StaffCommandAuditEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

/// <summary>Structured audit trail entry for a staff chat command check (stored newest first).</summary>
public sealed class StaffCommandAuditEntry
{
    /// <summary>Gets or sets the UTC timestamp when the command was evaluated.</summary>
    public DateTime UtcTime { get; set; }

    /// <summary>Gets or sets the character name that attempted the command.</summary>
    public string Character { get; set; } = string.Empty;

    /// <summary>Gets or sets the owning account login name.</summary>
    public string Account { get; set; } = string.Empty;

    /// <summary>Gets or sets the command key (for example <c>/notice</c>).</summary>
    public string Command { get; set; } = string.Empty;

    /// <summary>Gets or sets the safely shortened command text.</summary>
    public string ShortenedText { get; set; } = string.Empty;

    /// <summary>Gets or sets the required permission group for the command.</summary>
    public GmPermission Group { get; set; }

    /// <summary>Gets or sets a value indicating whether the command was allowed.</summary>
    public bool Allowed { get; set; }

    /// <summary>Gets or sets the reason code explaining the allow or refuse decision.</summary>
    public string Reason { get; set; } = string.Empty;
}
