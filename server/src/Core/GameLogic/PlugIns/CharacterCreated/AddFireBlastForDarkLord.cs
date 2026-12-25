// <copyright file="AddFireBlastForDarkLord.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.CharacterCreated;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>A new Dark Lord knows the skill Fire Blast from the start.</summary>
[Guid("49D2D6F2-4E70-4F4B-B7CE-0645EC2F094A")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AddFireBlastForDarkLord_Name), Description = nameof(PlugInResources.AddFireBlastForDarkLord_Description), ResourceType = typeof(PlugInResources))]
public sealed class AddFireBlastForDarkLord() : InitialSkillPlugInBase(16, 74);
