// <copyright file="IllusionTempleAllianceStorageTalkPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Properties;

/// <summary>Takes the relic of the Illusion Temple for the allied forces.</summary>
[Guid("7F4C09B5-28EA-4D63-8C1F-6B0A95E3D472")]
[PlugIn]
[Display(Name = nameof(PlugInResources.IllusionTempleAllianceStorageTalkPlugIn_Name), Description = nameof(PlugInResources.IllusionTempleAllianceStorageTalkPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class IllusionTempleAllianceStorageTalkPlugIn : IllusionTempleTeamStorageTalkPlugInBase
{
    /// <inheritdoc />
    protected override short? DefaultNpcNumber => IllusionTempleGame.AlliedStorageNumber;

    /// <inheritdoc />
    protected override IllusionTempleTeam Team => IllusionTempleTeam.AlliedForces;
}
