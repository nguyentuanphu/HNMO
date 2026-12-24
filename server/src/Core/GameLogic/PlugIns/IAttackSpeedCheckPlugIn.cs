// <copyright file="IAttackSpeedCheckPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;

/// <summary>Can refuse an attack which comes too early.</summary>
/// <remarks>Unconfirmed: the parameters and the texts of the plug-in point.</remarks>
[Guid("6E2D7A1B-5C3F-4F0E-9B7A-1D2C3E4F5A6B")]
[PlugInPoint("Attack speed check", "Is asked before a player attacks or uses a skill. It can refuse it.")]
public interface IAttackSpeedCheckPlugIn
{
    /// <summary>Is asked before an attack.</summary>
    /// <param name="player">The player.</param>
    /// <param name="skill">The skill; <c>null</c> for an attack without one.</param>
    /// <param name="args">Refuses the attack when it's cancelled.</param>
    /// <returns>The task.</returns>
    ValueTask IsAttackAllowedAsync(Player player, Skill? skill, CancelEventArgs args);
}
