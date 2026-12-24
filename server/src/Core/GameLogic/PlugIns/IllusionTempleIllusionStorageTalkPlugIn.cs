// <copyright file="IllusionTempleIllusionStorageTalkPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Properties;

/// <summary>Takes the relic of the Illusion Temple for the forces of the illusion.</summary>
[Guid("C62B8D14-9F30-4A75-B5E8-1D47A0C396FB")]
[PlugIn]
[Display(Name = nameof(PlugInResources.IllusionTempleIllusionStorageTalkPlugIn_Name), Description = nameof(PlugInResources.IllusionTempleIllusionStorageTalkPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class IllusionTempleIllusionStorageTalkPlugIn : IllusionTempleTeamStorageTalkPlugInBase
{
    /// <inheritdoc />
    protected override short? DefaultNpcNumber => IllusionTempleGame.IllusionStorageNumber;

    /// <inheritdoc />
    protected override IllusionTempleTeam Team => IllusionTempleTeam.IllusionForces;
}
