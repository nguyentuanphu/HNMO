// <copyright file="IPlayerAttackRestrictionPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Is asked before a player, its pet or its summoned monster hits another player.</summary>
[Guid("9130ECFA-9916-4074-92DC-5AEA17BC4F1A")]
[PlugInPoint("Player attack restriction", "Is asked before a player hits another one, which can be prevented.")]
public interface IPlayerAttackRestrictionPlugIn
{
    /// <summary>Is asked before a hit. It must be quick, because skills ask for everybody around.</summary>
    /// <param name="args">Both players. If it's cancelled, there is no hit.</param>
    void PlayerAttacking(PlayerAttackingArgs args);
}
