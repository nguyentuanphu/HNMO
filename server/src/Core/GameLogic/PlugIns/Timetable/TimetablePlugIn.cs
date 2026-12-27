// <copyright file="TimetablePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Timetable;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;

/// <summary>Pushes an event, invasion, and boss timetable snapshot to players on world entry or request.</summary>
[Guid("B62D3841-904F-4E2A-B7C5-13D904A8E612")]
[PlugIn]
[Display(Name = nameof(PlugInResources.TimetablePlugIn_Name), Description = nameof(PlugInResources.TimetablePlugIn_Description), ResourceType = typeof(PlugInResources))]
public class TimetablePlugIn : IPlayerStateChangedPlugIn, ISupportCustomConfiguration<TimetableConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    /// <inheritdoc />
    public TimetableConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the backing state store.</summary>
    public IHnmoStateStore StateStore { get; set; } = FileHnmoStateStore.Instance;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new TimetableConfiguration();

    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (currentState != PlayerState.EnteredWorld || player.SelectedCharacter is null)
        {
            return;
        }

        await this.SendToPlayerAsync(player, requested: false).ConfigureAwait(false);
    }

    /// <summary>Builds and sends the timetable snapshot to <paramref name="player"/>.</summary>
    /// <param name="player">The target player.</param>
    /// <param name="requested">Whether the player explicitly requested the timetable.</param>
    /// <returns>The task.</returns>
    public async ValueTask SendToPlayerAsync(Player player, bool requested)
    {
        ArgumentNullException.ThrowIfNull(player);
        var cfg = this.Configuration ?? new TimetableConfiguration();
        var collected = TimetableEngine.CollectFromContext(player.GameContext, cfg);
        var winners = TimetableStore.ReadWinners(this.StateStore, cfg.FileName);
        var json = TimetableEngine.BuildSnapshotJson(cfg, collected, winners, player.GameContext.Clock.UtcNow);
        await player.ShowAsync<IHnmoTimetableViewPlugIn>(v => v.ShowTimetableAsync(json, requested)).ConfigureAwait(false);
    }
}
