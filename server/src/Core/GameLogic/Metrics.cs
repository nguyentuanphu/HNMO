// <copyright file="Metrics.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.Pathfinding;

/// <summary>The names of the meters which tell something about the running game.</summary>
/// <remarks>The meter of the parties isn't among them, like in the specification.</remarks>
public static class Metrics
{
    /// <summary>Gets the names.</summary>
    public static IEnumerable<string> Meters => [GameContext.MeterName, PlayerActions.Trade.BaseTradeAction.MeterName, PathFinder.MeterName];
}
