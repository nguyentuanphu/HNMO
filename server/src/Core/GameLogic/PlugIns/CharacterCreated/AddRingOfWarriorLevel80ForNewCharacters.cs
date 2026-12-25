// <copyright file="AddRingOfWarriorLevel80ForNewCharacters.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.CharacterCreated;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.GameLogic.Properties;

/// <summary>Each new character gets the Ring of Warrior for level 80.</summary>
[Guid("BF9A7B67-9404-4E86-B1A4-77B96C19F55C")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AddRingOfWarriorLevel80ForNewCharacters_Name), Description = nameof(PlugInResources.AddRingOfWarriorLevel80ForNewCharacters_Description), ResourceType = typeof(PlugInResources))]
public sealed class AddRingOfWarriorLevel80ForNewCharacters() : InitialItemPlugInBase(null, new(20, 13), InventoryConstants.LastEquippableItemSlotIndex + 2, 2, null);
