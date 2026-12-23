// <copyright file="ICharacterDeletedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;

/// <summary>Is called when a character was deleted, after that is saved.</summary>
/// <remarks>Unconfirmed: the signature, and when it's called.</remarks>
[Guid("566F8E98-D4A3-40AD-B2EF-1B8359259B7A")]
[PlugInPoint("Character deleted", "Is called when a character was deleted.")]
public interface ICharacterDeletedPlugIn
{
    /// <summary>Is called when a character is gone.</summary>
    /// <param name="player">The player, who has the turn of the persistence.</param>
    /// <param name="character">The character.</param>
    /// <returns>The task.</returns>
    ValueTask CharacterDeletedAsync(Player player, Character character);
}
