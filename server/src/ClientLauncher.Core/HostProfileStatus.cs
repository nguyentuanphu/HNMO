// <copyright file="HostProfileStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

/// <summary>
/// Outcome of reading a bundled or adjacent <c>hnmo-server.json</c> profile.
/// </summary>
public enum HostProfileStatus
{
    /// <summary>No <c>hnmo-server.json</c> file was found.</summary>
    NotFound,

    /// <summary>A valid <c>hnmo-server.json</c> profile was parsed.</summary>
    Loaded,

    /// <summary>An <c>hnmo-server.json</c> file was present but invalid.</summary>
    Invalid,
}
