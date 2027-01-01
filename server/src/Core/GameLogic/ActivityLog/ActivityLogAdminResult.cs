// <copyright file="ActivityLogAdminResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

/// <summary>Localized response returned by <see cref="ActivityLogAdminService"/>.</summary>
public sealed record ActivityLogAdminResult
{
    /// <summary>Gets the HTTP-aligned status code (<c>200</c>, <c>400</c>, <c>401</c>, <c>403</c>, <c>500</c>).</summary>
    public int Status { get; init; } = 200;

    /// <summary>Gets a value indicating whether the operation succeeded.</summary>
    public bool Ok { get; init; }

    /// <summary>Gets the machine-readable error code, if failed.</summary>
    public string? ErrorCode { get; init; }

    /// <summary>Gets the safe localized English or Vietnamese message.</summary>
    public string? Message { get; init; }

    /// <summary>Gets the returned viewer rows for query calls.</summary>
    public IReadOnlyList<ActivityLogAdminRowView> Rows { get; init; } = [];

    /// <summary>Gets the affected row count for preview or cleanup calls.</summary>
    public int AffectedCount { get; init; }

    /// <summary>Gets the current host settings for settings calls.</summary>
    public ActivityLogSettings? Settings { get; init; }
}
