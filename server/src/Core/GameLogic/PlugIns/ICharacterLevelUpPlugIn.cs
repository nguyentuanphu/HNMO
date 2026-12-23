// <copyright file="ICharacterLevelUpPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Is called when the level of a character has risen.</summary>
[Guid("049D9A94-504B-4BED-9DC9-13793F8AC7E4")]
[PlugInPoint("Character level up", "Is called when the level of a character has risen.")]
public interface ICharacterLevelUpPlugIn
{
    /// <summary>Is called once for each gain of experience, even if it brought several levels.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    ValueTask CharacterLeveledUpAsync(Player player);
}
