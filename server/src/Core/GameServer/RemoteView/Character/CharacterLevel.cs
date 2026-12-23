// <copyright file="CharacterLevel.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using HNMO.GameLogic.Attributes;
using Character = HNMO.DataModel.Entities.Character;

/// <summary>Reads the level of characters which aren't in the world.</summary>
internal static class CharacterLevel
{
    /// <summary>Gets the level.</summary>
    /// <param name="character">The character.</param>
    /// <returns>The level, at least 1. Unconfirmed: without the master level.</returns>
    public static ushort GetLevel(this Character character)
        => Math.Max(1, character.Attributes.FirstOrDefault(x => x.Definition == Stats.Level)?.Value ?? 1).ToUInt16Clamped();
}
