// <copyright file="ICharacterMasterLevelUpPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Is called when the master level of a character has risen.</summary>
[Guid("4F63B5A9-2E4E-4F0F-8A6B-19B7A9E1D4C3")]
[PlugInPoint("Character master level up", "Is called when the master level of a character has risen.")]
public interface ICharacterMasterLevelUpPlugIn
{
    /// <summary>Is called for each new master level.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    ValueTask CharacterMasterLeveledUpAsync(Player player);
}
