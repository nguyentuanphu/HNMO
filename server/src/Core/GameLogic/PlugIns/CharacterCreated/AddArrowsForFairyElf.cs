// <copyright file="AddArrowsForFairyElf.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.CharacterCreated;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>A new Fairy Elf gets the item Arrows.</summary>
[Guid("71B6EB8D-E676-4B22-9E7E-15C7C3969852")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AddArrowsForFairyElf_Name), Description = nameof(PlugInResources.AddArrowsForFairyElf_Description), ResourceType = typeof(PlugInResources))]
public sealed class AddArrowsForFairyElf() : InitialItemPlugInBase(8, new(15, 4), 0, 0, 255);
