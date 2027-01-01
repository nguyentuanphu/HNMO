// <copyright file="HostSettingApplicability.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

/// <summary>Classifies host settings as startup-only (restart required) or live-reloadable.</summary>
public enum HostSettingApplicability
{
    /// <summary>Change applies live without restarting the server process.</summary>
    Live = 0,

    /// <summary>Change takes effect only after restarting the server process.</summary>
    StartupOnly = 1,
}
