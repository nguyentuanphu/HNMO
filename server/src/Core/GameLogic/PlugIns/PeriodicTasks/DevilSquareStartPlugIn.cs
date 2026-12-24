// <copyright file="DevilSquareStartPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Properties;

/// <summary>Opens the Devil Square by a timetable.</summary>
[Guid("61C61A58-211E-4D6A-9EA1-D25E0C4A47C5")]
[PlugIn]
[Display(Name = nameof(PlugInResources.DevilSquareStartPlugIn_Name), Description = nameof(PlugInResources.DevilSquareStartPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class DevilSquareStartPlugIn : MiniGameStartBasePlugIn<DevilSquareStartConfiguration, DevilSquareGameServerState>
{
    /// <inheritdoc />
    public override MiniGameType Key => MiniGameType.DevilSquare;

    /// <inheritdoc />
    public override object CreateDefaultConfig() => DevilSquareStartConfiguration.Default;

    /// <inheritdoc />
    protected override DevilSquareGameServerState CreateState(IGameContext gameContext) => new(gameContext);
}
