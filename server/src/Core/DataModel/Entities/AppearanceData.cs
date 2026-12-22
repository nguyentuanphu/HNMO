// <copyright file="AppearanceData.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

using HNMO.DataModel.Configuration;

/// <summary>
/// The stored appearance of a character.
/// </summary>
public class AppearanceData : IAppearanceData
{
#pragma warning disable CS0067 // Nothing in this class raises the event.
    /// <inheritdoc />
    public event EventHandler? AppearanceChanged;
#pragma warning restore CS0067

    /// <summary>Gets or sets the character class.</summary>
    public virtual CharacterClass? CharacterClass { get; set; }

    /// <summary>Gets or sets the status of the character.</summary>
    public CharacterStatus CharacterStatus { get; set; }

    /// <summary>Gets or sets the pose.</summary>
    public CharacterPose Pose { get; set; }

    /// <summary>Gets or sets a value indicating whether a full ancient set is equipped.</summary>
    public bool FullAncientSetEquipped { get; set; }

    /// <summary>Gets the equipped items.</summary>
    [MemberOfAggregate]
    public virtual ICollection<ItemAppearance> EquippedItems { get; protected set; } = null!;

    /// <inheritdoc />
    IEnumerable<ItemAppearance> IAppearanceData.EquippedItems => this.EquippedItems;
}
