// <copyright file="AddChargeForRageFighter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.CharacterCreated;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>A new Rage Fighter knows the skill Charge from the start.</summary>
[Guid("53F23DDD-3676-4D24-8DFF-2EF657255832")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AddChargeForRageFighter_Name), Description = nameof(PlugInResources.AddChargeForRageFighter_Description), ResourceType = typeof(PlugInResources))]
public sealed class AddChargeForRageFighter() : InitialSkillPlugInBase(24, 269);
