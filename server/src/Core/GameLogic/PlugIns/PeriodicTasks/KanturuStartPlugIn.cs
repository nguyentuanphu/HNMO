// <copyright file="KanturuStartPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MiniGames;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>Opens the Kanturu event at the times of its timetable, except while the tower is open.</summary>
[Guid("A8F3C2D1-9E74-4ECB-8963-08A3697278C4")]
[PlugIn]
public class KanturuStartPlugIn : MiniGameStartBasePlugIn<KanturuStartConfiguration, KanturuGameServerState>
{
    /// <inheritdoc />
    public override MiniGameType Key => MiniGameType.Kanturu;

    /// <summary>Gets how the event runs.</summary>
    internal KanturuEventDefinition EventDefinition => this.Settings.EventDefinition ?? KanturuEventDefinition.CreateDefault();

    /// <summary>Gets how long the tower is open.</summary>
    internal TimeSpan TowerOpenDuration => this.Settings.TowerOpenDuration;

    /// <summary>Gets the stored end of the time in which the tower is open.</summary>
    internal DateTime? TowerEnd => this.Settings.TowerOpenUntilUtc?.ToUniversalTime();

    /// <inheritdoc />
    protected override bool IsAnnounced => false;

    /// <inheritdoc />
    public override object CreateDefaultConfig() => KanturuStartConfiguration.Default;

    /// <inheritdoc />
    /// <remarks>If the tower is open and has no game, this makes one.</remarks>
    public override async ValueTask<MiniGameContext?> GetMiniGameContextAsync(IGameContext gameContext, MiniGameDefinition miniGameDefinition)
    {
        var game = await base.GetMiniGameContextAsync(gameContext, miniGameDefinition).ConfigureAwait(false);
        if (this.GetTowerEnd(gameContext.Clock.UtcNow) is null || (game is not null && game.State != MiniGameState.Ended))
        {
            return game;
        }

        if (game is not null)
        {
            await StopAsync(gameContext, [game]).ConfigureAwait(false);
        }

        return await gameContext.MiniGames.GetOrCreateAsync(miniGameDefinition, null).ConfigureAwait(false);
    }

    /// <summary>Finds the plug-in of a running game.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns>The plug-in; <c>null</c> if it's switched off.</returns>
    internal static KanturuStartPlugIn? Find(IGameContext gameContext)
        => gameContext.PlugInManager.GetStrategy<MiniGameType, IPeriodicMiniGameStartPlugIn>(MiniGameType.Kanturu) as KanturuStartPlugIn;

    /// <summary>Gets the end of the time in which the tower is open.</summary>
    /// <param name="utcNow">The time.</param>
    /// <returns>The end; <c>null</c> if the tower isn't open.</returns>
    internal DateTime? GetTowerEnd(DateTime utcNow) => this.TowerEnd is { } end && end > utcNow ? end : null;

    /// <summary>Changes the time in which the tower is open, and stores it with the settings.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <param name="end">The end; <c>null</c> to close it.</param>
    /// <returns>The task.</returns>
    internal async ValueTask SetTowerEndAsync(IGameContext gameContext, DateTime? end)
    {
        var settings = this.Settings;
        settings.TowerOpenUntilUtc = end;
        if (gameContext.Configuration.PlugInConfigurations.FirstOrDefault(x => x.TypeId == typeof(KanturuStartPlugIn).GUID) is not { } known)
        {
            gameContext.LoggerFactory.CreateLogger<KanturuStartPlugIn>().LogWarning("The settings of the Kanturu event aren't stored, so the time of the tower is lost with the next start.");
            return;
        }

        known.SetConfiguration(settings, gameContext.PlugInManager.CustomConfigReferenceHandler);
        using var context = gameContext.PersistenceContextProvider.CreateNewTypedContext(typeof(PlugInConfiguration), false);
        if (await context.GetByIdAsync<PlugInConfiguration>(known.GetId()).ConfigureAwait(false) is { } stored)
        {
            stored.CustomConfiguration = known.CustomConfiguration;
            await context.SaveChangesAsync().ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    protected override KanturuGameServerState CreateState(IGameContext gameContext) => new(gameContext);

    /// <inheritdoc />
    /// <remarks>An open tower only stands in the way of the timetable.</remarks>
    protected override bool IsPreviousStillRunning(KanturuGameServerState state)
        => this.GetSharedGames(state.Context).Any(x => x.State is MiniGameState.Open or MiniGameState.Closed or MiniGameState.Playing && x is not KanturuGame { IsWon: true });

    /// <inheritdoc />
    protected override bool IsTimetableSuspended(KanturuGameServerState state) => this.GetTowerEnd(state.Context.Clock.UtcNow) is not null;

    /// <inheritdoc />
    /// <remarks>If the tower is still open here, somebody has forced the start. Then the tower closes for the new event.</remarks>
    protected override async ValueTask OnPrepareAsync(KanturuGameServerState state)
    {
        if (this.TowerEnd is not null)
        {
            await this.SetTowerEndAsync(state.Context, null).ConfigureAwait(false);
        }

        await StopAsync(state.Context, this.GetSharedGames(state.Context)).ConfigureAwait(false);
    }
}
