// <copyright file="IllusionTempleIllusionStorageTalkPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.MiniGames;

/// <summary>Takes the relic of the Illusion Temple for the forces of the illusion.</summary>
[Guid("C62B8D14-9F30-4A75-B5E8-1D47A0C396FB")]
[PlugIn]
public class IllusionTempleIllusionStorageTalkPlugIn : IllusionTempleTeamStorageTalkPlugInBase
{
    /// <inheritdoc />
    protected override short? DefaultNpcNumber => IllusionTempleGame.IllusionStorageNumber;

    /// <inheritdoc />
    protected override IllusionTempleTeam Team => IllusionTempleTeam.IllusionForces;
}
