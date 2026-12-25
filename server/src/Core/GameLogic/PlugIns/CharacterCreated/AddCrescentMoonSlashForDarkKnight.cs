// <copyright file="AddCrescentMoonSlashForDarkKnight.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.CharacterCreated;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>A new Dark Knight knows the skill Crescent Moon Slash from the start.</summary>
[Guid("2BB94D35-0DEF-4458-84AC-ECAAE6E896BE")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AddCrescentMoonSlashForDarkKnight_Name), Description = nameof(PlugInResources.AddCrescentMoonSlashForDarkKnight_Description), ResourceType = typeof(PlugInResources))]
public sealed class AddCrescentMoonSlashForDarkKnight() : InitialSkillPlugInBase(4, 44);
