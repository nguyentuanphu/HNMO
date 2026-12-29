// <copyright file="BugReportEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.BugReports;

/// <summary>Represents a stored player bug report or automated client error report.</summary>
/// <param name="Id">The unique report identifier.</param>
/// <param name="Kind">The report category (<c>bug</c> or <c>auto_error</c>).</param>
/// <param name="AccountLoginName">The submitting account login name.</param>
/// <param name="CharacterName">The submitting character name.</param>
/// <param name="Summary">Short sanitized summary text.</param>
/// <param name="Detail">Sanitized report body text.</param>
/// <param name="CreatedAtUtc">UTC timestamp when the report was recorded.</param>
public sealed record BugReportEntry(
    string Id,
    string Kind,
    string AccountLoginName,
    string CharacterName,
    string Summary,
    string Detail,
    DateTime CreatedAtUtc);
