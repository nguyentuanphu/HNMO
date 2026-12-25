// <copyright file="AddManaRaysForMagicGladiator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.CharacterCreated;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>A new Magic Gladiator knows the skill Mana Rays from the start.</summary>
[Guid("D83347DB-4D33-47E9-B898-5EDB2777B8A1")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AddManaRaysForMagicGladiator_Name), Description = nameof(PlugInResources.AddManaRaysForMagicGladiator_Description), ResourceType = typeof(PlugInResources))]
public sealed class AddManaRaysForMagicGladiator() : InitialSkillPlugInBase(12, 73);
