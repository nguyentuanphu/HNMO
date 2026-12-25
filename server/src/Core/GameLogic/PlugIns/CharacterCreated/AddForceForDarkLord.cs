// <copyright file="AddForceForDarkLord.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.CharacterCreated;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>A new Dark Lord knows the skill Force from the start.</summary>
[Guid("D197321F-1BAC-4A82-8548-13674AF6D82C")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AddForceForDarkLord_Name), Description = nameof(PlugInResources.AddForceForDarkLord_Description), ResourceType = typeof(PlugInResources))]
public sealed class AddForceForDarkLord() : InitialSkillPlugInBase(16, 60);
