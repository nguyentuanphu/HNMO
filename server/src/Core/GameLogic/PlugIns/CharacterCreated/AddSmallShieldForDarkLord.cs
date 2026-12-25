// <copyright file="AddSmallShieldForDarkLord.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.CharacterCreated;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>A new Dark Lord gets the item Small Shield.</summary>
[Guid("CD60BD4A-2BD5-4E36-95D0-EDB6B94CDDD8")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AddSmallShieldForDarkLord_Name), Description = nameof(PlugInResources.AddSmallShieldForDarkLord_Description), ResourceType = typeof(PlugInResources))]
public sealed class AddSmallShieldForDarkLord() : InitialItemPlugInBase(16, new(0, 6), 1, 0, null);
