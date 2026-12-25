// <copyright file="AddShortBowForFairyElf.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.CharacterCreated;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>A new Fairy Elf gets the item Short Bow.</summary>
[Guid("9EF17296-0436-4059-BC4E-0A71967F36EC")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AddShortBowForFairyElf_Name), Description = nameof(PlugInResources.AddShortBowForFairyElf_Description), ResourceType = typeof(PlugInResources))]
public sealed class AddShortBowForFairyElf() : InitialItemPlugInBase(8, new(0, 4), 1, 0, null);
