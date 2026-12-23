// <copyright file="CastleSiegeMiniMapNpcInfo.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>A gate or a statue on the small map.</summary>
/// <param name="IsGate">Whether it's a gate.</param>
/// <param name="X">The x-coordinate of the place where it was set up.</param>
/// <param name="Y">The y-coordinate of the place where it was set up.</param>
public sealed record CastleSiegeMiniMapNpcInfo(bool IsGate, byte X, byte Y);
