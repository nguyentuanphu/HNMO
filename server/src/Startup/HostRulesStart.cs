// <copyright file="HostRulesStart.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.IO;
using HNMO.GameLogic;
using HNMO.Interfaces;

/// <summary>Puts the functions of a host without a linked account in force when the server starts.</summary>
internal static class HostRulesStart
{
    /// <summary>A database younger than this was made by the start which is going on.</summary>
    private static readonly TimeSpan FirstStartTime = TimeSpan.FromHours(1);

    /// <summary>Notes the first start with these rules and puts them in force.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <param name="nowUtc">The time now.</param>
    public static void Apply(string saveDirectory, DateTimeOffset nowUtc)
    {
        DeveloperHub.NoteHostRulesStart(nowUtc, WasInUse(saveDirectory, DeveloperHub.ReadState(), nowUtc));
        HostFeatureSource.Use(DeveloperHub.EvaluateHostRules);
    }

    /// <summary>Whether the server was in use before this start: its database, or what the hub module noted, is older.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <param name="state">The saved state of the hub module.</param>
    /// <param name="nowUtc">The time now.</param>
    /// <returns><c>true</c> for a server which existed.</returns>
    internal static bool WasInUse(string saveDirectory, DeveloperHubState state, DateTimeOffset nowUtc)
    {
        var limit = nowUtc.UtcDateTime - FirstStartTime;
        if (new[] { state.SetupReportedUtc, state.SetupTriedUtc, state.LastWeeklyUtc, state.LastWeeklyTryUtc, state.GraceStartedUtc }.Any(t => t < limit))
        {
            return true;
        }

        if (GrandfatherSealStore.RanBefore(saveDirectory, limit))
        {
            return true;
        }

        // PostgreSQL writes this file once, when the database is made.
        var versionFile = Path.Combine(saveDirectory, "database", "PG_VERSION");
        return File.Exists(versionFile) && File.GetLastWriteTimeUtc(versionFile) < limit;
    }
}
