// <copyright file="AddLanceForSummoner.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.CharacterCreated;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>A new Summoner knows the skill Lance from the start.</summary>
[Guid("AC326833-D60E-4705-A7DF-740FA37ACBA8")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AddLanceForSummoner_Name), Description = nameof(PlugInResources.AddLanceForSummoner_Description), ResourceType = typeof(PlugInResources))]
public sealed class AddLanceForSummoner() : InitialSkillPlugInBase(20, 45);
