// <copyright file="ChaosCastleStartPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;

/// <summary>Opens the Chaos Castle by a timetable.</summary>
[Guid("3AD96A70-ED24-4979-80B8-169E461E548F")]
[PlugIn]
public class ChaosCastleStartPlugIn : MiniGameStartBasePlugIn<ChaosCastleStartConfiguration, ChaosCastleGameServerState>
{
    /// <inheritdoc />
    public override MiniGameType Key => MiniGameType.ChaosCastle;

    /// <inheritdoc />
    public override object CreateDefaultConfig() => ChaosCastleStartConfiguration.Default;

    /// <inheritdoc />
    protected override ChaosCastleGameServerState CreateState(IGameContext gameContext) => new(gameContext);
}
