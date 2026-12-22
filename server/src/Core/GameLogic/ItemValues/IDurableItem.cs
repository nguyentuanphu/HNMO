// <copyright file="IDurableItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The properties of an item which decide its maximum durability.
/// </summary>
public interface IDurableItem
{
    /// <summary>Gets the level of the item.</summary>
    int Level { get; }

    /// <summary>Gets the durability of this kind of item, before any bonus.</summary>
    int BaseDurability { get; }

    /// <summary>Gets a value indicating whether the item can be worn.</summary>
    bool IsWearable { get; }

    /// <summary>Gets a value indicating whether the item is a trainable pet.</summary>
    bool IsTrainablePet { get; }

    /// <summary>Gets a value indicating whether the item is an ancient one.</summary>
    bool IsAncient { get; }

    /// <summary>Gets a value indicating whether the item has an excellent option.</summary>
    bool IsExcellent { get; }
}
