// <copyright file="LoginTimeoutPlugInConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>The settings for clients which do not log in.</summary>
public class LoginTimeoutPlugInConfiguration
{
    /// <summary>Gets or sets how long a client may be connected without a login.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(5);
}
