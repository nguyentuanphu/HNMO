// <copyright file="IWalkStepPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Is called for the steps of the players.</summary>
/// <remarks>Unconfirmed: the parameters, the id and the texts of the plug-in point.</remarks>
[Guid("6C3E0C0F-6E0C-4C8B-8E0B-52B0E9E2F7A1")]
[PlugInPoint("Walk step", "Is called when a player has taken a step.")]
public interface IWalkStepPlugIn
{
    /// <summary>Is called when a player has taken a step, or was put to where its client is.</summary>
    /// <param name="player">The player.</param>
    /// <param name="step">The step. It has no direction when the player was put there.</param>
    /// <param name="stepDelay">The time which the player needs for it.</param>
    void WalkStepPerformed(Player player, WalkingStep step, TimeSpan stepDelay);
}
