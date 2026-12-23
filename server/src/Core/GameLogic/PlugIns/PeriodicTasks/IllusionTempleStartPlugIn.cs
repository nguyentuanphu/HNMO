// <copyright file="IllusionTempleStartPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;

/// <summary>Opens the Illusion Temple by a timetable.</summary>
[Guid("3AD96A70-ED24-4979-80B8-169E464E545F")]
[PlugIn]
public class IllusionTempleStartPlugIn : MiniGameStartBasePlugIn<IllusionTempleStartConfiguration, IllusionTempleGameServerState>
{
    /// <inheritdoc />
    public override MiniGameType Key => MiniGameType.IllusionTemple;

    /// <inheritdoc />
    public override object CreateDefaultConfig() => IllusionTempleStartConfiguration.Default;

    /// <inheritdoc />
    protected override IllusionTempleGameServerState CreateState(IGameContext gameContext) => new(gameContext);
}
