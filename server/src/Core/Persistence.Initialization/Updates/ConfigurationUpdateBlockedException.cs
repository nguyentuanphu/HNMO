// <copyright file="ConfigurationUpdateBlockedException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

/// <summary>An update can't run on this data. Nothing was changed, and it's tried again the next time.</summary>
/// <param name="updateName">The name of the update.</param>
/// <param name="report">What is in the way.</param>
public class ConfigurationUpdateBlockedException(string updateName, string report)
    : InvalidOperationException($"The update '{updateName}' was not applied (nothing was changed): {report}")
{
    /// <summary>Gets the name of the update.</summary>
    public string UpdateName => updateName;

    /// <summary>Gets what is in the way.</summary>
    public string Report => report;
}
