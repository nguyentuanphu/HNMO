// <copyright file="MiniGameMapCreationPolicy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// Tells for whom the map of a mini game is created.
/// </summary>
public enum MiniGameMapCreationPolicy
{
    /// <summary>One for each party.</summary>
    OnePerParty = 0,

    /// <summary>One for each player.</summary>
    OnePerPlayer = 1,

    /// <summary>A shared one.</summary>
    Shared = 2,
}
