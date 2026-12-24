// <copyright file="MiniGameStartBasePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;

/// <summary>Base class for opening all mini games of one type for everybody.</summary>
/// <typeparam name="TConfiguration">The type of the settings.</typeparam>
/// <typeparam name="TGameState">The type of the state in one running game.</typeparam>
public abstract class MiniGameStartBasePlugIn<TConfiguration, TGameState> : PeriodicTaskBasePlugIn<TConfiguration, TGameState>, IPeriodicMiniGameStartPlugIn
    where TConfiguration : MiniGameStartConfiguration
    where TGameState : MiniGameStartState
{
    /// <inheritdoc />
    public abstract MiniGameType Key { get; }

    /// <summary>Gets a value indicating whether everybody hears of the open entrance.</summary>
    protected virtual bool IsAnnounced => true;

    /// <inheritdoc />
    public override async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        await base.ExecuteTaskAsync(gameContext).ConfigureAwait(false);
        await this.AnnounceAsync(this.GetState(gameContext)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask<TimeSpan?> GetDurationUntilNextStartAsync(IGameContext gameContext, MiniGameDefinition miniGameDefinition)
    {
        if (gameContext.MiniGames.TryGetRunningMiniGame(miniGameDefinition, null) is { State: MiniGameState.Open })
        {
            return new(TimeSpan.Zero);
        }

        var now = gameContext.Clock.UtcNow;
        var zone = (gameContext as GameContext)?.ServerTimeZone ?? TimeZoneInfo.Local;
        return new(this.IsEnabledOn(gameContext) ? this.GetNextStartUtc(now, zone) - now : null);
    }

    /// <inheritdoc />
    public virtual ValueTask<MiniGameContext?> GetMiniGameContextAsync(IGameContext gameContext, MiniGameDefinition miniGameDefinition)
        => new(gameContext.MiniGames.TryGetRunningMiniGame(miniGameDefinition, null));

    /// <inheritdoc />
    public bool IsEventActive(IGameContext gameContext) => this.GetSharedGames(gameContext).Any();

    /// <inheritdoc />
    public ValueTask DisposeRunningGamesAsync(IGameContext gameContext) => StopAsync(gameContext, this.GetSharedGames(gameContext));

    /// <summary>Ends games at once.</summary>
    /// <param name="context">The running game.</param>
    /// <param name="games">The mini games.</param>
    /// <returns>A task which ends when they are over.</returns>
    protected static async ValueTask StopAsync(IGameContext context, IEnumerable<MiniGameContext> games)
    {
        foreach (var game in games.ToList())
        {
            await (game is HostedMiniGame hosted ? new(hosted.StopAsync()) : context.MiniGames.RemoveAsync(game)).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    /// <remarks>A game which has ended doesn't count, also if its players are still there.</remarks>
    protected override bool IsPreviousStillRunning(TGameState state)
        => this.GetSharedGames(state.Context).Any(x => x.State is MiniGameState.Open or MiniGameState.Closed or MiniGameState.Playing);

    /// <inheritdoc />
    protected override async ValueTask OnStartedAsync(TGameState state)
    {
        // The players of the last games go back before the new ones open.
        await StopAsync(state.Context, this.GetSharedGames(state.Context).Where(x => x.State == MiniGameState.Ended)).ConfigureAwait(false);
        var definitions = state.Context.Configuration.MiniGameDefinitions
            .Where(x => x.Type == this.Key && x.MapCreationPolicy == MiniGameMapCreationPolicy.Shared && x.IsAvailable(state.Context))
            .ToList();
        var openTime = TimeSpan.Zero;
        foreach (var definition in definitions)
        {
            if (await state.Context.MiniGames.GetOrCreateAsync(definition, null).ConfigureAwait(false) is not null && definition.EnterDuration > openTime)
            {
                openTime = definition.EnterDuration;
            }
        }

        if (!this.IsAnnounced || openTime == TimeSpan.Zero)
        {
            return;
        }

        state.AnnouncedMinutes = (int)openTime.TotalMinutes;
        if (state.AnnouncedMinutes >= 1)
        {
            await ShowToAllAsync(state.Context, this.Settings.EntranceOpenedMessage, state.AnnouncedMinutes.Value).ConfigureAwait(false);
        }
    }

    /// <summary>Gets the running games which are for everybody.</summary>
    /// <param name="context">The running game.</param>
    /// <returns>The mini games.</returns>
    protected IEnumerable<MiniGameContext> GetSharedGames(IGameContext context)
        => context.MiniGames.GetRunningMiniGames(this.Key).Where(x => x.Definition.MapCreationPolicy == MiniGameMapCreationPolicy.Shared);

    /// <remarks>A format with a mistake is shown as it is.</remarks>
    private static async ValueTask ShowToAllAsync(IGameContext context, LocalizedString message, int minutes)
    {
        if (message.ToString() is not { Length: > 0 } text)
        {
            return;
        }

        text = text.Replace("{0}", minutes.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        foreach (var player in await context.GetPlayersAsync().ConfigureAwait(false))
        {
            player.Show<IShowMessagePlugIn>(x => x.ShowMessageAsync(text, MessageType.GoldenCenter));
        }
    }

    /// <summary>Gets the minutes to announce. They change with each full minute since the opening, also if the time isn't a number of full minutes.</summary>
    private static int GetMinutesLeft(HostedMiniGame game, DateTime now)
    {
        var enterTime = game.Definition.EnterDuration;
        return (int)enterTime.TotalMinutes - (int)(enterTime - (game.EnterEndsAtUtc - now)).TotalMinutes;
    }

    private async ValueTask AnnounceAsync(TGameState state)
    {
        if (state.AnnouncedMinutes is not { } announced)
        {
            return;
        }

        var now = state.Context.Clock.UtcNow;
        var open = this.GetSharedGames(state.Context).Where(x => x.State == MiniGameState.Open).ToList();
        if (open.Count == 0)
        {
            state.AnnouncedMinutes = null;
            await ShowToAllAsync(state.Context, this.Settings.EntranceClosedMessage, 0).ConfigureAwait(false);
            return;
        }

        var minutes = open.OfType<HostedMiniGame>().Select(x => GetMinutesLeft(x, now)).DefaultIfEmpty().Max();
        if (minutes >= 1 && minutes < announced)
        {
            state.AnnouncedMinutes = minutes;
            await ShowToAllAsync(state.Context, this.Settings.EntranceOpenedMessage, minutes).ConfigureAwait(false);
        }
    }
}
