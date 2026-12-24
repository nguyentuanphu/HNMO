// <copyright file="IllusionTempleStartPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Properties;

/// <summary>Opens the Illusion Temple by a timetable.</summary>
[Guid("3AD96A70-ED24-4979-80B8-169E464E545F")]
[PlugIn]
[Display(Name = nameof(PlugInResources.IllusionTempleStartPlugIn_Name), Description = nameof(PlugInResources.IllusionTempleStartPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class IllusionTempleStartPlugIn : MiniGameStartBasePlugIn<IllusionTempleStartConfiguration, IllusionTempleGameServerState>
{
    /// <inheritdoc />
    public override MiniGameType Key => MiniGameType.IllusionTemple;

    /// <inheritdoc />
    public override object CreateDefaultConfig() => IllusionTempleStartConfiguration.Default;

    /// <inheritdoc />
    protected override IllusionTempleGameServerState CreateState(IGameContext gameContext) => new(gameContext);
}
