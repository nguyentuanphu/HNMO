// <copyright file="PeriodicSaveProgressPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Saves each player in the world now and then.</summary>
/// <remarks>Each player has its own time, which begins when it is in the world. What was sold meanwhile is settled before.</remarks>
[Guid("CEBBD5BD-B0DF-4768-816D-AF8DF78888B2")]
[PlugIn]
[Display(Name = nameof(PlugInResources.PeriodicSaveProgressPlugIn_Name), Description = nameof(PlugInResources.PeriodicSaveProgressPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class PeriodicSaveProgressPlugIn : PlayerTaskPlugInBase, ISupportCustomConfiguration<PeriodicSaveProgressPlugInConfiguration>, ISupportDefaultCustomConfiguration
{
    private readonly PlayerTimes _times = new();

    /// <inheritdoc />
    public PeriodicSaveProgressPlugInConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new PeriodicSaveProgressPlugInConfiguration();

    /// <inheritdoc />
    protected override async ValueTask UpdateAsync(Player player)
    {
        if (player.PlayerState.CurrentState != PlayerState.EnteredWorld)
        {
            return;
        }

        if (this._times.IsOver(player, (this.Configuration ??= new PeriodicSaveProgressPlugInConfiguration()).Interval))
        {
            await player.GameContext.Restrictions.SettlePendingSalesAsync(player).ConfigureAwait(false);
            await player.SaveProgressAsync().ConfigureAwait(false);
        }
    }
}
