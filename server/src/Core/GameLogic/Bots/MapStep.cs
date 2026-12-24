// <copyright file="MapStep.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.DataModel.Configuration;

/// <summary>A change of the map. Exactly one of both is there.</summary>
/// <param name="Warp">An entry of the list of warps.</param>
/// <param name="Gate">A gate of the current map.</param>
public sealed record MapStep(WarpInfo? Warp, EnterGate? Gate);
