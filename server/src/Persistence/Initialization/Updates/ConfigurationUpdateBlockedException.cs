// <copyright file="ConfigurationUpdateBlockedException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

/// <summary>
/// Thrown by an update which found the data in a state in which it must not run (unknown or customized data, or
/// data it can't change without risking items). An update throws it <b>before it changes anything</b>, so nothing is
/// saved and the update is not marked as installed: it stays pending and runs again on the next start, after the
/// host has resolved what the <see cref="Report"/> says. The <see cref="DataUpdateService"/> skips such an update and
/// goes on with the others.
/// </summary>
public sealed class ConfigurationUpdateBlockedException : InvalidOperationException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ConfigurationUpdateBlockedException"/> class.
    /// </summary>
    /// <param name="updateName">The name of the blocked update.</param>
    /// <param name="report">The readable report: why it is blocked, and what to do.</param>
    public ConfigurationUpdateBlockedException(string updateName, string report)
        : base($"The update '{updateName}' was not applied (nothing was changed): {report}")
    {
        this.UpdateName = updateName;
        this.Report = report;
    }

    /// <summary>
    /// Gets the name of the blocked update.
    /// </summary>
    public string UpdateName { get; }

    /// <summary>
    /// Gets the readable report of the reasons.
    /// </summary>
    public string Report { get; }
}
