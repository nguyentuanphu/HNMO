// <copyright file="HostProfileStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

/// <summary>
/// Whether a host profile was found and could be used.
/// </summary>
public enum HostProfileStatus
{
    /// <summary>
    /// There is no profile file; the launcher keeps its own server list.
    /// </summary>
    Missing,

    /// <summary>
    /// The profile is valid and selects the server.
    /// </summary>
    Valid,

    /// <summary>
    /// The profile exists but can't be used; connecting is blocked until the host fixes it.
    /// </summary>
    Invalid,
}
