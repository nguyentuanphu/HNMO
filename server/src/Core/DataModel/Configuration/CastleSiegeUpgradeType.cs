// <copyright file="CastleSiegeUpgradeType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// The types of upgrades of the castle siege.
/// </summary>
public enum CastleSiegeUpgradeType : byte
{
    /// <summary>No type is defined.</summary>
    Undefined = 0,

    /// <summary>The defense.</summary>
    Defense = 1,

    /// <summary>The regeneration.</summary>
    Regen = 2,

    /// <summary>The life.</summary>
    Life = 3,
}
