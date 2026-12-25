// <copyright file="AddSmallAxeForDarkKnight.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.CharacterCreated;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>A new Dark Knight gets the item Small Axe.</summary>
[Guid("2377C222-4418-4F17-8388-1F8825E6243C")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AddSmallAxeForDarkKnight_Name), Description = nameof(PlugInResources.AddSmallAxeForDarkKnight_Description), ResourceType = typeof(PlugInResources))]
public sealed class AddSmallAxeForDarkKnight() : InitialItemPlugInBase(4, new(0, 1), 0, 0, null);
