// <copyright file="UnlockDarkLordAtLevel250.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.UnlockCharacterClass;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Unlocks the dark lord at level 250.</summary>
[Guid("2DFFD75A-765D-4FA7-93DD-9890CA0F04F0")]
[PlugIn]
[Display(Name = nameof(PlugInResources.UnlockDarkLordAtLevel250_Name), Description = nameof(PlugInResources.UnlockDarkLordAtLevel250_Description), ResourceType = typeof(PlugInResources))]
public class UnlockDarkLordAtLevel250() : UnlockCharacterAtLevelBase(16, 250);
