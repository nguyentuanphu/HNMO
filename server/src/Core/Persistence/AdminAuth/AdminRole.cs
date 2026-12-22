// <copyright file="AdminRole.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.AdminAuth;

/// <summary>The roles of administrators which build on each other: a higher one includes the lower ones.</summary>
public enum AdminRole
{
    /// <summary>May look at things.</summary>
    Viewer = 0,

    /// <summary>May also manage the players and the running server.</summary>
    Operator = 1,

    /// <summary>May do everything.</summary>
    Administrator = 2,
}
