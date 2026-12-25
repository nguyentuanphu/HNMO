// <copyright file="AddEnergyBallForDarkWizard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.CharacterCreated;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>A new Dark Wizard knows the skill Energy Ball from the start.</summary>
[Guid("6A721FED-51CD-41AD-BA7C-EC1642FFF00A")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AddEnergyBallForDarkWizard_Name), Description = nameof(PlugInResources.AddEnergyBallForDarkWizard_Description), ResourceType = typeof(PlugInResources))]
public sealed class AddEnergyBallForDarkWizard() : InitialSkillPlugInBase(0, 17);
