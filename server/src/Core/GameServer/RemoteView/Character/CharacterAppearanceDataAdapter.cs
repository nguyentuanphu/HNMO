// <copyright file="CharacterAppearanceDataAdapter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using Character = HNMO.DataModel.Entities.Character;

/// <summary>Describes how a character looks which isn't in the world.</summary>
public class CharacterAppearanceDataAdapter : IAppearanceData
{
    private readonly Character _character;

    /// <summary>Initializes a new instance of the <see cref="CharacterAppearanceDataAdapter"/> class.</summary>
    /// <param name="character">The character.</param>
    public CharacterAppearanceDataAdapter(Character character)
    {
        this._character = character;
        List<Item> items = [.. (character.Inventory?.Items ?? []).Where(x => x.ItemSlot <= InventoryConstants.LastEquippableItemSlotIndex)];
        this.FullAncientSetEquipped = CharacterAppearance.HasFullAncientSet(items);
        this.EquippedItems = [.. items.Select(x => new WornItem(x))];
    }

    /// <inheritdoc />
    /// <remarks>It never changes.</remarks>
    public event EventHandler? AppearanceChanged
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public CharacterClass? CharacterClass => this._character.CharacterClass;

    /// <inheritdoc />
    public CharacterStatus CharacterStatus => this._character.CharacterStatus;

    /// <inheritdoc />
    public CharacterPose Pose => this._character.Pose;

    /// <inheritdoc />
    public bool FullAncientSetEquipped { get; }

    /// <inheritdoc />
    public IEnumerable<ItemAppearance> EquippedItems { get; }

    /// <summary>How a worn item looks. It's never stored.</summary>
    private sealed class WornItem : ItemAppearance
    {
        /// <summary>Initializes a new instance of the <see cref="WornItem"/> class.</summary>
        /// <param name="item">The item.</param>
        public WornItem(Item item)
        {
            (this.ItemSlot, this.Definition, this.Level) = (item.ItemSlot, item.Definition, item.Level);
            this.VisibleOptions = [.. CharacterAppearance.GetVisibleOptions(item)];
        }
    }
}
