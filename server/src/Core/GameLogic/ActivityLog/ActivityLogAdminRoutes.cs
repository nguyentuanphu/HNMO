// <copyright file="ActivityLogAdminRoutes.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

/// <summary>Single route-constant table for administrator activity log endpoints.</summary>
public static class ActivityLogAdminRoutes
{
    /// <summary>Base admin route path.</summary>
    public const string Base = "/admin/activity-log";

    /// <summary>Query endpoint path.</summary>
    public const string Query = "/admin/activity-log/query";

    /// <summary>Settings read/update endpoint path.</summary>
    public const string Settings = "/admin/activity-log/settings";

    /// <summary>Archived cleanup preview endpoint path.</summary>
    public const string ArchivePreview = "/admin/activity-log/archive/preview";

    /// <summary>Archived cleanup execution endpoint path.</summary>
    public const string ArchiveCleanup = "/admin/activity-log/archive/cleanup";
}
