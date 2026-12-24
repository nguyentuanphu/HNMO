// <copyright file="UnlockMagicGladiatorAtLevel220.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.UnlockCharacterClass;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Unlocks the magic gladiator at level 220.</summary>
[Guid("8C765FF3-B574-41C6-9151-ABC10D3FD959")]
[PlugIn]
[Display(Name = nameof(PlugInResources.UnlockMagicGladiatorAtLevel220_Name), Description = nameof(PlugInResources.UnlockMagicGladiatorAtLevel220_Description), ResourceType = typeof(PlugInResources))]
public class UnlockMagicGladiatorAtLevel220() : UnlockCharacterAtLevelBase(12, 220);
