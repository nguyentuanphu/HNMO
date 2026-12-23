// <copyright file="StoredPlace.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;

/// <summary>Where an item was.</summary>
/// <param name="Part">The part of the storage.</param>
/// <param name="Item">The item.</param>
/// <param name="Slot">The slot.</param>
/// <param name="Durability">The durability or amount.</param>
internal readonly record struct StoredPlace(Storage Part, Item Item, byte Slot, double Durability);
