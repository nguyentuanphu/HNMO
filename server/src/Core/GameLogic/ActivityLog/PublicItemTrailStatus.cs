// <copyright file="PublicItemTrailStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

/// <summary>Outcome status returned by <see cref="PublicItemTrailService"/>.</summary>
public enum PublicItemTrailStatus
{
    /// <summary>Query succeeded.</summary>
    Ok = 200,

    /// <summary>Invalid realm, date range, or event type (not cached).</summary>
    BadRequest = 400,

    /// <summary>Disabled by either the signed policy switch or the host per-season switch.</summary>
    Forbidden = 403,

    /// <summary>Rate limited or search concurrency wait expired.</summary>
    RateLimited = 429,
}
