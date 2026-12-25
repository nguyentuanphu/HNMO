// <copyright file="AddStarfallForFairyElf.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.CharacterCreated;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>A new Fairy Elf knows the skill Starfall from the start.</summary>
[Guid("5AC4F8C8-8B4C-4DD6-B1CF-D4F6491DC17A")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AddStarfallForFairyElf_Name), Description = nameof(PlugInResources.AddStarfallForFairyElf_Description), ResourceType = typeof(PlugInResources))]
public sealed class AddStarfallForFairyElf() : InitialSkillPlugInBase(8, 46);
