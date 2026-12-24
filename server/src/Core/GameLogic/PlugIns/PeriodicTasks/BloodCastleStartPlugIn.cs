// <copyright file="BloodCastleStartPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Properties;

/// <summary>Opens the Blood Castle by a timetable.</summary>
[Guid("95E68C14-AD87-4B3C-AF46-45B8F1C3BC2A")]
[PlugIn]
[Display(Name = nameof(PlugInResources.BloodCastleStartPlugIn_Name), Description = nameof(PlugInResources.BloodCastleStartPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class BloodCastleStartPlugIn : MiniGameStartBasePlugIn<BloodCastleStartConfiguration, BloodCastleGameServerState>
{
    /// <inheritdoc />
    public override MiniGameType Key => MiniGameType.BloodCastle;

    /// <inheritdoc />
    public override object CreateDefaultConfig() => BloodCastleStartConfiguration.Default;

    /// <inheritdoc />
    protected override BloodCastleGameServerState CreateState(IGameContext gameContext) => new(gameContext);
}
