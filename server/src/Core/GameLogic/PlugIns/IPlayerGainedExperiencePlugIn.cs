// <copyright file="IPlayerGainedExperiencePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Is called when a player gained experience for a kill.</summary>
[Guid("D5A0F2F1-3C1E-4E60-9E8B-59A6EF8A0C21")]
[PlugInPoint("Player gained experience", "Is called when a player gained experience for a kill.")]
public interface IPlayerGainedExperiencePlugIn
{
    /// <summary>Is called after the experience was added.</summary>
    /// <param name="player">The player.</param>
    /// <param name="experience">The calculated experience, even if the player couldn't take all of it.</param>
    /// <param name="killedObject">What was killed for it.</param>
    /// <returns>The task.</returns>
    ValueTask PlayerGainedExperienceAsync(Player player, int experience, IAttackable? killedObject);
}
