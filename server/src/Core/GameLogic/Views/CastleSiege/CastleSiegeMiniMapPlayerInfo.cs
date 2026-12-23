// <copyright file="CastleSiegeMiniMapPlayerInfo.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>A player on the small map.</summary>
/// <param name="X">The x-coordinate.</param>
/// <param name="Y">The y-coordinate.</param>
public sealed record CastleSiegeMiniMapPlayerInfo(byte X, byte Y);
