// <copyright file="KillTarget.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// The targets which have to be killed.
/// </summary>
public enum KillTarget
{
    /// <summary>Any object.</summary>
    AnyObject = 0,

    /// <summary>Any monster.</summary>
    AnyMonster = 1,

    /// <summary>A specific target.</summary>
    Specific = 2,
}
