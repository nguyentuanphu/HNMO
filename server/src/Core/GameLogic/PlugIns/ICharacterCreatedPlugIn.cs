// <copyright file="ICharacterCreatedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;

/// <summary>Is called when a character was made, before that is saved.</summary>
/// <remarks>Unconfirmed: the signature, and when it's called.</remarks>
[Guid("B5588572-A324-4A94-9644-4DC3C8FEA4A4")]
[PlugInPoint("Character made", "Is called when a character was made.")]
public interface ICharacterCreatedPlugIn
{
    /// <summary>Is called when a character is new.</summary>
    /// <param name="player">The player, who has the turn of the persistence.</param>
    /// <param name="character">The character.</param>
    /// <returns>The task.</returns>
    ValueTask CharacterCreatedAsync(Player player, Character character);
}
