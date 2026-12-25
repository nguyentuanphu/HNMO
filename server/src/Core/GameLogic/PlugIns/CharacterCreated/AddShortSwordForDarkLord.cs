// <copyright file="AddShortSwordForDarkLord.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.CharacterCreated;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>A new Dark Lord gets the item Short Sword.</summary>
[Guid("BAC120D0-D981-4EBB-8F5A-0EC19434AF16")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AddShortSwordForDarkLord_Name), Description = nameof(PlugInResources.AddShortSwordForDarkLord_Description), ResourceType = typeof(PlugInResources))]
public sealed class AddShortSwordForDarkLord() : InitialItemPlugInBase(16, new(1, 0), 0, 0, null);
