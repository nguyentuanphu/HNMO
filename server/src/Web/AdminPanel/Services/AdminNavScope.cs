// <copyright file="AdminNavScope.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

/// <summary>What a menu page's settings apply to (#506 Phase 2, "Scope badges").</summary>
public enum AdminNavScope
{
    /// <summary>One copy for every season: the host computer's files, the admin users, the shared accounts and coins, the website.</summary>
    Shared,

    /// <summary>Saved in this season's own database and used by this season's game program only.</summary>
    ThisSeason,
}
