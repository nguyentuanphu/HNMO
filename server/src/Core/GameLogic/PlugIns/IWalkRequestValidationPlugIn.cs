// <copyright file="IWalkRequestValidationPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.Pathfinding;

/// <summary>Can refuse the walks which clients ask for.</summary>
/// <remarks>Unconfirmed: the parameters, the id and the texts of the plug-in point.</remarks>
[Guid("0B1A5C52-3C0E-4E57-9B57-3A9C1B1C7F64")]
[PlugInPoint("Walk request validation", "Is called before a player walks. It can refuse the walk.")]
public interface IWalkRequestValidationPlugIn
{
    /// <summary>Is called before a player walks.</summary>
    /// <param name="player">The player.</param>
    /// <param name="target">The end of the walk.</param>
    /// <param name="steps">The steps.</param>
    /// <param name="args">Refuses the walk when it's cancelled.</param>
    /// <returns>The task.</returns>
    ValueTask ValidateWalkRequestAsync(Player player, Point target, ReadOnlyMemory<WalkingStep> steps, CancelEventArgs args);
}
