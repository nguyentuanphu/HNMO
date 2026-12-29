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

    /// <summary>Runs the periodic save check for a single <paramref name="player"/>.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public ValueTask UpdatePlayerAsync(Player player) => this.UpdateAsync(player);

    /// <inheritdoc />
    protected override async ValueTask UpdateAsync(Player player)
    {
        var isEligible = player.PlayerState.CurrentState == PlayerState.EnteredWorld
            || (player.PlayerState.CurrentState == PlayerState.NpcDialogOpened
                && (player.Vault is not null || player.ShopStorage is { StoreOpen: true }));
        if (!isEligible)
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
