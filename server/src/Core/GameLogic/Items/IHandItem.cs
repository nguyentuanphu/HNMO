// <copyright file="IHandItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The properties of an item which decide whether it can be held together with another one.
/// </summary>
public interface IHandItem
{
    /// <summary>Gets a value indicating whether the item has a definition of the slots where it can be worn.</summary>
    bool HasWearableSlots { get; }

    /// <summary>Gets the number of covered columns. Items with 2 or more need both hands.</summary>
    int Width { get; }

    /// <summary>Gets a value indicating whether the item is a shield.</summary>
    bool IsShield { get; }

    /// <summary>Gets a value indicating whether the item is ammunition, such as arrows.</summary>
    bool IsAmmunition { get; }

    /// <summary>Gets a value indicating whether the item can be worn in either hand.</summary>
    bool FitsEitherHand { get; }
}
