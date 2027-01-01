// <copyright file="ActivityLogAdminFilter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

/// <summary>Admin viewer filter parameters using the host's configured time zone for start/end bounds.</summary>
public sealed record ActivityLogAdminFilter
{
    /// <summary>Gets the primary account substring filter (actor or partner).</summary>
    public string? Account { get; init; }

    /// <summary>Gets the optional second account filter (paired with <see cref="Account"/>; ignored without <see cref="Account"/>).</summary>
    public string? PartnerAccount { get; init; }

    /// <summary>Gets the character substring filter (actor or partner).</summary>
    public string? Character { get; init; }

    /// <summary>Gets the item summary, legacy ID, or description substring filter.</summary>
    public string? ItemText { get; init; }

    /// <summary>Gets the exact origin serial filter (strictly excludes legacy text matches).</summary>
    public Guid? OriginSerial { get; init; }

    /// <summary>Gets the exact activity kind filter.</summary>
    public ActivityEventKind? Kind { get; init; }

    /// <summary>Gets the allowed activity kind set filter.</summary>
    public IReadOnlySet<ActivityEventKind>? AllowedKinds { get; init; }

    /// <summary>Gets the exact combat mode filter.</summary>
    public string? CombatMode { get; init; }

    /// <summary>Gets the inclusive start date/time entered in the host's configured time zone.</summary>
    public DateTime? FromHostTime { get; init; }

    /// <summary>Gets the inclusive end date/time entered in the host's configured time zone.</summary>
    public DateTime? ToHostTime { get; init; }

    /// <summary>Gets a value indicating whether bot entries are excluded. Defaults to <c>true</c>.</summary>
    public bool ExcludeBots { get; init; } = true;

    /// <summary>Gets account names excluded from results (case-insensitive).</summary>
    public IReadOnlySet<string>? ExcludedAccounts { get; init; }

    /// <summary>Gets a value indicating whether blank primary accounts are excluded.</summary>
    public bool RequireAccount { get; init; }

    /// <summary>Gets the requested row limit (<c>1..2,000</c>; defaults to <see cref="ActivityLogAdminService.DefaultViewerLimit"/> = 250).</summary>
    public int? Limit { get; init; }

    /// <summary>Gets a value indicating whether to disable the result cap for exports/internal sweeps.</summary>
    public bool Unlimited { get; init; }
}
