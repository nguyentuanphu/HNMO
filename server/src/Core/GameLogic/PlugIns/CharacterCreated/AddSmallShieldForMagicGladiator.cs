// <copyright file="AddSmallShieldForMagicGladiator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.CharacterCreated;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>A new Magic Gladiator gets the item Small Shield.</summary>
[Guid("74FC7D85-7AA0-4437-88BA-CE008FD31745")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AddSmallShieldForMagicGladiator_Name), Description = nameof(PlugInResources.AddSmallShieldForMagicGladiator_Description), ResourceType = typeof(PlugInResources))]
public sealed class AddSmallShieldForMagicGladiator() : InitialItemPlugInBase(12, new(0, 6), 1, 0, null);
