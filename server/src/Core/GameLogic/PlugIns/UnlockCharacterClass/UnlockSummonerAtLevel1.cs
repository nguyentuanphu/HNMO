// <copyright file="UnlockSummonerAtLevel1.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.UnlockCharacterClass;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Unlocks the summoner at level 1.</summary>
[Guid("2DFFD751-7651-4FA1-93D1-9890CA0F04F1")]
[PlugIn]
[Display(Name = nameof(PlugInResources.UnlockSummonerAtLevel1_Name), Description = nameof(PlugInResources.UnlockSummonerAtLevel1_Description), ResourceType = typeof(PlugInResources))]
public class UnlockSummonerAtLevel1() : UnlockCharacterAtLevelBase(20, 1);
