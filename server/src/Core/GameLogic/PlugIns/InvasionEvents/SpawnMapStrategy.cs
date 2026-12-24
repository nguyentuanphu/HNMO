// <copyright file="SpawnMapStrategy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.InvasionEvents;

/// <summary>On which of its maps a kind of monster appears.</summary>
public enum SpawnMapStrategy
{
    /// <summary>On one of them, which is drawn for each invasion.</summary>
    RandomMap,

    /// <summary>On all of them.</summary>
    AllMaps,
}
