// <copyright file="DevilSquareGameServerState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

/// <summary>How far the opening of the Devil Square is.</summary>
/// <param name="context">The running game.</param>
public class DevilSquareGameServerState(IGameContext context) : MiniGameStartState(context);
