// <copyright file="BugReportsState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.BugReports;

/// <summary>Persisted state container for <see cref="BugReportsPlugIn"/>.</summary>
public sealed class BugReportsState
{
    /// <summary>Gets or sets the bounded list of recorded reports.</summary>
    public List<BugReportEntry> Reports { get; set; } = [];
}
