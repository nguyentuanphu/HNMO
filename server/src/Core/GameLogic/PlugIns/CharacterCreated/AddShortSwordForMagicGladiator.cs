// <copyright file="AddShortSwordForMagicGladiator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.CharacterCreated;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>A new Magic Gladiator gets the item Short Sword.</summary>
[Guid("3D2790E3-B757-46FD-8618-2441B7E9E2B3")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AddShortSwordForMagicGladiator_Name), Description = nameof(PlugInResources.AddShortSwordForMagicGladiator_Description), ResourceType = typeof(PlugInResources))]
public sealed class AddShortSwordForMagicGladiator() : InitialItemPlugInBase(12, new(1, 0), 0, 0, null);
