// <copyright file="PeriodicSaveProgressPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Saves each player in the world now and then.</summary>
/// <remarks>Unconfirmed: each player has its own time, which begins when it is in the world.</remarks>
[Guid("CEBBD5BD-B0DF-4768-816D-AF8DF78888B2")]
[PlugIn]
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
            await player.SaveProgressAsync().ConfigureAwait(false);
        }
    }
}
