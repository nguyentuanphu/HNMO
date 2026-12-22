// <copyright file="IAppearanceData.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

using HNMO.DataModel.Configuration;

/// <summary>
/// The appearance of a character.
/// </summary>
public interface IAppearanceData
{
    /// <summary>Occurs when the appearance has changed.</summary>
    event EventHandler? AppearanceChanged;

    /// <summary>Gets the character class.</summary>
    CharacterClass? CharacterClass { get; }

    /// <summary>Gets the status of the character.</summary>
    CharacterStatus CharacterStatus { get; }

    /// <summary>Gets the pose.</summary>
    CharacterPose Pose { get; }

    /// <summary>Gets a value indicating whether a full ancient set is equipped.</summary>
    bool FullAncientSetEquipped { get; }

    /// <summary>Gets the equipped items.</summary>
    IEnumerable<ItemAppearance> EquippedItems { get; }
}
