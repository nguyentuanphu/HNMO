// <copyright file="KanturuInfo.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>What the gateway to the Kanturu event says.</summary>
/// <param name="State">The state.</param>
/// <param name="Detail">The detail of the state.</param>
/// <param name="CanEnter">Whether players can enter.</param>
/// <param name="PlayerCount">The number of living players.</param>
/// <param name="Time">The time which is left, or the time until the next event.</param>
internal sealed record KanturuInfo(KanturuState State, byte Detail, bool CanEnter, int PlayerCount, TimeSpan Time);
