// <copyright file="AddRingOfWarriorLevel40ForNewCharacters.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.CharacterCreated;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.GameLogic.Properties;

/// <summary>Each new character gets the Ring of Warrior for level 40.</summary>
[Guid("19B0BB9D-32C9-4DBC-BD95-41801D078962")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AddRingOfWarriorLevel40ForNewCharacters_Name), Description = nameof(PlugInResources.AddRingOfWarriorLevel40ForNewCharacters_Description), ResourceType = typeof(PlugInResources))]
public sealed class AddRingOfWarriorLevel40ForNewCharacters() : InitialItemPlugInBase(null, new(20, 13), InventoryConstants.LastEquippableItemSlotIndex + 1, 1, null);
