// <copyright file="ReducedRequirement.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Consumption;

/// <summary>The requirement of an item which an option reduces.</summary>
public enum ReducedRequirement
{
    /// <summary>The option doesn't reduce a requirement.</summary>
    None,

    /// <summary>The option reduces the required strength.</summary>
    Strength,

    /// <summary>The option reduces the required agility.</summary>
    Agility,
}
