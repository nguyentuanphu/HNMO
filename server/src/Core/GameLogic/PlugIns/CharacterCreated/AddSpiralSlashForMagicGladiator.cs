// <copyright file="AddSpiralSlashForMagicGladiator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.CharacterCreated;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>A new Magic Gladiator knows the skill Spiral Slash from the start.</summary>
[Guid("83B0D163-7E97-40FC-851A-D5500B4BB33E")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AddSpiralSlashForMagicGladiator_Name), Description = nameof(PlugInResources.AddSpiralSlashForMagicGladiator_Description), ResourceType = typeof(PlugInResources))]
public sealed class AddSpiralSlashForMagicGladiator() : InitialSkillPlugInBase(12, 57);
