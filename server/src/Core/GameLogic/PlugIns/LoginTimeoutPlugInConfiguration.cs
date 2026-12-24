// <copyright file="LoginTimeoutPlugInConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>The settings for clients which do not log in.</summary>
public class LoginTimeoutPlugInConfiguration
{
    /// <summary>Gets or sets how long a client may be connected without a login.</summary>
    [Display(Name = nameof(PlugInResources.LoginTimeoutPlugInConfiguration_Timeout_Caption), ResourceType = typeof(PlugInResources))]
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(5);
}
