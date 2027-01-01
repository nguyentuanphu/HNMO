// <copyright file="HubLinkPollResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

/// <summary>Outcome of bounded Hub host-account link polling.</summary>
/// <param name="Status">Final poll status.</param>
/// <param name="Attempts">Number of poll attempts executed.</param>
/// <param name="StoppedOnTerminalState">True when polling stopped immediately upon receiving a terminal status.</param>
public sealed record HubLinkPollResult(HubLinkPollStatus Status, int Attempts, bool StoppedOnTerminalState);
